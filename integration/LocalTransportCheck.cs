using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MelonLoader;
using MultiplayerFix;

[assembly: MelonInfo(typeof(LocalTransportCheck), "Local transport check", "2.0.0", "koopio")]
[assembly: MelonGame("TVGS", "Schedule I")]

// Test fixture only. Every phase uses fresh Steam socket pairs on this PC and no
// lobby operations. Phases marked "game transport" send with the game's own
// FishySteamworks code, so they show whether the installed mod's send guard works
// in the game. Compare a run with that preference on and off.
public sealed class LocalTransportCheck : MelonMod
{
    private sealed record Phase(string Name, bool Limits, int Chunk, int Count, int Pairs = 1,
        double Deaf = 0, bool Drop = false, bool Game = false);

    // Deaf: the first receiver ignores its messages for this long. Drop: the
    // first connection closes while data is still waiting.
    private static readonly Phase[] Plan =
    {
        new("stock queue", false, 65536, 64),
        new("mod limits", true, 65536, 64),
        new("stock queue", false, 65536, 64),
        new("mod limits", true, 65536, 64),
        new("largest message", true, 511 * 1024, 8),
        new("slow peer beside a normal peer", true, 65536, 64, 2, 5),
        new("disconnect with data waiting", true, 65536, 64, 2, 0, true),
        new("small messages", true, 1024, 4096),
        new("game transport", false, 65536, 64, Game: true),
        new("game transport, small messages", false, 1024, 4096, Game: true)
    };

    private sealed class Pair
    {
        internal object Tx = null!, Rx = null!;
        internal int Attempted, Accepted, Received, Damaged;
        internal double Last;
        internal bool Closed;
    }

    private readonly Stopwatch timer = Stopwatch.StartNew();
    private readonly List<Pair> pairs = new();
    private readonly Il2CppStructArray<IntPtr>[] inbox = new Il2CppStructArray<IntPtr>[1];
    private Type? handle, identity, callback, information, listenSocket;
    private MethodInfo? create, send, receive, close, release, gameSend;
    private ConstructorInfo? gameSegment;
    private object? gameSocket;
    private int phase = -1;
    private bool finished;
    private string refusal = "";

    private static Type Steam(string name) =>
        Assembly.Load("Il2Cppcom.rlabrecque.steamworks.net").GetType("Il2CppSteamworks." + name, true)!;

    public override void OnUpdate()
    {
        if (finished || (phase < 0 && timer.Elapsed.TotalSeconds < 10)) return;
        try
        {
            if (phase < 0)
            {
                Bind();
                HookCheck.Run(LoggerInstance.Msg);
                Start(0);
                return;
            }
            double now = timer.Elapsed.TotalSeconds;
            foreach (var pair in pairs) Drain(pair, now);
            var plan = Plan[phase];
            if (plan.Drop && !pairs[0].Closed && now > 1) CloseBoth(pairs[0]);
            bool done = pairs.All(p => p.Closed || p.Received == p.Accepted);
            if (!done && now < 60) return;
            foreach (var pair in pairs)
                LoggerInstance.Msg($"Transport {phase} [{plan.Name}] peer={pairs.IndexOf(pair)}, planned={plan.Count}x{plan.Chunk}, " +
                    $"attempted={pair.Attempted}, accepted={pair.Accepted}, received={pair.Received}, damaged={pair.Damaged}, " +
                    $"closed={pair.Closed}, last={pair.Last:F2}s, refusal={refusal}.");
            Stop();
            if (phase + 1 < Plan.Length) Start(phase + 1);
            else Complete("Transport check complete.");
        }
        catch (Exception ex)
        {
            Complete("Transport check aborted: " + (ex.GetBaseException()).GetType().Name + ".");
        }
    }

    private void Complete(string message)
    {
        finished = true;
        Stop();
        LoggerInstance.Msg(message);
    }

    private void Bind()
    {
        var api = Steam("SteamNetworkingSockets");
        MethodInfo Find(string name, int count) => api.GetMethods().Single(m => m.Name == name && m.GetParameters().Length == count);
        create = Find("CreateSocketPair", 5);
        send = Find("SendMessageToConnection", 5);
        receive = Find("ReceiveMessagesOnConnection", 3);
        close = Find("CloseConnection", 4);
        release = Steam("SteamNetworkingMessage_t").GetMethods().Single(m => m.Name == "Release" && m.IsStatic);
        handle = Steam("HSteamNetConnection");
        identity = Steam("SteamNetworkingIdentity");
        callback = Steam("SteamNetConnectionStatusChangedCallback_t");
        information = Steam("SteamNetConnectionInfo_t");
        listenSocket = Steam("HSteamListenSocket");
        inbox[0] = new Il2CppStructArray<IntPtr>(1);
        var socket = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType("Il2CppFishySteamworks.Client.ClientSocket")).First(t => t != null)!;
        gameSend = socket.BaseType!.GetMethods().Single(m => m.Name == "Send" && m.GetParameters().Length == 3);
        gameSegment = gameSend.GetParameters()[1].ParameterType
            .GetConstructor(new[] { typeof(Il2CppStructArray<byte>), typeof(int), typeof(int) })!;
        // Never opened or connected. It only runs the game's code for one send.
        gameSocket = Activator.CreateInstance(socket);
    }

    private void Start(int index)
    {
        phase = index;
        refusal = "none";
        var plan = Plan[index];
        for (int i = 0; i < plan.Pairs; i++)
        {
            object?[] args = { null, null, true, Activator.CreateInstance(identity!), Activator.CreateInstance(identity!) };
            if (create!.Invoke(null, args) is not true) throw new InvalidOperationException("No local socket pair");
            var pair = new Pair { Tx = args[0]!, Rx = args[1]! };
            pairs.Add(pair);
            if (plan.Limits) ApplyLimits(pair.Tx);
        }
        timer.Restart();
        foreach (var pair in pairs) Burst(pair, plan);
    }

    // Exercise the same filtering and readback path as the mod. Only the callback
    // and its owner are synthetic. Never dispatch into game code.
    private void ApplyLimits(object connection)
    {
        static void Set(object target, string name, object value)
        {
            var type = target.GetType();
            if (type.GetProperty(name) is { } property) property.SetValue(target, value);
            else type.GetField(name)!.SetValue(target, value);
        }
        var state = Steam("ESteamNetworkingConnectionState");
        var info = Activator.CreateInstance(information!)!;
        Set(info, "m_eState", Enum.Parse(state, "k_ESteamNetworkingConnectionState_Connected"));
        Set(info, "m_hListenSocket", Activator.CreateInstance(listenSocket!)!);
        var update = Activator.CreateInstance(callback!)!;
        Set(update, "m_hConn", connection);
        Set(update, "m_info", info);
        SteamLimits.Changed(new { _socket = connection }, update, false, true, true,
            (code, message) => LoggerInstance.Msg(code + " " + message));
    }

    private void Burst(Pair pair, Phase plan)
    {
        var payload = new byte[plan.Chunk];
        var memory = Marshal.AllocHGlobal(plan.Chunk);
        try
        {
            for (int i = 0; i < plan.Count; i++)
            {
                Fill(payload, i);
                Marshal.Copy(payload, 0, memory, plan.Chunk);
                object?[] args = { pair.Tx, memory, (uint)plan.Chunk, 8, 0L };
                var result = plan.Game ? SendWithGame(pair, payload) : send!.Invoke(null, args)!.ToString()!;
                pair.Attempted++;
                if (result == "k_EResultOK") pair.Accepted++;
                else refusal = result;
            }
        }
        finally { Marshal.FreeHGlobal(memory); }
    }

    private string SendWithGame(Pair pair, byte[] payload)
    {
        // The game appends one byte for the channel. Channel 0 is reliable.
        var buffer = new Il2CppStructArray<byte>(payload.Length + 16);
        Marshal.Copy(payload, 0, buffer.Pointer + 4 * IntPtr.Size, payload.Length);
        var segment = gameSegment!.Invoke(new object[] { buffer, 0, payload.Length });
        try { return gameSend!.Invoke(gameSocket, new[] { pair.Tx, segment, (byte)0 })!.ToString()!; }
        catch (TargetInvocationException) { return "game error after a refusal"; }
    }

    private static void Fill(byte[] data, int index)
    {
        for (int i = 0; i < data.Length; i++) data[i] = (byte)(index * 31 + i);
        BitConverter.TryWriteBytes(data, index);
    }

    private void Drain(Pair pair, double now)
    {
        var plan = Plan[phase];
        if (pair.Closed || (pair == pairs[0] && now < plan.Deaf)) return;
        var expected = new byte[plan.Chunk];
        var data = new byte[plan.Chunk];
        for (int budget = 0; budget < 256; budget++)
        {
            int read = (int)receive!.Invoke(null, new object[] { pair.Rx, inbox[0], 1 })!;
            if (read <= 0) return;
            var message = inbox[0][0];
            try
            {
                // SteamNetworkingMessage_t begins with the data pointer and its size.
                int size = Marshal.ReadInt32(message, IntPtr.Size);
                Fill(expected, pair.Received);
                if (size != plan.Chunk + (plan.Game ? 1 : 0)) pair.Damaged++;
                else
                {
                    Marshal.Copy(Marshal.ReadIntPtr(message), data, 0, data.Length);
                    if (!data.AsSpan().SequenceEqual(expected)) pair.Damaged++;
                }
                pair.Received++;
                pair.Last = now;
            }
            finally { release!.Invoke(null, new object[] { message }); }
        }
    }

    private void CloseBoth(Pair pair)
    {
        if (pair.Closed) return;
        pair.Closed = true;
        close!.Invoke(null, new object[] { pair.Tx, 0, "test complete", false });
        close!.Invoke(null, new object[] { pair.Rx, 0, "test complete", false });
    }

    private void Stop()
    {
        foreach (var pair in pairs) CloseBoth(pair);
        pairs.Clear();
    }

    public override void OnDeinitializeMelon() => Stop();
}
