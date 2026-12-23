using System;
using System.IO;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace ScheduleSetup
{
    internal static class InstallerChecks
    {
        static int checks;
        static void Check(bool ok, string description)
        {
            if (!ok) throw new Exception(description);
            Console.WriteLine("OK " + description);
            checks++;
        }
        static bool Refuses(GameSetup setup, Action<string> status)
        {
            try { setup.Run(false, status); return false; }
            catch (IOException) { return true; }
        }

        [STAThread] static void Main(string[] args)
        {
            var root = Path.Combine(Path.GetFullPath(args[0]), "Test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var app = new GameSetup(root);
            Action<string> silent = delegate {};
            Check(Refuses(app, silent), "Reject empty directory");
            string data = Path.Combine(root, @"Schedule I_Data\il2cpp_data\Metadata");
            Directory.CreateDirectory(data);
            File.WriteAllText(Path.Combine(root, "Schedule I.exe"), "");
            File.WriteAllText(Path.Combine(root, "GameAssembly.dll"), "");
            File.WriteAllText(Path.Combine(root, @"Schedule I_Data\app.info"), "TVGS\nSchedule I");
            Check(Refuses(app, silent), "Reject unknown build");
            string source = Path.Combine(args[1], @"Schedule I_Data\il2cpp_data\Metadata\global-metadata.dat");
            File.Copy(source, Path.Combine(data, "global-metadata.dat"));
            Check(GameSetup.FromSelection(root) == root, "Select a folder");
            Check(GameSetup.FromSelection(Path.Combine(root, "Schedule I.exe")) == root, "Select the game EXE");
            bool rejected = false;
            try { GameSetup.FromSelection(Path.Combine(root, "GameAssembly.dll")); }
            catch (IOException) { rejected = true; }
            Check(rejected, "Reject wrong file");
            string primary = Path.Combine(root, "Steam test");
            string library = Path.Combine(root, "Library 2");
            var other = Path.Combine(library, @"steamapps\common\Test installation");
            Directory.CreateDirectory(Path.Combine(primary, "steamapps"));
            Directory.CreateDirectory(Path.Combine(other, @"Schedule I_Data\il2cpp_data\Metadata"));
            foreach (var item in new[] {"Schedule I.exe", "GameAssembly.dll", @"Schedule I_Data\app.info", @"Schedule I_Data\il2cpp_data\Metadata\global-metadata.dat"})
                File.Copy(Path.Combine(root, item), Path.Combine(other, item));
            File.WriteAllText(Path.Combine(primary, @"steamapps\libraryfolders.vdf"), "\"path\" \"" + library.Replace(@"\", @"\\") + "\"");
            File.WriteAllText(Path.Combine(library, @"steamapps\appmanifest_3164500.acf"), "\"installdir\" \"Test installation\"");
            Check(GameSetup.FindIn(new System.Collections.Generic.List<string>{primary}) == other, "Detect second library and custom installation name");
            Check(GameSetup.FindIn(new System.Collections.Generic.List<string>()) == "", "Manual fallback when libraries unavailable");
            var proxy = Path.Combine(root, "winhttp.dll");
            var mod = Path.Combine(root, @"Mods\ScheduleI.MultiplayerFix.dll");
            var loader = Path.Combine(root, "MelonLoader");
            File.WriteAllText(proxy, "existing");
            Check(Refuses(app, silent) && File.ReadAllText(proxy) == "existing", "Never replace foreign loader");
            File.Move(proxy, proxy + ".test");
            Check(Refuses(app, s => { if (s.Contains(".NET")) throw new IOException("synthetic"); })
                && !File.Exists(proxy) && !Directory.Exists(loader), "Roll back interrupted installation");
            app.Run(false, silent);
            Check(app.Installed && File.Exists(proxy) && File.Exists(Path.Combine(loader, @"Dependencies\dotnet\dotnet.exe")), "Install all components");
            DateTime stamp = File.GetLastWriteTimeUtc(mod);
            app.Run(false, silent);
            Check(stamp == File.GetLastWriteTimeUtc(mod), "Second install leaves matching DLL alone");
            app.Run(true, silent);
            Check(!app.Installed && !File.Exists(proxy), "Uninstall and disable bundled loader");
            app.Run(false, silent);
            Check(app.Installed && File.Exists(proxy), "Reactivate");
            string foreign = Path.Combine(root, @"Mods\Other.dll");
            File.WriteAllText(foreign, "other");
            app.Run(true, silent);
            Check(!app.Installed && File.Exists(proxy) && File.ReadAllText(foreign) == "other", "Preserve other mods and active loader");
            File.WriteAllText(mod, "unknown");
            Check(Refuses(app, silent) && File.ReadAllText(mod) == "unknown", "Reject unknown DLL");
            Console.WriteLine(checks + " installer checks passed");
            if (args.Length > 2)
            {
                Application.EnableVisualStyles();
                using (var window = new Window())
                using (var image = new Bitmap(window.Width, window.Height))
                {
                    window.Opacity = 0;
                    window.ShowInTaskbar = false;
                    window.Show();
                    Application.DoEvents();
                    window.DrawToBitmap(image, new Rectangle(0,0,window.Width,window.Height));
                    window.Close();
                    image.Save(args[2], System.Drawing.Imaging.ImageFormat.Png);
                }
            }
        }
    }
}
