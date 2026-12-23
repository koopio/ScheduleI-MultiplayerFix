namespace MultiplayerFix;

internal enum SendOutcome { Accepted, Full, Gone }

// Started and Overflow describe a live backlog. The others end it.
// Drained means that Steam accepted every held message, not that the peer received them.
internal enum BacklogEvent { Started, Overflow, Drained, Stalled, Uncertain, Closed }

// Lost counts messages this backlog refused or gave up on. The peer will miss them.
internal readonly record struct BacklogReport(BacklogEvent Event, uint Connection, int Held, int Released,
    int Lost, int PeakBytes, double LongestWait);

// The game never repeats a reliable message that Steam refused because its send queue was full.
// Hold these messages in order and offer them again. A refusal means that Steam queued nothing,
// so a later attempt cannot duplicate data. Use from the game's main thread only.
internal sealed class SendBacklog
{
    // k_nSteamNetworkingSend_Reliable. Losing unreliable messages is expected, so never hold them.
    internal const int Reliable = 8;

    // Steam sends 256 KiB/s by default. 32 MiB already takes over two minutes, so holding more is
    // unlikely to save a join.
    internal const int PeerBytes = 32 * 1024 * 1024;
    // Enough for the three guests of a full lobby, and small for a 64-bit game.
    internal const int TotalBytes = 3 * PeerBytes;
    // Bounds the overhead of small messages. Reached before the byte limit below 512 bytes on average.
    internal const int PeerMessages = 65_536;
    // Steam reports a dead link after 10 s, or 30 s with the extended timeout. Without any progress for
    // twice that long, the peer is connected but has stopped reading.
    internal const double StallSeconds = 60;

    // Give Steam's queue time to drain between offers. Refilling it on every frame would leave no room
    // for unreliable updates. At 256 KiB/s this frees about 25 KiB while seconds of data remain queued.
    internal const double RetrySeconds = 0.1;

    private readonly record struct Message(byte[] Data, int Flags, double Added);
    private sealed class Peer
    {
        internal readonly Queue<Message> Queue = new();
        internal readonly uint Connection;
        internal double Progress, LongestWait, RetryAt;
        internal int Bytes, PeakBytes, Released, Refused;
        internal Peer(uint connection, double now) => (Connection, Progress) = (connection, now);
    }

    private readonly Dictionary<uint, Peer> peers = new();
    private readonly Action<BacklogReport>? report;
    private bool pumping, totalReported;
    internal int Count { get; private set; }
    internal int Bytes { get; private set; }

    internal SendBacklog(Action<BacklogReport>? report = null) => this.report = report;

    // k_EResultOK and k_EResultLimitExceeded. No other result promises that a retry is useful and safe.
    internal static SendOutcome Outcome(int result) =>
        result switch { 1 => SendOutcome.Accepted, 25 => SendOutcome.Full, _ => SendOutcome.Gone };

    // While true, hold every later reliable message as well. Sending it directly would overtake older ones.
    internal bool Pending(uint connection) => peers.ContainsKey(connection);

    // False means that the message is not held. Return Steam's refusal to the game and do not send it
    // directly while older messages are pending.
    internal bool Hold(uint connection, ReadOnlySpan<byte> data, int flags, double now)
    {
        if (connection == 0 || (flags & Reliable) == 0) return false;
        peers.TryGetValue(connection, out var peer);
        if (data.Length > PeerBytes - (peer?.Bytes ?? 0) || data.Length > TotalBytes - Bytes ||
            peer?.Queue.Count >= PeerMessages)
        {
            // A burst can overflow thousands of times. Report the first. A live backlog counts the rest
            // for its final report.
            if (peer != null)
            {
                if (peer.Refused++ == 0) Report(BacklogEvent.Overflow, peer);
            }
            else if (!totalReported)
            {
                totalReported = true;
                Report(BacklogEvent.Overflow, new Peer(connection, now) { Refused = 1 });
            }
            return false;
        }
        var message = new Message(data.ToArray(), flags, now);
        bool started = peer == null;
        if (peer == null) peers.Add(connection, peer = new Peer(connection, now));
        peer.Queue.Enqueue(message);
        peer.Bytes += data.Length;
        peer.PeakBytes = Math.Max(peer.PeakBytes, peer.Bytes);
        Count++;
        Bytes += data.Length;
        if (started) Report(BacklogEvent.Started, peer);
        return true;
    }

    // The send callback may call back into this class. It must bypass the hook that calls Hold.
    internal void Pump(double now, Func<uint, byte[], int, SendOutcome> send)
    {
        if (Count == 0 || pumping) return;
        pumping = true;
        try
        {
            foreach (var peer in peers.Values.ToArray()) Pump(peer, now, send);
        }
        finally { pumping = false; }
    }

    private void Pump(Peer peer, double now, Func<uint, byte[], int, SendOutcome> send)
    {
        // If the clock moved back, restart the wait instead of extending it by the size of the jump.
        peer.Progress = Math.Min(peer.Progress, now);
        if (now < peer.RetryAt && peer.RetryAt - now <= RetrySeconds) return;
        // Messages added by the callback wait for the next pump, which keeps this loop finite.
        for (int left = peer.Queue.Count; left > 0 && Current(peer); left--)
        {
            var message = peer.Queue.Peek();
            SendOutcome outcome;
            try { outcome = send(peer.Connection, message.Data, message.Flags); }
            catch
            {
                // Steam may have queued this message. Repeating it could duplicate game operations,
                // and skipping it would deliver the rest with a gap.
                End(peer, BacklogEvent.Uncertain);
                return;
            }
            if (!Current(peer)) return;
            switch (outcome)
            {
                case SendOutcome.Accepted:
                    peer.Queue.Dequeue();
                    peer.Bytes -= message.Data.Length;
                    Count--;
                    Bytes -= message.Data.Length;
                    peer.Released++;
                    peer.Progress = now;
                    peer.LongestWait = Math.Max(peer.LongestWait, now - message.Added);
                    if (peer.Queue.Count == 0) End(peer, BacklogEvent.Drained);
                    break;
                case SendOutcome.Full:
                    peer.RetryAt = now + RetrySeconds;
                    if (now - peer.Progress >= StallSeconds) End(peer, BacklogEvent.Stalled);
                    return;
                default:
                    End(peer, BacklogEvent.Closed);
                    return;
            }
        }
    }

    // Steam can reuse a connection handle. Call this whenever a connection ends.
    internal void Discard(uint connection)
    {
        if (peers.TryGetValue(connection, out var peer)) End(peer, BacklogEvent.Closed);
    }

    internal void Clear()
    {
        foreach (var peer in peers.Values.ToArray()) End(peer, BacklogEvent.Closed);
    }

    private bool Current(Peer peer) => peers.TryGetValue(peer.Connection, out var current) && current == peer;

    private void End(Peer peer, BacklogEvent reason)
    {
        if (!Current(peer)) return;
        peers.Remove(peer.Connection);
        Count -= peer.Queue.Count;
        Bytes -= peer.Bytes;
        totalReported = false;
        Report(reason, peer);
    }

    private void Report(BacklogEvent reason, Peer peer)
    {
        bool live = reason is BacklogEvent.Started or BacklogEvent.Overflow;
        try
        {
            report?.Invoke(new(reason, peer.Connection, live ? peer.Queue.Count : 0, peer.Released,
                peer.Refused + (live ? 0 : peer.Queue.Count), peer.PeakBytes, peer.LongestWait));
        }
        catch { /* A diagnostic must not affect delivery. */ }
    }
}
