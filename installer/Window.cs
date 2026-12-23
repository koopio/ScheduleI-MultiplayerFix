using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Reflection;
using System.Runtime.InteropServices;
[assembly: AssemblyTitle("Schedule I Multiplayer Fix")]
[assembly: AssemblyProduct("Schedule I Multiplayer Fix")]
[assembly: AssemblyVersion("0.4.0.0")]

namespace ScheduleSetup
{
    internal sealed class Window : Form
    {
        static readonly Color Ink = Color.FromArgb(229,236,230);
        static readonly Color Muted = Color.FromArgb(174,190,183);
        static readonly Color Lime = Color.FromArgb(183,232,140);
        static readonly Color Slate = Color.FromArgb(48,64,59);
        static readonly Color Faded = Color.FromArgb(92,106,101);
        static readonly Color Amber = Color.FromArgb(255,176,145);
        readonly TextBox folder = new TextBox();
        readonly Button browse, install, remove, find, file;
        readonly Label status, detection;
        List<string> games = new List<string>();
        int shown;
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
            Application.Run(new Window(null));
            return 0;
        }

        Label Line(string text, int y, int height, float pts, Color color, bool bold)
        {
            var label = new Label { Text = text, AutoSize = false, UseMnemonic = false, ForeColor = color,
                Font = new Font("Segoe UI", pts, bold ? FontStyle.Bold : FontStyle.Regular) };
            label.SetBounds(30, y, 526, height);
            Controls.Add(label);
            return label;
        }

        Button ActionButton(string caption, int x, int y, int width, bool primary)
        {
            Color normal = primary ? Lime : Slate;
            var b = new Button { Text = caption, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                BackColor = normal, ForeColor = primary ? BackColor : Ink,
                Font = new Font("Segoe UI", 10, FontStyle.Bold) };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.BorderColor = Ink;
            // Flat buttons barely show the keyboard focus, and Windows darkens disabled text without changing the background.
            b.Enter += delegate { b.FlatAppearance.BorderSize = 2; };
            b.Leave += delegate { b.FlatAppearance.BorderSize = 0; };
            b.EnabledChanged += delegate { b.BackColor = b.Enabled ? normal : Faded; };
            b.SetBounds(x, y, width, 42);
            Controls.Add(b);
            return b;
        }

        // A null list means the installations registered in Steam.
        internal Window(List<string> known)
        {
            // Without this, scaling runs before any control exists and text is cut off above 100% display scale.
            SuspendLayout();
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
            Line("Beta 0.4.0    ·    Includes MelonLoader 0.7.5 and local .NET 6", 101, 28, 10, Muted, false);
            detection = Line("Game folder", 145, 24, 10, Lime, true);
            folder.Multiline = true;
            folder.SetBounds(32, 176, 520, 47);
            folder.ReadOnly = true;
            folder.AccessibleName = "Game folder";
            folder.BackColor = BackColor;
            folder.ForeColor = Ink;
            folder.BorderStyle = BorderStyle.None;
            Controls.Add(folder);
            find = ActionButton("&Find in Steam", 32, 228, 166, false);
            browse = ActionButton("&Choose folder", 210, 228, 166, false);
            file = ActionButton("Choose .&exe", 388, 228, 166, false);
            Line("You can also drop the game folder or Schedule I.exe here.", 282, 25, 9, Muted, false);
            status = Line("", 311, 93, 10, Muted, false);
            install = ActionButton("&Install mod", 32, 410, 202, true);
            remove = ActionButton("&Remove mod", 246, 410, 148, false);
            var logs = ActionButton("Open &logs", 406, 410, 148, false);
            logs.Click += delegate
            {
                // Progress stays visible while setup is working.
                Action<string> note = value => { if (!busy) { status.ForeColor = Muted; status.Text = value; } };
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ScheduleI-MultiplayerFix", "Logs");
                try
                {
                    if (Directory.Exists(dir))
                    {
                        System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\"");
                        note("Latest.log is the most recent session. Previous-1.log is the session before that.");
                    }
                    else note("No mod log yet. Launch the game first. If it fails to start, check MelonLoader\\Latest.log in the game folder.");
                }
                catch { note("Logs are in %LOCALAPPDATA%\\ScheduleI-MultiplayerFix\\Logs"); }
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
            find.Click += delegate { Discover(null); };
            AllowDrop = true;
            DragEnter += (s,e) => e.Effect = !busy && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            DragDrop += (s,e) =>
            {
                var drop = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (!busy && drop != null && drop.Length == 1) SelectGame(drop[0]);
            };
            ResumeLayout(false);
            PerformLayout();
            Discover(known);
            ActiveControl = install.Enabled ? install : browse;
        }

        // Each click on Find in Steam moves to the next installation, if there is more than one.
        void Discover(List<string> known)
        {
            string current = folder.Text;
            try { games = known ?? GameSetup.Find(); }
            catch (Exception) { games = new List<string>(); }
            shown = games.IndexOf(current) + 1;
            if (shown >= games.Count) shown = 0;
            SelectGame(games.Count == 0 ? "" : games[shown], true);
        }

        void SelectGame(string dir, bool automatic = false)
        {
            string text = "Choose the game folder or select Schedule I.exe manually.";
            bool compatible = false, installed = false;
            try
            {
                dir = GameSetup.FromSelection(dir);
                if (dir != "")
                {
                    var game = new GameSetup(dir);
                    string problem = game.Problem;
                    compatible = problem == null;
                    installed = game.Installed;
                    text = compatible ? game.Plan() : problem + (installed ? " You can still remove the mod." : "");
                }
            }
            catch (Exception ex)
            {
                dir = "";
                compatible = installed = false;
                text = GameSetup.Explain(ex);
            }
            folder.Text = dir;
            folder.SelectionLength = 0;
            remove.Enabled = installed;
            install.Enabled = compatible;
            install.Text = installed ? "&Verify and update" : "&Install mod";
            detection.Text = dir == "" ? "No game folder selected" : !compatible ? "Setup cannot install here" :
                automatic && games.Count > 1 ? "Found in Steam   /   Folder " + (shown + 1) + " of " + games.Count + "   /   Version verified" :
                automatic ? "Found in Steam   /   Game version verified" : "Game folder verified";
            detection.ForeColor = compatible ? Lime : Amber;
            status.ForeColor = Muted;
            status.Text = text + (automatic && games.Count > 1 ? " Click Find in Steam to see the next folder." : "");
        }

        void SetBusy(bool value)
        {
            busy = UseWaitCursor = value;
            find.Enabled = file.Enabled = browse.Enabled = !value;
            if (value) install.Enabled = remove.Enabled = false;
        }

        async Task Apply(bool uninstall)
        {
            if (busy) return;
            if (uninstall && MessageBox.Show(this, "Remove Multiplayer Fix? Other mods and saved worlds stay in place. A backup of the mod stays in the game folder.",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string path = folder.Text, message;
            bool finished = false;
            SetBusy(true);
            detection.ForeColor = Lime;
            detection.Text = uninstall ? "Removing…" : "Working…";
            status.ForeColor = Muted;
            status.Text = "Checking game installation…";
            try
            {
                message = await Task.Run(() => new GameSetup(path).Run(uninstall,
                    value => Invoke((Action)(() => status.Text = value))));
                finished = true;
            }
            catch (Exception ex) { message = GameSetup.Explain(ex); }
            SetBusy(false);
            SelectGame(path);
            detection.Text = finished ? "Finished" : "Setup stopped";
            detection.ForeColor = status.ForeColor = finished ? Lime : Amber;
            status.Text = message;
            ActiveControl = install.Enabled ? install : browse;
        }
    }
}
