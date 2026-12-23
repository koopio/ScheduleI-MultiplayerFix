using System.Diagnostics;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppSteamworks;
using MelonLoader;
using MultiplayerFix;

[assembly: MelonInfo(typeof(LocalTransportCheck), "Local transport check", "1.0.0", "koopio")]
[assembly: MelonGame("TVGS", "Schedule I")]

public sealed class LocalTransportCheck : MelonMod
{
    // Test fixture only. Each phase uses a fresh pair on this PC, no lobby operations.
    private const int Chunk = 65536, Total = 16, Phases = 6;
    private readonly Stopwatch timer = new();
    private HSteamNetConnection tx, rx;
    private bool open;
    private int phase, sent, received;
    private Il2CppStructArray<IntPtr>? messages;

    public override void OnInitializeMelon() => timer.Start();

    public override void OnUpdate()
    {
        if (phase >= Phases || (!open && timer.Elapsed.TotalSeconds < (phase == 0 ? 8 : 1))) return;
        try
        {
            if (!open) Begin();
            Drain();
            if (sent == received || timer.Elapsed.TotalSeconds > 20)
            {
                MelonLogger.Msg($"Loopback phase={phase}, accepted={sent}, received={received}, target={Total}.");
                Finish();
                phase++;
                timer.Restart();
            }
        }
        catch (Exception ex)
        {
            MelonLogger.Warning("Loopback aborted: " + ex.GetBaseException().GetType().Name + " " + ex.GetBaseException().Message);
            Finish();
            phase = Phases;
        }
    }

    private void Begin()
    {
        var a = new SteamNetworkingIdentity();
        var b = new SteamNetworkingIdentity();
        if (!SteamNetworkingSockets.CreateSocketPair(out tx, out rx, true, ref a, ref b))
            throw new InvalidOperationException("No local socket pair");
        open = true;
        sent = received = 0;
        messages = new Il2CppStructArray<IntPtr>(1);
        if (phase % 2 == 1)
        {
            // Exercise the same filtering and readback path as the mod. Only the
            // callback and owner are synthetic. Never dispatch into game code.
            bool server = phase == 3;
            var listener = new HSteamListenSocket(server ? 1u : 0u);
            object owner = server ? new { _socket = listener } : new { _socket = tx };
            var update = new SteamNetConnectionStatusChangedCallback_t {
                m_hConn = tx,
                m_info = new SteamNetConnectionInfo_t {
                    m_eState = ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected,
                    m_hListenSocket = listener
                }
            };
            SteamLimits.Changed(owner, update, server, true, phase != 1,
                (code, message) => MelonLogger.Msg(code + " " + message));
        }
        var payload = new byte[Chunk];
        var ptr = Marshal.AllocHGlobal(Chunk);
        try
        {
            for (int i = 0; i < Total; ++i)
            {
                Array.Fill(payload, (byte)(i+1));
                Marshal.Copy(payload, 0, ptr, Chunk);
                var result = SteamNetworkingSockets.SendMessageToConnection(tx, ptr, Chunk, 8, out _);
                if (result != EResult.k_EResultOK)
                {
                    MelonLogger.Msg($"Loopback phase={phase}, send result={result} after {sent} chunks.");
                    break;
                }
                sent++;
            }
        }
        finally { Marshal.FreeHGlobal(ptr); }
        timer.Restart();
    }

    private void Drain()
    {
        while (received < sent)
        {
            int read = SteamNetworkingSockets.ReceiveMessagesOnConnection(rx, messages!, 1);
            if (read == 0) return;
            if (read != 1) throw new InvalidOperationException("Receive failed");
            var ptr = messages![0];
            try
            {
                var msg = Marshal.PtrToStructure<SteamNetworkingMessage_t>(ptr);
                if (msg.m_cbSize != Chunk) throw new InvalidOperationException("Size mismatch");
                var data = new byte[Chunk];
                Marshal.Copy(msg.m_pData, data, 0, Chunk);
                if (data.Any(b => b != received+1)) throw new InvalidOperationException("Content or order mismatch");
                received++;
            }
            finally { SteamNetworkingMessage_t.Release(ptr); }
        }
    }

    private void Finish()
    {
        if (!open) return;
        open = false;
        SteamNetworkingSockets.CloseConnection(tx, 0, "test complete", false);
        SteamNetworkingSockets.CloseConnection(rx, 0, "test complete", false);
    }

    public override void OnDeinitializeMelon() => Finish();
}
