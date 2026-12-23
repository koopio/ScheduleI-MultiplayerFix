namespace MultiplayerFix;

internal sealed class JoinPolicy
{
    // Stay below Steam's 512 KiB ceiling. Let FishNet do its own framing and splitting.
    internal static int LimitMtu(int original) => Math.Min(original, 512 * 1024 - 1024);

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
        foreach (var label in new[] { "NPCBehavio", "NPCInventory", "WorldStorage",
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
internal sealed class PendingRacks
{
    internal sealed record Entry(Func<bool> Alive, Func<bool> Ready, Action Send, double Added);
    private readonly Dictionary<IntPtr, Queue<Entry>> queues = new();
    internal int Count { get; private set; }

    internal bool Hold(IntPtr peer, Entry item)
    {
        if (peer == IntPtr.Zero || !item.Alive()) return false;
        if (!queues.TryGetValue(peer, out var queue))
        {
            if (item.Ready() || Count >= 2048) return false;
            queues.Add(peer, queue = new());
        }
        if (Count >= 2048) return false;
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
            while (queue.TryPeek(out var item) && (finish.HasValue || sent < 16))
            {
                bool alive;
                bool ready;
                try
                {
                    alive = item.Alive();
                    ready = alive && item.Ready();
                }
                catch
                {
                    alive = false;
                    ready = false;
                    warn("Could not verify rack/peer lifetime.");
                }
                if (alive && !ready && !finish.HasValue && now - item.Added < 15) break;
                queue.Dequeue();
                Count--;
                if (!alive) continue;
                if (!ready) warn("Product data not confirmed. Releasing original RPC at deadline.");
                sent++;
                try { item.Send(); }
                catch { warn("Rack RPC failed. Not retrying a potentially delivered operation."); }
            }
            if (queue.Count == 0) queues.Remove(pair.Key);
        }
    }

    internal void Clear()
    {
        queues.Clear();
        Count = 0;
    }
}
