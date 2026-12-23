using System.Globalization;
using System.Text;

namespace MultiplayerFix;

// Only built-in messages, allowlisted phase names, durations and local sequence numbers
// reach disk. Never copy a raw game log line or exception message into the report.
internal sealed class JoinLog : IDisposable
{
    internal const string Version = "0.4.0";
    internal const string Name = "Latest.log";

    // What the caller knows when a stage ends. Received keeps the attempt open, because
    // replication completion does not establish that the world finished loading.
    internal enum Outcome { Unstated, NotCompleted, Received, Sent, Completed }

    private const string LocalPlayer = "Local";
    private const string JoinStage = "Joining";
    private const int MaxLine = 4096;
    private const int ReadBudget = 1024 * 1024;
    private const int MaxBehind = 8 * ReadBudget;

    // Lock order is tail, then gate. Never wait for tail while holding gate.
    private readonly object gate = new(), tail = new();
    private readonly Dictionary<string, Phase> active = new();
    private readonly Dictionary<string, Attempt> attempts = new();
    private readonly Dictionary<string, (double At, int Repeats)> signals = new();
    private readonly Func<double> clock;
    private readonly string file;
    private readonly FileStream owner;
    private readonly Timer? timer;
    // Set once the mod keeps refused reliable messages. The transport then logs only refusals of
    // unreliable updates, which are not a loss. Real losses arrive as SEND_LOST.
    internal volatile bool HoldsRefusals;
    private bool closed, capped;
    private int localAttempts, lost;

    // Player.log reader state. Guarded by tail.
    private readonly string? unity;
    private readonly byte[] chunk = new byte[65536], held = new byte[MaxLine], mark = new byte[64];
    private int heldLength, markLength, traceLines;
    private long position;
    private bool skipLine;

    // Why evidence from Player.log is incomplete, if it is. Guarded by gate.
    private string? blind;
    private bool readWarning, readRecovered, skipWarning;

    private sealed record Phase(string Name, double Since, bool Notified);

    private sealed class Attempt
    {
        internal readonly string Label;
        internal readonly bool Host;
        internal readonly double Since;
        internal readonly List<string> Later = new();
        internal string Step = "none";
        internal string? First;
        internal double FirstAt;
        internal int FirstCount;
        internal double? Exception, Received;
        internal bool Gap;
        internal Attempt(string label, bool host, double since) => (Label, Host, Since) = (label, host, since);
    }

    internal JoinLog(string directory, Func<double> seconds, string? playerLog = null, bool automatic = true)
    {
        clock = seconds;
        unity = playerLog;
        blind = playerLog == null ? "Player.log was not monitored." : null;
        Directory.CreateDirectory(directory);
        file = Path.Combine(directory, Name);
        owner = new FileStream(Path.Combine(directory, "session.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        bool kept;
        try
        {
            kept = Rotate(directory);
            // Create also empties a file that could not be moved. Never present it as this session.
            using (File.Open(file, FileMode.Create, FileAccess.Write, FileShare.Read)) { }
        }
        catch
        {
            owner.Dispose();
            throw;
        }
        Note("START", $"Multiplayer Fix {Version} | Local time | Local diagnostics only. No automatic uploads.");
        if (!kept) Note("LOG", "The previous session log could not be kept.");
        // Older lines belong to an earlier join. A negative position retries this on the next read.
        try
        {
            if (File.Exists(unity))
            {
                position = -1;
                using var input = OpenPlayerLog();
                Seek(input, input.Length);
            }
        }
        catch { /* The first read reports this. */ }
        if (automatic) timer = new Timer(_ => Tick(), null, 1000, 1000);
    }

    private static bool Rotate(string directory)
    {
        bool kept = true;
        for (int i = 4; i > 0; i--)
        {
            string from = Path.Combine(directory, i == 1 ? Name : $"Previous-{i - 1}.log");
            string to = Path.Combine(directory, $"Previous-{i}.log");
            if (!File.Exists(from)) continue;
            try { File.Move(from, to, true); }
            catch
            {
                if (i > 1) continue;
                try { File.Copy(from, to, true); }
                catch { kept = false; }
            }
        }
        return kept;
    }

    // Callers pass predefined text only. A failure code also counts towards the open attempts.
    internal void Note(string code, string text)
    {
        // Read what the game logged earlier, so that the first problem stays first.
        if (NextSteps.ContainsKey(code)) Poll(50);
        lock (gate)
        {
            Track(code);
            Write(code, text);
        }
    }

    private void Write(string code, string text)
    {
        if (closed || capped) return;
        try
        {
            using var output = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            using var writer = new StreamWriter(output, new UTF8Encoding(true));
            if (output.Position >= 2 * 1024 * 1024)
            {
                writer.WriteLine("Log size reached 2 MiB. Further events omitted.");
                capped = true;
                return;
            }
            string time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
            // A failed write can leave half a line behind.
            if (lost > 0) writer.Write($"{Environment.NewLine}{time}  [LOG]  {lost} earlier entries could not be written.{Environment.NewLine}");
            writer.WriteLine($"{time}  [{code}]  {text}");
            writer.Flush();
            lost = 0;
        }
        catch { lost++; /* Logging must never interrupt the game. */ }
    }

    internal void Stage(string who, string stage)
    {
        lock (gate)
        {
            if (closed) return;
            stage = SafeStage(stage);
            if (active.TryGetValue(who, out var before) && before.Name == stage) return;
            double now = clock();
            bool local = who == LocalPlayer;
            // Loading your own world also reports local stages. Only a join is an attempt.
            if (local && stage == JoinStage && attempts.ContainsKey(who))
                Finish(who, "New join attempt.", Outcome.NotCompleted);
            string role = "";
            if (!attempts.TryGetValue(who, out var attempt) && (!local || stage == JoinStage))
            {
                if (local) signals.Clear();
                attempt = new Attempt(local ? $"Local attempt {++localAttempts}" : SafePeer(who), !local, now);
                attempts[who] = attempt;
                role = local ? " • Role: joining player" : " • Role: host";
            }
            active[who] = new Phase(stage, now, false);
            if (attempt != null && (stage != "Other" || attempt.Step == "none")) attempt.Step = stage;
            Write("STAGE", attempt == null ? $"{who} • {stage}" :
                $"{attempt.Label} • {stage} • {Seconds(now - attempt.Since)} since start{role}");
        }
    }

    internal void End(string who, string result, Outcome outcome = Outcome.Unstated)
    {
        lock (gate) if (!active.ContainsKey(who) && !attempts.ContainsKey(who)) return;
        Poll(50);
        lock (gate) Finish(who, result, outcome);
    }

    internal void EndAll(string reason, Outcome outcome = Outcome.NotCompleted)
    {
        Poll(50);
        lock (gate)
            foreach (var key in active.Keys.Union(attempts.Keys).ToArray()) Finish(key, reason, outcome);
    }

    private void Finish(string who, string result, Outcome outcome)
    {
        double now = clock();
        bool staged = active.Remove(who, out var phase);
        attempts.TryGetValue(who, out var attempt);
        if (!staged && attempt == null) return;
        string text = $"{attempt?.Label ?? SafePeer(who)} • {result}";
        if (phase != null) text += $" Last stage {phase.Name} lasted {Seconds(now - phase.Since)}.";
        if (attempt != null) text += $" Attempt time {Seconds(now - attempt.Since)}.";
        Write("END", text);
        if (attempt == null) return;
        if (outcome == Outcome.Received)
        {
            attempt.Received ??= now - attempt.Since;
            return;
        }
        attempts.Remove(who);
        Write("SUMMARY", Summary(attempt, outcome, now - attempt.Since));
    }

    // State what was observed. If nothing was, name the missing evidence instead of a cause.
    private string Summary(Attempt attempt, Outcome outcome, double elapsed)
    {
        var text = new StringBuilder(attempt.Label).Append(": ").Append(outcome switch
        {
            Outcome.Completed => $"the game reported the world as loaded after {Seconds(elapsed)}.",
            Outcome.Sent => $"the host sent completion after {Seconds(elapsed)}. Receipt by the client is unknown here.",
            Outcome.NotCompleted => $"not completed after {Seconds(elapsed)}.",
            _ => $"ended after {Seconds(elapsed)}. Completion was not confirmed."
        });
        if (outcome == Outcome.Completed && attempt.Received == null)
            text.Append(" Replication completion was not recorded before that.");
        else if (outcome != Outcome.Completed && attempt.Received is { } received)
            text.Append($" Replication completion arrived at {Seconds(received)}, but a loaded world was not reported.");
        text.Append($" Last confirmed step: {attempt.Step}.");
        string? missing = attempt.Gap ? "Part of Player.log was skipped." : blind;
        if (attempt.First is { } first)
        {
            text.Append($" First problem: {first} at {Seconds(attempt.FirstAt)}");
            if (attempt.FirstCount > 1) text.Append($" ({attempt.FirstCount} matching events)");
            text.Append('.');
            if (attempt.Later.Count > 0) text.Append($" Followed by: {string.Join(", ", attempt.Later)}.");
            if (attempt.Host) text.Append(" It is not known which peer this affected.");
            if (missing != null) text.Append($" {missing} An earlier problem may be missing.");
            return text.Append($" Next step: {NextSteps[first]}").ToString();
        }
        if (outcome == Outcome.Completed)
            return text.Append(" No known problem was recorded.").Append(missing == null ? "" : " " + missing).ToString();
        text.Append(" No known problem was recorded on this PC.");
        if (attempt.Exception is { } exception)
            text.Append($" A game exception at {Seconds(exception)} may be unrelated.");
        text.Append(" Missing evidence: ");
        if (missing != null) text.Append(missing).Append(" Also needed: ");
        return text.Append(attempt.Host ? "the joining player's log" : "the host's log")
            .Append(" for the same time. Next step: compare the last stages in both logs.").ToString();
    }

    // The first signal is kept apart from the ones that usually cascade from it.
    private void Track(string code)
    {
        if (attempts.Count == 0) return;
        double now = clock();
        foreach (var attempt in attempts.Values)
        {
            if (code == "EXCEPTION") attempt.Exception ??= now - attempt.Since;
            if (!NextSteps.ContainsKey(code)) continue;
            // The host tracks a peer only after authentication, so this belongs to someone else.
            if (attempt.Host && code is "AUTH_FAILED" or "DUPLICATE_AUTH") continue;
            if (attempt.First == null)
            {
                attempt.First = code;
                attempt.FirstAt = now - attempt.Since;
            }
            if (attempt.First == code) attempt.FirstCount++;
            else if (attempt.Later.Count < 4 && !attempt.Later.Contains(code)) attempt.Later.Add(code);
        }
    }

    private static string Seconds(double value) => value.ToString("F1", CultureInfo.InvariantCulture) + " s";

    private static string SafeStage(string stage) =>
        stage is JoinStage or "Starting" or "ReplicationStart" or "WaitingForWorld" ? stage : JoinPolicy.Stage(stage);

    private static string SafePeer(string who)
    {
        const string prefix = "Host / peer ";
        if (who == LocalPlayer) return who;
        return who.Length <= prefix.Length + 5 && Between(who, prefix, "") ? who : "Unnumbered peer";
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

    // Failure codes that can explain an attempt, each with one thing to check.
    // EXCEPTION is left out because most game exceptions have nothing to do with joining.
    private static readonly Dictionary<string, string> NextSteps = new()
    {
        ["SEND_QUEUE"] = "Check SendBufferSize in TRANSPORT on this PC and retry with a fresh invite.",
        ["SEND_LOST"] = "The receiving player should leave and join again with a fresh invite.",
        ["SEND_REJECTED"] = "Check CONNECTION_END and LIMIT on this PC.",
        ["MESSAGE_SIZE"] = "Check the LIMIT line on the sending PC.",
        ["CONNECTION_REJECTED"] = "Check the number of players and use a fresh invite.",
        ["CONNECTION_LOST"] = "Look for an earlier problem in the logs of both PCs.",
        ["CONNECTION_CLOSED"] = "Read CONNECTION_END on this PC and compare the host's log.",
        ["CONNECTION_END"] = "Read the Steam reason in CONNECTION_END and compare the other PC's log.",
        ["AUTH_FAILED"] = "Check Steam login, Steam friendship with the host and matching game builds. Use a new invite.",
        ["DUPLICATE_AUTH"] = "Close the prior connection and use a new invite.",
        ["TIMEOUT"] = "Compare the last stages on both PCs.",
        ["HOST_LOST"] = "Compare CONNECTION_END and TIMEOUT on both PCs.",
        ["BAD_PACKET"] = "Look for SEND_LOST or SEND_QUEUE on the other PC and compare game and mod versions."
    };

    private static (string, string) Signal(string code, string observed, string cause) =>
        (code, $"Observed: {observed} Likely cause: {cause} Next step: {NextSteps[code]}");

    private const string Unknown = "not established by this line.";
    private static readonly (string, string)
        QueueFull = Signal("SEND_QUEUE", "Steam refused a send because its queue was full. The transport does not send that data again.",
            "more data was waiting than the connection could deliver."),
        QueueBusy = ("SEND_BUSY", "Observed: Steam's queue was full, so some short-lived updates such as movement were skipped. " +
            "The mod holds required data separately. See SEND_WAIT and SEND_DONE."),
        InvalidSend = Signal("SEND_REJECTED", "Steam rejected a send with InvalidParam.",
            "the connection was already gone or a single message was too large."),
        OtherSend = Signal("SEND_REJECTED", "Steam rejected a send for a reason other than a full queue.", Unknown),
        TooLarge = Signal("MESSAGE_SIZE", "a network component reported an oversized message.",
            "a message above the limit of the transport or of FishNet."),
        Rejected = Signal("CONNECTION_REJECTED", "the host transport did not accept an incoming connection.",
            "the player limit was reached or Steam had already dropped the request."),
        Lost = Signal("CONNECTION_LOST", "the transport found the connection unusable while sending and closed it.",
            "an earlier disconnect or a rejected oversized message."),
        Closed = Signal("CONNECTION_CLOSED", "the client transport reported a closed connection.",
            "not established. The same text covers a close by the host and a problem found on this PC."),
        Duplicate = Signal("DUPLICATE_AUTH", "Steam reported a duplicate authentication request.",
            "the prior session of this player was not closed."),
        Unauthorized = Signal("AUTH_FAILED", "authentication was rejected.", Unknown),
        HostLost = Signal("HOST_LOST", "the game reported loss of the host.",
            "not established. This does not mean that the host quit."),
        TimedOut = Signal("TIMEOUT", "the game or FishNet reported a connection timeout.", Unknown),
        BadPacket = Signal("BAD_PACKET", "FishNet could not process a received packet and discarded data.",
            "data lost earlier on the sending PC or different game or mod versions."),
        Exception = ("EXCEPTION", "Game logged an exception. It may be unrelated to joining. Check Player.log near this timestamp.");

    // Transport and FishNet messages are matched from the start of the line, as their sources
    // write them. Words inside chat or other messages are not evidence.
    internal static (string Code, string Message)? Classify(string line)
    {
        string text = Body(line);
        if (text.Length == 0) return null;
        bool Starts(string value) => text.StartsWith(value, StringComparison.Ordinal);
        bool Has(string value) => text.Contains(value, StringComparison.Ordinal);
        bool Framed(string start, string end) => Starts(start) && text.EndsWith(end, StringComparison.Ordinal);

        foreach (string prefix in SendPrefixes)
        {
            if (!Starts(prefix)) continue;
            switch (text.Substring(prefix.Length))
            {
                case "LimitExceeded": return QueueFull;
                case "InvalidParam": return InvalidSend;
                case "NoConnection": return Lost;
                case { Length: > 0 } other when other.All(char.IsLetterOrDigit): return OtherSend;
                default: return null;
            }
        }
        if (text == "Connection to server was lost." || Between(text, "Connection to ", " was lost.")) return Lost;
        if (Starts("Connection was closed by peer,")) return Closed;
        if (Framed("Incoming connection ", " was rejected because would exceed the maximum connection count.") ||
            Starts("Connection ") && Has(" could not be accepted: k_EResult")) return Rejected;
        if ((Starts("SendMessageToConnection") || Starts("FishySteamworks") || Starts("[FishySteamworks]")) &&
            Token(text, "k_EResultLimitExceeded")) return QueueFull;

        if (Framed("Segment is length of ", "Packet was not split properly and will not be sent.") ||
            Starts("A packet of length ") && Has(" exceeds the maximum packet size allowed by a client of ") ||
            Starts("A split packet of [") && Has("] exceeds the maximum allowed bytes of [") ||
            Starts("ConnectionId ") && (Has(", which exceeds the maximum client packet size. ") ||
                Has(" bytes while the maximum allowed amount is "))) return TooLarge;
        if (Starts("ConnectionId ") && Has(" without being authenticated. Connection will be kicked immediately."))
            return Unauthorized;
        foreach (string side in Sides)
            if (Starts(side + "received an unhandled PacketId of ") ||
                Starts(side + "encountered an error while parsing data for packetId ")) return BadPacket;
        if (Starts("Something went wrong when trying to get the [splitReader] for ") ||
            Starts("Something went wrong when writing a split message from the server.") ||
            Starts("Something went wrong when trying to write a split message for connection [") ||
            Framed("RPCLink of Id ", " could not be found. Remaining data will be purged.") ||
            Framed("NetworkBehaviour could not be found for packetId ", ". Remaining data will be purged.") ||
            Starts("ObjectId ") && Has(" for RPCLink ") && Has(" could not be found.")) return BadPacket;
        if (Has(" has timed out. You can modify this feature on the ServerManager component.")) return TimedOut;

        if (Token(text, "DuplicateRequest") && text.Contains("auth", StringComparison.OrdinalIgnoreCase)) return Duplicate;
        if (Token(text, "InvalidTicket") && text.Contains("auth", StringComparison.OrdinalIgnoreCase)) return Unauthorized;
        if (GameException(text)) return Exception;

        // The game's own wording is not available as source. Accept a whole phrase, alone or after a known label.
        if (Phrase(text, "client timed out") || Phrase(text, "server timed out")) return TimedOut;
        text = Unlabeled(text);
        if (Phrase(text, "individual message is too big") || Phrase(text, "exceeded maximum allowed MTU")) return TooLarge;
        if (Phrase(text, "authentication failed") || Phrase(text, "authorisation failed") ||
            Phrase(text, "authorization failed")) return Unauthorized;
        if (Phrase(text, "host left game") || Phrase(text, "host left the game") ||
            Phrase(text, "host has left the game")) return HostLost;
        if (Phrase(text, "connection timed out") || Phrase(text, "connection timeout")) return TimedOut;
        return null;
    }

    // FishNet can prepend "[date] " and "LocalTick [number] ". Any other prefix stays in place.
    private static string Body(string line)
    {
        string text = line.Trim(' ', '\t', '\r', '\n', '\uFEFF');
        int end = text.StartsWith('[') ? text.IndexOf(']') : -1;
        if (end is > 0 and < 32 && text.Substring(1, end - 1).All(c => c is >= '-' and <= ':' or ' '))
            text = text.Substring(end + 1).TrimStart();
        if (text.StartsWith("LocalTick [", StringComparison.Ordinal))
            text = text.Substring(text.IndexOf(']') + 1).TrimStart();
        return text;
    }

    private static bool Between(string text, string start, string end) =>
        text.Length > start.Length + end.Length && text.StartsWith(start, StringComparison.Ordinal) &&
        text.EndsWith(end, StringComparison.Ordinal) &&
        text.Substring(start.Length, text.Length - start.Length - end.Length).All(c => c is >= '0' and <= '9');

    // The name must end here, so that LimitExceededRetry or InvalidTicketFormat are not taken for it.
    private static bool Token(string text, string name)
    {
        int at = text.IndexOf(name, StringComparison.Ordinal);
        return at >= 0 && (at + name.Length == text.Length || !char.IsLetterOrDigit(text[at + name.Length]));
    }

    private static readonly string[] SendPrefixes = { "Send issue: k_EResult", "Could not send: k_EResult" };
    private static readonly string[] Sides = { "Client ", "Server " };
    private static readonly string[] Exceptions =
        { "NullReferenceException", "IndexOutOfRangeException", "KeyNotFoundException" };
    private static readonly string[] Labels =
    {
        "Error: ", "Warning: ", "Steam: ", "Steam ", "FishNet: ", "Client ", "Server ", "Client: ", "Server: ",
        "FishNetSteamAuthenticator: ", "LoadManager: ", "Lobby: ", "NetworkManager: "
    };

    // Accept "Type", "Type: message" and wrapped exceptions. A sentence that mentions one is not a report.
    private static bool GameException(string text)
    {
        foreach (string name in Exceptions)
        {
            int at = text.IndexOf(name, StringComparison.Ordinal);
            if (at < 0) continue;
            int end = at + name.Length, start = at;
            if (end < text.Length && text[end] != ':') continue;
            while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '.')) start--;
            if (start < at && text[at - 1] != '.') continue;
            string before = text.Substring(0, start);
            if (before.Length == 0 || before.EndsWith("Exception: ", StringComparison.Ordinal) ||
                before.EndsWith("---> ", StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static string Unlabeled(string text)
    {
        for (int i = 0; i < 3; i++)
        {
            string? label = Labels.FirstOrDefault(l => text.StartsWith(l, StringComparison.OrdinalIgnoreCase));
            if (label == null) break;
            text = text.Substring(label.Length);
        }
        return text;
    }

    private static bool Phrase(string text, string phrase)
    {
        if (!text.StartsWith(phrase, StringComparison.OrdinalIgnoreCase)) return false;
        string rest = text.Substring(phrase.Length);
        return rest.Length == 0 || ".,:;!(-".Contains(rest[0]) || rest.StartsWith(" - ", StringComparison.Ordinal) ||
            rest.StartsWith(" (", StringComparison.Ordinal) ||
            rest.StartsWith(" for client", StringComparison.OrdinalIgnoreCase) ||
            rest.StartsWith(" for user", StringComparison.OrdinalIgnoreCase) ||
            rest.StartsWith(" for connection", StringComparison.OrdinalIgnoreCase);
    }

    // Only label known frames immediately following an exception. Never copy a stack trace.
    private static string? Frame(string line)
    {
        string frame = line.TrimStart();
        if (frame.StartsWith("at ", StringComparison.Ordinal)) frame = frame.Substring(3);
        if (frame.StartsWith("Il2Cpp", StringComparison.Ordinal)) frame = frame.Substring(6).TrimStart('.');
        bool Is(string type) => frame.StartsWith(type, StringComparison.Ordinal) &&
            frame.Length > type.Length && ".:+/<".Contains(frame[type.Length]);
        if (Is("ScheduleOne.AvatarFramework.Eye")) return "Avatar eye animation";
        if (Is("ScheduleOne.ObjectScripts.DryingRack")) return "Drying rack";
        if (Is("ScheduleOne.ObjectScripts.MixingStation")) return "Mixing station";
        if (Is("ScheduleOne.Networking.ReplicationQueue")) return "Replication queue";
        if (Is("ScheduleOne.Networking.FishNetSteamAuthenticator")) return "Steam authentication";
        if (Is("ScheduleOne.Product.ProductManager")) return "Product manager";
        if (Is("ScheduleOne.Persistence.LoadManager")) return "World loading";
        if (Is("ScheduleOne.Storage.StorageEntity")) return "Storage";
        if (Is("FishySteamworks")) return "Steam transport";
        return null;
    }

    private void Poll(int wait)
    {
        if (unity == null || !Monitor.TryEnter(tail, wait)) return;
        try
        {
            if (closed || capped) return;
            string? state;
            bool failed = false;
            try { state = ReadSignals(); }
            catch
            {
                failed = true;
                state = "Player.log could not be read.";
            }
            lock (gate)
            {
                blind = state;
                if (failed && !readWarning)
                {
                    readWarning = true;
                    Write("LOG", "Cannot read Player.log. Retrying. Direct mod events will still be recorded.");
                }
                else if (!failed && readWarning && !readRecovered)
                {
                    readRecovered = true;
                    Write("LOG", "Player.log is readable again.");
                }
            }
        }
        finally { Monitor.Exit(tail); }
    }

    private FileStream OpenPlayerLog() =>
        new(unity!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);

    // Returns the reason why evidence is incomplete, or null after reaching the end of the file.
    private string? ReadSignals()
    {
        if (!File.Exists(unity)) return "Player.log was not found.";
        using var input = OpenPlayerLog();
        long length = input.Length;
        if (position < 0) Seek(input, length);
        if (length == position) return null;
        if (length < position || !SameFile(input)) Seek(input, 0);
        if (length - position > MaxBehind)
        {
            Seek(input, length - ReadBudget);
            lock (gate)
            {
                foreach (var attempt in attempts.Values) attempt.Gap = true;
                if (!skipWarning) Write("LOG", "Player.log grew too fast to read completely. Older lines were skipped.");
                skipWarning = true;
            }
        }
        for (int left = ReadBudget; left > 0;)
        {
            input.Position = position;
            int count = input.Read(chunk, 0, chunk.Length);
            if (count == 0) return null;
            position += count;
            left -= count;
            markLength = Math.Min(mark.Length, count);
            Array.Copy(chunk, count - markLength, mark, 0, markLength);
            Split(chunk.AsSpan(0, count));
        }
        return position < length ? "Part of Player.log was not read yet." : null;
    }

    private void Seek(FileStream input, long offset)
    {
        heldLength = traceLines = 0;
        markLength = 0;
        var before = new byte[Math.Min(mark.Length, offset)];
        if (!Fill(input, offset - before.Length, before)) throw new EndOfStreamException();
        before.CopyTo(mark, 0);
        markLength = before.Length;
        position = offset;
        // The rest of a line that began earlier is not a line of its own.
        skipLine = markLength > 0 && mark[markLength - 1] != (byte)'\n';
    }

    // A replaced file can already be longer than the old one. Compare the bytes before the last position.
    private bool SameFile(FileStream input)
    {
        var before = new byte[markLength];
        return Fill(input, position - markLength, before) && before.AsSpan().SequenceEqual(mark.AsSpan(0, markLength));
    }

    private static bool Fill(FileStream input, long offset, byte[] target)
    {
        input.Position = offset;
        for (int done = 0; done < target.Length;)
        {
            int count = input.Read(target, done, target.Length - done);
            if (count == 0) return false;
            done += count;
        }
        return true;
    }

    // Split bytes, not text, because a read can end inside a UTF-8 character. Only the beginning
    // of a long line is kept, so that its end cannot be taken for a line of its own.
    private void Split(ReadOnlySpan<byte> bytes)
    {
        while (bytes.Length > 0)
        {
            int end = bytes.IndexOf((byte)'\n');
            var part = end < 0 ? bytes : bytes.Slice(0, end);
            if (!skipLine)
            {
                int taken = Math.Min(part.Length, held.Length - heldLength);
                part.Slice(0, taken).CopyTo(held.AsSpan(heldLength));
                heldLength += taken;
            }
            if (end < 0) return;
            int size = heldLength;
            heldLength = 0;
            if (!skipLine) ReadLine(Encoding.UTF8.GetString(held, 0, size));
            skipLine = false;
            bytes = bytes.Slice(end + 1);
        }
    }

    private void ReadLine(string line)
    {
        var match = Classify(line);
        if (HoldsRefusals && match?.Code == QueueFull.Item1) match = QueueBusy;
        string? area = null;
        if (traceLines > 0)
        {
            area = match == null ? Frame(line) : null;
            traceLines = match != null || area != null || string.IsNullOrWhiteSpace(line) ? 0 : traceLines - 1;
        }
        if (match == null && area == null) return;
        lock (gate)
        {
            if (area != null) Write("CONTEXT", $"Exception stack includes {area}. This alone does not identify a cause.");
            if (match is not { } found) return;
            Track(found.Code);
            double now = clock();
            bool repeated = signals.TryGetValue(found.Code, out var previous);
            if (repeated && now - previous.At < 10)
            {
                signals[found.Code] = (previous.At, previous.Repeats + 1);
                return;
            }
            signals[found.Code] = (now, 0);
            string text = found.Message;
            if (found.Code == "EXCEPTION")
            {
                traceLines = 5;
                text = (active.Count > 0 ? "A loading stage was active. " : "No join stage was being tracked. ") + text;
            }
            if (previous.Repeats > 0) text += $" Repeated {previous.Repeats} more times after the previous entry.";
            Write(found.Code, text);
        }
    }

    internal void Tick()
    {
        try
        {
            Poll(0);
            lock (gate)
            {
                if (closed) return;
                double now = clock();
                foreach (var pair in active.ToArray())
                {
                    var stage = pair.Value;
                    if (stage.Notified || now - stage.Since < 20) continue;
                    active[pair.Key] = stage with { Notified = true };
                    attempts.TryGetValue(pair.Key, out var attempt);
                    string total = attempt == null ? "" : $" ({Seconds(now - attempt.Since)} since start)";
                    Write("WAIT", $"{attempt?.Label ?? SafePeer(pair.Key)} • {stage.Name} unchanged for at least 20s{total}. Cause unconfirmed. {Hint(stage.Name)}");
                }
            }
        }
        catch { /* An exception in a timer callback would end the game process. */ }
    }

    public void Dispose()
    {
        lock (tail)
        {
            if (closed) return;
            timer?.Dispose();
            EndAll("Game exited while this stage was pending.");
            lock (gate)
            {
                Write("END", "Mod stopped.");
                closed = true;
            }
            try { owner.Dispose(); } catch { }
        }
    }
}
