using System.Runtime.InteropServices;
using System.Text;

namespace NockleApp;

/// <summary>Only documented Win32 calls, so Windows updates have nothing of ours to break.</summary>
public static class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }

    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr m, ref MONITORINFO i);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int t, uint flags);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr h, int cmd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
    public static string TitleOf(IntPtr h) { var s = new StringBuilder(200); GetWindowTextW(h, s, 200); return s.Length > 60 ? s.ToString(0, 58) + "..." : s.ToString(); }
    public static int ScreenW => GetSystemMetrics(0);
    public static int ScreenH => GetSystemMetrics(1);
    public static long ExStyle(IntPtr h) => GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHParseDisplayName(string name, IntPtr context, out IntPtr item, uint ask, out uint got);

    /// <summary>Windows' own list of everything in the Start menu.</summary>
    public static string AppPath(string id) => @"shell:AppsFolder\" + id;
    public static bool AppInstalled(string id)
    {
        if (id.Length == 0 || SHParseDisplayName(AppPath(id), IntPtr.Zero, out var item, 0, out _) != 0) return false;
        Marshal.FreeCoTaskMem(item);
        return true;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowW(string cls, string? name);
    public static IntPtr Find(string cls) => FindWindowW(cls, null);
    public static IntPtr Find(string cls, IntPtr after) => FindWindowExW(0, after, cls, null);
    public static string ClassOf(IntPtr h) { var s = new StringBuilder(80); GetClassNameW(h, s, 80); return s.ToString(); }
    public static void MoveTo(IntPtr h, int x, int y) => SetWindowPos(h, IntPtr.Zero, x, y, 0, 0, 0x1 | 0x4 | 0x10); // NOSIZE | NOZORDER | NOACTIVATE
    public static void PutBehind(IntPtr h, IntPtr front) => SetWindowPos(h, front, 0, 0, 0, 0, 0x1 | 0x2 | 0x10);

    const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    const long WS_CAPTION = 0xC00000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x8000000;

    /// <summary>No Alt+Tab entry, and clicking the notch doesn't steal focus from the app in use.</summary>
    public static void MakeOverlay(IntPtr h) =>
        SetWindowLongPtr(h, GWL_EXSTYLE, (IntPtr)(GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64() | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));

    /// <summary>The opposite: with a button in the taskbar and a place in Alt+Tab.</summary>
    public static void MakeOrdinary(IntPtr h) =>
        SetWindowLongPtr(h, GWL_EXSTYLE, (IntPtr)(GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64() & ~(long)(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)));

    /// <summary>Typing needs real focus, which the no-activate style would refuse.</summary>
    public static void TakeFocus(IntPtr h)
    {
        SetWindowLongPtr(h, GWL_EXSTYLE, (IntPtr)(GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64() & ~WS_EX_NOACTIVATE));
        SetForegroundWindow(h);
    }

    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint which);
    /// <summary>The one that is further down, so that something put behind it is behind all of them.</summary>
    public static IntPtr Lowest(params IntPtr[] windows)
    {
        var left = windows.Where(w => w != 0).ToHashSet();
        IntPtr h = left.FirstOrDefault();
        if (left.Count < 2) return h;
        for (IntPtr w = GetWindow(h, 0); w != 0; w = GetWindow(w, 2)) // HWNDFIRST, then HWNDNEXT
            if (left.Remove(w)) { h = w; if (left.Count == 0) break; }
        return h;
    }

    /// <summary>Among the windows below <paramref name="mine"/>, the lowest visible one that belongs to these programs. 0 if none is hidden behind it.</summary>
    public static IntPtr LowestBelow(IntPtr mine, ICollection<int> programs)
    {
        IntPtr found = 0;
        for (IntPtr w = GetWindow(mine, 2); w != 0; w = GetWindow(w, 2))
            if (IsWindowVisible(w) && GetWindowThreadProcessId(w, out int pid) != 0 && programs.Contains(pid) && GetWindowRect(w, out var r) && r.R - r.L > 60 && r.B - r.T > 40) found = w;
        return found;
    }

    [DllImport("user32.dll")] static extern IntPtr GetTopWindow(IntPtr parent);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int what, out int value, int size);
    /// <summary>All windows of other programs that can be seen, or could if nothing were in front of them. The front one comes first.</summary>
    public static List<IntPtr> Others()
    {
        var found = new List<IntPtr>();
        for (IntPtr w = GetTopWindow(0); w != 0 && found.Count < 500; w = GetWindow(w, 2))
            if (IsWindowVisible(w) && !IsOurs(w) && GetWindowRect(w, out var r) && r.R - r.L > 60 && r.B - r.T > 40 && !(DwmGetWindowAttribute(w, 14, out int hidden, 4) == 0 && hidden != 0)) found.Add(w);
        return found;
    }
    /// <summary>Whether the first one is further down than the second.</summary>
    public static bool IsBelow(IntPtr h, IntPtr other)
    {
        for (IntPtr w = GetWindow(other, 2); w != 0; w = GetWindow(w, 2)) if (w == h) return true;
        return false;
    }

    public static bool IsOurs(IntPtr h) { GetWindowThreadProcessId(h, out int pid); return pid == Environment.ProcessId; }

    /// <summary>Something of ours lies over the whole screen for a moment, and nothing may come up through it.</summary>
    public static bool Covered { get; set; }

    public static void KeepOnTop(IntPtr h)
    {
        if (!Covered && !MenuOpen) SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10); // NOSIZE | NOMOVE | NOACTIVATE
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string? name);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    /// <summary>The name of the program a window belongs to, without .exe, or nothing if it can't be told.</summary>
    public static string ProgramOf(IntPtr h)
    {
        if (h == 0 || GetWindowThreadProcessId(h, out int pid) == 0) return "";
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); return p.ProcessName; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return ""; }
    }
    /// <summary>Whether a menu is open, ours or of any app. Some apps draw their own, which is then in front and above everything else.</summary>
    public static bool MenuOpen
    {
        get
        {
            if (Menus.IsOpen) return true;
            for (IntPtr m = 0; (m = FindWindowExW(0, m, "#32768", null)) != 0;) if (IsWindowVisible(m)) return true;
            IntPtr front = GetForegroundWindow();
            if (front == 0 || (ExStyle(front) & 0x8) == 0 || !IsWindowVisible(front) || front == Taskbar.Handle) return false; // TOPMOST
            GetWindowThreadProcessId(front, out int pid);
            return pid != Environment.ProcessId;
        }
    }

    /// <summary>For tests, whose result must not depend on what is open on this PC.</summary>
    internal static bool? Covering { get; set; }

    /// <summary>True when a game, video or F11 window covers the monitor that <paramref name="self"/> is on.</summary>
    public static bool FullscreenAppInFront(IntPtr self)
    {
        IntPtr h = GetForegroundWindow();
        if (Covering is { } pretend) return pretend;
        if (h == IntPtr.Zero || h == self) return false;
        GetWindowThreadProcessId(h, out int pid);
        if (pid == Environment.ProcessId) return false; // our own Start
        var cls = new StringBuilder(64);
        GetClassNameW(h, cls, 64);
        if (cls.ToString() is "WorkerW" or "Progman" or "XamlExplorerHostIslandWindow" or "Windows.UI.Core.CoreWindow") return false;

        IntPtr mon = MonitorFromWindow(h, 2);
        if (mon != MonitorFromWindow(self, 2)) return false;
        var mi = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(mon, ref mi) || !GetWindowRect(h, out var r)) return false;
        bool covers = r.L <= mi.Monitor.L && r.T <= mi.Monitor.T && r.R >= mi.Monitor.R && r.B >= mi.Monitor.B;
        // With an auto-hidden taskbar an ordinary maximized window covers the monitor too.
        bool justMaximized = IsZoomed(h) && (GetWindowLongPtr(h, GWL_STYLE).ToInt64() & WS_CAPTION) == WS_CAPTION;
        if (!covers || justMaximized) { _covering = 0; return false; }
        // Choosing a part of the screen for a picture isn't a film: everything has to stay as it is. And whatever else is only there for a moment doesn't count.
        if (h != _covering) (_covering, _coversSince, _capture) = (h, Environment.TickCount64, ProgramOf(h) is "SnippingTool" or "ScreenClippingHost" or "ScreenSketch");
        return !_capture && Environment.TickCount64 - _coversSince >= 400;
    }
    static IntPtr _covering;
    static long _coversSince;
    static bool _capture;

    public static bool IsAlive(int pid)
    {
        IntPtr h = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (h == IntPtr.Zero) return false;
        try { return GetExitCodeProcess(h, out uint code) && code == 259; }
        finally { CloseHandle(h); }
    }
}
