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

var q = new PendingStations();
IntPtr a = new(1), b = new(2);
var sent = new List<int>();
var warnings = new List<string>();
bool active = true;
bool readyA = false, readyB = false;
PendingStations.Entry Entry(int id, Func<bool> ready) =>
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
var host = new HostQueue(5);
Check(!host.Update(0, 6) && host.Last == 5, "Untouched host queue is not a finished join");
Check(!host.Update(3, 7) && host.Last == 7, "Queued join data counts as activity");
Check(!host.Update(3, 30) && host.Last == 7, "Unchanged host queue cannot hide a stall");
Check(!host.Update(5, 31) && host.Last == 31, "Added join data counts as activity");
Check(host.Update(0, 40), "Emptied host queue ends the attempt");
var other = new HostQueue(40);
Check(!other.Update(0, 41), "Host queue state is separate for each peer");
Check(JoinPolicy.WithoutSelection(0x1F7) == 0x1B7 && JoinPolicy.WithoutSelection(0x1B7) == 0x1B7 &&
      JoinPolicy.WithoutSelection(0x07) == 0x87, "Console selection turned off without touching other input modes");
Check(JoinPolicy.LimitMtu(524288) == 524288, "Exact Steam ceiling unchanged");
Check(JoinPolicy.Stage("Syncing NPC Behaviors...") == "NPCBehaviors", "Space-separated NPC status");
Check(JoinPolicy.Stage("Spawning Player") == "SpawningPlayer", "Space-separated spawn status");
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
    File.AppendAllText(unity, "  at ScheduleOne.ObjectScripts.MixingStation.User_9999()\n");
    log.Tick();
    Check(File.ReadAllText(latest).Contains("A loading stage was active.") &&
          File.ReadAllText(latest).Contains("stack includes Mixing station"), "Stack context across log reads");
    log.End("Local", "Disconnected.");
    clock += 50;
    File.AppendAllText(unity, "NullReferenceException\n  at ScheduleOne.AvatarFramework.Eye.StopEyeCoroutines() [private]\n\n  at FishySteamworks.Client.ClientSocket.Test()\n");
    log.Tick();
    var idle = File.ReadAllText(latest);
    Check(idle.Contains("No join stage was being tracked.") && idle.Contains("stack includes Avatar eye animation") &&
        !idle.Contains("stack includes Steam transport"), "Separate menu exceptions and stop at first recognized frame");
    Check(!idle.Contains("9999") && !idle.Contains("[private]") && !idle.Contains("StopEyeCoroutines"), "Raw stack traces never copied");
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
Check(JoinPolicy.Stage("Syncing NPC Inventories") == "NPCInventory" &&
      JoinPolicy.Stage("StorageEntity") == "WorldStorage" &&
      JoinPolicy.Stage("Mixing Station") == "MixingStation", "Additional reported stage aliases");
Check(JoinLog.Classify("SendMessageToConnection k_EResultLimitExceeded")?.Code == "SEND_QUEUE" &&
      JoinLog.Classify("individual message is too big")?.Code == "MESSAGE_SIZE" &&
      JoinLog.Classify("Steam Workshop k_EResultLimitExceeded") == null, "Separate queue pressure, oversize and unrelated errors");
Check(SteamLimits.Target(524288, SteamLimits.QueueBytes) == 2097152 &&
      SteamLimits.Target(10000, SteamLimits.ConnectedMs) == 30000, "Steam queue and timeout targets");
Check(SteamLimits.Target(35000, 30000) == 35000 && SteamLimits.Target(-1, 1000) == -1 &&
      SteamLimits.Target(0, 1000) == 0, "Preserve larger, unknown and disabled Steam settings");
var notices = new List<string>();
var changed = new List<uint>();
void State(uint owner, uint remote, uint listener, bool server, string state = "Connected", int reason = 0)
{
    var info = new { m_hListenSocket = new Handle(listener),
        m_eState = "k_ESteamNetworkingConnectionState_" + state, m_eEndReason = reason };
    changed.Add(SteamLimits.Changed(new { _socket = new Handle(owner) },
        new { m_info = info, m_hConn = new Handle(remote) }, server, false, false,
        (code, message) => notices.Add(code + " " + message)));
}
State(10, 0, 10, true);
State(10, 11, 12, true);
State(10, 11, 10, false);
State(0, 11, 0, true);
State(10, 10, 0, false, "Connecting");
Check(notices.Count == 0, "Foreign, invalid, and incomplete Steam connections ignored");
State(10, 11, 10, true);
State(11, 11, 0, false);
Check(notices.Count == 2 && notices[0].StartsWith("TRANSPORT Host") &&
    notices[1].StartsWith("TRANSPORT Client"), "Listener and client handle checks are independent");
State(11, 11, 0, false, "ProblemDetectedLocally", 5003);
State(10, 11, 10, true, "ClosedByPeer", 4001);
Check(notices.Count == 4 && notices[2].Contains("5003") && notices[3].Contains("4001") &&
      !SteamLimits.EndHint(123).Contains("timed out"), "Report actual end code without guessing unknown causes");
Check(changed.SequenceEqual(new uint[] { 0, 0, 0, 0, 0, 11, 11, 11, 11 }),
      "Held messages are forgotten only when an owned connection opens or ends");
var gate = new ScreenGate();
for (int bits = 0; bits < 128; bits++)
{
    bool Bit(int i) => (bits & (1 << i)) != 0;
    gate.Reset();
    for (int tick = 0; tick <= 12; tick++)
    {
        bool result = gate.Poll(tick * .5, Bit(0), Bit(1), Bit(2), Bit(3), Bit(4), Bit(5), Bit(6));
        if (result != (bits == 59 && tick >= 10)) throw new Exception($"Readiness {bits} at {tick}");
    }
}
Check(true, "All 128 combinations of replication, scene, player and screen readiness");
bool Stable(double seconds, bool player = true) => gate.Poll(seconds, true, true, false, true, player, true, false);
gate.Reset();
for (int i = 0; i <= 4; i++) Stable(i);
Check(!Stable(5, false) && gate.Status.Contains("player") && !Stable(6), "Loss of player resets close timer");
Check(!Stable(45), "Suspended game does not count towards screen readiness");
for (int i = 46; i < 50; i++) Stable(i);
Check(Stable(50), "Five seconds of uninterrupted readiness required");
gate.Reset();
Check(!Stable(51), "New screen cannot inherit readiness");
var order = new List<string>();
bool mixing = true, definitions = false;
q.Hold(a, new(() => true, () => definitions, () => order.Add("rack"), 0));
q.Hold(a, new(() => mixing, () => true, () => order.Add("old mix"), 0));
q.Hold(a, new(() => true, () => true, () => order.Add("new mix"), 0));
q.Pump(1, warnings.Add);
Check(order.Count == 0, "Mixer waits behind older rack update on same connection");
mixing = false;
definitions = true;
q.Pump(2, warnings.Add);
Check(order.SequenceEqual(new[]{"rack","new mix"}) && q.Count == 0, "Replaced operation excluded from ordered release");
LogChecks.Run(Check);
BacklogChecks.Run(Check);
Console.WriteLine($"{count} checks passed.");

sealed class Handle(uint id)
{
    public readonly uint m_HSteamNetConnection = id;
    public readonly uint m_HSteamListenSocket = id;
}
