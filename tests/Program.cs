using MultiplayerFix;

int count = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new Exception("FAIL: " + description);
    Console.WriteLine("OK " + description);
    count++;
}

Check(JoinPolicy.LimitMtu(1048576) == 523264, "Oversized Steam budget capped");
Check(JoinPolicy.LimitMtu(1200) == 1200, "Small channel unchanged");
Check(JoinPolicy.LimitMtu(-1) == -1, "Negative sentinel unchanged");
var join = new JoinPolicy();
Check(!join.AllowGrace(0), "No grace in menu");
join.Start();
Check(!join.AllowGrace(1), "No extension without replication activity");
join.Start();
Check(join.Progress("NPCBehaviours", 5) && join.AllowGrace(14), "Progress earns grace");
Check(!join.Progress("NPCBehaviours", 14) && !join.AllowGrace(15), "Repeated status cannot hide a stall");
Check(join.Progress("WorldStorageEntity", 43) && !join.AllowGrace(44), "Hard deadline survives task change");
join.Finish();
Check(!join.Progress("NPCInventory", 45) && !join.AllowGrace(45), "Finished join stays finished");
join.Start();
Check(!join.AllowGrace(50), "Reconnect clears stale progress");
join.Start();
Check(join.Progress("NPCInventory", 60) && join.AllowGrace(62), "New session independent");
Check(JoinPolicy.Stage("Syncing NPCBehaviours: user-ID") == "NPCBehaviors", "Normalize NPC labels");
Check(JoinPolicy.Stage("WorldStorageEntity") == "WorldStorage", "Recognize storage stage");
Check(JoinPolicy.Stage("SpawningPlayer") == "SpawningPlayer", "Recognize spawn stage");
Check(JoinPolicy.Stage("User-supplied item name") == "Other", "Redact unknown text");

var q = new PendingRacks();
IntPtr a = new(1), b = new(2);
var sent = new List<int>();
var warnings = new List<string>();
bool active = true;
bool readyA = false, readyB = false;
PendingRacks.Entry Entry(int id, Func<bool> ready) =>
    new(() => active, ready, () => sent.Add(id), 0);
Check(!q.Hold(a, Entry(0, () => true)), "Ready data goes directly to game");
Check(!q.Hold(IntPtr.Zero, Entry(0, () => false)), "No queue for unknown connection");
q.Hold(a, Entry(1, () => readyA));
q.Hold(a, Entry(2, () => true));
q.Hold(b, Entry(3, () => readyB));
readyB = true;
q.Pump(2, warnings.Add);
Check(sent.SequenceEqual(new[]{3}) && q.Count == 2, "Peers progress independently");
readyA = true;
q.Pump(3, warnings.Add);
q.Pump(4, warnings.Add);
Check(sent.SequenceEqual(new[]{3,1,2}) && q.Count == 0, "FIFO and no duplicate sends");
q.Hold(a, Entry(4, () => false));
active = false;
q.Pump(5, warnings.Add);
Check(!sent.Contains(4) && q.Count == 0, "Discard disconnected peer");
active = true;
q.Hold(a, Entry(5, () => false));
q.Hold(b, Entry(6, () => false));
q.Pump(6, warnings.Add, a);
Check(sent.Last() == 5 && q.Count == 1, "Finish flushes one peer only");
q.Pump(15, warnings.Add);
Check(sent.Last() == 6 && warnings.Count == 2, "Fallback after deadline");
int calls = 0;
q.Hold(a, new(() => true, () => false, () => { calls++; throw new Exception(); }, 0));
q.Pump(16, warnings.Add);
q.Pump(17, warnings.Add);
Check(calls == 1 && q.Count == 0, "No retry on ambiguous delivery");
for (int i = 0; i < 2048; i++) q.Hold(a, Entry(i, () => false));
Check(!q.Hold(a, Entry(2049, () => false)) && q.Count == 2048, "Bounded backlog");
q.Pump(16, warnings.Add);
Check(q.Count == 2032, "Per-peer send limit per tick");
q.Clear();
Check(q.Count == 0, "Menu clears pending work");
Console.WriteLine($"{count} checks passed.");
