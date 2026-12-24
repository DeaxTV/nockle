using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace NockleApp;

/// <summary>
/// The real Windows taskbar. It isn't changed, only told to auto-hide, so it takes up no room, and then hidden.
/// What it was set to before is written down first, so it can always be put back, even after a crash.
/// </summary>
public sealed class Taskbar(Settings settings, Func<int>? read = null, Action<int>? write = null, Action<bool>? show = null)
{
    [StructLayout(LayoutKind.Sequential)] internal struct ABD { public int Size; public IntPtr Window; public uint Message, Edge; public Native.RECT Rect; public IntPtr Param; }
    [DllImport("shell32.dll")] internal static extern IntPtr SHAppBarMessage(uint message, ref ABD d);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    internal static IntPtr Handle => Native.Find("Shell_TrayWnd");
    internal static ABD Data(IntPtr h) => new() { Size = Marshal.SizeOf<ABD>(), Window = h };

    readonly Func<int> _read = read ?? (() => { var d = Data(IntPtr.Zero); return (int)SHAppBarMessage(4, ref d); }); // ABM_GETSTATE
    readonly Action<int> _write = write ?? (s => { var d = Data(Handle); d.Param = s; SHAppBarMessage(10, ref d); }); // ABM_SETSTATE
    readonly Action<bool> _show = show ?? ShowAll;

    /// <summary>Away means only the one on our screen. The bars of the other screens stay, or come back once we left there.</summary>
    static void ShowAll(bool on)
    {
        Set(Handle, on || !Display.IsMain);
        for (IntPtr h = 0; (h = Native.Find("Shell_SecondaryTrayWnd", h)) != 0;) Set(h, on || !Display.Holds(h));
        static void Set(IntPtr h, bool there) { if (IsWindowVisible(h) != there) Native.ShowWindow(h, there ? 8 : 0); } // SHOWNA, HIDE
    }

    public void Tuck()
    {
        // After a crash the bar is still hidden by us, and the note from before is the one that counts.
        if (settings.TaskbarBefore == null) { settings.TaskbarBefore = _read(); settings.Save(); }
        _write(settings.TaskbarBefore.Value | 1);
        _show(false);
    }

    /// <summary>In case Windows brought it back by itself.</summary>
    public void KeepAway() { if (settings.TaskbarBefore != null) _show(false); }

    public void PutBack()
    {
        if (settings.TaskbarBefore is not { } before) return;
        _show(true);
        _write(before);
        settings.TaskbarBefore = null;
        settings.Save();
    }
}

/// <summary>Space along an edge of the screen that other windows keep free, asked for the way every taskbar does.</summary>
public sealed class Room(IntPtr window, uint edge)
{
    public const uint Top = 1, Bottom = 3;
    bool _on;

    public void Take(int height)
    {
        var d = Taskbar.Data(window);
        if (!_on) { d.Message = 0x8001; Taskbar.SHAppBarMessage(0, ref d); _on = true; } // ABM_NEW
        d.Edge = edge;
        var a = Display.Area;
        d.Rect = new() { L = a.L, R = a.R, T = edge == Top ? a.T : a.B - height, B = edge == Top ? a.T + height : a.B };
        Taskbar.SHAppBarMessage(2, ref d); // ABM_QUERYPOS
        if (edge == Top) d.Rect.B = d.Rect.T + height; else d.Rect.T = d.Rect.B - height;
        Taskbar.SHAppBarMessage(3, ref d); // ABM_SETPOS
    }

    public void Give()
    {
        if (!_on) return;
        var d = Taskbar.Data(window);
        Taskbar.SHAppBarMessage(1, ref d); // ABM_REMOVE
        _on = false;
    }

    public void Forget() => _on = false;
}

/// <summary>
/// When the last window is minimized or closed, Windows gives the keyboard focus to the topmost window left. That would be
/// the taskbar, even while hidden from view, and then the desktop gets no keys. So an invisible dot sits above it, gets the
/// focus instead, and passes it on to the desktop.
/// </summary>
public sealed class DesktopFocus : IDisposable
{
    readonly HwndSource _dot;

    public DesktopFocus()
    {
        _dot = new(new HwndSourceParameters("Dock focus", 1, 1)
        {
            PositionX = 0, PositionY = 0,
            WindowStyle = unchecked((int)0x80000000), // POPUP, not visible yet: showing it here would take the focus
            ExtendedWindowStyle = 0x80 | 0x8 | 0x20, // TOOLWINDOW, TOPMOST, TRANSPARENT to the mouse
            UsesPerPixelOpacity = true,
        });
        KeepOnTop();
        Native.ShowWindowAsync(_dot.Handle, 4); // SHOWNOACTIVATE
        _dot.AddHook(OnMessage);
    }

    public void KeepOnTop() => Native.KeepOnTop(_dot.Handle);
    public void Dispose() => _dot.Dispose();

    IntPtr OnMessage(IntPtr h, int m, IntPtr w, IntPtr l, ref bool handled)
    {
        if (m == 0x6 && (w & 0xFFFF) != 0) _ = PassOn(); // WM_ACTIVATE
        return IntPtr.Zero;
    }

    /// <summary>Only once Windows has finished handing it over, or it is ignored.</summary>
    async Task PassOn()
    {
        for (int i = 0; i < 10; i++)
        {
            await Task.Delay(15);
            if (_dot.IsDisposed || Native.GetForegroundWindow() != _dot.Handle) return;
            Native.SetForegroundWindow(Native.Find("Progman"));
        }
    }
}

/// <summary>The Recycle Bin, with Windows' own warnings left on.</summary>
public static class RecycleBin
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct OP { public IntPtr Window; public uint Func; public string From; public string? To; public ushort Flags; public bool Aborted; public IntPtr Names; public string? Title; }
    [StructLayout(LayoutKind.Sequential)] struct INFO { public int Size; public long Bytes, Items; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperationW(ref OP op);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBinW(string? root, ref INFO info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBinW(IntPtr h, string? root, uint flags);

    public static bool IsEmpty() { var i = new INFO { Size = Marshal.SizeOf<INFO>() }; return SHQueryRecycleBinW(null, ref i) != 0 || i.Items == 0; }

    /// <summary>No question asked for a normal move to the bin, but Windows still warns if something can't be recycled and would be deleted for good.</summary>
    public static bool Add(IntPtr window, IEnumerable<string> files)
    {
        var op = new OP { Window = window, Func = 3, From = string.Join('\0', files) + "\0\0", Flags = 0x40 | 0x10 | 0x4000 }; // ALLOWUNDO, NOCONFIRMATION, WANTNUKEWARNING
        return SHFileOperationW(ref op) == 0 && !op.Aborted;
    }

    /// <summary>Windows asks first.</summary>
    public static void Empty(IntPtr window) => SHEmptyRecycleBinW(window, null, 0);
}
