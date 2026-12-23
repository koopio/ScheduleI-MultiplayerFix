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
Check(JoinPolicy.LimitMtu(524288) == 524288, "Exact Steam ceiling unchanged");
Check(JoinPolicy.Stage("Syncing NPC Behaviors...") == "NPCBehaviors", "Space-separated NPC status");
Check(JoinPolicy.Stage("Spawning Player") == "SpawningPlayer", "Space-separated spawn status");
var session = new SessionEnd(42);
Check(!session.Claim(false, false), "Active sessions cannot be closed");
Check(!session.Claim(true, true), "Do not touch another active connection");
session.Observed(25);
Check(session.Claim(true, false) && !session.Claim(true, false), "Orphan closed only once");
session = new SessionEnd(42);
session.Observed(42);
Check(!session.Claim(true, false), "Respect native cleanup");
Check(!new SessionEnd(0).Claim(true, false), "Unidentified sessions ignored");
sent.Clear();
q.Hold(a, Entry(101, () => false));
q.Hold(b, Entry(201, () => false));
q.Discard(a);
q.Hold(a, Entry(102, () => false));
q.Pump(16, warnings.Add);
Check(sent.Count == 2 && sent.Contains(102) && sent.Contains(201) && !sent.Contains(101),
    "Reused connection cannot inherit a previous session");
q.Hold(a, new(() => true, () => false, () => q.Discard(a), 0));
q.Hold(a, Entry(103, () => true));
q.Pump(16, warnings.Add);
Check(q.Count == 0 && !sent.Contains(103), "Disconnect during delivery cancels remaining work");
bool probeError = false;
q.Hold(a, Entry(104, () => probeError ? throw new Exception() : false));
probeError = true;
q.Pump(5, warnings.Add);
Check(q.Count == 1, "Readiness check exception retains pending operation");
q.Pump(16, warnings.Add);
Check(sent.Last() == 104 && q.Count == 0, "Readiness check failure has finite fallback");
var random = new Random(39);
for (int run = 0; run < 1000; run++)
{
    bool ready = false;
    int number = random.Next(1, 150);
    sent.Clear();
    for (int i = 0; i < number; i++)
        if (!q.Hold(a, Entry(i, () => ready))) throw new Exception("Unexpected overflow");
    q.Pump(random.Next(0, 15), warnings.Add);
    if (sent.Count != 0) throw new Exception("Released early");
    bool drop = random.Next(2) == 0;
    if (drop) q.Discard(a);
    ready = true;
    for (int k = 0; k < 10; k++) q.Pump(14, warnings.Add);
    if (q.Count != 0 || !sent.SequenceEqual(Enumerable.Range(0, drop ? 0 : number)))
        throw new Exception("Loss, duplication, or delivery after disconnect");
}
Check(true, "1,000 randomized join/disconnect queue scenarios");
var testPath = Path.Combine(Path.GetTempPath(), "ScheduleI-log-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(testPath);
var unity = Path.Combine(testPath, "Player.log");
var latest = Path.Combine(testPath, JoinLog.Name);
double clock = 0;
File.WriteAllText(unity, "Authentication failed\n");
using (var log = new JoinLog(testPath, () => clock, unity, false))
{
    log.Stage("Local", JoinPolicy.Stage("Syncing NPCBehaviors USER_1234567890"));
    clock = 19.9;
    log.Tick();
    Check(!File.ReadAllText(latest).Contains("[WAIT]"), "No premature stall warning");
    clock = 20;
    log.Tick();
    clock = 30;
    log.Tick();
    var lines = File.ReadAllLines(latest);
    Check(lines.Count(l => l.Contains("[WAIT]")) == 1 && lines.Last().Contains("Cause unconfirmed"), "One warning per stalled phase, no false diagnosis");
    Check(!lines.Any(l => l.Contains("AUTH_FAILED")), "No stale failure from previous log");
    File.AppendAllText(unity, "USER_1234567890 Steam auth DuplicateRequest\nindividual message is too ");
    log.Tick();
    File.AppendAllText(unity, "big\nHost left the game\nconnection timed out\nconnection timed out\nNullReferenceException\n");
    log.Tick();
    var events = File.ReadAllText(latest);
    Check(events.Contains("[DUPLICATE_AUTH]") && events.Contains("[MESSAGE_SIZE]"), "Concurrent signals and split lines");
    Check(events.Contains("[HOST_LOST]") && events.Contains("[EXCEPTION]"), "Host loss and engine exceptions");
    Check(File.ReadAllLines(latest).Count(l => l.Contains("[TIMEOUT]")) == 1, "Repeated errors rate limited");
    Check(!events.Contains("USER_") && !events.Contains("1234567890"), "Private strings excluded");
    log.End("Local", "Disconnected.");
    clock += 50;
    log.Tick();
    Check(File.ReadAllLines(latest).Count(l => l.Contains("[WAIT]")) == 1, "No warning after disconnect");
}
Check(File.ReadAllText(latest).Contains("Mod stopped."), "Clean exit recorded");
for (int i = 1; i <= 6; i++)
{
    using var log = new JoinLog(testPath, () => clock, null, false);
    log.Note("TEST", $"session-{i}");
}
Check(File.ReadAllText(Path.Combine(testPath, "Previous-1.log")).Contains("session-5"), "Previous session preserved");
Check(Directory.GetFiles(testPath, "Previous-*.log").Length == 4, "Log retention bounded");
foreach (string file in Directory.GetFiles(testPath)) File.Delete(file);
Directory.Delete(testPath);
Console.WriteLine($"{count} checks passed.");
