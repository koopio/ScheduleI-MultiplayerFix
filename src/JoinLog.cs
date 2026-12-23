using System.Text;

namespace MultiplayerFix;

// Only built-in messages, allowlisted phase names, durations and local sequence numbers
// reach disk. Never copy a raw game log line or exception message into the report.
internal sealed class JoinLog : IDisposable
{
    internal const string Name = "Latest.log";
    private readonly object gate = new();
    private readonly Dictionary<string, Phase> active = new();
    private readonly Dictionary<string, double> signals = new();
    private readonly Func<double> clock;
    private readonly string? unity;
    private long position;
    private string partial = "";
    private int traceLines;
    private readonly string file;
    private readonly FileStream owner;
    private readonly Timer? timer;
    private bool closed, readWarning, capped;
    private sealed record Phase(string Name, double Since, bool Notified);

    internal JoinLog(string directory, Func<double> seconds, string? playerLog = null, bool automatic = true)
    {
        clock = seconds;
        unity = playerLog;
        Directory.CreateDirectory(directory);
        file = Path.Combine(directory, Name);
        owner = new FileStream(Path.Combine(directory, "session.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        for (int i = 4; i > 0; i--)
        {
            string from = Path.Combine(directory, i == 1 ? Name : $"Previous-{i-1}.log");
            if (File.Exists(from)) File.Move(from, Path.Combine(directory, $"Previous-{i}.log"), true);
        }
        using (File.Open(file, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { }
        Note("START", "Multiplayer Fix 0.3.0 | Local time | Local diagnostics only. No automatic uploads.");
        try { if (File.Exists(unity)) position = new FileInfo(unity).Length; } catch { }
        if (automatic) timer = new Timer(_ => Tick(), null, 1000, 1000);
    }

    internal void Note(string code, string text)
    {
        lock (gate)
        {
            if (closed) return;
            try
            {
                if (capped) return;
                using var output = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                using var writer = new StreamWriter(output, new UTF8Encoding(true));
                if (output.Position >= 2 * 1024 * 1024)
                {
                    if (!capped) writer.WriteLine("Log size reached 2 MiB. Further events omitted.");
                    capped = true;
                    return;
                }
                writer.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  [{code}]  {text}");
            }
            catch { /* Logging must never interrupt the game. */ }
        }
    }

    internal void Stage(string who, string stage)
    {
        lock (gate)
        {
            if (active.TryGetValue(who, out var before) && before.Name == stage) return;
            active[who] = new Phase(stage, clock(), false);
            Note("STAGE", $"{who} • {stage}");
        }
    }

    internal void End(string who, string result)
    {
        lock (gate)
        {
            if (active.Remove(who, out var phase))
                Note("END", $"{who} • {result} Last stage {phase.Name} lasted {clock()-phase.Since:F1} s.");
        }
    }

    internal void EndAll(string reason)
    {
        lock (gate) foreach (var key in active.Keys.ToArray()) End(key, reason);
    }

    private static string Hint(string stage) => stage switch
    {
        "NPCBehaviors" or "NPCInventory" or "WorldStorage" =>
            "Compare host and client timestamps. On a copy, try empty racks and finish any unnamed recipes.",
        "MixingStation" => "Finish any pending recipe and compare with an idle mixing station on a test copy.",
        "WaitingForWorld" => "Host replication completion arrived. Check client initialization and player spawning.",
        "DryingRack" or "Product" => "Empty custom mixes from drying racks on a copy of the save, then reload.",
        "WaitingForAuth" or "Joining" => "Check both Steam sessions and game versions. Try a fresh invite.",
        "SpawningPlayer" => "Check whether the host finished sending data. Try joining from the lobby before world load.",
        "WaitingForHost" => "Check if the host finished loading the world.",
        _ => "Compare host and client timestamps. Check game versions and try a fresh world."
    };

    internal static (string Code, string Message)? Classify(string line)
    {
        bool Has(string value) => line.Contains(value, StringComparison.OrdinalIgnoreCase);
        if (Has("LimitExceeded") && (Has("SendMessageToConnection") || Has("FishySteamworks")))
            return ("SEND_QUEUE", "Steam rejected a send because the queue was full. Check SendBufferSize in TRANSPORT on the sender.");
        if (Has("individual message is too big") || Has("exceeded maximum allowed MTU"))
            return ("MESSAGE_SIZE", "Transport reported an oversized message. Check the LIMIT line on the sending PC.");
        if (Has("DuplicateRequest") && (Has("Auth") || Has("Steam")))
            return ("DUPLICATE_AUTH", "Duplicate Steam authentication request. Close the prior connection and use a new invite.");
        if (Has("Authentication failed") || Has("Authorisation failed") || Has("InvalidTicket") && Has("Auth"))
            return ("AUTH_FAILED", "Authentication failed. Confirm Steam friendship with the host, Steam login and matching builds. Try a new invite.");
        if (Has("host left game") || Has("host left the game") || Has("host has left the game"))
            return ("HOST_LOST", "Game reported loss of the host. This does not establish that the host quit.");
        if (Has("connection timed out") || Has("connection timeout") || Has("client timed out") || Has("server timed out"))
            return ("TIMEOUT", "Game reported a connection timeout. Compare the last stages on both PCs.");
        if (Has("NullReferenceException") || Has("IndexOutOfRangeException") || Has("KeyNotFoundException"))
            return ("EXCEPTION", "Game logged an exception. It may be unrelated to joining. Check Player.log near this timestamp.");
        return null;
    }

    // Only label known frames immediately following an exception. Never copy a stack trace.
    private static string? Frame(string line)
    {
        string frame = line.TrimStart();
        if (frame.StartsWith("at ", StringComparison.Ordinal)) frame = frame.Substring(3);
        if (frame.StartsWith("Il2Cpp", StringComparison.Ordinal)) frame = frame.Substring(7);
        bool Is(string prefix) => frame.StartsWith(prefix, StringComparison.Ordinal);
        if (Is("ScheduleOne.AvatarFramework.Eye.")) return "Avatar eye animation";
        if (Is("ScheduleOne.ObjectScripts.DryingRack.")) return "Drying rack";
        if (Is("ScheduleOne.ObjectScripts.MixingStation.")) return "Mixing station";
        if (Is("ScheduleOne.Networking.ReplicationQueue.")) return "Replication queue";
        if (Is("ScheduleOne.Networking.FishNetSteamAuthenticator.")) return "Steam authentication";
        if (Is("ScheduleOne.Product.ProductManager.")) return "Product manager";
        if (Is("ScheduleOne.Persistence.LoadManager.")) return "World loading";
        if (Is("ScheduleOne.Storage.StorageEntity.")) return "Storage";
        if (Is("FishySteamworks.")) return "Steam transport";
        return null;
    }

    private void ReadSignals()
    {
        if (unity == null || !File.Exists(unity)) return;
        using var input = new FileStream(unity, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (input.Length < position) { position = 0; partial = ""; }
        if (position == input.Length) return;
        input.Position = position;
        var buffer = new byte[65536];
        int n = input.Read(buffer, 0, buffer.Length);
        position += n;
        var lines = (partial + Encoding.UTF8.GetString(buffer, 0, n)).Split('\n');
        partial = lines[^1].Length > 4096 ? "" : lines[^1];
        for (int i = 0; i < lines.Length - 1; i++)
        {
            string line = lines[i];
            var match = Classify(line);
            if (traceLines > 0)
            {
                if (string.IsNullOrWhiteSpace(line) || match != null) traceLines = 0;
                else
                {
                    traceLines--;
                    if (Frame(line) is { } area)
                    {
                        Note("CONTEXT", $"Exception stack includes {area}. This alone does not identify a cause.");
                        traceLines = 0;
                    }
                }
            }
            if (match is not { } m) continue;
            if (signals.TryGetValue(m.Code, out double previous) && clock() - previous < 10) continue;
            signals[m.Code] = clock();
            if (m.Code == "EXCEPTION")
            {
                traceLines = 5;
                string state = active.Count > 0 ? "A loading stage was active." : "No join stage was being tracked.";
                Note(m.Code, $"{state} {m.Message}");
            }
            else Note(m.Code, m.Message);
        }
    }

    internal void Tick()
    {
        lock (gate)
        {
            if (closed) return;
            try { ReadSignals(); }
            catch
            {
                if (!readWarning) Note("LOG", "Cannot read Player.log. Direct mod events will still be recorded.");
                readWarning = true;
            }
            foreach (var pair in active.ToArray())
            {
                var stage = pair.Value;
                if (stage.Notified || clock() - stage.Since < 20) continue;
                active[pair.Key] = stage with { Notified = true };
                Note("WAIT", $"{pair.Key} • {stage.Name} unchanged for at least 20s. Cause unconfirmed. {Hint(stage.Name)}");
            }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (closed) return;
            timer?.Dispose();
            Tick();
            EndAll("Game exited while this stage was pending.");
            Note("END", "Mod stopped.");
            closed = true;
            try { owner.Dispose(); } catch { }
        }
    }
}
