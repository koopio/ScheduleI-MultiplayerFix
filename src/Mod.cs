using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using MelonLoader;

[assembly: MelonInfo(typeof(MultiplayerFix.Mod), "Schedule I Multiplayer Fix", "0.1.0-alpha.1", "koopio")]
[assembly: MelonGame("TVGS", "Schedule I")]

namespace MultiplayerFix;

public sealed class Mod : MelonMod
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static double Now => Clock.Elapsed.TotalSeconds;
    private static readonly JoinPolicy Client = new();
    private static readonly PendingRacks Racks = new();
    private static object? products;
    private static MethodInfo? hasSent, rackWriter;
    private static bool graceLogged, mtuLogged, rackLogged;
    [ThreadStatic] private static bool releasing;
    private static double nextCheck;
    private const BindingFlags Methods = BindingFlags.Public | BindingFlags.NonPublic |
                                         BindingFlags.Instance | BindingFlags.DeclaredOnly;

    public override void OnInitializeMelon()
    {
        var config = MelonPreferences.CreateCategory("ScheduleIMultiplayerFix");
        bool mtu = config.CreateEntry("LimitSteamMessages", true).Value;
        bool grace = config.CreateEntry("ClientProgressGrace", true).Value;
        bool racks = config.CreateEntry("ExperimentalRackOrder", false).Value;

        // Game interop assemblies are generated on the user's first MelonLoader launch.
        foreach (var name in new[] { "Assembly-CSharp", "FishySteamworks", "FishNet.Runtime" })
        {
            try { Assembly.Load(name); } catch { /* Also search already loaded assemblies below. */ }
        }
        const string queue = "ScheduleOne.Networking.ReplicationQueue";
        const string load = "ScheduleOne.Persistence.LoadManager";
        if (mtu) Hook("FishySteamworks.FishySteamworks", "GetMTU", 1, nameof(Mtu), typeof(int));
        bool start = Hook(queue, "OnStartClient", 0, nameof(StartClient));
        bool progress = Hook(queue, "set_CurrentReplicationTask", 1, nameof(TaskChanged),
            first: typeof(string));
        bool done = Hook(queue, "set_ReplicationDoneForLocalPlayer", 1, nameof(Completed),
            first: typeof(bool));
        bool reset = Hook(load, "ExitToMenu", 3, nameof(Reset), prefix: true);
        if (grace && start && progress && done && reset)
            Hook(queue, "get_LocalPlayerReplicationTimedOut", 0, nameof(Timeout), typeof(bool));
        Hook(load, "set_LoadStatus", 1, nameof(LoadChanged));
        Hook(load, "set_IsGameLoaded", 1, nameof(Completed), first: typeof(bool));
        Hook("ScheduleOne.Networking.FishNetSteamAuthenticator", "OnHostAuthenticationResult",
            2, nameof(AuthResult), second: typeof(bool));
        Hook(queue, "OnSpawnServer", 1, nameof(PeerJoined));
        bool finishing = Hook(queue, "SetReplicationDone", 1, nameof(PeerFinishing), prefix: true);
        if (racks && reset && finishing) EnableRackOrder();
        MelonLogger.Msg("Alpha initialized. Check hook results before testing.");
    }

    private static MethodInfo Resolve(string typeName, string method, int count)
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = asm.GetType("Il2Cpp" + typeName) ?? asm.GetType(typeName);
            if (type == null) continue;
            var target = type.GetMethods(Methods).SingleOrDefault(m =>
                m.Name == method && m.GetParameters().Length == count);
            if (target != null) return target;
        }
        throw new MissingMethodException(typeName, method);
    }

    private bool Hook(string type, string name, int count, string handler,
        Type? result = null, Type? first = null, Type? second = null, bool prefix = false)
    {
        try
        {
            var method = Resolve(type, name, count);
            var args = method.GetParameters();
            if (method.ReturnType != (result ?? typeof(void)) ||
                (first != null && args[0].ParameterType != first) ||
                (second != null && args[1].ParameterType != second))
                throw new InvalidOperationException("Signature mismatch");
            var patch = new HarmonyMethod(typeof(Mod), handler);
            HarmonyInstance.Patch(method, prefix: prefix ? patch : null, postfix: prefix ? null : patch);
            MelonLogger.Msg("Hooked " + type + "." + name);
            return true;
        }
        catch (Exception e)
        {
            MelonLogger.Warning($"Skipped {type}.{name} ({e.GetType().Name})");
            return false;
        }
    }

    private static void Mtu(ref int __result)
    {
        var limited = JoinPolicy.LimitMtu(__result);
        if (!mtuLogged && limited != __result)
        {
            mtuLogged = true;
            MelonLogger.Msg($"Steam message budget: {__result} -> {limited} bytes.");
        }
        __result = limited;
    }

    private static void StartClient()
    {
        Client.Start();
        graceLogged = false;
        MelonLogger.Msg("Local replication started.");
    }

    private static void TaskChanged(string __0)
    {
        if (Client.Progress(__0, Now)) MelonLogger.Msg("Replication: " + JoinPolicy.Stage(__0));
    }

    private static void LoadChanged(object __0)
    {
        try { MelonLogger.Msg("Load: " + JoinPolicy.Stage(__0?.ToString())); }
        catch { /* A diagnostic must not break loading. */ }
    }

    private static void Completed(bool __0)
    {
        if (!__0) return;
        Client.Finish();
        MelonLogger.Msg("Local replication or world load complete.");
    }

    private static void Timeout(ref bool __result)
    {
        if (!__result || !Client.AllowGrace(Now)) return;
        __result = false;
        if (graceLogged) return;
        graceLogged = true;
        MelonLogger.Msg("Recent replication progress. Allowing up to 30 additional seconds.");
    }

    private static void AuthResult(bool __1) =>
        MelonLogger.Msg(__1 ? "Host accepted authentication." : "Host rejected authentication.");

    private static void PeerJoined() => MelonLogger.Msg("Server: replication started for a peer.");

    private static void PeerFinishing(object __0)
    {
        if (Racks.Count > 0)
        {
            try { Racks.Pump(Now, Warn, Pointer(__0)); }
            catch { Warn("Unable to flush before replication completion."); }
        }
        MelonLogger.Msg("Server: replication completion sent to a peer.");
    }

    private static void Reset()
    {
        Client.Finish();
        products = null;
        Racks.Clear();
        rackLogged = false;
    }

    private static void Warn(string message) => MelonLogger.Warning(message);

    // Optional host-only ordering guard, exclusively for targeted initial rack RPCs.
    private void EnableRackOrder()
    {
        const string product = "ScheduleOne.Product.ProductManager";
        const string rack = "ScheduleOne.ObjectScripts.DryingRack";
        const string writer = "RpcWriter___Target_PleaseReceiveOp_1575047616";
        try
        {
            hasSent = Resolve(product, "HasSentProductDataToConnection", 1);
            rackWriter = Resolve(rack, writer, 2);
            if (hasSent.ReturnType != typeof(bool) ||
                hasSent.GetParameters()[0].ParameterType != rackWriter.GetParameters()[0].ParameterType)
                throw new InvalidOperationException();
            if (Hook(product, "OnStartServer", 0, nameof(CaptureProducts)))
                Hook(rack, writer, 2, nameof(BeforeRack), prefix: true);
        }
        catch { Warn("Rack ordering unavailable for this build."); }
    }

    private static void CaptureProducts(object __instance) => products = __instance;

    private static IntPtr Pointer(object value) =>
        (IntPtr)(value.GetType().GetProperty("Pointer")!.GetValue(value) ?? IntPtr.Zero);

    private static bool Flag(object value, string name) =>
        (bool)value.GetType().GetProperty(name)!.GetValue(value)!;

    private static bool BeforeRack(object __instance, object __0, object __1)
    {
        var manager = products;
        if (releasing || manager == null || __0 == null || __1 == null) return true;
        try
        {
            if (Flag(__0, "IsLocalClient")) return true;
            var peer = Pointer(__0);
            var entry = new PendingRacks.Entry(
                () => ReferenceEquals(manager, products) && Pointer(__0) == peer &&
                    Flag(__0, "IsActive") && Flag(__instance, "IsSpawned"),
                () => (bool)hasSent!.Invoke(manager, new[] { __0 })!,
                () =>
                {
                    releasing = true;
                    try { rackWriter!.Invoke(__instance, new[] { __0, __1 }); }
                    finally { releasing = false; }
                }, Now);
            if (!Racks.Hold(peer, entry)) return true;
            if (!rackLogged)
            {
                rackLogged = true;
                MelonLogger.Msg("Deferring targeted rack data until product definitions are sent.");
            }
            return false;
        }
        catch { Warn("Could not check product readiness. Using original RPC."); return true; }
    }

    public override void OnUpdate()
    {
        if (Racks.Count == 0 || Now < nextCheck) return;
        nextCheck = Now + 0.05;
        Racks.Pump(Now, Warn);
    }
}
