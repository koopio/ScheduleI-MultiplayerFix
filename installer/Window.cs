using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Reflection;
using System.Runtime.InteropServices;
[assembly: AssemblyTitle("Schedule I Multiplayer Fix")]
[assembly: AssemblyProduct("Schedule I Multiplayer Fix")]
[assembly: AssemblyVersion("0.3.0.0")]

namespace ScheduleSetup
{
    internal sealed class Window : Form
    {
        static readonly Color Ink = Color.FromArgb(229,236,230);
        static readonly Color Muted = Color.FromArgb(174,190,183);
        static readonly Color Lime = Color.FromArgb(183,232,140);
        static readonly Color Slate = Color.FromArgb(48,64,59);
        readonly TextBox folder = new TextBox();
        readonly Button browse, install, remove, find, file;
        readonly Label status, detection;
        bool busy;
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread] static int Main(string[] args)
        {
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length != 0)
            {
                if (args.Length == 1 && (args[0] == "--install" || args[0] == "--remove"))
                {
                    try
                    {
                        var found = GameSetup.Find();
                        if (found.Count == 0) return 2;
                        new GameSetup(found[0]).Run(args[0] == "--remove", delegate {});
                        return 0;
                    }
                    catch (Exception ex) { Console.Error.WriteLine(GameSetup.Explain(ex)); return 1; }
                }
                return 2;
            }
            Application.Run(new Window());
            return 0;
        }

        Label Line(string text, int y, int height, float pts, Color color, bool bold)
        {
            var label = new Label { Text = text, AutoSize = false, ForeColor = color,
                Font = new Font("Segoe UI", pts, bold ? FontStyle.Bold : FontStyle.Regular) };
            label.SetBounds(30, y, 526, height);
            Controls.Add(label);
            return label;
        }

        Button ActionButton(string caption, int x, int y, int width, bool primary)
        {
            var b = new Button { Text = caption, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                BackColor = primary ? Lime : Slate, ForeColor = primary ? BackColor : Ink,
                Font = new Font("Segoe UI", 10, FontStyle.Bold) };
            b.FlatAppearance.BorderSize = 0;
            b.SetBounds(x, y, width, 42);
            Controls.Add(b);
            return b;
        }

        internal Window()
        {
            Text = "Schedule I   •   Multiplayer Fix";
            AutoScaleDimensions = new SizeF(96,96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 10);
            BackColor = Color.FromArgb(21,32,29);
            ClientSize = new Size(586,486);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            ShowIcon = false;
            StartPosition = FormStartPosition.CenterScreen;
            Line("SCHEDULE I     /     0.4.7f12    •    IL2CPP", 24, 23, 9, Lime, true);
            Line("Multiplayer Fix", 45, 50, 23, Ink, true);
            Line("Beta 0.3.0    ·    Includes MelonLoader 0.7.5 and local .NET 6", 101, 28, 10, Muted, false);
            detection = Line("Game folder", 145, 24, 10, Lime, true);
            folder.Multiline = true;
            folder.SetBounds(32, 176, 520, 47);
            folder.ReadOnly = true;
            folder.TabStop = false;
            folder.BackColor = BackColor;
            folder.ForeColor = Ink;
            folder.BorderStyle = BorderStyle.None;
            Controls.Add(folder);
            find = ActionButton("Find in Steam", 32, 228, 166, false);
            browse = ActionButton("Choose folder", 210, 228, 166, false);
            file = ActionButton("Choose .exe", 388, 228, 166, false);
            Line("You can also drop the game folder or Schedule I.exe here.", 282, 25, 9, Muted, false);
            status = Line("", 329, 73, 10, Muted, false);
            install = ActionButton("Install mod", 32, 410, 202, true);
            remove = ActionButton("Remove mod", 246, 410, 148, false);
            var logs = ActionButton("Open logs", 406, 410, 148, false);
            logs.Click += delegate
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ScheduleI-MultiplayerFix", "Logs");
                try
                {
                    if (Directory.Exists(dir))
                    {
                        System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\"");
                        status.Text = "Latest.log is the most recent session. Previous-1.log is the session before that.";
                    }
                    else status.Text = "No mod log yet. Launch the game first. If it fails to start, check MelonLoader\\Latest.log in the game folder.";
                }
                catch { status.Text = "Logs are in %LOCALAPPDATA%\\ScheduleI-MultiplayerFix\\Logs"; }
            };
            install.Click += async delegate { await Apply(false); };
            remove.Click += async delegate { await Apply(true); };
            FormClosing += (s,e) => e.Cancel = busy;
            file.Click += delegate
            {
                using (var d = new OpenFileDialog { Filter = "Schedule I|Schedule I.exe", Title = "Select Schedule I.exe" })
                    if (d.ShowDialog(this) == DialogResult.OK) SelectGame(d.FileName);
            };
            browse.Click += delegate
            {
                using (var d = new FolderBrowserDialog { Description = "Select the folder containing Schedule I.exe", ShowNewFolderButton = false, SelectedPath = folder.Text })
                    if (d.ShowDialog(this) == DialogResult.OK) SelectGame(d.SelectedPath);
            };
            find.Click += delegate { Discover(); };
            AllowDrop = true;
            DragEnter += (s,e) => e.Effect = !busy && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            DragDrop += (s,e) =>
            {
                var drop = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (!busy && drop != null && drop.Length == 1) SelectGame(drop[0]);
            };
            Discover();
            ActiveControl = install.Enabled ? install : browse;
        }

        void Discover()
        {
            try
            {
                var found = GameSetup.Find();
                SelectGame(found.Count == 0 ? "" : found[0], true);
            }
            catch { SelectGame(""); }
        }

        void SelectGame(string dir, bool automatic = false)
        {
            string error = null;
            bool compatible = false;
            try
            {
                dir = GameSetup.FromSelection(dir);
                compatible = dir != "" && new GameSetup(dir).Problem == null;
            }
            catch (Exception ex) { dir = ""; error = GameSetup.Explain(ex); }
            folder.Text = dir;
            folder.SelectionLength = 0;
            status.ForeColor = Muted;
            bool exists = !String.IsNullOrEmpty(dir);
            remove.Enabled = exists && File.Exists(Path.Combine(dir, @"Mods\ScheduleI.MultiplayerFix.dll"));
            install.Enabled = compatible;
            detection.Text = !exists ? "Game not found" : !compatible ? "Unsupported game build" :
                automatic ? "Found in Steam   /   Game version verified" : "Game folder verified";
            detection.ForeColor = compatible ? Lime : Color.FromArgb(255,176,145);
            install.Text = remove.Enabled ? "Verify and update" : "Install mod";
            status.Text = !exists ? (error ?? "Choose the game folder or select Schedule I.exe manually.") :
                !compatible ? "This package supports 0.4.7f12 IL2CPP only. Installation is disabled for this build." :
                remove.Enabled ? "Mod detected. Close the game before updating or removing it. You can view the log while playing." :
                "Close the game first. Setup adds the mod and its dependencies to your game folder. It leaves saved worlds untouched.";
        }

        async Task Apply(bool uninstall)
        {
            if (busy) return;
            if (uninstall && MessageBox.Show(this, "Remove Multiplayer Fix? Other mods will stay in place.",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string path = folder.Text;
            busy = true;
            find.Enabled = file.Enabled = browse.Enabled = install.Enabled = remove.Enabled = false;
            status.ForeColor = Muted;
            status.Text = "Checking game installation…";
            string message;
            try
            {
                message = await Task.Run(() => new GameSetup(path).Run(uninstall,
                    value => Invoke((Action)(() => status.Text = value))));
                status.ForeColor = Lime;
            }
            catch (Exception ex)
            {
                message = GameSetup.Explain(ex);
                status.ForeColor = Color.FromArgb(255,176,145);
            }
            busy = false;
            find.Enabled = file.Enabled = browse.Enabled = true;
            var messageColor = status.ForeColor;
            SelectGame(path);
            status.ForeColor = messageColor;
            status.Text = message;
        }
    }
}
