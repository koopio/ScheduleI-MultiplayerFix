using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;

namespace MultiplayerFix;

// FishySteamworks offers each message to Steam once. When the outgoing queue is
// full, Steam answers LimitExceeded without taking the message, and the transport
// drops it even on the reliable channel. A joining client then waits for world
// data that never arrives. Keep only those refused messages and offer them again.
public sealed partial class Mod
{
    private sealed class Link
    {
        internal int Number, Released, PeakBytes;
        internal double LongestWait, QuietSince;
        internal bool Waiting;
    }

    private static readonly SendBacklog Backlog = new(SendsChanged);
    private static readonly Dictionary<uint, Link> links = new();
    private static MethodInfo? steamSend;
    private static FieldInfo? steamHandle;
    private static object? accepted, refused;
    private static int gameThread, linkCount;
    private static bool offering, sendSeen, guardFailed;

    // A larger Steam queue does not finish a transfer sooner while refused messages are kept.
    // It only makes movement and other short-lived updates wait behind more data.
    private static bool HoldingSends => steamSend != null && !guardFailed;

    private bool EnableSendGuard()
    {
        try
        {
            var steam = Assembly.Load("Il2Cppcom.rlabrecque.steamworks.net");
            const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            var send = steam.GetType("Il2CppSteamworks.SteamNetworkingSockets", true)!.GetMethods(any)
                .Single(m => m.Name == "SendMessageToConnection");
            // The game's transport calls this import directly. A patch on the wrapper above never runs.
            var native = steam.GetType("Il2CppSteamworks.NativeMethods", true)!.GetMethods(any)
                .Single(m => m.Name == "ISteamNetworkingSockets_SendMessageToConnection");
            var types = send.GetParameters().Select(p => p.ParameterType).ToArray();
            var handle = types[0].GetField("m_HSteamNetConnection");
            if (types.Length != 5 || handle?.FieldType != typeof(uint) || types[1] != typeof(IntPtr) ||
                types[2] != typeof(uint) || types[3] != typeof(int) || types[4] != typeof(long).MakeByRefType() ||
                !send.ReturnType.IsEnum || native.ReturnType != send.ReturnType ||
                !native.GetParameters().Select(p => p.ParameterType).SequenceEqual(types.Prepend(typeof(IntPtr))))
                throw new MissingMethodException();
            accepted = Enum.Parse(send.ReturnType, "k_EResultOK");
            refused = Enum.Parse(send.ReturnType, "k_EResultLimitExceeded");
            if (SendBacklog.Outcome(Convert.ToInt32(accepted)) != SendOutcome.Accepted ||
                SendBacklog.Outcome(Convert.ToInt32(refused)) != SendOutcome.Full)
                throw new MissingMemberException();
            steamSend = send;
            steamHandle = handle;
            gameThread = Environment.CurrentManagedThreadId;
            HarmonyInstance.Patch(native, prefix: new HarmonyMethod(typeof(Mod), nameof(BeforeSend)),
                postfix: new HarmonyMethod(typeof(Mod), nameof(AfterSend)));
            if (report != null) report.HoldsRefusals = true;
            WriteInfo("Hooked Steam message sending.");
            return true;
        }
        catch (Exception ex)
        {
            steamSend = null;
            Warn($"Skipped Steam message sending ({ex.GetType().Name}). Refused messages are lost as in the original game.");
            return false;
        }
    }

    private static bool Guarded(int flags) => !offering && !guardFailed && (flags & SendBacklog.Reliable) != 0 &&
        Environment.CurrentManagedThreadId == gameThread;

    private static unsafe bool Hold(uint connection, IntPtr data, uint size, int flags) =>
        size <= int.MaxValue && (size == 0 || data != IntPtr.Zero) &&
        Backlog.Hold(connection, new ReadOnlySpan<byte>((void*)data, (int)size), flags, Now);

    // Later reliable messages must wait behind the refused ones, or they would overtake them.
    private static bool BeforeSend(object __1, IntPtr __2, uint __3, int __4, ref object __result)
    {
        if (!Guarded(__4)) return true;
        try
        {
            uint connection = (uint)steamHandle!.GetValue(__1)!;
            if (!sendSeen)
            {
                sendSeen = true;
                report?.Note("TRANSPORT", "Watching reliable messages sent through Steam.");
            }
            if (!Backlog.Pending(connection)) return true;
            // If the limit is reached, report Steam's own refusal so the game sees an honest failure.
            __result = Hold(connection, __2, __3, __4) ? accepted! : refused!;
            return false;
        }
        catch { return StopGuard(); }
    }

    private static void AfterSend(object __1, IntPtr __2, uint __3, int __4, ref object __result, bool __runOriginal)
    {
        if (!__runOriginal || !Guarded(__4) || !Equals(__result, refused)) return;
        try
        {
            if (Hold((uint)steamHandle!.GetValue(__1)!, __2, __3, __4)) __result = accepted!;
        }
        catch { StopGuard(); }
    }

    private static bool StopGuard()
    {
        guardFailed = true;
        // Later messages now go straight to Steam. Sending the held ones after them would break the order.
        Backlog.Clear();
        if (report != null) report.HoldsRefusals = false;
        Warn("Steam message check failed. Using the original sending behavior from now on.");
        return true;
    }

    private static void OfferSends()
    {
        if (Backlog.Count > 0) Backlog.Pump(Now, Offer);
        foreach (var link in links.Values)
        {
            // One line for a whole burst. The queue can fill and drain many times a second.
            if (!link.Waiting || Now - link.QuietSince < 5) continue;
            report?.Note("SEND_DONE", $"Link {link.Number}: Steam accepted all {link.Released} delayed messages. " +
                $"Longest wait {link.LongestWait:F1}s, peak {link.PeakBytes / 1024} KiB. Receipt by the other PC is not confirmed here.");
            link.Waiting = false;
            link.Released = link.PeakBytes = 0;
            link.LongestWait = 0;
        }
    }

    private static SendOutcome Offer(uint connection, byte[] data, int flags)
    {
        var target = Activator.CreateInstance(steamHandle!.DeclaringType!)!;
        steamHandle.SetValue(target, connection);
        var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
        offering = true;
        try
        {
            object?[] args = { target, pin.AddrOfPinnedObject(), (uint)data.Length, flags, 0L };
            return SendBacklog.Outcome(Convert.ToInt32(steamSend!.Invoke(null, args)));
        }
        finally
        {
            offering = false;
            pin.Free();
        }
    }

    private static void SendsChanged(BacklogReport change)
    {
        if (!links.TryGetValue(change.Connection, out var link))
            links[change.Connection] = link = new Link { Number = ++linkCount };
        link.Released += change.Released;
        link.PeakBytes = Math.Max(link.PeakBytes, change.PeakBytes);
        link.LongestWait = Math.Max(link.LongestWait, change.LongestWait);
        link.QuietSince = change.Event == BacklogEvent.Drained ? Now : double.PositiveInfinity;
        if (change.Event == BacklogEvent.Started && !link.Waiting)
        {
            link.Waiting = true;
            report?.Note("SEND_WAIT", $"Link {link.Number}: Steam's outgoing queue is full. Holding later messages in order until it has room.");
        }
        if (change.Event is BacklogEvent.Started or BacklogEvent.Drained) return;
        // This burst is incomplete, so it must not end with SEND_DONE.
        link.Waiting = false;
        string reason = change.Event switch
        {
            BacklogEvent.Overflow => "The waiting data reached its memory limit.",
            BacklogEvent.Stalled => "Steam accepted nothing for 60s. The other PC may have stopped responding.",
            BacklogEvent.Uncertain => "Steam's answer was unclear, so nothing was repeated.",
            _ => guardFailed ? "The message check failed." : "The connection closed."
        };
        if (change.Lost > 0)
            report?.Note(change.Event == BacklogEvent.Closed && !guardFailed ? "SEND_END" : "SEND_LOST",
                $"Link {link.Number}: {change.Lost} or more messages were not delivered. {reason}");
        if (change.Event != BacklogEvent.Overflow) links.Remove(change.Connection);
    }

    private static void ForgetSends(uint connection)
    {
        Backlog.Discard(connection);
        links.Remove(connection);
    }
}
