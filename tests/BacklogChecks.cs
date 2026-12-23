using MultiplayerFix;

// Deterministic checks for SendBacklog. Steam is replaced by a scripted send callback.
internal static class BacklogChecks
{
    private const uint A = 11, B = 22;
    private const int Reliable = SendBacklog.Reliable;

    // Records what the fake transport took. Script decides the result of each attempt.
    private sealed class Wire
    {
        internal readonly List<(uint Peer, byte[] Data, int Flags)> Sent = new();
        internal readonly List<BacklogReport> Reports = new();
        internal readonly SendBacklog Backlog;
        internal Func<uint, byte[], SendOutcome> Script = (_, _) => SendOutcome.Accepted;
        internal int Attempts;

        internal Wire() => Backlog = new SendBacklog(Reports.Add);

        internal bool Hold(uint peer, int id, double now = 0) =>
            Backlog.Hold(peer, BitConverter.GetBytes(id), Reliable, now);

        internal void Pump(double now) => Backlog.Pump(now, (peer, data, flags) =>
        {
            Attempts++;
            var outcome = Script(peer, data);
            if (outcome == SendOutcome.Accepted) Sent.Add((peer, data, flags));
            return outcome;
        });

        internal int[] Ids(uint peer) =>
            Sent.Where(x => x.Peer == peer).Select(x => BitConverter.ToInt32(x.Data)).ToArray();
        internal bool Empty => Backlog.Count == 0 && Backlog.Bytes == 0;
        internal bool Saw(params BacklogEvent[] events) => Reports.Select(r => r.Event).SequenceEqual(events);
    }

    internal static void Run(Action<bool, string> check)
    {
        Order(check);
        Peers(check);
        Limits(check);
        Waiting(check);
        Endings(check);
        Reentry(check);
        Inputs(check);
        Randomized(check, seed: 8128);
    }

    private static void Order(Action<bool, string> check)
    {
        check(SendBacklog.Outcome(1) == SendOutcome.Accepted && SendBacklog.Outcome(25) == SendOutcome.Full &&
            new[] { 0, 2, 3, 8, 11, 84 }.All(code => SendBacklog.Outcome(code) == SendOutcome.Gone),
            "Backlog retries only a full Steam queue");

        var wire = new Wire();
        check(!wire.Backlog.Pending(A) && wire.Hold(A, 1, 2) && wire.Hold(A, 2, 3) && wire.Backlog.Pending(A) &&
            wire.Backlog.Count == 2 && wire.Backlog.Bytes == 8, "Backlog counts held messages and bytes");
        int room = 1;
        wire.Script = (_, _) => room-- > 0 ? SendOutcome.Accepted : SendOutcome.Full;
        wire.Pump(4);
        check(wire.Ids(A).SequenceEqual(new[] { 1 }) && wire.Attempts == 2 && wire.Backlog.Pending(A),
            "Backlog stops at the first refusal and keeps that message");
        check(wire.Hold(A, 3, 5), "Backlog holds new messages behind older ones");
        room = 10;
        wire.Pump(6);
        wire.Pump(7);
        check(wire.Ids(A).SequenceEqual(new[] { 1, 2, 3 }) && wire.Empty && !wire.Backlog.Pending(A) && wire.Attempts == 4,
            "Backlog releases once and in order");
        check(wire.Saw(BacklogEvent.Started, BacklogEvent.Drained) &&
            wire.Reports[1] == new BacklogReport(BacklogEvent.Drained, A, 0, 3, 0, 8, 3),
            "Backlog reports start, drain, peak bytes and longest wait");
    }

    private static void Peers(Action<bool, string> check)
    {
        var wire = new Wire { Script = (peer, _) => peer == A ? SendOutcome.Full : SendOutcome.Accepted };
        for (int i = 0; i < 50; i++)
        {
            wire.Hold(A, i);
            wire.Hold(B, 100 + i);
        }
        wire.Pump(1);
        check(wire.Ids(B).SequenceEqual(Enumerable.Range(100, 50)) && wire.Ids(A).Length == 0 && wire.Attempts == 51,
            "Slow backlog peer does not block another");
        wire.Backlog.Discard(B);
        wire.Script = (_, _) => SendOutcome.Accepted;
        wire.Pump(2);
        check(wire.Ids(A).SequenceEqual(Enumerable.Range(0, 50)) && wire.Empty, "Slow backlog peer catches up later");
    }

    private static void Limits(Action<bool, string> check)
    {
        var half = new byte[SendBacklog.PeerBytes / 2];
        var wire = new Wire();
        bool Hold(uint peer, int length) => wire.Backlog.Hold(peer, half.AsSpan(0, length), Reliable, 0);

        check(Hold(A, half.Length) && Hold(A, half.Length - 1) && !Hold(A, 2) && Hold(A, 1) && !Hold(A, 1) &&
            wire.Backlog.Bytes == SendBacklog.PeerBytes, "Backlog byte limit is exact");
        check(wire.Saw(BacklogEvent.Started, BacklogEvent.Overflow) && wire.Reports[1].Lost == 1,
            "Repeated backlog overflow is reported once");
        wire.Pump(1);
        check(wire.Sent.Select(x => x.Data.Length).SequenceEqual(new[] { half.Length, half.Length - 1, 1 }) &&
            wire.Reports[2] == new BacklogReport(BacklogEvent.Drained, A, 0, 3, 2, SendBacklog.PeerBytes, 1),
            "Drained backlog still reports messages lost to overflow");

        wire = new Wire();
        for (uint peer = 1; peer <= 3; peer++) if (!Hold(peer, half.Length) || !Hold(peer, half.Length)) check(false, "Total limit setup");
        check(wire.Backlog.Bytes == SendBacklog.TotalBytes && !Hold(4, 1) && !Hold(4, 1) && !wire.Backlog.Pending(4) &&
            wire.Reports.Count(r => r.Event == BacklogEvent.Overflow && r.Connection == 4) == 1,
            "Total backlog limit leaves a new peer to the original game");
        wire.Backlog.Discard(1);
        check(Hold(4, half.Length) && wire.Backlog.Bytes == SendBacklog.TotalBytes - half.Length,
            "Discarded backlog frees its share of the total limit");
        wire.Backlog.Clear();

        wire = new Wire();
        for (int i = 0; i < SendBacklog.PeerMessages; i++) if (!wire.Hold(A, i)) check(false, "Message limit setup");
        check(!wire.Hold(A, -1) && wire.Hold(B, 1) && wire.Backlog.Count == SendBacklog.PeerMessages + 1,
            "Backlog message limit is per peer");
        wire.Pump(1);
        check(wire.Ids(A).SequenceEqual(Enumerable.Range(0, SendBacklog.PeerMessages)) && wire.Empty,
            "Full backlog drains without the refused message");
    }

    private static void Waiting(Action<bool, string> check)
    {
        const double stall = SendBacklog.StallSeconds;
        var wire = new Wire { Script = (_, _) => SendOutcome.Full };
        wire.Hold(A, 1, 100);
        wire.Hold(A, 2, 100);
        wire.Pump(100 + stall - 0.2);
        check(wire.Backlog.Count == 2, "Backlog waits until the stall limit");
        int room = 1;
        wire.Script = (_, _) => room-- > 0 ? SendOutcome.Accepted : SendOutcome.Full;
        wire.Pump(100 + stall);
        wire.Pump(100 + 2 * stall - 0.2);
        check(wire.Backlog.Count == 1, "Any progress restarts the stall limit");
        wire.Pump(100 + 2 * stall);
        check(wire.Empty && !wire.Backlog.Pending(A) && wire.Saw(BacklogEvent.Started, BacklogEvent.Stalled) &&
            wire.Reports[1].Released == 1 && wire.Reports[1].Lost == 1, "Stalled backlog is given up and reported as loss");

        wire = new Wire { Script = (peer, _) => peer == A ? SendOutcome.Full : SendOutcome.Accepted };
        wire.Hold(A, 1, 10);
        wire.Pump(10);
        wire.Hold(A, 2, 10);
        wire.Hold(B, 3, 10);
        wire.Pump(10 + SendBacklog.RetrySeconds / 2);
        check(wire.Attempts == 2 && wire.Ids(B).SequenceEqual(new[] { 3 }), "A refusal pauses only that connection");
        wire.Script = (_, _) => SendOutcome.Accepted;
        wire.Pump(10 + SendBacklog.RetrySeconds);
        check(wire.Ids(A).SequenceEqual(new[] { 1, 2 }) && wire.Empty, "The pause after a refusal is short and keeps order");

        wire = new Wire();
        wire.Hold(A, 1, 0);
        wire.Pump(10_000);
        check(wire.Ids(A).SequenceEqual(new[] { 1 }), "Backlog tries again before giving up after a long frame");

        wire = new Wire { Script = (_, _) => SendOutcome.Full };
        wire.Hold(A, 1, 5_000);
        wire.Pump(5_001);
        wire.Pump(10);
        wire.Pump(10 + stall - 0.2);
        bool waiting = wire.Backlog.Count == 1;
        wire.Pump(10 + stall);
        check(waiting && wire.Empty, "Clock moving back restarts the stall limit once");
        wire = new Wire();
        wire.Hold(A, 1, 5_000);
        wire.Pump(10);
        check(wire.Ids(A).Length == 1 && wire.Reports[1].LongestWait == 0, "Clock moving back never reports a negative wait");
    }

    private static void Endings(Action<bool, string> check)
    {
        var wire = new Wire { Script = (peer, data) => peer == A && data[0] == 2 ? SendOutcome.Gone : SendOutcome.Accepted };
        for (int i = 1; i <= 4; i++) { wire.Hold(A, i); wire.Hold(B, i); }
        wire.Pump(1);
        wire.Pump(2);
        check(wire.Ids(A).SequenceEqual(new[] { 1 }) && wire.Ids(B).Length == 4 && wire.Attempts == 6 && wire.Empty &&
            wire.Reports.Single(r => r.Event == BacklogEvent.Closed) is { Connection: A, Released: 1, Lost: 3 },
            "Closed connection drops only its own backlog");

        wire = new Wire { Script = (peer, data) => peer == A && data[0] == 2 ? throw new Exception() : SendOutcome.Accepted };
        for (int i = 1; i <= 4; i++) { wire.Hold(A, i); wire.Hold(B, i); }
        wire.Pump(1);
        wire.Pump(2);
        check(wire.Ids(A).SequenceEqual(new[] { 1 }) && wire.Ids(B).Length == 4 && wire.Attempts == 6 && wire.Empty &&
            wire.Reports.Single(r => r.Event == BacklogEvent.Uncertain) is { Connection: A, Released: 1, Lost: 3 },
            "Send exception is never retried and ends only that backlog");

        wire = new Wire();
        wire.Hold(A, 1);
        wire.Backlog.Discard(A);
        wire.Backlog.Discard(A);
        wire.Backlog.Discard(B);
        check(wire.Empty && wire.Hold(A, 2, 500), "Discarded handle can be reused");
        wire.Script = (_, _) => SendOutcome.Full;
        wire.Pump(500 + SendBacklog.StallSeconds - 0.2);
        wire.Script = (_, _) => SendOutcome.Accepted;
        wire.Pump(501 + SendBacklog.StallSeconds);
        check(wire.Ids(A).SequenceEqual(new[] { 2 }) && wire.Saw(BacklogEvent.Started, BacklogEvent.Closed,
            BacklogEvent.Started, BacklogEvent.Drained) && wire.Reports[3] is { Released: 1, Lost: 0, PeakBytes: 4 },
            "Reused handle inherits no message, age or statistic");

        wire = new Wire();
        wire.Hold(A, 1);
        wire.Hold(B, 2);
        wire.Backlog.Clear();
        wire.Pump(1);
        check(wire.Empty && wire.Attempts == 0 && !wire.Backlog.Pending(A) && !wire.Backlog.Pending(B) &&
            wire.Reports.Count(r => r is { Event: BacklogEvent.Closed, Lost: 1 }) == 2, "Menu clears every backlog");
    }

    private static void Reentry(Action<bool, string> check)
    {
        var wire = new Wire();
        void During(uint peer, int id, Action action) => wire.Script = (p, data) =>
        {
            if (p == peer && data[0] == id) action();
            return SendOutcome.Accepted;
        };
        wire.Hold(A, 1); wire.Hold(A, 2); wire.Hold(B, 3);
        During(A, 1, () => wire.Backlog.Discard(A));
        wire.Pump(1);
        wire.Pump(2);
        check(wire.Ids(A).SequenceEqual(new[] { 1 }) && wire.Ids(B).SequenceEqual(new[] { 3 }) && wire.Empty,
            "Disconnect during a backlog send cancels the rest");

        wire = new Wire();
        wire.Hold(A, 1); wire.Hold(A, 2);
        During(A, 1, () => { wire.Backlog.Discard(A); wire.Hold(A, 9); });
        wire.Pump(1);
        check(wire.Ids(A).SequenceEqual(new[] { 1 }) && wire.Backlog.Count == 1 && wire.Backlog.Bytes == 4,
            "New session during a backlog send keeps its own queue");
        wire.Pump(2);
        check(wire.Ids(A).SequenceEqual(new[] { 1, 9 }) && wire.Empty, "New session after a backlog send starts clean");

        wire = new Wire();
        wire.Hold(A, 1); wire.Hold(A, 2); wire.Hold(B, 3);
        During(A, 1, () => wire.Backlog.Clear());
        wire.Pump(1);
        check(wire.Sent.Count == 1 && wire.Empty, "Menu during a backlog send cancels every peer");

        wire = new Wire();
        wire.Hold(A, 1); wire.Hold(A, 2);
        During(A, 1, () => { wire.Hold(A, 3); wire.Hold(B, 4); wire.Pump(1); });
        wire.Pump(1);
        check(wire.Ids(A).SequenceEqual(new[] { 1, 2 }) && wire.Backlog.Count == 2,
            "Messages added during a backlog send wait their turn");
        wire.Pump(2);
        check(wire.Ids(A).SequenceEqual(new[] { 1, 2, 3 }) && wire.Ids(B).SequenceEqual(new[] { 4 }) && wire.Empty,
            "Nested backlog pump sends nothing twice");

        wire = new Wire();
        wire.Hold(A, 1);
        wire.Script = (_, _) => { wire.Backlog.Discard(A); throw new Exception(); };
        wire.Pump(1);
        check(wire.Empty && wire.Saw(BacklogEvent.Started, BacklogEvent.Closed), "Exception after disconnect is harmless");

        var backlog = new SendBacklog(_ => throw new Exception());
        int sent = 0;
        bool held = backlog.Hold(A, new byte[3], Reliable, 0);
        backlog.Pump(1, (_, _, _) => { sent++; return SendOutcome.Accepted; });
        check(held && sent == 1 && backlog.Count == 0, "Broken backlog diagnostics do not affect delivery");
    }

    private static void Inputs(Action<bool, string> check)
    {
        var wire = new Wire();
        check(!wire.Backlog.Hold(A, new byte[4], 0, 0) && !wire.Backlog.Hold(A, new byte[4], 5, 0) &&
            !wire.Backlog.Hold(0, new byte[4], Reliable, 0) && wire.Empty && !wire.Backlog.Pending(A) &&
            wire.Reports.Count == 0, "Unreliable messages and invalid handles are never held");
        var buffer = new byte[] { 1, 2, 3 };
        wire.Backlog.Hold(A, buffer.AsSpan(1), Reliable | 1, 0);
        wire.Backlog.Hold(A, default, Reliable, 0);
        Array.Clear(buffer);
        check(wire.Backlog.Count == 2 && wire.Backlog.Bytes == 2, "Zero-length reliable message is held");
        wire.Pump(1);
        check(wire.Sent[0].Data.SequenceEqual(new byte[] { 2, 3 }) && wire.Sent[0].Flags == (Reliable | 1) &&
            wire.Sent[1].Data.Length == 0 && wire.Empty, "Backlog copies bytes and preserves flags");
    }

    // The model tracks what each session of a connection should deliver. Every message has a unique ID,
    // so any loss, repetition, reordering or delivery to another peer changes the comparison.
    private static void Randomized(Action<bool, string> check, int seed)
    {
        const int runs = 2_000, steps = 200;
        var random = new Random(seed);
        int delivered = 0, abandoned = 0;
        for (int run = 0; run < runs; run++)
        {
            var wire = new Wire();
            var waiting = new Dictionary<uint, Queue<int>>();
            var lastProgress = new Dictionary<uint, double>();
            var expected = new List<(uint, int)>();
            double now = 0;
            int id = 0;
            for (uint peer = 1; peer <= 4; peer++) waiting[peer] = new();

            void Drop(uint peer) { abandoned += waiting[peer].Count; waiting[peer].Clear(); }

            wire.Script = (peer, data) =>
            {
                if (BitConverter.ToInt32(data) != waiting[peer].Peek()) throw new InvalidDataException();
                int dice = random.Next(1000);
                if (dice < 3) { Drop(peer); throw new IOException(); }
                if (dice < 6) { Drop(peer); return SendOutcome.Gone; }
                if (dice < 10)
                {
                    // Disconnect while Steam is accepting this message.
                    expected.Add((peer, waiting[peer].Dequeue()));
                    Drop(peer);
                    wire.Backlog.Discard(peer);
                    return SendOutcome.Accepted;
                }
                if (dice < 300)
                {
                    if (now - lastProgress[peer] >= SendBacklog.StallSeconds) Drop(peer);
                    return SendOutcome.Full;
                }
                expected.Add((peer, waiting[peer].Dequeue()));
                lastProgress[peer] = now;
                return SendOutcome.Accepted;
            };

            for (int step = 0; step < steps; step++)
            {
                uint peer = (uint)random.Next(1, 5);
                int action = random.Next(100);
                if (action < 60)
                {
                    if (waiting[peer].Count == 0) lastProgress[peer] = now;
                    waiting[peer].Enqueue(++id);
                    if (!wire.Hold(peer, id, now)) throw new Exception($"Seed {seed}, run {run}: unexpected overflow");
                }
                else if (action < 95) wire.Pump(now += random.NextDouble() * (random.Next(20) == 0 ? 90 : 1));
                else if (action < 99) { Drop(peer); wire.Backlog.Discard(peer); }
                else { foreach (uint p in waiting.Keys) Drop(p); wire.Backlog.Clear(); }

                if (wire.Backlog.Count != waiting.Values.Sum(q => q.Count) || wire.Backlog.Bytes != wire.Backlog.Count * 4 ||
                    waiting.Any(x => wire.Backlog.Pending(x.Key) != x.Value.Count > 0))
                    throw new Exception($"Seed {seed}, run {run}, step {step}: state differs from the model");
            }
            var actual = wire.Sent.Select(x => (x.Peer, BitConverter.ToInt32(x.Data)));
            if (!actual.SequenceEqual(expected)) throw new Exception($"Seed {seed}, run {run}: delivery differs from the model");
            abandoned += wire.Backlog.Count;
            wire.Backlog.Clear();
            if (!wire.Empty || wire.Reports.Where(r => r.Event > BacklogEvent.Overflow).Sum(r => r.Released + r.Lost) != id)
                throw new Exception($"Seed {seed}, run {run}: reports do not account for every message");
            delivered += expected.Count;
        }
        check(delivered > 0 && abandoned > 0,
            $"{runs:N0} randomized backlog sessions match a reference model (seed {seed}, {delivered:N0} sent, {abandoned:N0} given up)");
    }
}
