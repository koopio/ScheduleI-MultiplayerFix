using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace ScheduleSetup
{
    // Its message is shown to the player as is: plain English, a next step, no full paths.
    internal sealed class SetupException : IOException
    {
        internal SetupException(string message) : base(message) { }
    }

    internal sealed partial class GameSetup
    {
        const string LoaderSha = "D9907A43F57B8301E5564273E06C143B2ACFF10DF1DFA3722F07EF7AD628E9FC";
        const string RuntimeSha = "935DB5C6CEE19F2C016E67168BFAE7B491044735DE76C673ABB3B125DD325FD5E779D7EFE12BA80178D46689AE70A25E558A3FA846417D44C5F4CA256E7F4BF2";
        const string MetadataSha = "CFDA14BE3C5C2FDA2850C996D259A4009CA6C5E4567B78ADA051CC2EA06507AF";
        const string ProxySha = "1B15C0B7C76C1942F40BBE3A3D2CE20776BD1854330D25E2B00FCF60B9A78B21";
        const string CoreSha = "00B69A9CE7AA6A202A83A0336AAB1A82B38EFC4418762CF5EBEF734A8FEA765B";
        // SHA-256 of every mod DLL published or handed out before this one. Setup may replace or remove these.
        // Add the DLL of each release before the next one. Otherwise players of that release cannot update.
        static readonly HashSet<string> Published = new HashSet<string>
        {
            "44324AF413A803AB7B085BEE140CC147FF6B70ECA8169863765581FA787946FC", // v0.3.0-beta
            "CFF4B34622CBB4EF1B4BD54247F9D57215CBDEB586A5C5AECEBBDA1E91FC8878", // first alpha
            "2DA514A8CD9BB25AD0B727A89117BA9A2062406FBB391130C218D01DD7BB729A",
            "B2E87610D7E458C2EE7E88A8D9323F63DE4423A83B56C3F6E88695B5F0735F88",
            "465FD4BB375FAE1A28D5EF9C2CA7859951906BCAAC989CD59B0B6DCBDFEFCE1E",
            "70F9EA6799AD093C91A1F150253BB79249F2F647AF9F12B64448E88B95E9E524",
            "6F681C20A2FE337DEC8FD2B9CE36FC07206FF25FB4DC9A3C276DEE6691989EA4"
        };
        const string Mod = @"Mods\ScheduleI.MultiplayerFix.dll";
        const string Staged = "ScheduleI.MultiplayerFix.dll.multiplayerfix-new";
        const string Proxy = "winhttp.dll";
        const string Sleeping = "winhttp.dll.multiplayerfix-disabled";
        const string Core = @"MelonLoader\net6\MelonLoader.dll";
        const string Mark = @"MelonLoader\MultiplayerFix.owner";
        const string Runtime = @"MelonLoader\Dependencies\dotnet";
        const string Metadata = @"Schedule I_Data\il2cpp_data\Metadata\global-metadata.dat";
        const string Vault = "MultiplayerFix.Backup";
        const long Cluster = 4096;

        const string Unsupported = "This game build is not supported. Setup works only with 0.4.8f10 (IL2CPP). Check for a newer version of the mod.";
        const string MissingFiles = "Some game files are missing. Verify the installed files of Schedule I in Steam, then try again.";
        const string Damaged = "The installer file is damaged. Download it again.";
        const string UnknownMod = "Mods has a ScheduleI.MultiplayerFix.dll that setup does not recognize. Move that file out of Mods, then try again.";

        readonly string root;
        readonly Stack<Action> rollback = new Stack<Action>();
        string backup, vault;

        // The production build has no body for these, so the compiler removes them and every call to them.
        // InstallerChecks.cs implements them to replace pinned values and to interrupt setup at a chosen step.
        static partial void Pin(string name, ref string hash);
        static partial void Recognize(string hash, ref bool known);
        static partial void Reach(string step);
        static partial void Detect(ref bool running);
        static partial void Measure(ref long free);

        internal GameSetup(string folder)
        {
            root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        }

        internal static List<string> Find()
        {
            var roots = new List<string>();
            var steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (!String.IsNullOrEmpty(steam)) roots.Add(steam);
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
            string machine = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
            if (!String.IsNullOrEmpty(machine)) roots.Add(machine);
            return FindIn(roots);
        }

        // Returns every installation once. Supported builds come first, and those registered in Steam before leftovers.
        internal static List<string> FindIn(IEnumerable<string> steam)
        {
            var libraries = new List<string>();
            foreach (var dir in steam) AddLibrary(libraries, dir);
            foreach (var dir in libraries.ToArray())
            {
                try
                {
                    var file = Path.Combine(dir, @"steamapps\libraryfolders.vdf");
                    if (!File.Exists(file)) continue;
                    foreach (Match m in Regex.Matches(File.ReadAllText(file), "\"path\"\\s*\"([^\"]+)\""))
                        AddLibrary(libraries, m.Groups[1].Value.Replace(@"\\", @"\"));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            var ranked = new[] { new List<string>(), new List<string>(), new List<string>(), new List<string>() };
            foreach (var dir in libraries)
            {
                try
                {
                    string name = "Schedule I";
                    var manifest = Path.Combine(dir, @"steamapps\appmanifest_3164500.acf");
                    bool registered = File.Exists(manifest);
                    if (registered)
                    {
                        var m = Regex.Match(File.ReadAllText(manifest), "\"installdir\"\\s*\"([^\"/\\\\:]+)\"");
                        if (m.Success && !m.Groups[1].Value.Contains("..")) name = m.Groups[1].Value;
                    }
                    string game = Path.Combine(dir, @"steamapps\common", name);
                    if (!File.Exists(Path.Combine(game, "Schedule I.exe"))) continue;
                    var candidate = new GameSetup(game);
                    candidate.CheckFolder();
                    ranked[(candidate.Problem == null ? 0 : 2) + (registered ? 0 : 1)].Add(game);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
                catch (NotSupportedException) { }
            }
            var games = new List<string>();
            foreach (var list in ranked) games.AddRange(list);
            return games;
        }

        static void AddLibrary(List<string> libraries, string dir)
        {
            if (!Regex.IsMatch(dir, @"^[A-Za-z]:[\\/]")) return;
            try { dir = Path.GetFullPath(dir + "\\"); }
            catch (IOException) { return; }
            catch (ArgumentException) { return; }
            catch (NotSupportedException) { return; }
            foreach (var known in libraries)
                if (string.Equals(known, dir, StringComparison.OrdinalIgnoreCase)) return;
            libraries.Add(dir);
        }

        internal static string FromSelection(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            if (File.Exists(value))
            {
                if (!string.Equals(Path.GetFileName(value), "Schedule I.exe", StringComparison.OrdinalIgnoreCase))
                    throw new SetupException("Choose Schedule I.exe or the folder that contains it.");
                value = Path.GetDirectoryName(value);
            }
            new GameSetup(value).CheckFolder();
            return Path.GetFullPath(value);
        }

        // Windows error text can contain full paths, so the player sees one of these sentences instead.
        internal static string Explain(Exception ex)
        {
            if (ex is SetupException) return ex.Message;
            if (ex is UnauthorizedAccessException || ex is SecurityException)
                return "Windows denied access to a file in the game folder. Close the game, check the folder permissions and your security software, then try again.";
            if (ex is PathTooLongException)
                return "The game folder path is too long for Windows. Move the game to a Steam library with a shorter path, then try again.";
            if (ex is IOException)
                switch (ex.HResult & 0xFFFF)
                {
                    case 39: case 112:
                        return "The game drive is full. Free some space, then try again.";
                    case 32: case 33: case 1224:
                        return "A file in the game folder is in use. Close the game and other programs that use the folder, then try again.";
                }
            if (ex is ArgumentException || ex is NotSupportedException)
                return "This folder cannot be used. Choose the folder that contains Schedule I.exe.";
            return "Windows could not read or write a file in the game folder. Check that the drive is connected and that security software is not blocking setup, then try again.";
        }

        static FileAttributes Attributes(string path)
        {
            try { return File.GetAttributes(path); }
            catch (FileNotFoundException) { return 0; }
            catch (DirectoryNotFoundException) { return 0; }
        }

        string Local(string name)
        {
            var file = Path.GetFullPath(Path.Combine(root, name));
            if (!file.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new SetupException(Damaged);
            if (file.Length > 259 || Path.GetDirectoryName(file).Length > 247) throw new PathTooLongException();
            // The chosen folder may itself be a link. A link below it could lead changes to a place nobody chose.
            for (var p = file; p != null && p.Length >= root.Length; p = Path.GetDirectoryName(p))
                if ((Attributes(p) & FileAttributes.ReparsePoint) != 0)
                    throw new SetupException("The game folder contains a link to another location. Replace it with a normal file or folder, then try again.");
            return file;
        }

        static string Hash(Stream stream, bool sha512)
        {
            using (HashAlgorithm alg = sha512 ? (HashAlgorithm)SHA512.Create() : SHA256.Create())
                return BitConverter.ToString(alg.ComputeHash(stream)).Replace("-", "");
        }

        string Digest(string file)
        {
            string path = Local(file);
            if (!File.Exists(path)) return "";
            using (var stream = File.OpenRead(path)) return Hash(stream, false);
        }

        static Stream Resource(string name)
        {
            var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
            if (stream == null) throw new SetupException(Damaged);
            return stream;
        }

        static string Bundled()
        {
            using (var mod = Resource("fix")) return Hash(mod, false);
        }

        internal static bool Known(string hash)
        {
            bool known = Published.Contains(hash) || hash == Bundled();
            Recognize(hash, ref known);
            return known;
        }

        internal bool Installed { get { return File.Exists(Local(Mod)); } }

        // Null for the supported build. Otherwise the reason why setup will not install here.
        internal string Problem
        {
            get
            {
                string expected = MetadataSha, actual = Digest(Metadata);
                Pin("metadata", ref expected);
                return actual == expected ? null : actual == "" ? MissingFiles : Unsupported;
            }
        }

        void CheckFolder()
        {
            const string wrong = "This is not the Schedule I folder. Choose the folder that contains Schedule I.exe.";
            if (!File.Exists(Local("Schedule I.exe"))) throw new SetupException(wrong);
            string info = Local(@"Schedule I_Data\app.info");
            if (File.Exists(info) && File.ReadAllText(info).Replace("\r", "").Trim() != "TVGS\nSchedule I") throw new SetupException(wrong);
            if (!File.Exists(Local("GameAssembly.dll")) && Directory.Exists(Local(@"Schedule I_Data\Managed")))
                throw new SetupException("This is the Mono version of the game. Switch Schedule I to its default branch in Steam, then try again.");
            if (!File.Exists(info) || !File.Exists(Local("GameAssembly.dll"))) throw new SetupException(MissingFiles);
        }

        static void CheckClosed()
        {
            var games = Process.GetProcessesByName("Schedule I");
            bool running = games.Length > 0;
            foreach (var game in games) game.Dispose();
            Detect(ref running);
            if (running) throw new SetupException("Schedule I is running. Close the game, then try again.");
        }

        void Validate(bool remove)
        {
            CheckFolder();
            CheckClosed();
            string problem = remove ? null : Problem;
            if (problem != null) throw new SetupException(problem);
            if (Installed && !Known(Digest(Mod))) throw new SetupException(UnknownMod);
        }

        void MakeFolder(string path)
        {
            var missing = new Stack<string>();
            for (var p = path; !Directory.Exists(p); p = Path.GetDirectoryName(p)) missing.Push(p);
            while (missing.Count > 0)
            {
                string dir = missing.Pop();
                Directory.CreateDirectory(dir);
                rollback.Push(delegate { Directory.Delete(dir, false); });
            }
        }

        void Create(string name, Stream input)
        {
            var path = Local(name);
            MakeFolder(Path.GetDirectoryName(path));
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                rollback.Push(delegate { File.Delete(path); });
                Reach("create " + name);
                input.CopyTo(output);
            }
        }

        void Move(string from, string to)
        {
            string a = Local(from), b = Local(to);
            MakeFolder(Path.GetDirectoryName(b));
            Reach("move " + from);
            File.Move(a, b);
            rollback.Push(delegate { File.Move(b, a); });
        }

        // Keeps the bytes of a file that setup has to replace. One folder is used per run.
        void Aside(string name)
        {
            if (vault == null) vault = Vault + "\\" + Guid.NewGuid().ToString("N").Substring(0, 8);
            Move(name, vault + "\\" + name);
        }

        void Replace(string name, Stream input)
        {
            if (File.Exists(Local(name))) Aside(name);
            Create(name, input);
        }

        void Backup()
        {
            string name = "ScheduleI.MultiplayerFix." + Guid.NewGuid().ToString("N") + ".bak";
            Move(Mod, name);
            // The file could have changed after the first check.
            if (!Known(Digest(name))) throw new SetupException(UnknownMod);
            backup = name;
        }

        // Every update used to leave one more backup. Older ones go only if setup named them and the content is a known build.
        void Prune()
        {
            var files = new string[0];
            try { files = Directory.GetFiles(root, "ScheduleI.MultiplayerFix.*.bak"); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            foreach (var path in files)
                try
                {
                    string name = Path.GetFileName(path);
                    if (name != backup && Regex.IsMatch(name, @"^ScheduleI\.MultiplayerFix\.[0-9a-f]{32}\.bak$") && Known(Digest(name)))
                        File.Delete(path);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        }

        // Files found in an embedded archive, compared with the game folder.
        sealed class Part
        {
            internal readonly Dictionary<string, ZipArchiveEntry> Missing = new Dictionary<string, ZipArchiveEntry>();
            internal readonly Dictionary<string, ZipArchiveEntry> Changed = new Dictionary<string, ZipArchiveEntry>();
            internal int Present;
        }

        static ZipArchive Archive(string id, string hash)
        {
            Pin(id, ref hash);
            var stream = Resource(id);
            if (Hash(stream, hash.Length == 128) != hash)
            {
                stream.Dispose();
                throw new SetupException(Damaged);
            }
            stream.Position = 0;
            return new ZipArchive(stream, ZipArchiveMode.Read);
        }

        // The loader's bootstrap DLL is left out because it is handled separately, as the last step.
        static Dictionary<string, ZipArchiveEntry> Contents(ZipArchive zip, string folder)
        {
            var files = new Dictionary<string, ZipArchiveEntry>();
            foreach (var entry in zip.Entries)
            {
                if (entry.Name.Length == 0) continue;
                string file = entry.FullName.Replace('/', '\\');
                if (file.Contains("..") || file.Contains(":") || Path.IsPathRooted(file) ||
                    (folder == "" && file != Proxy && !file.StartsWith(@"MelonLoader\", StringComparison.OrdinalIgnoreCase)))
                    throw new SetupException(Damaged);
                if (folder != "" || file != Proxy) files.Add(Path.Combine(folder, file), entry);
            }
            return files;
        }

        static int Fill(Stream stream, byte[] buffer)
        {
            int total = 0, count;
            while (total < buffer.Length && (count = stream.Read(buffer, total, buffer.Length - total)) > 0) total += count;
            return total;
        }

        static bool Same(string path, ZipArchiveEntry entry)
        {
            using (var disk = File.OpenRead(path))
            {
                if (disk.Length != entry.Length) return false;
                byte[] a = new byte[65536], b = new byte[65536];
                using (var data = entry.Open())
                    while (true)
                    {
                        int count = Fill(disk, a);
                        if (count != Fill(data, b)) return false;
                        if (count == 0) return true;
                        for (int i = 0; i < count; i++) if (a[i] != b[i]) return false;
                    }
            }
        }

        Part Inspect(ZipArchive zip, string folder)
        {
            var part = new Part();
            foreach (var file in Contents(zip, folder))
            {
                string path = Local(file.Key);
                if (!File.Exists(path)) { part.Missing.Add(file.Key, file.Value); continue; }
                part.Present++;
                if (!Same(path, file.Value)) part.Changed.Add(file.Key, file.Value);
            }
            return part;
        }

        void Restore(Part part, bool replace)
        {
            foreach (var file in part.Missing)
                using (var data = file.Value.Open()) Create(file.Key, data);
            if (!replace) return;
            foreach (var file in part.Changed)
                using (var data = file.Value.Open()) Replace(file.Key, data);
        }

        static long Size(Dictionary<string, ZipArchiveEntry> files)
        {
            long total = 0;
            foreach (var file in files.Values) total += file.Length + Cluster;
            return total;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetDiskFreeSpaceEx(string folder, out long available, IntPtr total, IntPtr free);

        void CheckSpace(long needed)
        {
            long free;
            if (needed == 0) return;
            // Without an answer, a full drive is still reported and rolled back while files are written.
            if (!GetDiskFreeSpaceEx(root, out free, IntPtr.Zero, IntPtr.Zero)) free = long.MaxValue;
            Measure(ref free);
            if (free < needed)
                throw new SetupException("There is not enough free disk space. Setup needs about " + (needed / 1048576 + 1) + " MB on the game drive. Free some space, then try again.");
        }

        bool Marked()
        {
            string file = Local(Mark);
            return File.Exists(file) && File.ReadAllText(file).Trim() == ProxySha;
        }

        bool Alone()
        {
            foreach (var folder in new[] { "Mods", "Plugins", "UserLibs" })
            {
                var dir = Local(folder);
                if (!Directory.Exists(dir)) continue;
                foreach (var item in Directory.GetFileSystemEntries(dir))
                    if (!string.Equals(item, Local(Mod), StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        string Remove()
        {
            bool installed = Installed;
            if (installed) Backup();
            string proxy = Digest(Proxy);
            bool disable = proxy == ProxySha && Marked() && Alone();
            if (disable)
            {
                if (File.Exists(Local(Sleeping))) Aside(Sleeping);
                Move(Proxy, Sleeping);
            }
            if (!installed && !disable) return "The mod is not installed in this folder. No files were changed.";
            return (installed ? "Mod removed. " : "The mod was already gone. ") +
                (disable ? "The bundled MelonLoader is now turned off. " : proxy == "" ? "" :
                    "The mod loader was left on, because other mods use it or setup did not install it. ") +
                "Still in the game folder: " + (installed ? "a .bak copy of the mod, " : "") + "loader files, settings and logs. Saved worlds were not touched.";
        }

        // Returns null if the loader in the game folder is absent, supported or turned off by setup.
        string Conflict(string proxy, string core)
        {
            if (File.Exists(Local("version.dll")) || Directory.Exists(Local("BepInEx")))
                return "Another mod loader was found (version.dll or BepInEx). Remove it from the game folder, then try again.";
            if ((proxy != "" && proxy != ProxySha) || (core != "" && core != CoreSha))
                return "Another loader or MelonLoader version was found. Setup needs MelonLoader 0.7.5 x64. Move winhttp.dll and the MelonLoader folder out of the game folder, then try again.";
            return null;
        }

        string Install(Action<string> status)
        {
            string proxy = Digest(Proxy), core = Digest(Core);
            string conflict = Conflict(proxy, core);
            if (conflict != null) throw new SetupException(conflict);
            // Only setup uses this name, so a verified copy also proves that setup installed the loader.
            bool asleep = Digest(Sleeping) == ProxySha;
            bool owned = asleep || Marked();
            status("Checking the installed files…");
            using (var loader = Archive("loader", LoaderSha))
            using (var runtime = Archive("runtime", RuntimeSha))
            using (var mod = Resource("fix"))
            {
                var loaderPart = Inspect(loader, "");
                var runtimePart = Inspect(runtime, Runtime);
                bool fresh = loaderPart.Present == 0;
                if (!owned && !fresh && (proxy == "" || core == ""))
                    throw new SetupException("MelonLoader is incomplete and was not installed by this setup. Move winhttp.dll and the MelonLoader folder out of the game folder, then try again.");
                if (!owned && runtimePart.Changed.Count > 0)
                    throw new SetupException(@"The .NET files in MelonLoader\Dependencies\dotnet are damaged or were changed. Move that folder out of the game folder, then try again.");
                if (!owned && fresh && proxy == "" && !Alone())
                    throw new SetupException("Mods, Plugins or UserLibs has other files, but no loader is installed. Move them out, or install MelonLoader 0.7.5 x64 first, then try again.");
                owned |= fresh;

                string expected = Hash(mod, false);
                bool update = Digest(Mod) != expected;
                var bootstrap = loader.GetEntry(Proxy);
                CheckSpace(Size(loaderPart.Missing) + Size(runtimePart.Missing) + (owned ? Size(loaderPart.Changed) + Size(runtimePart.Changed) : 0) +
                    (proxy == "" && !asleep ? bootstrap.Length + Cluster : 0) + (update ? mod.Length + Cluster : 0));

                // The mark goes first, so an installation cut off by a power loss is recognized and repaired next time.
                if (owned && !Marked())
                    using (var marker = new MemoryStream(Encoding.ASCII.GetBytes(ProxySha))) Replace(Mark, marker);
                if (loaderPart.Missing.Count > 0 || (owned && loaderPart.Changed.Count > 0))
                {
                    status(fresh ? "Installing MelonLoader 0.7.5…" : "Repairing MelonLoader 0.7.5…");
                    Restore(loaderPart, owned);
                }
                if (runtimePart.Missing.Count > 0 || runtimePart.Changed.Count > 0)
                {
                    status(runtimePart.Present == 0 ? "Installing a local .NET 6 runtime for the game…" : "Repairing the local .NET 6 runtime…");
                    Restore(runtimePart, owned);
                }
                if (proxy == "" && !asleep)
                    using (var data = bootstrap.Open()) Replace(Sleeping, data);
                if (update)
                {
                    status("Installing the mod…");
                    mod.Position = 0;
                    Replace(Staged, mod);
                }

                // Until here the game folder works as before. The last steps are renames, checked again right before.
                Reach("activate");
                CheckClosed();
                if (update)
                {
                    if (Installed) Backup();
                    Move(Staged, Mod);
                }
                if (proxy == "") Move(Sleeping, Proxy);
                Verify(loader, runtime, expected);

                if (rollback.Count == 0) return "Already up to date. Every file was checked and nothing was changed.";
                return (backup != null ? "Mod updated. The previous version is kept as a .bak file in the game folder. " : "Ready. ") +
                    "Start Schedule I from Steam." +
                    (fresh ? " The first start needs internet access and may take a few minutes." : "") +
                    (vault != null ? " Replaced files are kept in " + Vault + "." : "") +
                    (!owned && loaderPart.Changed.Count > 0 ? " Some MelonLoader files differ from 0.7.5 and were left as they are." : "");
            }
        }

        void Verify(ZipArchive loader, ZipArchive runtime, string mod)
        {
            bool complete = Digest(Mod) == mod && Digest(Proxy) == ProxySha && Digest(Core) == CoreSha;
            foreach (var file in Contents(loader, "").Keys) complete &= File.Exists(Local(file));
            foreach (var file in Contents(runtime, Runtime).Keys) complete &= File.Exists(Local(file));
            if (!complete)
                throw new SetupException("A new file was changed or removed while setup was running. Check the history of your security software, then try again.");
        }

        static string Names(List<string> items)
        {
            string text = String.Join(", ", items);
            int last = text.LastIndexOf(", ");
            return last < 0 ? text : text.Substring(0, last) + " and " + text.Substring(last + 2);
        }

        // Describes the next run for the window. Run repeats every check before it changes anything.
        internal string Plan()
        {
            string proxy = Digest(Proxy), core = Digest(Core), mod = Digest(Mod);
            string conflict = mod != "" && !Known(mod) ? UnknownMod : Conflict(proxy, core);
            if (conflict != null) return conflict;
            var add = new List<string>();
            var keep = new List<string>();
            (core == "" ? add : keep).Add("MelonLoader 0.7.5" + (core != "" && proxy == "" ? " (now off)" : ""));
            (Directory.Exists(Local(Runtime)) ? keep : add).Add(".NET 6");
            if (mod == "") add.Add("the mod");
            else if (mod == Bundled()) keep.Add("the mod");
            return (mod != "" && mod != Bundled() ? "Setup will update the mod. " : "") +
                (add.Count > 0 ? "Setup will install " + Names(add) + ". " : "") +
                (keep.Count > 0 ? "Already here and will be checked: " + Names(keep) + ". " : "") +
                "Close the game first. Saved worlds are not touched.";
        }

        // Antivirus and indexing tools can hold a new file for a moment. All steps share one limit of about two seconds.
        bool Undo()
        {
            bool complete = true;
            int retries = 20;
            while (rollback.Count > 0)
            {
                var step = rollback.Pop();
                while (true)
                {
                    try { step(); break; }
                    catch (Exception)
                    {
                        if (retries-- <= 0) { complete = false; break; }
                        Thread.Sleep(100);
                    }
                }
            }
            return complete;
        }

        internal string Run(bool remove, Action<string> status)
        {
            // Two setups at once could each roll back or trust files of the other.
            using (var single = new Mutex(false, "ScheduleI-MultiplayerFix-Setup"))
            {
                bool mine;
                try { mine = single.WaitOne(0); }
                catch (AbandonedMutexException) { mine = true; }
                if (!mine) throw new SetupException("Another setup window is working. Wait until it finishes, then try again.");
                try { return Apply(remove, status); }
                finally { single.ReleaseMutex(); }
            }
        }

        string Apply(bool remove, Action<string> status)
        {
            string result;
            backup = vault = null;
            try
            {
                Validate(remove);
                result = remove ? Remove() : Install(status);
            }
            catch (Exception ex)
            {
                bool changed = rollback.Count > 0;
                throw new SetupException(Explain(ex) + (!changed ? " No files were changed." : Undo() ? " All changes were undone." :
                    " Some changes could not be undone. Restart Windows, then run setup again to repair the installation."));
            }
            rollback.Clear();
            if (backup != null) Prune();
            return result;
        }
    }
}
