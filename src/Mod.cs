using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using MelonLoader;

[assembly: MelonInfo(typeof(MultiplayerFix.Mod), "Schedule I Multiplayer Fix", MultiplayerFix.JoinLog.Version, "koopio")]
[assembly: MelonGame("TVGS", "Schedule I")]

namespace MultiplayerFix;

public sealed partial class Mod : MelonMod
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static double Now => Clock.Elapsed.TotalSeconds;
    private static readonly JoinPolicy Client = new();
    private static readonly PendingStations Stations = new();
    private static JoinLog? report;
    private static int sequence;
    private static bool timedOut;
    private const string Local = "Local";
    private static object? hostQueue, products;
    private static MethodInfo? hasSent, rackSend, mixWriter;
    private static string loadStage = "";
    private static bool graceLogged, mtuLogged, steamSeen, rackLogged, mixerLogged;
    private static bool queueBudget, transportTimeout;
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
                "CFDA14BE3C5C2FDA2850C996D259A4009CA6C5E4567B78ADA051CC2EA06507AF")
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
        bool mixers = config.CreateEntry("OrderMixingStations", true).Value;
        bool indicator = config.CreateEntry("ShowMenuStatus", true).Value;
        bool overlay = config.CreateEntry("CloseStaleLoadingScreen", true).Value;
        queueBudget = config.CreateEntry("IncreaseSteamQueue", true).Value;
        transportTimeout = config.CreateEntry("ExtendSteamTimeout", true).Value;
        bool guard = config.CreateEntry("HoldRefusedMessages", true).Value;
        bool console = config.CreateEntry("IgnoreConsoleClicks", true).Value;
        report?.Note("CONFIG", $"Racks={racks}, mixers={mixers}, loading screen={overlay}, Steam queue={queueBudget}, Steam timeout={transportTimeout}, hold refused messages={guard}.");
        report?.Note("BUILD", $"0.4.8f10 IL2CPP verified. Message limit={mtu}, grace={grace}, ignore console clicks={console}.");
        if (console) EnableConsoleGuard();

        // Game interop assemblies are generated on the user's first MelonLoader launch.
        foreach (var name in new[] { "Assembly-CSharp", "Il2CppFishNet.Runtime" })
        {
            try { Assembly.Load(name); } catch { /* Also search already loaded assemblies below. */ }
        }
        const string queue = "ScheduleOne.Networking.ReplicationQueue";
        const string load = "ScheduleOne.Persistence.LoadManager";
        Hook("FishySteamworks.Server.ServerSocket", "OnRemoteConnectionState", 1, nameof(HostTransport), prefix: true);
        Hook("FishySteamworks.Client.ClientSocket", "OnLocalConnectionState", 1, nameof(ClientTransport), prefix: true);
        // The native compiler inlines many small methods, so a patch on them never runs.
        // Every method below has a direct caller in the game or is called through a table or delegate.
        Hook(load, "JoinGame", 1, nameof(Joining), first: typeof(string));
        if (guard) EnableSendGuard();
        if (mtu) Hook("FishySteamworks.FishySteamworks", "GetMTU", 1, nameof(Mtu), typeof(int));
        bool start = Hook(queue, "OnStartClient", 0, nameof(StartClient));
        bool progress = Hook(queue, "RpcReader___Target_SetReplicationTask_2971853958", 2, nameof(TaskChanged));
        bool done = Hook(queue, "RpcReader___Target_SetReplicationDone_328543758", 2, nameof(ReplicationDone));
        bool reset = Hook(load, "ExitToMenu", 2, nameof(Reset), second: typeof(bool), prefix: true);
        if (grace && start && progress && done && reset)
            Hook(queue, "get_LocalPlayerReplicationTimedOut", 0, nameof(Timeout), typeof(bool));
        Hook(load, "InvokeOnLoadComplete", 0, nameof(Completed));
        Hook("ScheduleOne.Networking.FishNetSteamAuthenticator", "OnHostAuthenticationResult",
            2, nameof(AuthResult), second: typeof(bool));
        bool disconnected = Hook("ScheduleOne.Networking.FishNetSteamAuthenticator",
            "ServerManager_OnRemoteConnectionState", 2, nameof(PeerConnection), prefix: true);
        bool joined = disconnected && Hook(queue, "OnSpawnServer", 1, nameof(PeerJoined));
        if ((racks || mixers) && reset && joined) EnableStationOrder(racks, mixers);
        if (overlay && done && reset) EnableScreenGuard();
        if (indicator) Hook("ScheduleOne.UI.MainMenu.MainMenuController", "Start", 0, nameof(MenuReady));
        if (report == null) partialSetup = true;
        customSetup = !(mtu && grace && racks && mixers && overlay && queueBudget && transportTimeout && guard && console);
        WriteInfo("Initialization complete. Check for skipped hooks above.");
    }

    public override void OnDeinitializeMelon()
    {
        report?.Dispose();
        report = null;
    }

    private static void HostTransport(object __instance, object __0) => Transport(__instance, __0, true);
    private static void ClientTransport(object __instance, object __0) => Transport(__instance, __0, false);

    private static void Transport(object socket, object update, bool server)
    {
        try
        {
            uint connection = SteamLimits.Changed(socket, update, server, queueBudget && !HoldingSends, transportTimeout,
                (code, message) => report?.Note(code, message));
            // Steam can reuse a handle. Nothing held for an earlier peer may reach the next one.
            if (connection == 0) return;
            ForgetSends(connection);
            if (!server) steamSeen = true;
        }
        catch (Exception ex)
        {
            Warn($"Steam transport update unavailable ({ex.GetBaseException().GetType().Name}). Keeping game defaults.");
        }
    }

    // Runs after the original, which may first leave a running world and reset the previous attempt.
    private static void Joining(object __instance)
    {
        Client.Finish();
        steamSeen = false;
        loadStage = "";
        BeginScreenCheck(__instance);
        menuVisible = false;
        report?.End(Local, "New join attempt.", JoinLog.Outcome.NotCompleted);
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
        if (loadManager != null && !steamSeen)
            report?.Note("TRANSPORT", "This join does not use the Steam transport. The Steam options have no effect on it.");
        graceLogged = false;
        MelonLogger.Msg("Local replication started.");
    }

    private static void TaskChanged(object __instance)
    {
        try
        {
            var task = Read(__instance, "CurrentReplicationTask") as string;
            if (!Client.Progress(task, Now)) return;
            var stage = JoinPolicy.Stage(task);
            report?.Stage(Local, stage);
            MelonLogger.Msg("Replication: " + stage);
        }
        catch { /* Without progress the original timer applies. */ }
    }

    private static void ReplicationDone(object __instance)
    {
        try { if (!Flag(__instance, "ReplicationDoneForLocalPlayer")) return; }
        catch { return; }
        Client.Finish();
        report?.End(Local, "Received replication completion. World readiness is separate.", JoinLog.Outcome.Received);
        MarkReplicationDone();
    }

    // The game sets its load status in inlined code, so read it during a tracked join instead.
    private static void WatchLoading()
    {
        if (loadManager == null || receivedDone) return;
        try
        {
            var stage = JoinPolicy.Stage(Read(loadManager, "LoadStatus")?.ToString());
            if (stage == "Other" || stage == loadStage) return;
            loadStage = stage;
            report?.Stage(Local, stage);
        }
        catch { /* A diagnostic must not break loading. */ }
    }

    private static void Completed()
    {
        Client.Finish();
        // The game opens the world after its timer expires even if data is still missing.
        if (timedOut) report?.End(Local, "The game opened the world after its replication timer expired. World data may be missing.", JoinLog.Outcome.NotCompleted);
        else report?.End(Local, "World loaded.", JoinLog.Outcome.Completed);
        WorldReady();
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

    private static void PeerJoined(object __instance, object __0)
    {
        try
        {
            // The host's own player is not a remote join.
            if (Flag(__0, "IsLocalClient")) return;
            var key = Pointer(__0);
            if (Peers.Remove(key, out var old))
            {
                Stations.Discard(key);
                report?.End(old.Label, "New replication attempt.", JoinLog.Outcome.NotCompleted);
            }
            hostQueue = __instance;
            var peer = Peers[key] = new Peer(__0, Now);
            report?.Stage(peer.Label, "Starting");
        }
        catch { Warn("Peer diagnostics unavailable."); }
    }

    private static void PeerConnection(object __0, object __1)
    {
        try
        {
            var state = __1.GetType().GetField("ConnectionState")?.GetValue(__1)?.ToString();
            if (state is not ("Started" or "Stopped")) return;
            // FishNet can reuse a connection object after a disconnect.
            var key = Pointer(__0);
            Stations.Discard(key);
            Peers.Remove(key, out var peer);
            if (state == "Started")
            {
                if (peer != null) report?.End(peer.Label, "Connection replaced.", JoinLog.Outcome.NotCompleted);
                WriteInfo("Remote connection opened. Waiting for authentication.");
            }
            else if (peer != null)
            {
                report?.End(peer.Label, "Disconnected before replication completed. Compare the other PC's log.", JoinLog.Outcome.NotCompleted);
                Warn($"Server: disconnected during {peer.Stage} after {Now - peer.Start:F1}s.");
            }
            else WriteInfo("Remote connection closed outside tracked replication.");
        }
        catch { Warn("Remote connection change could not be read."); }
    }

    // The game sends stage and completion updates from inlined code. Read the queue
    // it sends them from. This never changes the queue or a peer.
    private static void WatchPeers()
    {
        if (hostQueue == null || Peers.Count == 0) return;
        try
        {
            var map = Read(hostQueue, "requestsByConnection")!;
            foreach (var pair in Peers.ToArray())
            {
                var peer = pair.Value;
                var waiting = (bool)map.GetType().GetMethod("ContainsKey")!.Invoke(map, new[] { peer.Connection })!
                    ? map.GetType().GetMethod("get_Item")!.Invoke(map, new[] { peer.Connection }) : null;
                int count = waiting == null ? 0 : (int)Read(waiting, "Count")!;
                if (peer.Queue.Update(count, Now))
                {
                    Stations.Pump(Now, Warn, pair.Key);
                    Peers.Remove(pair.Key);
                    report?.End(peer.Label, $"Host sent all queued join data after {Now - peer.Start:F1}s. Client receipt unknown.", JoinLog.Outcome.Sent);
                    MelonLogger.Msg($"Server: queued join data sent after {Now - peer.Start:F1}s.");
                    continue;
                }
                if (count > 0) ShowStage(peer, waiting!);
                if (peer.Warned || Now - peer.Queue.Last < 20) continue;
                peer.Warned = true;
                Warn($"Server: no progress for 20s at {peer.Stage}. This alone does not prove a stall.");
            }
        }
        catch
        {
            hostQueue = null;
            Warn("Host progress could not be read. Only connection changes are logged from now on.");
        }
    }

    private static void ShowStage(Peer peer, object waiting)
    {
        var request = waiting.GetType().GetMethod("get_Item")!.Invoke(waiting, new object[] { 0 })!;
        var name = request.GetType().GetProperties().Where(p => p.PropertyType == typeof(string)).Take(2).ToArray();
        var stage = JoinPolicy.Stage(name.Length == 1 ? name[0].GetValue(request) as string : null);
        if (peer.Stage == stage) return;
        peer.Stage = stage;
        report?.Stage(peer.Label, stage);
        MelonLogger.Msg($"Server: {stage} at {Now - peer.Start:F1}s.");
    }

    private static void Reset()
    {
        report?.EndAll("Returned to menu. This may be a voluntary exit.");
        Client.Finish();
        products = null;
        Peers.Clear();
        hostQueue = null;
        Stations.Clear();
        rackLogged = false;
        mixerLogged = false;
        ResetScreenCheck();
    }

    private static void Warn(string message)
    {
        if (message.StartsWith("Skipped", StringComparison.Ordinal))
            partialSetup = true;
        report?.Note("WARN", message);
        MelonLogger.Warning(message);
    }

    private static void WriteInfo(string message)
    {
        report?.Note("INFO", message);
        MelonLogger.Msg(message);
    }

    // Both initial station operations can depend on definitions still in flight.
    // Broadcast operations and changes to game state are left to the game.
    // Build 0.4.8f10 also waits for these definitions itself. Until a two-player
    // test confirms that, this stays as a second check. It holds nothing the game already ordered.
    private void EnableStationOrder(bool racks, bool mixers)
    {
        const string product = "ScheduleOne.Product.ProductManager";
        const string rack = "ScheduleOne.ObjectScripts.DryingRack";
        const string mixer = "ScheduleOne.ObjectScripts.MixingStation";
        const string mix = "RpcWriter___Target_SetMixOperation_1073078804";
        try
        {
            hasSent = Resolve(product, "HasSentProductDataToConnection", 1);
            if (hasSent.ReturnType != typeof(bool)) throw new InvalidOperationException();
            if (!Hook(product, "OnStartServer", 0, nameof(CaptureProducts))) return;
            Hook(product, "OnSpawnServer", 1, nameof(CaptureProducts), prefix: true);
        }
        catch { Warn("Skipped station ordering: product manager unavailable."); return; }
        var connection = hasSent.GetParameters()[0].ParameterType;
        if (racks)
        {
            try
            {
                // The targeted writer is inlined here, so a patch on it never runs.
                rackSend = Resolve(rack, "PleaseReceiveOp", 2);
                Hook(rack, "PleaseReceiveOp", 2, nameof(BeforeRack), first: connection, prefix: true);
            }
            catch { Warn("Skipped rack ordering for this build."); }
        }
        if (mixers)
        {
            try
            {
                mixWriter = Resolve(mixer, mix, 3);
                if (mixWriter.GetParameters()[2].ParameterType != typeof(int)) throw new MissingMethodException();
                Hook(mixer, mix, 3, nameof(BeforeMixer), first: connection, prefix: true);
            }
            catch { Warn("Skipped mixing station ordering for this build."); }
        }
    }

    private static void CaptureProducts(object __instance) => products = __instance;

    private static IntPtr Pointer(object value) =>
        (IntPtr)(value.GetType().GetProperty("Pointer")!.GetValue(value) ?? IntPtr.Zero);

    private static object? Read(object value, string name) =>
        value.GetType().GetProperty(name)!.GetValue(value);

    private static bool Flag(object value, string name) => (bool)Read(value, name)!;

    private static bool BeforeRack(object __instance, object __0, object __1) =>
        BeforeStation(__instance, __0, __1, null);

    private static bool BeforeMixer(object __instance, object __0, object __1, int __2) =>
        BeforeStation(__instance, __0, __1, __2);

    private static bool BeforeStation(object station, object connection, object operation, int? mixTime)
    {
        var manager = products;
        if (releasing || manager == null || connection == null || operation == null) return true;
        bool held = false;
        try
        {
            if (Flag(connection, "IsLocalClient")) return true;
            var peer = Pointer(connection);
            int clientId = (int)connection.GetType().GetProperty("ClientId")!.GetValue(connection)!;
            if (clientId < 0) return true;
            bool mixer = mixTime.HasValue;
            bool SameOperation()
            {
                if (mixer)
                {
                    var current = station.GetType().GetProperty("CurrentMixOperation")!.GetValue(station);
                    return current != null && Pointer(current) == Pointer(operation);
                }
                var operations = station.GetType().GetProperty("DryingOperations")!.GetValue(station)!;
                return (bool)operations.GetType().GetMethod("Contains")!.Invoke(operations, new[] { operation })!;
            }
            if (!SameOperation()) return true;
            if (Stations.Count >= PendingStations.Limit)
            {
                Warn("Station queue full. Flushing older operations for this peer first.");
                Stations.Pump(Now, Warn, peer);
            }
            var entry = new PendingStations.Entry(
                () => Pointer(manager) == (products == null ? IntPtr.Zero : Pointer(products)) &&
                    Pointer(connection) == peer &&
                    (int)connection.GetType().GetProperty("ClientId")!.GetValue(connection)! == clientId &&
                    Flag(connection, "IsActive") && Flag(station, "IsSpawned") && SameOperation(),
                () => (bool)hasSent!.Invoke(manager, new[] { connection })!,
                () =>
                {
                    releasing = true;
                    try
                    {
                        if (mixer) mixWriter!.Invoke(station, new object[] { connection, operation, mixTime!.Value });
                        else rackSend!.Invoke(station, new[] { connection, operation });
                    }
                    finally { releasing = false; }
                }, Now);
            held = Stations.Hold(peer, entry);
            if (!held) return true;
            if (mixer && !mixerLogged)
            {
                mixerLogged = true;
                WriteInfo("Deferring targeted mixer data until product definitions are sent.");
            }
            if (!mixer && !rackLogged)
            {
                rackLogged = true;
                WriteInfo("Deferring targeted rack data until product definitions are sent.");
            }
            return false;
        }
        catch (Exception ex)
        {
            if (!held) Warn($"Station check unavailable ({ex.GetType().Name}). Using original RPC.");
            return !held;
        }
    }

    public override void OnUpdate()
    {
        CheckScreen();
        OfferSends();
        if (Now < nextCheck) return;
        nextCheck = Now + 0.05;
        WatchLoading();
        WatchPeers();
        Stations.Pump(Now, Warn);
    }

    private static readonly Dictionary<IntPtr, Peer> Peers = new();
    private sealed class Peer
    {
        internal readonly string Label = $"Host / peer {++sequence}";
        internal readonly object Connection;
        internal readonly HostQueue Queue;
        internal readonly double Start;
        internal string Stage = "Starting";
        internal bool Warned;
        internal Peer(object connection, double start)
        {
            Connection = connection;
            Queue = new HostQueue(start);
            Start = start;
        }
    }
}
