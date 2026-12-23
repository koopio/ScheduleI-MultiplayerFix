using System.Globalization;
using System.Net.Sockets;
using System.Text;
using MultiplayerFix;

// Synthetic data only. Every check works in its own temporary folder.
internal static class LogChecks
{
    private static readonly double[] Time = { 0 };

    internal static void Run(Action<bool, string> check)
    {
        Classification(check);
        Tailing(check);
        Attempts(check);
        Files(check);
        Privacy(check);
        Concurrency(check);
        HeldRefusals(check);
    }

    private sealed class Session : IDisposable
    {
        internal readonly string Folder = Path.Combine(Path.GetTempPath(), "ScheduleI-log-" + Guid.NewGuid().ToString("N"));
        internal readonly string Player;
        private JoinLog? log;

        internal Session(string? existing = "", bool monitored = true)
        {
            Time[0] = 0;
            Directory.CreateDirectory(Folder);
            Player = Path.Combine(Folder, "Player.log");
            if (existing != null) File.WriteAllText(Player, existing);
            if (monitored) Open();
        }

        internal JoinLog Log => log!;
        internal void Open(string? player = "") => log = new JoinLog(Folder, () => Time[0], player == "" ? Player : player, false);
        internal string Text => File.ReadAllText(Path.Combine(Folder, JoinLog.Name));
        internal string Summary => File.ReadAllLines(Path.Combine(Folder, JoinLog.Name)).Last(l => l.Contains("[SUMMARY]"));
        internal int Count(string code) => File.ReadAllLines(Path.Combine(Folder, JoinLog.Name)).Count(l => l.Contains($"[{code}]"));
        internal void Game(string text) => File.AppendAllText(Player, text);
        internal void Game(byte[] bytes)
        {
            using var output = new FileStream(Player, FileMode.Append);
            output.Write(bytes);
        }

        public void Dispose()
        {
            log?.Dispose();
            Directory.Delete(Folder, true);
        }
    }

    private static void Classification(Action<bool, string> check)
    {
        // Copied from the FishySteamworks and FishNet sources, with synthetic numbers.
        var known = new (string Line, string Code)[]
        {
            ("Send issue: k_EResultLimitExceeded", "SEND_QUEUE"),
            ("Could not send: k_EResultLimitExceeded", "SEND_QUEUE"),
            ("[2026.01.02 03:04:05] LocalTick [123456] Send issue: k_EResultLimitExceeded\r", "SEND_QUEUE"),
            ("Send issue: k_EResultInvalidParam", "SEND_REJECTED"),
            ("Could not send: k_EResultInvalidState", "SEND_REJECTED"),
            ("Could not send: k_EResultRateLimitExceeded", "SEND_REJECTED"),
            ("Send issue: k_EResultNoConnection", "CONNECTION_LOST"),
            ("Connection to 3 was lost.", "CONNECTION_LOST"),
            ("Connection to server was lost.", "CONNECTION_LOST"),
            ("Connection was closed by peer, ", "CONNECTION_CLOSED"),
            ("Connection was closed by peer, Timed out attempting to connect", "CONNECTION_CLOSED"),
            ("Incoming connection 10000000000000001 was rejected because would exceed the maximum connection count.", "CONNECTION_REJECTED"),
            ("Connection 10000000000000001 could not be accepted: k_EResultInvalidState", "CONNECTION_REJECTED"),
            ("Segment is length of 700000 while the maximum is 523000. Packet was not split properly and will not be sent.", "MESSAGE_SIZE"),
            ("A packet of length 900000 cannot be sent because it exceeds the maximum packet size allowed by a client of 1200.", "MESSAGE_SIZE"),
            ("A split packet of [900000] exceeds the maximum allowed bytes of [1200].", "MESSAGE_SIZE"),
            ("ConnectionId 2 sent a split packet of 900 messages, which exceeds the maximum client packet size. Connection will be kicked immediately.", "MESSAGE_SIZE"),
            ("ConnectionId 2 sent a message of 9000 bytes while the maximum allowed amount is 1200. Connection will be kicked immediately.", "MESSAGE_SIZE"),
            ("Client received an unhandled PacketId of 9321 on channel Reliable. Remaining data has been purged.", "BAD_PACKET"),
            ("Server received an unhandled PacketId of 9321 on channel Reliable from connectionId 2. Connection will be kicked immediately.", "BAD_PACKET"),
            ("Client encountered an error while parsing data for packetId ObjectSpawn. Message: NullReferenceException.", "BAD_PACKET"),
            ("Server encountered an error while parsing data for packetId Split from connectionId 2. Connection will be kicked immediately. Message: x.", "BAD_PACKET"),
            ("Something went wrong when writing a split message from the server.", "BAD_PACKET"),
            ("Something went wrong when trying to get the [splitReader] for a server message.", "BAD_PACKET"),
            ("RPCLink of Id 77 could not be found. Remaining data will be purged.", "BAD_PACKET"),
            ("NetworkBehaviour could not be found for packetId ObserversRpc. Remaining data will be purged.", "BAD_PACKET"),
            ("Id [2] has timed out. You can modify this feature on the ServerManager component.", "TIMEOUT"),
            ("Client connection timed out.", "TIMEOUT"),
            ("ConnectionId 2 sent packetId ServerRpc without being authenticated. Connection will be kicked immediately.", "AUTH_FAILED"),
            ("BeginAuthSession returned k_EBeginAuthSessionResultInvalidTicket", "AUTH_FAILED"),
            ("Error: Authentication failed for client 2", "AUTH_FAILED"),
            ("BeginAuthSession returned k_EBeginAuthSessionResultDuplicateRequest", "DUPLICATE_AUTH"),
            ("Host has left the game!", "HOST_LOST"),
            ("NullReferenceException: Object reference not set to an instance of an object.", "EXCEPTION"),
            ("Il2CppException: System.IndexOutOfRangeException: Index was outside the bounds.", "EXCEPTION"),
            ("TargetInvocationException: text ---> System.NullReferenceException: text", "EXCEPTION")
        };
        foreach (var (line, code) in known)
            if (JoinLog.Classify(line)?.Code != code) throw new Exception($"FAIL: expected {code} for: {line}");
        check(true, $"{known.Length} transport, FishNet and game messages classified by their exact text");

        var unrelated = new[]
        {
            "", " ", "\r", "[", "[]", "LocalTick [", "Steam Workshop k_EResultLimitExceeded",
            "SteamUGC: could not send vote, k_EResultLimitExceeded", "RateLimitExceeded",
            "HTTP error RateLimitExceeded for FishySteamworks mirror", "RateLimitExceededException: slow down",
            "Send issue: ", "Send issue: lost parcel", "Could not send: k_EResult", "Could not send: k_EResultLimitExceeded lol",
            "Friend: Send issue: k_EResultLimitExceeded", "Friend: Connection to server was lost.",
            "Connection to the dealer was lost.", "Connection to 3 was lost. Again", "Connection to  was lost.",
            "Connection state changed: k_ESteamNetworkingConnectionState_FindingRoute - ", "Accepting connection 10000000000000001",
            "Client with ConnectionID 2 disconnected.", "Friend: connection timed out", "my connection timed out again lol",
            "connection timed out again lol", "Friend: Host left the game", "the host left game night early",
            "Friend: authentication failed haha", "authentication failed me again", "I got a NullReferenceException yesterday",
            "Friend: NullReferenceException", "MyNullReferenceException: x", "NullReferenceExceptionHandler ready",
            "FileNotFoundException: k_EResultLimitExceeded", "InvalidOperationException: x", "unhandled PacketId",
            "Friend: my individual message is too big", "An author wrote DuplicateRequestHandler", "k_EResultDuplicateRequest",
            "Připojení k serveru vypršelo", "连接超时", "Verbindung zum Host verloren", "ＣＯＮＮＥＣＴＩＯＮ ＴＩＭＥＤ ＯＵＴ"
        };
        foreach (string line in unrelated)
            if (JoinLog.Classify(line) is { } wrong) throw new Exception($"FAIL: {wrong.Code} for: {line}");
        check(true, $"{unrelated.Length} unrelated, localized and chat-like lines ignored");

        check(known.Select(k => JoinLog.Classify(k.Line)!.Value).Where(m => m.Code != "EXCEPTION").All(m =>
                m.Message.IndexOf("Observed: ") == 0 && m.Message.Contains(" Likely cause: ") && m.Message.Contains(" Next step: ")),
            "Each signal separates the observation, the likely cause and a suggestion");
    }

    private static void Tailing(Action<bool, string> check)
    {
        using (var s = new Session("Could not send: k_EResultLimitExceeded\nFriend: "))
        {
            s.Game("Connection to 1 was lost.\nConnection to server was lost.");
            s.Log.Tick();
            check(s.Count("SEND_QUEUE") == 0 && s.Count("CONNECTION_LOST") == 0, "Older, partly older and unfinished lines not reported");
            s.Game("\n");
            s.Log.Tick();
            check(s.Count("CONNECTION_LOST") == 1, "Line reported once it is complete");
        }

        using (var s = new Session())
        {
            // The multibyte text shares a read with each half of the message.
            foreach (byte b in Encoding.UTF8.GetBytes("Žluťoučký kůň 连接 😀\r\nCould not send: k_EResultLimitExceeded\r\n😀\r\n"))
            {
                s.Game(new[] { b });
                s.Log.Tick();
            }
            check(s.Count("SEND_QUEUE") == 1, "UTF-8 text split at every byte");
            s.Game(new byte[] { 0xFF, 0xFE, 0x00, 0xC3, 0x0A, 0xF0, 0x9F, 0x0A, 0x0A });
            s.Game("Connection to 4 was lost.\n");
            s.Log.Tick();
            check(s.Count("CONNECTION_LOST") == 1, "Invalid bytes do not affect the next line");
        }

        using (var s = new Session())
        {
            foreach (int size in new[] { 4095, 4096, 4097, 65535, 65536, 70000, 200000 })
            {
                s.Game(new string('x', size));
                s.Log.Tick();
                s.Game("Connection to server was lost.\n");
                s.Log.Tick();
                s.Game(new string('x', size) + "connection timed out\n");
                s.Log.Tick();
            }
            check(s.Count("CONNECTION_LOST") == 0 && s.Count("TIMEOUT") == 0, "End of a very long line is not a line of its own");
            s.Game("Connection was closed by peer, " + new string('x', 150000));
            s.Log.Tick();
            s.Game("\nConnection to server was lost.\n");
            s.Log.Tick();
            check(s.Count("CONNECTION_CLOSED") == 1 && s.Count("CONNECTION_LOST") == 1, "Long line judged once by its beginning");
        }

        string filler = string.Concat(Enumerable.Repeat(new string('y', 99) + "\n", 10000));
        using (var s = new Session())
        {
            s.Log.Stage("Local", "Joining");
            for (int i = 0; i < 3; i++) s.Game(filler);
            s.Game("Could not send: k_EResultLimitExceeded\n");
            int ticks = 0;
            while (s.Count("SEND_QUEUE") == 0 && ticks < 10) { s.Log.Tick(); ticks++; }
            check(ticks <= 3 && s.Count("LOG") == 0, "3 MB of new text read within three ticks");
            s.Log.End("Local", "Returned.");
            check(s.Summary.Contains("First problem: SEND_QUEUE") && !s.Summary.Contains("skipped"), "Backlog does not hide a problem");
            s.Log.Stage("Local", "Joining");
            for (int i = 0; i < 12; i++) s.Game(filler);
            s.Game("Connection to server was lost.\n");
            s.Log.Tick();
            s.Log.Tick();
            check(s.Count("CONNECTION_LOST") == 1 && s.Count("LOG") == 1, "Excessive backlog skipped with a note");
            s.Log.End("Local", "Returned.");
            check(s.Summary.Contains("Part of Player.log was skipped. An earlier problem may be missing."), "Skipped text named in the summary");
        }

        using (var s = new Session("first line of an old log\n"))
        {
            File.WriteAllText(s.Player, "Connection to 1 was lost.\n");
            s.Log.Tick();
            check(s.Count("CONNECTION_LOST") == 1, "Truncated file read from its start");
            File.Delete(s.Player);
            s.Log.Tick();
            check(s.Count("LOG") == 0, "Missing file tolerated");
            File.WriteAllText(s.Player, "Host left the game\n" + new string('z', 500) + "\n");
            s.Log.Tick();
            check(s.Count("HOST_LOST") == 1, "Replaced file read from its start although it is longer");
            s.Log.Tick();
            string before = s.Text;
            for (int i = 0; i < 200; i++) s.Log.Tick();
            check(s.Text == before, "Idle ticks write nothing");
        }

        using (var s = new Session(null))
        {
            s.Game("Could not send: k_EResultLimitExceeded\n");
            s.Log.Tick();
            check(s.Count("SEND_QUEUE") == 1, "File created after startup");
        }

        using (var s = new Session(null, false))
        {
            // An existing file that cannot be opened. A Unix socket works for every account, including root.
            FileStream? locked = null;
            Socket? socket = null;
            if (OperatingSystem.IsWindows())
            {
                File.WriteAllText(s.Player, "Host left the game\n");
                locked = new FileStream(s.Player, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }
            else
            {
                socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                socket.Bind(new UnixDomainSocketEndPoint(s.Player));
            }
            s.Open();
            s.Log.Stage("Local", "Joining");
            for (int i = 0; i < 20; i++) s.Log.Tick();
            check(s.Count("LOG") == 1, "Unreadable file reported once");
            s.Log.End("Local", "Returned.");
            check(s.Summary.Contains("Missing evidence: Player.log could not be read."), "Unreadable file named as missing evidence");
            locked?.Dispose();
            socket?.Dispose();
            File.Delete(s.Player);
            File.WriteAllText(s.Player, "Host left the game\n");
            s.Log.Tick();
            check(s.Count("HOST_LOST") == 0 && s.Text.Contains("readable again"), "Text from before a late first read is not reported as new");
            s.Game("Connection to server was lost.\n");
            s.Log.Tick();
            check(s.Count("CONNECTION_LOST") == 1, "Reading resumes after an error");
        }

        using (var s = new Session())
        {
            for (int i = 0; i < 100; i++) s.Game("Send issue: k_EResultLimitExceeded\nCould not send: k_EResultLimitExceeded\n");
            s.Log.Tick();
            Time[0] = 9.9;
            s.Game("Could not send: k_EResultLimitExceeded\n");
            s.Log.Tick();
            check(s.Count("SEND_QUEUE") == 1, "Repeated signal limited to one entry in ten seconds");
            Time[0] = 10;
            s.Game("Could not send: k_EResultLimitExceeded\n");
            s.Log.Tick();
            check(s.Count("SEND_QUEUE") == 2 && s.Text.Contains("Repeated 200 more times"), "Suppressed repeats counted");
        }
    }

    private static void Attempts(Action<bool, string> check)
    {
        using (var s = new Session())
        {
            s.Log.Stage("Local", "Joining");
            Time[0] = 5;
            s.Log.End("Local", "New join attempt.", JoinLog.Outcome.NotCompleted);
            check(s.Summary.Contains("Local attempt 1: not completed after 5.0 s. Last confirmed step: Joining. No known problem was recorded on this PC.") &&
                s.Summary.Contains("Missing evidence: the host's log"), "Without evidence the summary names what is missing");

            Time[0] = 100;
            s.Log.Stage("Local", "Joining");
            Time[0] = 110;
            s.Log.Stage("Local", "NPCInventory");
            Time[0] = 141.2;
            s.Game("Could not send: k_EResultLimitExceeded\n");
            s.Log.Tick();
            Time[0] = 150;
            s.Game("Connection to server was lost.\n");
            s.Log.Tick();
            Time[0] = 193.4;
            s.Game("Host left the game\n");
            s.Log.EndAll("Returned to menu. This may be a voluntary exit.");
            check(s.Summary.Contains("[SUMMARY]  Local attempt 2: not completed after 93.4 s. Last confirmed step: NPCInventory. " +
                "First problem: SEND_QUEUE at 41.2 s. Followed by: CONNECTION_LOST, HOST_LOST. Next step: Check SendBufferSize"),
                "First problem kept apart from later ones, including the last unread line");
            check(s.Text.Contains("Local attempt 2 • NPCInventory • 10.0 s since start") &&
                s.Text.Contains("Local attempt 2 • Joining • 0.0 s since start • Role: joining player"), "Attempt number, role and elapsed time logged");
            check(s.Count("SUMMARY") == 2, "One summary for each attempt");
            s.Log.End("Local", "Again.");
            s.Log.EndAll("Again.");
            check(s.Count("SUMMARY") == 2, "Ended attempt not summarized twice");
        }

        using (var s = new Session())
        {
            s.Log.Stage("Local", "Joining");
            Time[0] = 3;
            s.Game("Could not send: k_EResultLimitExceeded\n");
            s.Log.Note("CONNECTION_END", "Client Steam end reason 5003.");
            s.Log.End("Local", "Returned.", JoinLog.Outcome.NotCompleted);
            check(s.Summary.Contains("First problem: SEND_QUEUE at 3.0 s. Followed by: CONNECTION_END."),
                "Earlier Player.log line precedes a direct event");
            s.Log.Stage("Local", "Joining");
            s.Game("Could not send: k_EResultLimitExceeded\n");
            s.Log.Tick();
            s.Log.End("Local", "Returned.");
            check(s.Count("SEND_QUEUE") == 2 && s.Summary.Contains("Completion was not confirmed. Last confirmed step: Joining. First problem: SEND_QUEUE"),
                "Quick retry records its own first problem");
        }

        using (var s = new Session())
        {
            s.Log.Stage("Local", "Joining");
            s.Log.Stage("Local", "NPCInventory");
            Time[0] = 300;
            s.Log.Tick();
            s.Game("NullReferenceException: x\n  at ScheduleOne.AvatarFramework.Eye:Blink()\n  at FishySteamworks.Client.ClientSocket:Send()\n");
            s.Log.Tick();
            s.Log.End("Local", "Returned.", JoinLog.Outcome.NotCompleted);
            check(s.Count("WAIT") == 1 && s.Count("CONTEXT") == 1 && !s.Summary.Contains("First problem") && s.Summary.Contains("may be unrelated"),
                "Slow stage and game exception are not presented as the problem");
        }

        using (var s = new Session())
        {
            s.Log.Stage("Local", "Joining");
            Time[0] = 40;
            s.Log.End("Local", "Received replication completion.", JoinLog.Outcome.Received);
            check(s.Count("SUMMARY") == 0 && s.Count("END") == 1, "Replication completion alone does not finish an attempt");
            s.Log.Stage("Local", "WaitingForWorld");
            Time[0] = 44;
            s.Log.End("Local", "World loaded.", JoinLog.Outcome.Completed);
            check(s.Summary.Contains("Local attempt 1: the game reported the world as loaded after 44.0 s. Last confirmed step: WaitingForWorld. No known problem"),
                "Completed attempt");
            Time[0] = 50;
            s.Log.Stage("Local", "Joining");
            Time[0] = 90;
            s.Log.End("Local", "Received replication completion.", JoinLog.Outcome.Received);
            Time[0] = 95;
            s.Log.EndAll("Returned to menu.");
            check(s.Summary.Contains("not completed after 45.0 s. Replication completion arrived at 40.0 s, but a loaded world was not reported."),
                "World that never reported loading");
        }

        using (var s = new Session())
        {
            s.Log.Stage("Local", "LoadingScene");
            s.Game("Connection to 2 was lost.\n");
            s.Log.Tick();
            s.Log.End("Local", "World loaded.", JoinLog.Outcome.Completed);
            check(s.Count("SUMMARY") == 0 && s.Text.Contains("Local • LoadingScene") && s.Count("CONNECTION_LOST") == 1,
                "Loading your own world is not a join attempt");
            s.Log.Stage("Host / peer 1", "Starting");
            Time[0] = 2;
            s.Log.Stage("Host / peer 2", "Starting");
            s.Log.Note("AUTH_FAILED", "Host rejected authentication.");
            Time[0] = 12;
            s.Log.Stage("Host / peer 1", "MixingStation");
            s.Game("Send issue: k_EResultLimitExceeded\nCould not send: k_EResultLimitExceeded\n");
            s.Log.End("Host / peer 1", "Host sending completion.", JoinLog.Outcome.Sent);
            check(s.Summary.Contains("Host / peer 1: the host sent completion after 12.0 s. Receipt by the client is unknown here. Last confirmed step: MixingStation. " +
                "First problem: SEND_QUEUE at 12.0 s (2 matching events). It is not known which peer this affected."), "Host summary does not claim client receipt or guess a peer");
            Time[0] = 13;
            s.Log.End("Host / peer 2", "Disconnected.", JoinLog.Outcome.NotCompleted);
            check(s.Summary.Contains("Host / peer 2: not completed after 11.0 s.") && s.Summary.Contains("SEND_QUEUE at 10.0 s") &&
                !s.Summary.Contains("AUTH_FAILED"), "Peers keep their own clock. Another player's rejection is not theirs");
        }

        using (var s = new Session(null))
        {
            s.Log.Stage("Local", "Joining");
            s.Log.Tick();
            s.Log.End("Local", "Returned.");
            check(s.Summary.Contains("Missing evidence: Player.log was not found."), "Missing Player.log named as missing evidence");
        }

        using (var s = new Session("", false))
        {
            s.Open(null);
            s.Log.Stage("Local", "Joining");
            s.Log.Stage("Host / peer 1", "Product");
            Time[0] = 7;
            s.Log.Dispose();
            check(s.Count("SUMMARY") == 2 && s.Text.Contains("Player.log was not monitored.") &&
                s.Text.TrimEnd().EndsWith("Mod stopped."), "Exit summarizes every open attempt");
        }
    }

    private static void Files(Action<bool, string> check)
    {
        static bool Fails(Action action)
        {
            try { action(); return false; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
        }

        using (var s = new Session())
        {
            check(s.Text.Contains($"Multiplayer Fix {JoinLog.Version} |"), "Start entry uses the version constant");
            s.Log.Note("TEST", "first process");
            check(Fails(() => new JoinLog(s.Folder, () => 0, null, false)) && s.Text.Contains("first process") &&
                !File.Exists(Path.Combine(s.Folder, "Previous-1.log")), "Second process cannot rotate or replace the active log");
            s.Log.Note("TEST", "still writing");
            check(s.Text.Contains("still writing"), "First process continues after a refused second start");
        }

        using (var s = new Session("", false))
        {
            // Stands in for a read-only folder, which administrators and root can still write to.
            string blocker = Path.Combine(s.Folder, "session.lock");
            string latest = Path.Combine(s.Folder, JoinLog.Name);
            Directory.CreateDirectory(blocker);
            File.WriteAllText(latest, "earlier session");
            check(Fails(() => new JoinLog(s.Folder, () => 0, null, false)) && File.ReadAllText(latest) == "earlier session",
                "Unwritable folder leaves existing logs alone");
            Directory.Delete(blocker);
            File.Delete(latest);
            Directory.CreateDirectory(latest);
            check(Fails(() => new JoinLog(s.Folder, () => 0, null, false)), "Unusable log file reported to the caller");
            Directory.Delete(latest);
            s.Open();
            check(s.Text.Contains("[START]"), "Failed start does not keep the session lock");
        }

        using (var s = new Session("", false))
        {
            Directory.CreateDirectory(Path.Combine(s.Folder, "Previous-1.log", "blocked"));
            File.WriteAllText(Path.Combine(s.Folder, JoinLog.Name), "earlier session");
            s.Open();
            check(!s.Text.Contains("earlier session") && s.Text.Contains("previous session log could not be kept"),
                "Failed rotation cannot present an old log as current");
        }

        using (var s = new Session())
        {
            string latest = Path.Combine(s.Folder, JoinLog.Name);
            File.Delete(latest);
            Directory.CreateDirectory(latest);
            s.Log.Stage("Local", "Joining");
            s.Log.Note("TEST", "not written");
            s.Log.Tick();
            Directory.Delete(latest);
            s.Log.End("Local", "Returned.");
            check(s.Text.Contains("2 earlier entries could not be written.") && s.Count("SUMMARY") == 1, "Failed writes counted, logging resumes");
            if (OperatingSystem.IsLinux())
            {
                File.Delete(latest);
                File.CreateSymbolicLink(latest, "/dev/full");
                s.Log.Note("TEST", "disk full");
                s.Log.Tick();
                File.Delete(latest);
                s.Log.Note("TEST", "space available");
                check(s.Text.Contains("space available") && s.Text.Contains("1 earlier entries"), "Full disk does not interrupt the game");
            }
        }

        using (var s = new Session())
        {
            string text = new('t', 1000);
            for (int i = 0; i < 2300; i++) s.Log.Note("TEST", text);
            s.Log.Stage("Local", "Joining");
            s.Game("Could not send: k_EResultLimitExceeded\n");
            s.Log.Tick();
            s.Log.EndAll("Returned.");
            long size = new FileInfo(Path.Combine(s.Folder, JoinLog.Name)).Length;
            check(size is > 2 * 1024 * 1024 and < 2 * 1024 * 1024 + 2048 && s.Text.TrimEnd().EndsWith("Further events omitted."), "Log size bounded");
        }

        var culture = CultureInfo.CurrentCulture;
        try
        {
            foreach (string name in new[] { "cs-CZ", "th-TH", "ar-SA", "tr-TR" })
            {
                CultureInfo.CurrentCulture = new CultureInfo(name);
                using var s = new Session();
                s.Log.Stage("Local", "Joining");
                Time[0] = 1.5;
                s.Game("CONNECTION TIMED OUT\n");
                s.Log.End("Local", "Returned.");
                if (!s.Summary.Contains("after 1.5 s") || !s.Summary.Contains("TIMEOUT") ||
                    !s.Text.TrimStart('\uFEFF').StartsWith(DateTime.UtcNow.Year.ToString(CultureInfo.InvariantCulture).Substring(0, 3)))
                    throw new Exception("FAIL: culture " + name);
            }
        }
        finally { CultureInfo.CurrentCulture = culture; }
        check(true, "Dates, numbers and matching do not depend on the system language");
    }

    private static void Privacy(Action<bool, string> check)
    {
        // The path and the ID are invented, and assembled here so that scans of the source stay clean.
        string[] secrets =
        {
            string.Join('\\', "C:", "Users", "SyntheticUser", "AppData", "LocalLow", "secret.txt"), "SyntheticUser",
            "7656119" + "0000000001", "192.0.2.77", "2001:db8::7", "SyntheticFriend", "tok_SYNTHETIC0123456789abcdef", "synthetic@example.invalid", "private chat text"
        };
        string[] lines =
        {
            "{0}", "{0} Steam auth DuplicateRequest", "Connection was closed by peer, {0}", "Could not send: k_EResultLimitExceeded",
            "Connection {0} could not be accepted: k_EResultFail", "Incoming connection {0} was rejected because would exceed the maximum connection count.",
            "Client encountered an error while parsing data for packetId {0}. Message: {0}.", "Error: Authentication failed: {0}",
            "Host left the game: {0}", "connection timed out ({0})", "individual message is too big: {0}",
            "{0} has timed out. You can modify this feature on the ServerManager component.",
            "NullReferenceException: {0}\n  at ScheduleOne.Storage.StorageEntity.{0}() in {0}:line 7\n  at {0}",
            "NullReferenceException: {0}\n{0}\n  at FishySteamworks.{0}"
        };
        using var s = new Session();
        foreach (string secret in secrets)
        {
            foreach (string stage in new[] { secret, "Joining " + secret, "Syncing NPC Inventories " + secret, secret + "\n[FAKE]  x" })
            {
                s.Log.Stage("Local", "Joining");
                s.Log.Stage("Local", stage);
                s.Log.Stage(secret, stage);
                s.Log.Stage("Host / peer " + secret, stage);
                foreach (string line in lines)
                {
                    Time[0] += 11;
                    s.Game(line.Replace("{0}", secret) + "\n");
                    s.Log.Tick();
                }
                Time[0] += 25;
                s.Log.Tick();
                s.Log.End(secret, "Ended.");
                s.Log.EndAll("Ended.");
            }
        }
        s.Log.Dispose();
        s.Open();
        s.Log.Dispose();
        string output = string.Concat(Directory.GetFiles(s.Folder).Where(f => f != s.Player).Select(File.ReadAllText));
        foreach (string code in new[] { "DUPLICATE_AUTH", "CONNECTION_CLOSED", "SEND_QUEUE", "CONNECTION_REJECTED", "BAD_PACKET", "AUTH_FAILED",
            "HOST_LOST", "TIMEOUT", "MESSAGE_SIZE", "EXCEPTION", "CONTEXT", "WAIT", "STAGE", "END", "SUMMARY" })
            if (!output.Contains($"[{code}]")) throw new Exception("FAIL: privacy run did not reach " + code);
        foreach (string secret in secrets.Append("[FAKE]"))
            if (output.Contains(secret, StringComparison.OrdinalIgnoreCase)) throw new Exception("FAIL: private text reached a log file");
        check(output.Contains("Unnumbered peer"), "Paths, account names, IDs, addresses, tokens and chat never reach any log file");
    }

    private static void Concurrency(Action<bool, string> check)
    {
        using var s = new Session();
        var failures = new List<Exception>();
        const int rounds = 60;
        void Work(Action<int> action)
        {
            try { for (int i = 0; i < rounds; i++) action(i); }
            catch (Exception e) { lock (failures) failures.Add(e); }
        }
        var threads = new[]
        {
            new Thread(() => Work(i => { s.Log.Stage("Local", "Joining"); s.Log.Note("TIMEOUT", "Synthetic."); s.Log.End("Local", "Ended."); })),
            new Thread(() => Work(i => { s.Log.Stage($"Host / peer {i}", "Starting"); s.Log.End($"Host / peer {i}", "Ended."); })),
            new Thread(() => Work(i => { s.Game("Could not send: k_EResultLimitExceeded\n"); s.Log.Tick(); })),
            new Thread(() => Work(_ => s.Log.Tick()))
        };
        foreach (var thread in threads) thread.Start();
        bool finished = threads.All(t => t.Join(TimeSpan.FromSeconds(60)));
        check(finished && failures.Count == 0 && s.Count("SUMMARY") == 2 * rounds, "Timer and game threads can log at the same time");
        var late = new Thread(() => Work(i => { s.Log.Stage("Local", "Joining"); s.Log.Tick(); s.Log.EndAll("Ended."); }));
        late.Start();
        s.Log.Dispose();
        s.Log.Dispose();
        s.Log.Note("TEST", "late entry");
        check(late.Join(TimeSpan.FromSeconds(60)) && failures.Count == 0 && s.Text.TrimEnd().EndsWith("Mod stopped."),
            "Nothing is written after the log is closed");
    }

    private static void HeldRefusals(Action<bool, string> check)
    {
        using var held = new Session();
        held.Log.HoldsRefusals = true;
        held.Log.Stage("Local", "Joining");
        held.Game("Send issue: k_EResultLimitExceeded\n");
        held.Log.Tick();
        check(held.Count("SEND_BUSY") == 1 && held.Count("SEND_QUEUE") == 0, "Held messages are not reported as lost");
        held.Log.End("Local", "Synthetic end.", JoinLog.Outcome.Completed);
        check(held.Summary.Contains("No known problem was recorded."), "A busy queue alone is not the first problem");

        using var lost = new Session();
        lost.Log.HoldsRefusals = true;
        lost.Log.Stage("Local", "Joining");
        Time[0] = 7;
        lost.Log.Note("SEND_LOST", "Synthetic loss.");
        lost.Game("Connection to server was lost.\n");
        Time[0] = 9;
        lost.Log.End("Local", "Synthetic end.", JoinLog.Outcome.NotCompleted);
        check(lost.Summary.Contains("First problem: SEND_LOST at 7.0 s") && lost.Summary.Contains("CONNECTION_LOST"),
            "Lost data stays ahead of the disconnect it causes");
    }
}
