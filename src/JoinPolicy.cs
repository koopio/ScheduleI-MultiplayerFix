namespace MultiplayerFix;

internal sealed class JoinPolicy
{
    // Stay below Steam's 512 KiB ceiling. Let FishNet do its own framing and splitting.
    internal static int LimitMtu(int original) => original > 512 * 1024 ? 511 * 1024 : original;

    // Windows console input mode without quick edit (0x40). The flag 0x80 makes that change apply.
    internal static uint WithoutSelection(uint mode) => (mode & ~0x40u) | 0x80;

    private bool joining;
    private double lastProgress;
    private double? firstTimeout;
    private string? task;

    internal void Start()
    {
        joining = true;
        lastProgress = double.NegativeInfinity;
        task = null;
        firstTimeout = null;
    }

    internal void Finish() => joining = false;

    internal bool Progress(string? value, double now)
    {
        if (!joining || string.IsNullOrWhiteSpace(value) || value == task) return false;
        task = value;
        lastProgress = now;
        return true;
    }

    internal bool AllowGrace(double now)
    {
        if (!joining) return false;
        firstTimeout ??= now;
        return now - lastProgress < 10 && now - firstTimeout.Value < 30;
    }

    // Never print game-provided text, player names, IDs or modded item names.
    internal static string Stage(string? value)
    {
        value = value?.Replace(" ", string.Empty);
        if (value?.Contains("NPCInventor", StringComparison.OrdinalIgnoreCase) == true) return "NPCInventory";
        if (value?.Contains("StorageEntit", StringComparison.OrdinalIgnoreCase) == true) return "WorldStorage";
        foreach (var label in new[] { "NPCBehavio", "WorldStorage", "MixingStation",
            "DryingRack", "Product", "SpawningPlayer", "LoadingWorld", "WaitingForAuth",
            "LoadingScene", "Initializing", "LoadingData", "WaitingForHost" })
        {
            if (value?.Contains(label, StringComparison.OrdinalIgnoreCase) == true)
                return label == "NPCBehavio" ? "NPCBehaviors" : label;
        }
        return "Other";
    }
}

// One FIFO per connection. Never issue an automatic second send after an exception.
internal sealed class PendingStations
{
    internal sealed record Entry(Func<bool> Alive, Func<bool> Ready, Action Send, double Added);
    private readonly Dictionary<IntPtr, Queue<Entry>> queues = new();
    internal int Count { get; private set; }
    internal const int Limit = 2048;

    internal bool Hold(IntPtr peer, Entry item)
    {
        if (peer == IntPtr.Zero || !item.Alive()) return false;
        if (!queues.TryGetValue(peer, out var queue))
        {
            if (item.Ready() || Count >= Limit) return false;
            queues.Add(peer, queue = new());
        }
        if (Count >= Limit) return false;
        queue.Enqueue(item);
        Count++;
        return true;
    }

    internal void Pump(double now, Action<string> warn, IntPtr? finish = null)
    {
        if (Count == 0) return;
        foreach (var pair in queues.ToArray())
        {
            if (finish.HasValue && finish != pair.Key) continue;
            var queue = pair.Value;
            int sent = 0;
            bool reported = false;
            while (queue.TryPeek(out var item) && (finish.HasValue || sent < 16))
            {
                bool alive;
                bool ready;
                try
                {
                    alive = item.Alive();
                }
                catch
                {
                    alive = false;
                    warn("Could not verify station or connection lifetime.");
                }
                try { ready = alive && item.Ready(); }
                catch { ready = false; }
                if (alive && !ready && !finish.HasValue && now - item.Added < 15) break;
                queue.Dequeue();
                Count--;
                if (!alive) continue;
                if (!ready && !reported)
                {
                    reported = true;
                    warn("Product data not confirmed. Releasing original RPC at deadline.");
                }
                sent++;
                try { item.Send(); }
                catch { warn("Station RPC failed. Not retrying a potentially delivered operation."); }
            }
            if (queue.Count == 0 && queues.TryGetValue(pair.Key, out var current) && current == queue)
                queues.Remove(pair.Key);
        }
    }

    internal void Discard(IntPtr peer)
    {
        if (!queues.Remove(peer, out var queue)) return;
        Count -= queue.Count;
        queue.Clear();
    }

    internal void Clear()
    {
        foreach (var q in queues.Values) q.Clear();
        queues.Clear();
        Count = 0;
    }
}

// Follows how much join data the host still has queued for one peer.
internal sealed class HostQueue
{
    private int waiting;
    private bool used;
    internal double Last { get; private set; }
    internal HostQueue(double now) => Last = now;

    // True once a queue that held data is empty. An untouched queue proves nothing yet.
    internal bool Update(int count, double now)
    {
        if (count != waiting) Last = now;
        waiting = count;
        used |= count > 0;
        return used && count == 0;
    }
}

internal sealed class ScreenGate
{
    private double? readySince;
    private double lastPoll;
    internal string Status { get; private set; } = "Awaiting readiness checks";
    internal void Reset()
    {
        readySince = null;
        Status = "Awaiting readiness checks";
    }

    internal bool Poll(double now, bool replicated, bool loaded, bool loading, bool inWorld,
        bool playerReady, bool open, bool tutorial)
    {
        // A suspended game or a long frame cannot count as continuous readiness.
        if (now - lastPoll > 1.5 || now < lastPoll) Reset();
        lastPoll = now;
        string? blocked = !replicated ? "Replication incomplete" :
            !open ? "Screen already closed" : tutorial ? "Tutorial screen" :
            !inWorld ? "Outside game scene" : !loaded ? "World not loaded" :
            loading ? "Game still loading" : !playerReady ? "Local player not spawned and loaded" : null;
        if (blocked != null)
        {
            Reset();
            Status = blocked;
            return false;
        }
        Status = "Confirming stable readiness";
        readySince ??= now;
        return now - readySince.Value >= 5;
    }
}
