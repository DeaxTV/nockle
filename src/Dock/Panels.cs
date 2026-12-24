using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NockleApp;

/// <summary>
/// Opens Windows' own Start menu and panels the way the keyboard does, which works without a taskbar in view.
/// Windows slides them up from the bottom of the screen. Here they are moved while they do, so they come down from the
/// bar instead, right under what was clicked. If Windows ever changes them, they simply open where Windows puts them.
/// </summary>
public static class Panels
{
    internal const byte Win = 0x5B, Enter = 0x0D, Esc = 0x1B;
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, IntPtr extra);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowRgnBox(IntPtr h, out Native.RECT r);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();

    internal static void Press(params byte[] keys)
    {
        foreach (byte k in keys) keybd_event(k, 0, 0, KeyListener.Ours);
        foreach (byte k in keys.Reverse()) keybd_event(k, 0, 2, KeyListener.Ours);
    }

    public static void Start() => Press(Win);
    public static void StartMenuTools() => Press(Win, (byte)'X');
    public static void Notifications() => Press(Win, (byte)'N');

    /// <summary>Where Windows itself puts them.</summary>
    public static void QuickSettings() => Press(Win, (byte)'A');

    static IntPtr Quick => Native.Find("ControlCenterWindow");
    static bool InUse(IntPtr h) => h != IntPtr.Zero && IsWindowVisible(h) && Native.GetForegroundWindow() == h;

    /// <summary>Wi-Fi, sound, brightness and the like, with its middle at x and its top at y, in pixels.</summary>
    public static void QuickSettings(int x, int y)
    {
        bool open = InUse(Quick);
        _closing = open; // it keeps the focus until it is gone, so this is the only early sign
        Press(Win, (byte)'A');
        if (!open) Task.Run(() => Guarded("Quick settings", () => DropQuick(x, y)));
    }

    static volatile bool _closing;

    static void DropQuick(int x, int y)
    {
        if (!Until(() => InUse(Quick))) return;
        IntPtr q = Quick;
        if (!Native.GetWindowRect(q, out var r)) return;
        // A tall window of which only the lower part is the panel. How much depends on the page, and on whether music plays.
        int Hidden() => GetWindowRgnBox(q, out var part) > 1 ? part.T : 0;
        if (Hidden() == 0) return;
        int left = Beside(x, r.R - r.L), tall = r.B - r.T, hidden = 0;
        // Always a little behind Windows' own upward slide, so what you see only ever moves down.
        Animate(320, p => Native.MoveTo(q, left, y - (hidden = Hidden()) - (int)((tall - hidden) * Math.Pow(1 - p, 3.5))), () => !_closing);

        for (int i = 0; InUse(q) && !_closing; i++)
        {
            Thread.Sleep(10);
            if (i % 6 != 0 || Hidden() is var now && (now == hidden || now == 0)) continue;
            int from = hidden;
            Animate(140, p => Native.MoveTo(q, left, y - now - (int)((from - now) * Math.Pow(1 - p, 3))));
            hidden = now;
        }
        Animate(170, p => Native.MoveTo(q, left, y - hidden - (int)((tall - hidden + y) * Math.Pow(p, 3))), () => IsWindowVisible(q));
    }

    /// <summary>The left edge that puts something this wide under x without leaving the screen.</summary>
    static int Beside(int x, int wide) => Math.Clamp(x - wide / 2, 0, Math.Max(0, Native.ScreenW - wide));

    /// <summary>One step for every picture the screen shows.</summary>
    static void Animate(int ms, Action<double> step, Func<bool>? still = null)
    {
        var time = Stopwatch.StartNew();
        for (double p = 0; p < 1 && still?.Invoke() != false;)
        {
            p = Math.Min(1, time.Elapsed.TotalMilliseconds / ms);
            step(p);
            if (DwmFlush() != 0) Thread.Sleep(8);
        }
    }

    internal static bool Until(Func<bool> done)
    {
        for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < 700; Thread.Sleep(1)) if (done()) return true;
        return false;
    }

    internal static void Guarded(string what, Action a) { try { a(); } catch (Exception ex) { Log.Write($"{what}: {ex.Message}"); } }
}
