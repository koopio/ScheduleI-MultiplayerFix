using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using MelonLoader;

[assembly: MelonInfo(typeof(MultiplayerFix.Mod), "Schedule I Multiplayer Fix", "0.2.2", "koopio")]
[assembly: MelonGame("TVGS", "Schedule I")]

namespace MultiplayerFix;

public sealed partial class Mod : MelonMod
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static double Now => Clock.Elapsed.TotalSeconds;
    private static readonly JoinPolicy Client = new();
    private static readonly PendingRacks Racks = new();
    private static JoinLog? report;
    private static int sequence;
    private static bool timedOut;
    private const string Local = "Local";
    private static object? products;
    private static MethodInfo? hasSent, rackWriter;
    private static bool graceLogged, mtuLogged, rackLogged;
    [ThreadStatic] private static bool releasing;
    private static double nextCheck;
    private const BindingFlags Methods = BindingFlags.Public | BindingFlags.NonPublic |
                                         BindingFlags.Instance | BindingFlags.DeclaredOnly;

    public override void OnInitializeMelon()
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ScheduleI-MultiplayerFix", "Logs");
            string player = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "AppData", "LocalLow", "TVGS", "Schedule I", "Player.log");
            report = new JoinLog(dir, () => Now, player);
        }
        catch (Exception ex) { MelonLogger.Warning($"Local log unavailable ({ex.GetType().Name}). See MelonLoader/Latest.log."); }
        try
        {
            var folder = Path.GetDirectoryName(Environment.ProcessPath!)!;
            var path = Path.Combine(folder, "Schedule I_Data", "il2cpp_data", "Metadata", "global-metadata.dat");
            using var input = File.OpenRead(path);
            using var sha = System.Security.Cryptography.SHA256.Create();
            if (Convert.ToHexString(sha.ComputeHash(input)) !=
                "E775C97DA277DA8EB1A90265478F3B65C9C3D6464AFF4F7255D45280A1D1181F")
            {
                Warn("Unsupported game build. No patches applied.");
                return;
            }
        }
        catch { Warn("Game build could not be verified. No patches applied."); return; }
        var config = MelonPreferences.CreateCategory("ScheduleIMultiplayerFix");
        bool mtu = config.CreateEntry("LimitSteamMessages", true).Value;
        bool grace = config.CreateEntry("ClientProgressGrace", true).Value;
        bool racks = config.CreateEntry("ExperimentalRackOrder", true).Value;
        bool cleanup = config.CreateEntry("CloseStaleSessions", true).Value;
        bool indicator = config.CreateEntry("ShowMenuStatus", true).Value;
        report?.Note("BUILD", $"0.4.7f12 IL2CPP verified. Message limit={mtu}, grace={grace}, racks={racks}, session cleanup={cleanup}.");

        // Game interop assemblies are generated on the user's first MelonLoader launch.
        foreach (var name in new[] { "Assembly-CSharp", "Il2CppFishNet.Runtime" })
        {
            try { Assembly.Load(name); } catch { /* Also search already loaded assemblies below. */ }
        }
        const string queue = "ScheduleOne.Networking.ReplicationQueue";
        const string load = "ScheduleOne.Persistence.LoadManager";
        Hook(load, "LoadAsClient", 1, nameof(Joining), prefix: true);
        if (mtu) Hook("FishySteamworks.FishySteamworks", "GetMTU", 1, nameof(Mtu), typeof(int));
        bool start = Hook(queue, "OnStartClient", 0, nameof(StartClient));
        bool progress = Hook(queue, "RpcLogic___SetReplicationTask_2971853958", 2, nameof(TaskChanged),
            second: typeof(string));
        bool done = Hook(queue, "RpcLogic___SetReplicationDone_328543758", 1, nameof(ReplicationDone));
        bool reset = Hook(load, "ExitToMenu", 3, nameof(Reset), prefix: true);
        if (grace && start && progress && done && reset)
            Hook(queue, "get_LocalPlayerReplicationTimedOut", 0, nameof(Timeout), typeof(bool));
        Hook(load, "set_LoadStatus", 1, nameof(LoadChanged));
        Hook(load, "set_IsGameLoaded", 1, nameof(Completed), first: typeof(bool));
        Hook("ScheduleOne.Networking.FishNetSteamAuthenticator", "OnHostAuthenticationResult",
            2, nameof(AuthResult), second: typeof(bool));
        Hook(queue, "OnSpawnServer", 1, nameof(PeerJoined));
        Hook(queue, "SetReplicationTask", 2, nameof(PeerTask), second: typeof(string));
        bool finishing = Hook(queue, "SetReplicationDone", 1, nameof(PeerFinishing), prefix: true);
        bool disconnected = EnableDisconnect(cleanup && reset);
        if (racks && reset && finishing && disconnected) EnableRackOrder();
        if (indicator) Hook("ScheduleOne.UI.MainMenu.MainMenuController", "Start", 0, nameof(MenuReady));
        if (report == null) partialSetup = true;
        customSetup = !(mtu && grace && racks && cleanup);
        WriteInfo("Initialization complete. Check for skipped hooks above.");
    }

    public override void OnDeinitializeMelon()
    {
        report?.Dispose();
        report = null;
    }

    private static void Joining()
    {
        menuVisible = false;
        report?.End(Local, "New join attempt.");
        report?.Stage(Local, "Joining");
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
            WriteInfo("Hooked " + type + "." + name);
            return true;
        }
        catch (Exception e)
        {
            Warn($"Skipped {type}.{name} ({e.GetType().Name}). Check the game and MelonLoader versions.");
            return false;
        }
    }

    private static void Mtu(ref int __result)
    {
        var limited = JoinPolicy.LimitMtu(__result);
        if (!mtuLogged && limited != __result)
        {
            mtuLogged = true;
            report?.Note("LIMIT", $"Steam message budget changed from {__result} to {limited} bytes.");
            MelonLogger.Msg($"Steam message budget: {__result} -> {limited} bytes.");
        }
        __result = limited;
    }

    private static void StartClient()
    {
        menuVisible = false;
        Client.Start();
        timedOut = false;
        report?.Stage(Local, "ReplicationStart");
        graceLogged = false;
        MelonLogger.Msg("Local replication started.");
    }

    private static void TaskChanged(string __1)
    {
        if (!Client.Progress(__1, Now)) return;
        var stage = JoinPolicy.Stage(__1);
        report?.Stage(Local, stage);
        MelonLogger.Msg("Replication: " + stage);
    }

    private static void ReplicationDone()
    {
        Client.Finish();
        report?.End(Local, "Received replication completion. World readiness is separate.");
    }

    private static void LoadChanged(object __0)
    {
        try
        {
            var stage = JoinPolicy.Stage(__0?.ToString());
            if (stage != "Other") report?.Stage(Local, stage);
        }
        catch { /* A diagnostic must not break loading. */ }
    }

    private static void Completed(bool __0)
    {
        if (!__0) return;
        Client.Finish();
        report?.End(Local, "World loaded.");
        WriteInfo("World loaded.");
    }

    private static void Timeout(ref bool __result)
    {
        if (!__result) return;
        if (!Client.AllowGrace(Now))
        {
            if (!timedOut) report?.Note("TIMEOUT", "Game replication timer expired. No recent task change or grace exhausted. Check the last host and client stages.");
            timedOut = true;
            return;
        }
        __result = false;
        if (graceLogged) return;
        graceLogged = true;
        WriteInfo("Recent replication progress. Allowing up to 30 additional seconds.");
    }

    private static void AuthResult(bool __1)
    {
        if (__1) WriteInfo("Host accepted authentication.");
        else report?.Note("AUTH_FAILED", "Host rejected authentication. Verify Steam login and retry with a fresh invite. The cause was not provided.");
    }

    private static void PeerJoined(object __0)
    {
        try
        {
            var key = Pointer(__0);
            if (Peers.Remove(key, out var old)) report?.End(old.Label, "New replication attempt.");
            var peer = Peers[key] = new Peer(Now);
            report?.Stage(peer.Label, "Starting");
        }
        catch { Warn("Peer diagnostics unavailable."); }
    }

    private static void PeerTask(object __0, string __1)
    {
        try
        {
            if (!Peers.TryGetValue(Pointer(__0), out var peer)) return;
            peer.Last = Now;
            peer.Warned = false;
            var stage = JoinPolicy.Stage(__1);
            if (peer.Stage == stage) return;
            peer.Stage = stage;
            report?.Stage(peer.Label, stage);
            MelonLogger.Msg($"Server: {stage} at {Now - peer.Start:F1}s.");
        }
        catch { /* Diagnostics only. */ }
    }

    private static void PeerFinishing(object __0)
    {
        try
        {
            var key = Pointer(__0);
            Racks.Pump(Now, Warn, key);
            if (Peers.Remove(key, out var peer))
            {
                report?.End(peer.Label, $"Host sending completion after {Now - peer.Start:F1}s. Client receipt unknown.");
                MelonLogger.Msg($"Server: sending completion after {Now - peer.Start:F1}s.");
            }
        }
        catch { Warn("Unable to flush before replication completion."); }
    }

    private static void Reset()
    {
        report?.EndAll("Returned to menu. This may be a voluntary exit.");
        Client.Finish();
        products = null;
        Peers.Clear();
        closing = null;
        Racks.Clear();
        rackLogged = false;
    }

    private static void Warn(string message)
    {
        if (message.StartsWith("Skipped", StringComparison.Ordinal) || message.StartsWith("Rack ordering unavailable", StringComparison.Ordinal))
            partialSetup = true;
        report?.Note("WARN", message);
        MelonLogger.Warning(message);
    }

    private static void WriteInfo(string message)
    {
        report?.Note("INFO", message);
        MelonLogger.Msg(message);
    }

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
            int clientId = (int)__0.GetType().GetProperty("ClientId")!.GetValue(__0)!;
            if (clientId < 0) return true;
            if (Racks.Count >= PendingRacks.Limit)
            {
                Warn("Rack queue full. Flushing older operations for this peer first.");
                Racks.Pump(Now, Warn, peer);
            }
            var entry = new PendingRacks.Entry(
                () => ReferenceEquals(manager, products) && Pointer(__0) == peer &&
                    (int)__0.GetType().GetProperty("ClientId")!.GetValue(__0)! == clientId &&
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
                WriteInfo("Deferring targeted rack data until product definitions are sent.");
            }
            return false;
        }
        catch { Warn("Could not check product readiness. Using original RPC."); return true; }
    }

    public override void OnUpdate()
    {
        if ((Racks.Count == 0 && Peers.Count == 0) || Now < nextCheck) return;
        nextCheck = Now + 0.05;
        foreach (var peer in Peers.Values)
        {
            if (peer.Warned || Now - peer.Last < 20) continue;
            peer.Warned = true;
            Warn($"Server: no stage update for 20s at {peer.Stage}. This alone does not prove a stall.");
        }
        Racks.Pump(Now, Warn);
    }

    private static readonly Dictionary<IntPtr, Peer> Peers = new();
    private sealed class Peer
    {
        internal readonly string Label = $"Host / peer {++sequence}";
        internal readonly double Start;
        internal double Last;
        internal string Stage = "Starting";
        internal bool Warned;
        internal Peer(double start) => Start = Last = start;
    }
}
