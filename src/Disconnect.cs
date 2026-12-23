using HarmonyLib;
using MelonLoader;
using System.Reflection;

namespace MultiplayerFix;

public sealed partial class Mod
{
    // Use only associations the game already authenticated. Never read a ticket,
    // modify a result, approve a peer or trigger a synthetic connection.
    private sealed record ClosingPeer(object Account, SessionEnd End);
    [ThreadStatic] private static ClosingPeer? closing;
    private static MethodInfo? endSession;

    private bool EnableDisconnect(bool cleanup)
    {
        try
        {
            var changed = Resolve("ScheduleOne.Networking.FishNetSteamAuthenticator",
                "ServerManager_OnRemoteConnectionState", 2);
            if (cleanup)
            {
                var platform = changed.DeclaringType!.Assembly.GetType("Il2CppScheduleOne.Platform.PlatformAuth");
                var end = platform?.GetMethod("EndAuthSession", BindingFlags.Public | BindingFlags.Static);
                if (end?.ReturnType == typeof(void) && end.GetParameters().Length == 1 &&
                    end.GetParameters()[0].ParameterType.GetField("m_SteamID")?.FieldType == typeof(ulong))
                {
                    HarmonyInstance.Patch(end, prefix: new HarmonyMethod(typeof(Mod), nameof(EndObserved)));
                    endSession = end;
                }
                else Warn("Skipped session cleanup: unknown PlatformAuth signature.");
            }
            HarmonyInstance.Patch(changed,
                prefix: new HarmonyMethod(typeof(Mod), nameof(BeforeConnectionChange)),
                postfix: new HarmonyMethod(typeof(Mod), nameof(AfterConnectionChange)));
            WriteInfo("Hooked remote connection changes. Session cleanup: " + (endSession != null));
            return true;
        }
        catch (Exception ex)
        {
            endSession = null;
            Warn($"Skipped remote connection changes ({ex.GetType().Name}).");
            return false;
        }
    }

    private static ulong AccountKey(object value) =>
        (ulong)value.GetType().GetField("m_SteamID")!.GetValue(value)!;

    private static object? Lookup(object map, object peer)
    {
        var type = map.GetType();
        if (!(bool)type.GetMethod("ContainsKey")!.Invoke(map, new[] { peer })!) return null;
        return type.GetMethod("get_Item")!.Invoke(map, new[] { peer });
    }

    private static object Connections(object auth) =>
        auth.GetType().GetProperty("_authenticatedConnections")!.GetValue(auth)!;

    private static void BeforeConnectionChange(object __instance, object __0, object __1)
    {
        closing = null;
        try
        {
            var state = __1.GetType().GetField("ConnectionState")?.GetValue(__1);
            if (state?.ToString() == "Started")
            {
                // FishNet can reuse a connection object after a disconnect.
                Stations.Discard(Pointer(__0));
                if (Peers.Remove(Pointer(__0), out var old)) report?.End(old.Label, "Connection replaced.", JoinLog.Outcome.NotCompleted);
                WriteInfo("Remote connection opened. Waiting for authentication.");
                return;
            }
            if (state?.ToString() != "Stopped") return;
            var key = Pointer(__0);
            Stations.Discard(key);
            if (Peers.Remove(key, out var peer))
            {
                report?.End(peer.Label, "Disconnected before replication completed. Compare the other PC's log.", JoinLog.Outcome.NotCompleted);
                Warn($"Server: disconnected during {peer.Stage} after {Now - peer.Start:F1}s.");
            }
            else WriteInfo("Remote connection closed outside tracked replication.");
            if (endSession == null || Flag(__0, "IsLocalClient")) return;
            var account = Lookup(Connections(__instance), __0);
            if (account == null) return;
            closing = new ClosingPeer(account, new SessionEnd(AccountKey(account)));
        }
        catch { Warn("Disconnect could not be verified. Leaving session handling to the game."); }
    }

    private static void EndObserved(object __0)
    {
        if (closing == null) return;
        try { closing.End.Observed(AccountKey(__0)); }
        catch { closing = null; }
    }

    private static void AfterConnectionChange(object __instance, object __0)
    {
        var previous = closing;
        closing = null;
        if (previous == null || endSession == null) return;
        try
        {
            // If the game still associates the account with any peer, don't end it.
            var map = Connections(__instance);
            var active = (bool)map.GetType().GetMethod("ContainsValue")!.Invoke(map, new[] { previous.Account })!;
            if (!previous.End.Claim(true, active || Lookup(map, __0) != null)) return;
            endSession.Invoke(null, new[] { previous.Account });
            WriteInfo("Server: closed an orphaned Steam session after disconnect.");
        }
        catch { Warn("Session cleanup unavailable. No retry attempted."); }
    }
}
