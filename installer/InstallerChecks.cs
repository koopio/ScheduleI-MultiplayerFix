using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace ScheduleSetup
{
    // Compiled only into the checks. It supplies the bodies for the hooks declared in GameSetup.cs.
    internal sealed partial class GameSetup
    {
        internal static readonly Dictionary<string, string> Pins = new Dictionary<string, string>();
        internal static readonly HashSet<string> OldMods = new HashSet<string>();
        internal static Action<string> Reached;
        internal static bool GameRunning;
        internal static long FreeSpace;

        static partial void Pin(string name, ref string hash) { string pinned; if (Pins.TryGetValue(name, out pinned)) hash = pinned; }
        static partial void Recognize(string hash, ref bool known) { known |= OldMods.Contains(hash); }
        static partial void Reach(string step) { if (Reached != null) Reached(step); }
        static partial void Detect(ref bool running) { running = GameRunning; }
        static partial void Measure(ref long free) { free = FreeSpace; }
    }

    internal static class InstallerChecks
    {
        const string Mod = @"Mods\ScheduleI.MultiplayerFix.dll", Staged = "ScheduleI.MultiplayerFix.dll.multiplayerfix-new";
        const string Proxy = "winhttp.dll", Sleeping = "winhttp.dll.multiplayerfix-disabled";
        const string Core = @"MelonLoader\net6\MelonLoader.dll", Harmony = @"MelonLoader\net6\0Harmony.dll";
        const string Mark = @"MelonLoader\MultiplayerFix.owner", Runtime = @"MelonLoader\Dependencies\dotnet";
        const string CoreClr = Runtime + @"\shared\Microsoft.NETCore.App\6.0.36\coreclr.dll";
        const string Metadata = @"Schedule I_Data\il2cpp_data\Metadata\global-metadata.dat";
        const string Undone = "All changes were undone.", Untouched = "No files were changed.";
        static readonly HashSet<string> texts = new HashSet<string>();
        static string scratch;
        static int passed, failed, skipped;

        static void Check(bool ok, string description)
        {
            Console.WriteLine((ok ? "OK    " : "FAIL  ") + description);
            if (ok) passed++; else failed++;
        }

        static void Skip(string description) { Console.WriteLine("SKIP  " + description); skipped++; }

        static void Scenario(string name, Action body)
        {
            GameSetup.Reached = null;
            GameSetup.GameRunning = false;
            GameSetup.FreeSpace = long.MaxValue;
            GameSetup.Pins.Clear();
            GameSetup.Pins["metadata"] = Sha(Encoding.UTF8.GetBytes("synthetic metadata"));
            Console.WriteLine("--    " + name);
            try { body(); }
            catch (Exception ex) { Check(false, name + " stopped by " + ex.GetType().Name + ": " + ex.Message.Replace(scratch, "<scratch>")); }
        }

        static string Sha(Stream stream)
        {
            using (var alg = new SHA256Cng()) return BitConverter.ToString(alg.ComputeHash(stream)).Replace("-", "");
        }

        static string Sha(byte[] data) { using (var stream = new MemoryStream(data)) return Sha(stream); }

        static Stream Resource(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }

        // Relative path to size and SHA-256. Folders are listed too, so a leftover empty folder is a difference.
        static SortedDictionary<string, string> Manifest(string folder)
        {
            var result = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var open = new Stack<string>();
            open.Push(folder);
            while (open.Count > 0)
            {
                string dir = open.Pop();
                foreach (var file in Directory.GetFiles(dir))
                    using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        result.Add(file.Substring(folder.Length + 1), stream.Length + " " + Sha(stream));
                foreach (var sub in Directory.GetDirectories(dir))
                {
                    bool link = (File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0;
                    result.Add(sub.Substring(folder.Length + 1), link ? "link" : "folder");
                    if (!link) open.Push(sub);
                }
            }
            return result;
        }

        static bool Equal(SortedDictionary<string, string> expected, SortedDictionary<string, string> actual)
        {
            int shown = 0;
            foreach (var item in expected)
            {
                string value;
                if (actual.TryGetValue(item.Key, out value) && value == item.Value) continue;
                if (shown++ < 5) Console.WriteLine("      " + (value == null ? "missing: " : "different: ") + item.Key);
            }
            foreach (var item in actual)
                if (!expected.ContainsKey(item.Key) && shown++ < 5) Console.WriteLine("      unexpected: " + item.Key);
            return shown == 0;
        }

        static void Add(SortedDictionary<string, string> manifest, string name, string value)
        {
            for (string dir = Path.GetDirectoryName(name); dir != ""; dir = Path.GetDirectoryName(dir)) manifest[dir] = "folder";
            manifest[name] = value;
        }

        // The complete result of an installation, computed from the embedded archives without using GameSetup.
        static SortedDictionary<string, string> Expected(SortedDictionary<string, string> game)
        {
            var result = new SortedDictionary<string, string>(game, StringComparer.OrdinalIgnoreCase);
            foreach (var id in new[] { "loader", "runtime" })
                using (var zip = new ZipArchive(Resource(id), ZipArchiveMode.Read))
                    foreach (var entry in zip.Entries)
                        if (entry.Name != "")
                            using (var data = entry.Open())
                                Add(result, (id == "runtime" ? Runtime + "\\" : "") + entry.FullName.Replace('/', '\\'), entry.Length + " " + Sha(data));
            using (var mod = Resource("fix")) Add(result, Mod, mod.Length + " " + Sha(mod));
            Add(result, Mark, "64 " + Sha(Encoding.ASCII.GetBytes(result[Proxy].Split(' ')[1])));
            return result;
        }

        static string Game(string name)
        {
            string folder = Path.Combine(scratch, name);
            Directory.CreateDirectory(Path.Combine(folder, Path.GetDirectoryName(Metadata)));
            File.WriteAllText(Path.Combine(folder, "Schedule I.exe"), "synthetic game");
            File.WriteAllText(Path.Combine(folder, "GameAssembly.dll"), "synthetic assembly");
            File.WriteAllText(Path.Combine(folder, @"Schedule I_Data\app.info"), "TVGS\nSchedule I");
            File.WriteAllText(Path.Combine(folder, Metadata), "synthetic metadata");
            return folder;
        }

        static void Write(string game, string name, string text)
        {
            string path = Path.Combine(game, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
        }

        static string OldMod(string game, string text)
        {
            GameSetup.OldMods.Add(Sha(Encoding.UTF8.GetBytes(text)));
            Write(game, Mod, text);
            return text;
        }

        static string[] Backups(string game) { return Directory.GetFiles(game, "ScheduleI.MultiplayerFix.*.bak"); }

        // Returns the text shown to the player. An unexpected exception type is reported as such.
        static string Run(string game, bool remove, out bool ok)
        {
            string text;
            ok = false;
            try { text = new GameSetup(game).Run(remove, delegate { }); ok = true; }
            catch (SetupException ex) { text = ex.Message; }
            texts.Add(text);
            return text;
        }

        static string Succeeds(string game, bool remove, string words, string description)
        {
            bool ok;
            string text = Run(game, remove, out ok);
            Check(ok && text.Contains(words), description);
            if (!ok || !text.Contains(words)) Console.WriteLine("      message: " + text);
            return text;
        }

        static void Refuses(string game, bool remove, string words, string ending, string description)
        {
            var before = Manifest(game);
            bool ok;
            string text = Run(game, remove, out ok);
            GameSetup.Reached = null;
            bool same = Equal(before, Manifest(game));
            Check(!ok && same && text.Contains(words) && text.EndsWith(ending), description);
            if (ok || !text.Contains(words) || !text.EndsWith(ending)) Console.WriteLine("      message: " + text);
        }

        static void Interrupt(string game, bool remove, string step, Exception error, string words, string ending = Undone)
        {
            GameSetup.Reached = s => { if (s == step) throw error; };
            Refuses(game, remove, words, ending, "Undo everything after a failure at: " + step);
        }

        static Exception Failure(int code) { return new IOException("synthetic", unchecked((int)0x80070000) | code); }

        static bool Link(string link, string target)
        {
            using (var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true }))
                if (!p.WaitForExit(10000)) return false;
            return Directory.Exists(link) && (File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0;
        }

        static void Selection()
        {
            string empty = Path.Combine(scratch, "Empty");
            Directory.CreateDirectory(empty);
            Refuses(empty, false, "not the Schedule I folder", Untouched, "Reject an empty folder");
            Refuses(empty, true, "not the Schedule I folder", Untouched, "Reject removal from an empty folder");
            string game = Game("Selection");
            Check(GameSetup.FromSelection(game) == game, "Select a folder");
            Check(GameSetup.FromSelection(Path.Combine(game, "Schedule I.exe")) == game, "Select the game EXE");
            Check(GameSetup.FromSelection(" ") == "", "Accept an empty selection");
            string text = "";
            try { GameSetup.FromSelection(Path.Combine(game, "GameAssembly.dll")); }
            catch (SetupException ex) { text = ex.Message; }
            Check(text.StartsWith("Choose Schedule I.exe"), "Reject another file");
            File.WriteAllText(Path.Combine(game, Metadata), "other build");
            Refuses(game, false, "not supported", Untouched, "Reject an unsupported build");
            Succeeds(game, true, "not installed", "Allow removal on an unsupported build");
            File.Delete(Path.Combine(game, Metadata));
            Refuses(game, false, "game files are missing", Untouched, "Report missing game metadata as an incomplete game");
            File.Delete(Path.Combine(game, "GameAssembly.dll"));
            Refuses(game, false, "game files are missing", Untouched, "Report a missing game DLL as an incomplete game");
            Directory.CreateDirectory(Path.Combine(game, @"Schedule I_Data\Managed"));
            Refuses(game, false, "Mono version", Untouched, "Name the Mono version");
            File.WriteAllText(Path.Combine(game, @"Schedule I_Data\app.info"), "Somebody\nElse");
            Refuses(game, false, "not the Schedule I folder", Untouched, "Reject another game");
        }

        static void Messages()
        {
            var cases = new Dictionary<Exception, string>
            {
                { new UnauthorizedAccessException(@"C:\synthetic"), "denied access" }, { new PathTooLongException(@"C:\synthetic"), "too long" },
                { Failure(112), "drive is full" }, { Failure(39), "drive is full" }, { Failure(32), "in use" }, { Failure(33), "in use" },
                { new ArgumentException(@"C:\synthetic"), "cannot be used" }, { new InvalidOperationException(@"C:\synthetic"), "could not read or write" }
            };
            bool ok = true;
            foreach (var item in cases)
            {
                string text = GameSetup.Explain(item.Key);
                texts.Add(text);
                ok &= text.Contains(item.Value) && !text.Contains("synthetic");
            }
            Check(ok, "Tell access denied, long path, full drive, file in use and other errors apart");
            bool known = true;
            foreach (var hash in new[] { "44324AF413A803AB7B085BEE140CC147FF6B70ECA8169863765581FA787946FC",
                "CFF4B34622CBB4EF1B4BD54247F9D57215CBDEB586A5C5AECEBBDA1E91FC8878", "2DA514A8CD9BB25AD0B727A89117BA9A2062406FBB391130C218D01DD7BB729A",
                "B2E87610D7E458C2EE7E88A8D9323F63DE4423A83B56C3F6E88695B5F0735F88", "465FD4BB375FAE1A28D5EF9C2CA7859951906BCAAC989CD59B0B6DCBDFEFCE1E",
                "70F9EA6799AD093C91A1F150253BB79249F2F647AF9F12B64448E88B95E9E524", "6F681C20A2FE337DEC8FD2B9CE36FC07206FF25FB4DC9A3C276DEE6691989EA4" })
                known &= GameSetup.Known(hash);
            Check(known && !GameSetup.Known(Sha(new byte[1])), "Recognize v0.3.0-beta and all older builds, and nothing else");
        }

        static void Steam()
        {
            string primary = Path.Combine(scratch, "Steam"), library = Path.Combine(scratch, "Library 2 – ž");
            string second = Game(@"Library 2 – ž\steamapps\common\Test installation");
            string drive = "";
            for (char c = 'Y'; c > 'C' && drive == ""; c--) if (!Directory.Exists(c + @":\")) drive = c + @":\";
            Directory.CreateDirectory(Path.Combine(primary, "steamapps"));
            Action<string[]> list = paths =>
            {
                var text = new StringBuilder("\"libraryfolders\"\n{\n");
                foreach (var path in paths) text.Append("\"path\"\t\t\"" + path.Replace(@"\", @"\\") + "\"\n");
                File.WriteAllText(Path.Combine(primary, @"steamapps\libraryfolders.vdf"), text + "}");
            };
            list(new[] { drive + "SteamLibrary", drive + "bad|name", "relative", library, library.ToUpperInvariant() + @"\", library.Replace('\\', '/') });
            File.WriteAllText(Path.Combine(library, @"steamapps\appmanifest_3164500.acf"), "\"installdir\" \"Test installation\"");
            var found = GameSetup.FindIn(new[] { primary, primary + @"\", primary.Replace('\\', '/') });
            Check(found.Count == 1 && string.Equals(found[0], second, StringComparison.OrdinalIgnoreCase),
                "Find a second library once, with duplicates, a missing drive and an invalid entry in the list");
            string first = Game(@"Steam\steamapps\common\Schedule I");
            found = GameSetup.FindIn(new[] { primary });
            Check(found.Count == 2 && found[0] == second && found[1] == first, "List two installations, the one registered in Steam first");
            File.WriteAllText(Path.Combine(second, Metadata), "other build");
            found = GameSetup.FindIn(new[] { primary });
            Check(found.Count == 2 && found[0] == first, "List a supported build first");
            File.WriteAllText(Path.Combine(library, @"steamapps\appmanifest_3164500.acf"), "\"installdir\" \"..\"");
            Check(GameSetup.FindIn(new[] { primary }).Count == 1, "Ignore an unsafe folder name in a manifest");
            Check(GameSetup.FindIn(new string[0]).Count == 0 && GameSetup.FindIn(new[] { drive + "Steam", @"relative\path" }).Count == 0, "Return nothing if no library is available");
        }

        static void Obstacles()
        {
            string game = Game("Obstacles");
            GameSetup.GameRunning = true;
            Refuses(game, false, "is running", Untouched, "Stop while the game is running");
            GameSetup.GameRunning = false;
            GameSetup.FreeSpace = 100L << 20;
            Refuses(game, false, "enough free disk space", Untouched, "Stop before unpacking if the drive has 100 MB left");
            GameSetup.FreeSpace = long.MaxValue;
            foreach (var id in new[] { "loader", "runtime" })
            {
                GameSetup.Pins[id] = new string('0', id == "loader" ? 64 : 128);
                Refuses(game, false, "installer file is damaged", Untouched, "Stop on a checksum mismatch: " + id);
                GameSetup.Pins.Remove(id);
            }
            foreach (var name in new[] { Proxy, "version.dll", @"BepInEx\core.txt", Core })
            {
                Write(game, name, "foreign");
                Refuses(game, false, "nother", Untouched, "Leave another loader alone: " + name);
                File.Delete(Path.Combine(game, name));
            }
            Directory.Delete(Path.Combine(game, "BepInEx"));
            Directory.Delete(Path.Combine(game, "MelonLoader"), true);
            foreach (var name in new[] { @"Mods\Other.dll", @"Plugins\Other.dll", @"UserLibs\Other.dll" })
            {
                Write(game, name, "other mod");
                Refuses(game, false, "no loader is installed", Untouched, "Do not activate other mods without asking: " + name);
                Directory.Delete(Path.Combine(game, Path.GetDirectoryName(name)), true);
            }
            Write(game, Mod, "unknown");
            Refuses(game, false, "does not recognize", Untouched, "Keep an unknown DLL during installation");
            Refuses(game, true, "does not recognize", Untouched, "Keep an unknown DLL during removal");
            Check(new GameSetup(game).Plan().Contains("does not recognize"), "Announce an unknown DLL before installation");
            Directory.Delete(Path.Combine(game, "Mods"), true);
            using (var ready = new ManualResetEvent(false))
            using (var done = new ManualResetEvent(false))
            {
                var other = new Thread(delegate()
                {
                    using (var single = new Mutex(true, "ScheduleI-MultiplayerFix-Setup")) { ready.Set(); done.WaitOne(60000); single.ReleaseMutex(); }
                });
                other.Start();
                ready.WaitOne();
                Refuses(game, false, "Another setup window", "try again.", "Allow one setup at a time");
                done.Set();
                other.Join();
            }
            Refuses(Game(new string('x', 169 - scratch.Length)), false, "too long", Untouched, "Reject a path that is too long before unpacking");
        }

        static void Interruptions()
        {
            string game = Game("Interruptions");
            Interrupt(game, false, "create " + Mark, new UnauthorizedAccessException("synthetic"), "denied access");
            Interrupt(game, false, "create " + Core, Failure(112), "drive is full");
            Interrupt(game, false, "create " + Runtime + @"\dotnet.exe", new IOException("synthetic"), "could not read or write");
            Interrupt(game, false, "create " + CoreClr, Failure(32), "in use");
            Interrupt(game, false, "create " + Sleeping, Failure(112), "drive is full");
            Interrupt(game, false, "create " + Staged, Failure(112), "drive is full");
            Interrupt(game, false, "move " + Staged, new UnauthorizedAccessException("synthetic"), "denied access");
            Interrupt(game, false, "move " + Sleeping, Failure(32), "in use");
            GameSetup.Reached = s => { if (s == "activate") GameSetup.GameRunning = true; };
            Refuses(game, false, "is running", Undone, "Undo everything if the game starts during setup");
            GameSetup.GameRunning = false;
            GameSetup.Reached = s => { if (s == "activate") File.Delete(Path.Combine(game, CoreClr)); };
            Refuses(game, false, "security software", Undone, "Report no success if a new file disappears");

            var complete = Expected(Manifest(game));
            FileStream held = null;
            GameSetup.Reached = s =>
            {
                if (s != "activate") return;
                held = File.Open(Path.Combine(game, Runtime + @"\dotnet.exe"), FileMode.Open, FileAccess.Read, FileShare.None);
                throw new IOException("synthetic");
            };
            bool ok;
            string text = Run(game, false, out ok);
            GameSetup.Reached = null;
            Check(!ok && text.Contains("could not be undone") && held != null, "Admit an incomplete rollback");
            if (held != null) held.Dispose();
            Succeeds(game, false, "Ready.", "Install after an incomplete rollback");
            Check(Equal(complete, Manifest(game)), "Leave nothing behind from an incomplete rollback");
        }

        // One game folder goes through every stage. Its name covers spaces, parentheses and Unicode.
        static void Lifecycle()
        {
            string game = Game(@"Hry (x86)\Příliš žluťoučký – ゲーム");
            var complete = Expected(Manifest(game));
            var setup = new GameSetup(game);
            Check(setup.Plan().Contains("install MelonLoader 0.7.5, .NET 6 and the mod"), "Announce the components to install");
            Succeeds(game, false, "Ready.", "Install");
            Check(Equal(complete, Manifest(game)), "Install exactly the packaged files");
            Check(setup.Plan().Contains("checked: MelonLoader 0.7.5, .NET 6 and the mod"), "Announce the components to check");
            DateTime stamp = File.GetLastWriteTimeUtc(Path.Combine(game, Mod));
            GameSetup.FreeSpace = 0;
            Succeeds(game, false, "Already up to date", "Install again without needing disk space");
            GameSetup.FreeSpace = long.MaxValue;
            Check(Equal(complete, Manifest(game)) && File.GetLastWriteTimeUtc(Path.Combine(game, Mod)) == stamp, "Change nothing on a second installation");

            foreach (var name in new[] { Harmony, CoreClr, Proxy, Core, Mark, Mod }) File.Delete(Path.Combine(game, name));
            Refuses(game, false, "incomplete and was not installed", Untouched, "Do not guess the owner of a broken loader without a mark");
            Directory.Delete(Path.Combine(game, "MelonLoader"), true);
            Succeeds(game, false, "Ready.", "Install after a manual removal");
            Check(Equal(complete, Manifest(game)), "Match a new installation after a manual removal");
            foreach (var name in new[] { Harmony, CoreClr, Proxy, Core }) File.Delete(Path.Combine(game, name));
            Directory.Delete(Path.Combine(game, Runtime + @"\host"), true);
            GameSetup.FreeSpace = 1L << 20;
            Refuses(game, false, "enough free disk space", Untouched, "Check free space before a repair");
            GameSetup.FreeSpace = long.MaxValue;
            Interrupt(game, false, "move " + Sleeping, Failure(32), "in use");
            Succeeds(game, false, "Ready.", "Repair missing loader and runtime files");
            Check(Equal(complete, Manifest(game)), "Match a new installation after the repair");
            Directory.Delete(Path.Combine(game, "MelonLoader"), true);
            Succeeds(game, false, "Ready.", "Repair a deleted MelonLoader folder");
            Check(Equal(complete, Manifest(game)), "Match a new installation after restoring the folder");

            File.WriteAllText(Path.Combine(game, Harmony), "damaged");
            File.WriteAllText(Path.Combine(game, CoreClr), "");
            File.SetAttributes(Path.Combine(game, Harmony), FileAttributes.ReadOnly);
            Interrupt(game, false, "create " + CoreClr, Failure(112), "drive is full");
            Succeeds(game, false, "MultiplayerFix.Backup", "Repair damaged files, including a read-only one");
            string vault = Path.Combine(game, "MultiplayerFix.Backup");
            string run = Directory.GetDirectories(vault)[0];
            Check(File.ReadAllText(Path.Combine(run, Harmony)) == "damaged" && File.Exists(Path.Combine(run, CoreClr)), "Keep the replaced files");
            File.SetAttributes(Path.Combine(run, Harmony), FileAttributes.Normal);
            Directory.Delete(vault, true);
            Check(Equal(complete, Manifest(game)), "Match a new installation after replacing damaged files");
            foreach (var name in new[] { Core, Proxy })
            {
                byte[] original = File.ReadAllBytes(Path.Combine(game, name));
                File.WriteAllText(Path.Combine(game, name), "another version");
                Refuses(game, false, "Another loader or MelonLoader version", Untouched, "Never replace another version of " + name);
                File.WriteAllBytes(Path.Combine(game, name), original);
            }
            using (File.Open(Path.Combine(game, Harmony), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                bool ok;
                string text = Run(game, false, out ok);
                Check(!ok && text.Contains("in use"), "Report a locked loader file");
            }
            Updates(game, complete);
            Removal(game, complete);
        }

        static void Updates(string game, SortedDictionary<string, string> complete)
        {
            string mod = Path.Combine(game, Mod);
            string foreign = "ScheduleI.MultiplayerFix." + new string('a', 32) + ".bak", named = "ScheduleI.MultiplayerFix.mine.bak";
            Write(game, foreign, "unknown backup");
            Write(game, named, "unknown backup");
            string old = OldMod(game, "old build 1");
            Check(new GameSetup(game).Plan().StartsWith("Setup will update the mod."), "Announce an update");
            Interrupt(game, false, "move " + Mod, Failure(32), "in use");
            Interrupt(game, false, "move " + Staged, Failure(5), "could not read or write");
            using (File.Open(mod, FileMode.Open, FileAccess.Read, FileShare.Read))
                Refuses(game, false, "in use", Undone, "Undo an update of a locked DLL");
            using (File.Open(mod, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                bool ok;
                string text = Run(game, false, out ok);
                Check(!ok && text.Contains("in use") && text.EndsWith(Untouched), "Stop if the DLL cannot be read");
            }
            Check(File.ReadAllText(mod) == old, "Keep the old DLL after failed updates");
            Succeeds(game, false, "Mod updated.", "Update a recognized older DLL");
            for (int i = 2; i < 5; i++)
            {
                old = OldMod(game, "old build " + i);
                Succeeds(game, false, "Mod updated.", "Update again, build " + i);
            }
            int own = 0;
            foreach (var file in Backups(game)) if (File.ReadAllText(file) == old) { own++; File.Delete(file); }
            Check(own == 1 && Backups(game).Length == 2, "Keep one backup and leave unknown .bak files alone");
            File.Delete(Path.Combine(game, foreign));
            File.Delete(Path.Combine(game, named));
            Check(Equal(complete, Manifest(game)), "Match a new installation after updates");
            OldMod(game, "old build 5");
            File.SetAttributes(mod, FileAttributes.ReadOnly);
            Succeeds(game, false, "Mod updated.", "Update a read-only DLL");
            foreach (var file in Backups(game)) { File.SetAttributes(file, FileAttributes.Normal); File.Delete(file); }
        }

        static void Removal(string game, SortedDictionary<string, string> complete)
        {
            string mod = Path.Combine(game, Mod), proxy = Path.Combine(game, Proxy), sleeping = Path.Combine(game, Sleeping);
            Interrupt(game, true, "move " + Mod, Failure(32), "in use", Untouched);
            Interrupt(game, true, "move " + Proxy, new UnauthorizedAccessException("synthetic"), "denied access");
            string text = Succeeds(game, true, "Mod removed.", "Remove the mod");
            Check(text.Contains("turned off") && text.Contains(".bak"), "Say what was turned off and what stays");
            var removed = new SortedDictionary<string, string>(complete, StringComparer.OrdinalIgnoreCase);
            var backups = Backups(game);
            removed[Sleeping] = removed[Proxy];
            removed[Path.GetFileName(backups[0])] = removed[Mod];
            removed.Remove(Proxy);
            removed.Remove(Mod);
            Check(backups.Length == 1 && Equal(removed, Manifest(game)), "Move only the mod and the bootstrap DLL");
            Check(new GameSetup(game).Plan().Contains("MelonLoader 0.7.5 (now off)"), "Announce the loader that is turned off");
            Succeeds(game, true, "not installed", "Report a repeated removal");
            Check(Equal(removed, Manifest(game)), "Change nothing on a repeated removal");
            Interrupt(game, false, "move " + Sleeping, Failure(32), "in use");
            Succeeds(game, false, "Ready.", "Install again after removal");
            File.Delete(backups[0]);
            Check(Equal(complete, Manifest(game)), "Turn the bundled loader on again");

            File.Copy(proxy, sleeping);
            Succeeds(game, true, "turned off", "Remove with a leftover disabled bootstrap DLL");
            foreach (var file in Backups(game)) File.Delete(file);
            Directory.Delete(Path.Combine(game, "MultiplayerFix.Backup"), true);
            File.Delete(Path.Combine(game, Mark));
            Succeeds(game, false, "Ready.", "Install again with a missing mark file");
            Check(Equal(complete, Manifest(game)), "Restore the mark file");
            Succeeds(game, true, "turned off", "Remove once more");
            foreach (var file in Backups(game)) File.Delete(file);
            Directory.Delete(Path.Combine(game, "MelonLoader"), true);
            Succeeds(game, false, "Ready.", "Install again without the MelonLoader folder");
            Check(Equal(complete, Manifest(game)), "Match a new installation after restoring a disabled loader");

            File.Delete(mod);
            Succeeds(game, true, "already gone", "Turn off the bundled loader if the DLL was deleted by hand");
            Succeeds(game, false, "Ready.", "Install after the DLL was deleted by hand");
            Write(game, @"Mods\Other.dll", "other mod");
            text = Succeeds(game, true, "left on", "Remove next to another mod");
            Check(File.Exists(proxy) && !File.Exists(mod) && File.ReadAllText(Path.Combine(game, @"Mods\Other.dll")) == "other mod", "Keep another mod and its loader active");
            File.Delete(proxy);
            Directory.Delete(Path.Combine(game, "MelonLoader"), true);
            Refuses(game, false, "no loader is installed", Untouched, "Do not reactivate another mod without a known loader");
        }

        static void PowerLoss()
        {
            string game = Game("Power loss");
            var complete = Expected(Manifest(game));
            Write(game, Mark, complete[Proxy].Split(' ')[1]);
            Write(game, Harmony, "cut");
            Write(game, Sleeping, "cut");
            Write(game, Staged, "cut");
            Succeeds(game, false, "Ready.", "Finish an installation cut off by a power loss");
            Directory.Delete(Path.Combine(game, "MultiplayerFix.Backup"), true);
            Check(Equal(complete, Manifest(game)), "Match a new installation after a power loss");

            // From here on, the loader belongs to somebody else.
            File.Delete(Path.Combine(game, Mark));
            File.Delete(Path.Combine(game, Mod));
            File.Delete(Path.Combine(game, Harmony));
            string readme = @"MelonLoader\Documentation\README.md";
            Write(game, readme, "changed by the player");
            Succeeds(game, false, "left as they are", "Install next to an existing MelonLoader 0.7.5");
            complete.Remove(Mark);
            complete[readme] = "21 " + Sha(Encoding.UTF8.GetBytes("changed by the player"));
            Check(Equal(complete, Manifest(game)), "Add only missing files to an existing loader");
            byte[] clr = File.ReadAllBytes(Path.Combine(game, CoreClr));
            Write(game, CoreClr, "changed by the player");
            Refuses(game, false, "damaged or were changed", Untouched, "Do not replace a changed runtime that setup did not install");
            File.WriteAllBytes(Path.Combine(game, CoreClr), clr);
            Succeeds(game, true, "left on", "Remove without touching an existing loader");
            foreach (var file in Backups(game)) File.Delete(file);
            complete.Remove(Mod);
            Check(Equal(complete, Manifest(game)), "Keep an existing loader complete after removal");
        }

        static void Links()
        {
            string game = Game("Links"), outside = Path.Combine(scratch, "Outside"), link = Path.Combine(scratch, "Linked game");
            Write(outside, "keep.txt", "keep");
            if (!Link(Path.Combine(game, "Mods"), outside)) { Skip("Junctions (mklink /J is not available here)"); return; }
            var before = Manifest(outside);
            Refuses(game, false, "link to another location", Untouched, "Refuse a linked Mods folder");
            Refuses(game, true, "link to another location", Untouched, "Refuse removal through a linked Mods folder");
            Check(Equal(before, Manifest(outside)), "Write nothing outside the game folder");
            Directory.Delete(Path.Combine(game, "Mods"));
            Check(Link(link, game) && GameSetup.FromSelection(link) == link, "Accept a game folder that is itself a link");
            Directory.Delete(link);
        }

        static Control Named(Control window, string text)
        {
            foreach (Control control in window.Controls) if (control.Text.Replace("&", "") == text) return control;
            return null;
        }

        static bool Shows(Control window, string text)
        {
            foreach (Control control in window.Controls) if (control is Label && control.Text.Contains(text)) return true;
            return false;
        }

        static Window Open(params string[] games)
        {
            var window = new Window(new List<string>(games)) { Opacity = 0, ShowInTaskbar = false };
            window.Show();
            Application.DoEvents();
            return window;
        }

        static bool Wait(Window window, string text)
        {
            for (var watch = Stopwatch.StartNew(); watch.Elapsed.TotalSeconds < 120; Thread.Sleep(10))
            {
                Application.DoEvents();
                if (Shows(window, text)) return true;
            }
            return false;
        }

        static bool Fits(Control control, string text)
        {
            var size = TextRenderer.MeasureText(text, control.Font, new Size(control.Width, int.MaxValue), TextFormatFlags.WordBreak);
            if (size.Width <= control.Width && size.Height <= control.Height) return true;
            Console.WriteLine("      cut off: " + text);
            return false;
        }

        static void Interface(string image)
        {
            string game = Game("Window"), other = Game("Window 2");
            using (var window = Open())
            {
                Check(!Named(window, "Install mod").Enabled && !Named(window, "Remove mod").Enabled && Shows(window, "No game folder"), "Start without a game folder");
                var order = new List<string>();
                var keys = new HashSet<char>();
                bool named = true;
                for (var c = window.GetNextControl(null, true); c != null; c = window.GetNextControl(c, true))
                {
                    if (!c.TabStop || c is Label) continue;
                    order.Add(c is TextBox ? c.AccessibleName : c.Text.Replace("&", ""));
                    if (c is Button) named &= c.Text.Contains("&") && keys.Add(char.ToLowerInvariant(c.Text[c.Text.IndexOf('&') + 1]));
                }
                Check(String.Join("|", order) == "Game folder|Find in Steam|Choose folder|Choose .exe|Install mod|Remove mod|Open logs", "Follow the visual order with the Tab key");
                Check(named, "Give every button its own access key");
                window.Close();
            }
            using (var window = Open(game, other))
            {
                Check(Named(window, "Install mod").Enabled && !Named(window, "Remove mod").Enabled && Shows(window, "Folder 1 of 2"), "Offer installation and mention a second game folder");
                GameSetup.Reached = s => { if (s == "activate") throw new IOException("synthetic"); };
                ((Button)Named(window, "Install mod")).PerformClick();
                bool locked = true;
                foreach (var name in new[] { "Find in Steam", "Choose folder", "Choose .exe", "Install mod", "Remove mod" }) locked &= !Named(window, name).Enabled;
                window.Close();
                Check(locked && window.Visible, "Lock the actions and stay open while working");
                Check(Wait(window, "Setup stopped") && Shows(window, Undone) && Named(window, "Install mod").Enabled, "Show a failure in words and allow another try");
                GameSetup.Reached = null;
                ((Button)Named(window, "Install mod")).PerformClick();
                Check(Wait(window, "Finished") && Shows(window, "Start Schedule I") && Named(window, "Verify and update").Enabled && Named(window, "Remove mod").Enabled, "Install from the window");
                window.Close();
            }
            using (var window = Open(game))
            {
                Check(Named(window, "Verify and update").Enabled && Named(window, "Remove mod").Enabled, "Offer an update and removal for an installed mod");
                foreach (var folder in new[] { game, other }) texts.Add(new GameSetup(folder).Plan());
                Control status = null;
                bool fits = true, clean = true;
                foreach (Control c in window.Controls)
                {
                    if (!(c is TextBox)) fits &= Fits(c, c.Text.Replace("&", ""));
                    if (c is Label) status = c;
                }
                foreach (var text in texts)
                {
                    fits &= Fits(status, text);
                    clean &= !text.Contains(scratch) && !text.Contains(@":\") && !text.Contains("synthetic") && !text.Contains("Exception");
                }
                Check(fits, "Fit every label and all " + texts.Count + " messages at this display scale");
                Check(clean, "Keep full paths and raw errors out of every message");
                if (image != null)
                    using (var bitmap = new Bitmap(window.Width, window.Height))
                    {
                        window.DrawToBitmap(bitmap, new Rectangle(0, 0, window.Width, window.Height));
                        bitmap.Save(image, System.Drawing.Imaging.ImageFormat.Png);
                    }
                window.Close();
            }
            File.WriteAllText(Path.Combine(game, Metadata), "other build");
            using (var window = Open(game))
            {
                Check(!Named(window, "Verify and update").Enabled && Named(window, "Remove mod").Enabled && Shows(window, "still remove"), "Allow only removal on an unsupported build");
                window.Close();
            }
        }

        [STAThread] static int Main(string[] args)
        {
            if (args.Length < 1 || args.Length > 2)
            {
                Console.WriteLine("Usage: InstallerChecks <scratch folder> [window image.png]");
                return 2;
            }
            string target = Path.GetFullPath(args[0]);
            for (string dir = target; dir != null; dir = Path.GetDirectoryName(dir))
                if (File.Exists(Path.Combine(dir, "Schedule I.exe")))
                {
                    Console.WriteLine("Use an empty scratch folder outside the game.");
                    return 2;
                }
            scratch = Path.Combine(target, "Test-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            if (scratch.Length > 90)
            {
                Console.WriteLine("Use a scratch folder with a shorter path.");
                return 2;
            }
            Directory.CreateDirectory(scratch);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // DoEvents would remove an automatically installed context, and results would arrive on another thread.
            WindowsFormsSynchronizationContext.AutoInstall = false;
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            Scenario("Folder selection", Selection);
            Scenario("Messages and known builds", Messages);
            Scenario("Steam libraries", Steam);
            Scenario("Obstacles", Obstacles);
            Scenario("Interruptions", Interruptions);
            Scenario("Install, repair, update and remove", Lifecycle);
            Scenario("Power loss and existing loader", PowerLoss);
            Scenario("Links", Links);
            Scenario("Window", delegate { Interface(args.Length > 1 ? Path.GetFullPath(args[1]) : null); });
            Scenario("Cleanup", delegate
            {
                foreach (var file in Directory.GetFiles(scratch, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(scratch, true);
                Check(!Directory.Exists(scratch), "Delete the scratch folder");
            });
            Console.WriteLine(passed + " installer checks passed, " + failed + " failed, " + skipped + " skipped");
            return failed == 0 ? 0 : 1;
        }
    }
}
