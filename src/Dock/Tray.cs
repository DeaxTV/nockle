using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NockleApp;

public record TrayItem(string Name, ImageSource? Icon);

/// <summary>
/// The background apps. Only Windows' own list knows them all, and it has to be open to be asked. So it is opened out of
/// sight above the screen, read, and used to pass clicks on. It closes by itself as soon as something else is clicked.
/// </summary>
public static class Tray
{
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, in BMI info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [StructLayout(LayoutKind.Sequential)] struct BMI { public int Size, W, H; public short Planes, Bits; public int Compression, ImageSize, X, Y, Used, Important, Mask; }

    [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtrW(IntPtr h, int i);
    [DllImport("user32.dll")] static extern IntPtr SetWindowLongPtrW(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);

    const int ExStyle = -20;
    static int Away => Display.OutOfSight;
    static List<AutomationElement> _items = [];
    static IntPtr _before;
    static IntPtr List => Native.Find(Display.Is11 ? "TopLevelWindowForOverflowXamlIsland" : "NotifyIconOverflowWindow");
    public static bool IsOpen => Panels.IsWindowVisible(List);

    /// <summary>Opening and closing take turns: closing gives the focus back for a while, and would take it from an opening one.</summary>
    static readonly object _turn = new();
    static int _opening;

    /// <summary>Opens the real list out of sight. False when Windows doesn't play along.</summary>
    public static bool Open()
    {
        Interlocked.Increment(ref _opening);
        try
        {
            lock (_turn)
            {
                if (IsOpen) return true;
                IntPtr front = Native.GetForegroundWindow();
                if (front != 0 && front != Taskbar.Handle && front != List) _before = front;
                if (TryOpen() || TryOpen()) return true; // the focus may still have been on its way somewhere
                GiveBack(1);
                return false;
            }
        }
        finally { Interlocked.Decrement(ref _opening); }
    }

    static bool TryOpen()
    {
        Panels.Press(Panels.Win, (byte)'B');
        // Enter must only ever reach the taskbar, never the app being used.
        if (!Panels.Until(() => Native.GetForegroundWindow() == Taskbar.Handle)) { Log.Write("Background apps: the taskbar didn't take the focus"); return false; }
        Thread.Sleep(60);
        if (Native.GetForegroundWindow() != Taskbar.Handle) return false;
        Panels.Press(Panels.Enter);
        if (!Panels.Until(() => IsOpen)) { Log.Write("Background apps: the list didn't open"); return false; }
        Native.MoveTo(List, 0, Away);
        return true;
    }

    /// <summary>Windows 10's list is another kind of window, which is shown as it is, over the dock.</summary>
    public static void ShowTheirs(int middle, int bottom)
    {
        if (IsOpen) { Close(() => true); return; }
        if (Open() && Native.GetWindowRect(List, out var r)) Native.MoveTo(List, Math.Clamp(middle - (r.R - r.L) / 2, Display.Area.L, Math.Max(Display.Area.L, Display.Area.R - (r.R - r.L))), bottom - (r.B - r.T));
    }

    /// <summary>Names and pictures of what is in it now.</summary>
    public static List<TrayItem> Read()
    {
        IntPtr h = List;
        var found = new List<AutomationElement>();
        void Search(AutomationElement e)
        {
            for (var c = TreeWalker.RawViewWalker.GetFirstChild(e); c != null; c = TreeWalker.RawViewWalker.GetNextSibling(c))
                if (c.Current.AutomationId == "NotifyItemIcon") found.Add(c); else Search(c);
        }
        Search(AutomationElement.FromHandle(h));
        _items = found;
        var whole = Photo(h);
        Native.GetWindowRect(h, out var at);
        return [.. found.Select(e => new TrayItem(e.Current.Name.Trim(), whole == null ? null : Cut(whole, e.Current.BoundingRectangle, at)))];
    }

    static readonly object _clicking = new();

    /// <summary>
    /// For a menu Windows moves the mouse onto the icon, and apps open their menus and windows there. So for the moment of
    /// the click the hidden icon goes exactly under the mouse, see-through and not in the way of it.
    /// </summary>
    public static void Click(int i, bool menu)
    {
        lock (_clicking)
        {
            IntPtr list = List;
            if (i < 0 || i >= _items.Count || !IsOpen || !Native.GetCursorPos(out var p) || !Native.GetWindowRect(list, out var at)) return;
            var icon = _items[i].Current.BoundingRectangle;
            long style = GetWindowLongPtrW(list, ExStyle);
            string name = _items[i].Current.Name.Trim();
            var aim = Aim(name, p, Display.MainScale);
            SetWindowLongPtrW(list, ExStyle, (IntPtr)(style | 0x80000 | 0x20)); // LAYERED | TRANSPARENT
            try
            {
                if (!SetLayeredWindowAttributes(list, 0, 0, 2)) { Log.Write("Background apps: the list can't be made see-through"); return; } // ALPHA
                Native.MoveTo(list, at.L + aim.X - (int)Math.Round(icon.X + icon.Width / 2), at.T + aim.Y - (int)Math.Round(icon.Y + icon.Height / 2));
                if (!menu) ((InvokePattern)_items[i].GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                else
                {
                    _items[i].SetFocus();
                    Thread.Sleep(30);
                    if (Native.GetForegroundWindow() == list) Panels.Press(0x5D); // the menu key asks the app for its menu
                }
                // Some apps ask where their icon is only once they get to it.
                for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < (menu ? 700 : 400) && !Answered(list); Thread.Sleep(10)) { }
                Thread.Sleep(100);
                IntPtr m = Native.Find("#32768");
                if (menu && Panels.IsWindowVisible(m) && Native.GetWindowRect(m, out var r) && (p.X < r.L - 12 || p.X > r.R + 12 || p.Y < r.T - 12 || p.Y > r.B + 12))
                    Log.Write($"Background apps: a menu opened at {r.L},{r.T} instead of at the mouse ({p.X},{p.Y}): {name}");
            }
            finally
            {
                Native.MoveTo(list, at.L, Away);
                SetWindowLongPtrW(list, ExStyle, (IntPtr)style);
            }
        }
    }

    /// <summary>The app's menu or window is there.</summary>
    static bool Answered(IntPtr list)
    {
        if (Panels.IsWindowVisible(Native.Find("#32768"))) return true;
        IntPtr front = Native.GetForegroundWindow();
        return front != 0 && front != list && front != Taskbar.Handle && Panels.IsWindowVisible(front);
    }

    /// <summary>
    /// Where the icon has to be for the menu to open at the mouse. One icon, that of NVIDIA's list of programs,
    /// multiplies the place it is given by the screen's scaling once too often.
    /// </summary>
    internal static Native.POINT Aim(string name, Native.POINT mouse, double scale) =>
        name.StartsWith("NVIDIA") && name.Contains('(') ? new() { X = (int)Math.Round(mouse.X / scale), Y = (int)Math.Round(mouse.Y / scale) } : mouse;

    /// <param name="really">Asked when it is its turn: by then somebody may want it open again.</param>
    public static void Close(Func<bool> really)
    {
        lock (_turn)
        {
            if (!really()) return;
            if (IsOpen && Native.GetForegroundWindow() == List) Panels.Press(Panels.Esc);
            Panels.Until(() => !IsOpen);
            GiveBack(0);
        }
    }

    /// <summary>Closing it leaves the focus on the hidden taskbar, so typing would go nowhere.</summary>
    /// <param name="opening">Stops when more than this many want to open it.</param>
    static void GiveBack(int opening)
    {
        // Windows moves the focus there a moment after the list is gone, sometimes twice, so once isn't enough.
        IntPtr to = _before != 0 && _before != Taskbar.Handle ? _before : Native.Find("Progman");
        int nobody = 0;
        for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < 700 && !IsOpen && to != 0 && Volatile.Read(ref _opening) <= opening; Thread.Sleep(15))
        {
            IntPtr now = Native.GetForegroundWindow();
            nobody = now == 0 ? nobody + 1 : 0; // for a moment that is normal, also when the user just clicked another app
            if ((now == Taskbar.Handle || nobody >= 5) && !Native.SetForegroundWindow(to))
                Panels.Press(0xE8); // refused to whoever didn't cause the last key press, so cause one: this key means nothing
        }
    }

    static BitmapSource? Photo(IntPtr h)
    {
        if (!Native.GetWindowRect(h, out var r) || r.R <= r.L || r.B <= r.T) return null;
        int w = r.R - r.L, t = r.B - r.T;
        IntPtr dc = CreateCompatibleDC(0), bmp = CreateDIBSection(dc, new BMI { Size = 40, W = w, H = -t, Planes = 1, Bits = 32 }, 0, out IntPtr bits, 0, 0), was = SelectObject(dc, bmp);
        try { return PrintWindow(h, dc, 2) ? BitmapSource.Create(w, t, 96, 96, PixelFormats.Bgr32, null, bits, w * t * 4, w * 4) : null; } // RENDERFULLCONTENT
        finally { SelectObject(dc, was); DeleteObject(bmp); DeleteDC(dc); }
    }

    /// <summary>The icon in the middle of its button, with the list's flat background made see-through.</summary>
    static BitmapSource? Cut(BitmapSource whole, Rect button, Native.RECT list)
    {
        int side = (int)Math.Round(16.0 * Display.MainScale) + 2;
        int x = (int)Math.Round(button.X + button.Width / 2 - list.L - side / 2.0), y = (int)Math.Round(button.Y + button.Height / 2 - list.T - side / 2.0);
        if (x < 1 || y < 1 || x + side >= whole.PixelWidth || y + side >= whole.PixelHeight) return null;
        var px = new byte[side * side * 4];
        whole.CopyPixels(new(x, y, side, side), px, side * 4, 0);
        var back = new byte[4];
        whole.CopyPixels(new(x - 1, y - 1, 1, 1), back, 4, 0);
        for (int i = 0; i < px.Length; i += 4)
        {
            int far = Math.Max(Math.Abs(px[i] - back[0]), Math.Max(Math.Abs(px[i + 1] - back[1]), Math.Abs(px[i + 2] - back[2])));
            px[i + 3] = (byte)Math.Min(255, far * 6);
        }
        var icon = BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgra32, null, px, side * 4);
        icon.Freeze();
        return icon;
    }
}
