using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ScheduleSetup
{
    internal sealed class GameSetup
    {
        const string LoaderSha = "D9907A43F57B8301E5564273E06C143B2ACFF10DF1DFA3722F07EF7AD628E9FC";
        const string RuntimeSha = "935DB5C6CEE19F2C016E67168BFAE7B491044735DE76C673ABB3B125DD325FD5E779D7EFE12BA80178D46689AE70A25E558A3FA846417D44C5F4CA256E7F4BF2";
        const string MetadataSha = "E775C97DA277DA8EB1A90265478F3B65C9C3D6464AFF4F7255D45280A1D1181F";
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
        const string Proxy = "winhttp.dll";
        const string Sleeping = "winhttp.dll.multiplayerfix-disabled";
        const string Mark = @"MelonLoader\MultiplayerFix.owner";
        const string Runtime = @"MelonLoader\Dependencies\dotnet";
        readonly string root;
        readonly Stack<Action> rollback = new Stack<Action>();

        internal GameSetup(string folder)
        {
            root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        }

        internal static string Find()
        {
            var roots = new List<string>();
            var steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (!String.IsNullOrEmpty(steam)) roots.Add(steam.Replace('/', '\\'));
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
            string machine = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
            if (!String.IsNullOrEmpty(machine)) roots.Add(machine);
            return FindIn(roots);
        }

        internal static string FindIn(List<string> roots)
        {
            foreach (var dir in roots.ToArray())
            {
                var file = Path.Combine(dir, @"steamapps\libraryfolders.vdf");
                if (!File.Exists(file)) continue;
                try
                {
                    foreach (Match m in Regex.Matches(File.ReadAllText(file), "\"path\"\\s*\"([^\"]+)\""))
                        roots.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            string fallback = "";
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in roots)
            {
                if (!seen.Add(dir) || !Regex.IsMatch(dir, @"^[A-Za-z]:[\\/]")) continue;
                try
                {
                    string name = "Schedule I";
                    var manifest = Path.Combine(dir, @"steamapps\appmanifest_3164500.acf");
                    if (File.Exists(manifest))
                    {
                        var m = Regex.Match(File.ReadAllText(manifest), "\"installdir\"\\s*\"([^\"/\\\\:]+)\"");
                        if (m.Success && !m.Groups[1].Value.Contains("..")) name = m.Groups[1].Value;
                    }
                    string game = Path.Combine(dir, @"steamapps\common", name);
                    if (!File.Exists(Path.Combine(game, "Schedule I.exe"))) continue;
                    var candidate = new GameSetup(game);
                    candidate.CheckFolder();
                    if (candidate.Compatible) return game;
                    if (fallback == "") fallback = game;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
            }
            return fallback;
        }

        internal static string FromSelection(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            if (File.Exists(value))
            {
                if (!string.Equals(Path.GetFileName(value), "Schedule I.exe", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Choose Schedule I.exe or the folder containing it.");
                value = Path.GetDirectoryName(value);
            }
            new GameSetup(value).CheckFolder();
            return Path.GetFullPath(value);
        }

        string Local(string name)
        {
            var file = Path.GetFullPath(Path.Combine(root, name));
            if (!file.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Invalid package path.");
            for (var p = file; p != null && p.Length >= root.Length - 1; p = Path.GetDirectoryName(p))
                if ((File.Exists(p) || Directory.Exists(p)) && (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Redirected file or folder detected. Check the game path.");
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
            if (stream == null) throw new IOException("Missing installer resource " + name);
            return stream;
        }

        internal bool Installed { get { return File.Exists(Local(Mod)); } }

        internal bool Compatible { get { return Digest(@"Schedule I_Data\il2cpp_data\Metadata\global-metadata.dat") == MetadataSha; } }

        void CheckFolder()
        {
            if (!File.Exists(Local("Schedule I.exe")) || !File.Exists(Local("GameAssembly.dll")) ||
                !File.Exists(Local(@"Schedule I_Data\app.info")) ||
                File.ReadAllText(Local(@"Schedule I_Data\app.info")).Replace("\r", "").Trim() != "TVGS\nSchedule I")
                throw new IOException("Select the Steam installation of Schedule I (IL2CPP).");
        }

        void Validate(bool remove)
        {
            CheckFolder();
            if (Process.GetProcessesByName("Schedule I").Length > 0)
                throw new IOException("Close Schedule I and try again.");
            if (!remove && !Compatible)
                throw new IOException("Unsupported build. This package is for 0.4.7f12 (IL2CPP).");
            if (Installed)
            {
                using (var mod = Resource("fix"))
                {
                    var existing = Digest(Mod);
                    if (existing != Hash(mod, false) && !Published.Contains(existing))
                        throw new IOException("Unrecognized mod DLL. Back it up and move it out of Mods before continuing.");
                }
            }
        }

        void Create(string name, Stream input)
        {
            var path = Local(name);
            string parent = Path.GetDirectoryName(path);
            var missing = new Stack<string>();
            for (var p = parent; !Directory.Exists(p); p = Path.GetDirectoryName(p)) missing.Push(p);
            while (missing.Count > 0)
            {
                string dir = missing.Pop();
                Directory.CreateDirectory(dir);
                rollback.Push(delegate { Directory.Delete(dir, false); });
            }
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                rollback.Push(delegate { File.Delete(path); });
                input.CopyTo(output);
            }
        }

        void Unpack(string id, string hash, string folder)
        {
            using (var stream = Resource(id))
            {
                if (Hash(stream, hash.Length == 128) != hash) throw new IOException("Checksum mismatch. Download the installer again.");
                stream.Position = 0;
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                foreach (var entry in zip.Entries)
                {
                    if (entry.Name.Length == 0) continue;
                    string file = entry.FullName.Replace('/', '\\');
                    if (file.Contains("..") || file.Contains(":") || Path.IsPathRooted(file)) throw new IOException("Invalid archive.");
                    if (id == "loader" && file != Proxy && !file.StartsWith(@"MelonLoader\", StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Unexpected MelonLoader file.");
                    using (var data = entry.Open()) Create(Path.Combine(folder, file), data);
                }
            }
        }

        void Move(string from, string to)
        {
            string a = Local(from), b = Local(to);
            File.Move(a, b);
            rollback.Push(delegate { File.Move(b, a); });
        }

        string Backup()
        {
            string name = "ScheduleI.MultiplayerFix." + Guid.NewGuid().ToString("N") + ".bak";
            Move(Mod, name);
            return name;
        }

        bool Alone()
        {
            foreach (var folder in new[] { "Mods", "Plugins", "UserLibs" })
            {
                var dir = Local(folder);
                if (Directory.Exists(dir) && Directory.GetFileSystemEntries(dir).Length > 0) return false;
            }
            return true;
        }

        string Remove()
        {
            if (Installed) Backup();
            if (Digest(Proxy) == ProxySha && File.Exists(Local(Mark)) &&
                File.ReadAllText(Local(Mark)) == ProxySha && Alone())
            {
                Move(Proxy, Sleeping);
                return "Mod removed and bundled MelonLoader disabled. The game folder retains the backup and support files.";
            }
            return "Mod removed. MelonLoader and other mods were left in place.";
        }

        string Install(Action<string> status)
        {
            if (File.Exists(Local("version.dll")) || Directory.Exists(Local("BepInEx")))
                throw new IOException("Another loader was detected. Installation stopped to avoid a conflict.");
            if (!Directory.Exists(Local("MelonLoader")))
            {
                if (File.Exists(Local(Proxy)) || File.Exists(Local(Sleeping)) || !Alone())
                    throw new IOException("Another or incomplete mod installation was detected. No files changed.");
                status("Installing MelonLoader 0.7.5…");
                Unpack("loader", LoaderSha, "");
                using (var marker = new MemoryStream(Encoding.ASCII.GetBytes(ProxySha))) Create(Mark, marker);
            }
            if (!File.Exists(Local(Proxy)) && Digest(Sleeping) == ProxySha && File.Exists(Local(Mark))) Move(Sleeping, Proxy);
            if (Digest(Proxy) != ProxySha || Digest(@"MelonLoader\net6\MelonLoader.dll") != CoreSha)
                throw new IOException("Incompatible or incomplete MelonLoader. This installer requires 0.7.5 x64.");
            if (!Directory.Exists(Local(Runtime)))
            {
                status("Installing a local .NET 6 runtime for the game…");
                Unpack("runtime", RuntimeSha, Runtime);
            }
            if (Digest(Runtime + @"\host\fxr\6.0.36\hostfxr.dll") != "82AB369E059533EB7952855B7CC55916AB6B91FB36B2922F269037B1974BE627" ||
                !File.Exists(Local(Runtime + @"\shared\Microsoft.NETCore.App\6.0.36\coreclr.dll")))
                throw new IOException("The local runtime is incomplete or incompatible.");
            status("Checking the mod files…");
            using (var mod = Resource("fix"))
            {
                var expected = Hash(mod, false);
                if (Digest(Mod) != expected)
                {
                    if (Installed) Backup();
                    mod.Position = 0;
                    Create(Mod, mod);
                    if (Digest(Mod) != expected) throw new IOException("DLL verification failed.");
                }
            }
            return "Ready. Launch Schedule I from Steam. The first launch needs internet access and may take a few minutes.";
        }

        internal string Run(bool remove, Action<string> status)
        {
            Validate(remove);
            try
            {
                var result = remove ? Remove() : Install(status);
                rollback.Clear();
                return result;
            }
            catch (Exception ex)
            {
                bool failed = false;
                while (rollback.Count > 0)
                    try { rollback.Pop()(); } catch { failed = true; }
                if (failed) throw new IOException("Rollback incomplete. Check your game folder. " + ex.Message);
                throw;
            }
        }
    }
}
