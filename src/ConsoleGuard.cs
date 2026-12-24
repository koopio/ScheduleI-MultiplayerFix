using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace MultiplayerFix;

// A click into the loader's console window starts a text selection. Windows then
// blocks every write to that console, so the next log line stops the whole game.
// On a host, everyone else loses the connection. Turn off only this selection.
public sealed partial class Mod
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security,
        uint mode, uint flags, IntPtr template);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool GetConsoleMode(SafeFileHandle console, out uint mode);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool SetConsoleMode(SafeFileHandle console, uint mode);

    private static void EnableConsoleGuard()
    {
        try
        {
            const uint readWrite = 0xC0000000, share = 3, openExisting = 3;
            using var console = CreateFileW("CONIN$", readWrite, share, IntPtr.Zero, openExisting, 0, IntPtr.Zero);
            // Without a console window there is nothing to protect.
            if (console.IsInvalid || !GetConsoleMode(console, out uint old)) return;
            uint next = JoinPolicy.WithoutSelection(old);
            if (next != old && !SetConsoleMode(console, next)) throw new InvalidOperationException();
            if (!GetConsoleMode(console, out uint now) || now != next) throw new InvalidOperationException();
            WriteInfo("Clicks in the console window cannot pause the game.");
        }
        catch { Warn("Skipped console protection. Do not click into the console window while playing."); }
    }
}
