using System.Reflection;
using System.Runtime.InteropServices;

namespace MultiplayerFix;

internal static class SteamLimits
{
    internal const int QueueBytes = 2 * 1024 * 1024;
    internal const int ConnectedMs = 30_000;

    // Never lower an existing budget or change a disabled/unrecognized setting.
    internal static int Target(int current, int floor) => current <= 0 ? current : Math.Max(current, floor);

    private static object Property(object target, string name) =>
        target.GetType().GetProperty(name)!.GetValue(target)!;

    private static uint Id(object handle, string field) =>
        (uint)handle.GetType().GetField(field)!.GetValue(handle)!;

    internal static string EndHint(int reason) => reason switch
    {
        4001 or 5003 => "Steam timed out. Compare the last packet and loading stages on both PCs.",
        5005 => "Steam connectivity lost. Check whether Steam is still online.",
        5006 or 5008 or 5009 => "Steam could not establish or keep the P2P route. Check Steam connectivity and try a fresh invite.",
        5010 => "The other endpoint no longer recognizes this connection. Retry from a fresh lobby.",
        _ => "Compare the peer log at this timestamp. This code alone does not identify a game bug."
    };

    // Steam sends callbacks to multiple listeners. Use only a handle owned by
    // the game's client socket or by the matching server listen socket.
    // Returns that handle when the connection opened or ended, otherwise 0.
    internal static uint Changed(object owner, object update, bool server, bool queue, bool timeout,
        Action<string, string> log)
    {
        var info = Property(update, "m_info");
        var handle = Id(Property(update, "m_hConn"), "m_HSteamNetConnection");
        if (handle == 0) return 0;
        var socket = Property(owner, "_socket");
        if (server)
        {
            uint listener = Id(Property(info, "m_hListenSocket"), "m_HSteamListenSocket");
            if (listener == 0 || listener != Id(socket, "m_HSteamListenSocket")) return 0;
        }
        else if (handle != Id(socket, "m_HSteamNetConnection")) return 0;

        string role = server ? "Host" : "Client";
        switch (Property(info, "m_eState").ToString())
        {
            case "k_ESteamNetworkingConnectionState_Connected":
                log("TRANSPORT", role + " Steam connection established.");
                Apply(handle, queue, timeout, log);
                return handle;
            case "k_ESteamNetworkingConnectionState_ClosedByPeer":
            case "k_ESteamNetworkingConnectionState_ProblemDetectedLocally":
                int reason = (int)Property(info, "m_eEndReason");
                log("CONNECTION_END", $"{role} Steam end reason {reason}. {EndHint(reason)}");
                return handle;
        }
        return 0;
    }

    internal static void Apply(uint handle, bool queue, bool timeout, Action<string,string> log)
    {
        if (handle == 0 || (!queue && !timeout)) return;
        var api = Assembly.Load("Il2Cppcom.rlabrecque.steamworks.net")
            .GetType("Il2CppSteamworks.SteamNetworkingUtils", true)!;
        var get = api.GetMethod("GetConfigValue")!;
        var set = api.GetMethod("SetConfigValue")!;
        var types = set.GetParameters();
        object Config(int index, string value) =>
            Enum.Parse(types[index].ParameterType, "k_ESteamNetworkingConfig_" + value);
        var scope = Config(1, "Connection");
        var type = Config(3, "Int32");
        IntPtr socket = new((long)handle);
        IntPtr buffer = Marshal.AllocHGlobal(sizeof(int));
        try
        {
            int Read(object key)
            {
                object?[] values = { key, scope, socket, null, buffer, (ulong)sizeof(int) };
                var result = get.Invoke(null, values);
                if (result?.ToString() is not ("k_ESteamNetworkingGetConfigValue_OK" or
                    "k_ESteamNetworkingGetConfigValue_OKInherited") || !Equals(type, values[3]) ||
                    !Equals((ulong)sizeof(int), values[5])) return -1;
                return Marshal.ReadInt32(buffer);
            }
            void Raise(string option, int minimum)
            {
                var key = Config(0, option);
                int old = Read(key);
                if (old <= 0) { log("WARN", $"{option} not readable or disabled. Left unchanged."); return; }
                int next = Target(old, minimum);
                if (old == next) { log("TRANSPORT", $"{option} already at {old}."); return; }
                Marshal.WriteInt32(buffer, next);
                if (set.Invoke(null, new object[] { key, scope, socket, type, buffer }) is true && Read(key) == next)
                    log("TRANSPORT", $"{option} {old} -> {next} on this connection.");
                else log("WARN", $"{option} change not confirmed by Steam.");
            }
            if (queue) Raise("SendBufferSize", QueueBytes);
            if (timeout) Raise("TimeoutConnected", ConnectedMs);
            // Read only. The rate decides how long a large world takes to send.
            log("TRANSPORT", $"Send queue {Read(Config(0, "SendBufferSize"))} bytes, rate limits " +
                $"{Read(Config(0, "SendRateMin"))} to {Read(Config(0, "SendRateMax"))} bytes per second.");
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
}
