using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NockleApp;

/// <summary>Pictures of a window or of the whole screen.</summary>
public static class ScreenPicture
{
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint how);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr h);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr to, int x, int y, int w, int h, IntPtr from, int fx, int fy, uint how);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out Native.RECT v, int size);
    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(in Guid id, uint f, IntPtr token, [MarshalAs(UnmanagedType.LPWStr)] out string path);

    static BitmapSource? Draw(int w, int h, Func<IntPtr, IntPtr, bool> paint)
    {
        if (w < 1 || h < 1) return null;
        IntPtr screen = GetDC(0), dc = CreateCompatibleDC(screen), map = CreateCompatibleBitmap(screen, w, h), was = SelectObject(dc, map);
        try
        {
            if (!paint(dc, screen)) return null;
            SelectObject(dc, was);
            var b = Imaging.CreateBitmapSourceFromHBitmap(map, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var plain = new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0); // what is see-through is unknown, so nothing is
            plain.Freeze();
            return plain;
        }
        finally { DeleteDC(dc); DeleteObject(map); ReleaseDC(0, screen); }
    }

    /// <summary>What is on the screen there, in pixels.</summary>
    public static BitmapSource? Of(Native.RECT r) => Draw(r.R - r.L, r.B - r.T, (dc, screen) => BitBlt(dc, 0, 0, r.R - r.L, r.B - r.T, screen, r.L, r.T, 0x40CC0020)); // with see-through windows

    /// <summary>A window by itself, also when others are in front of it. Null if it doesn't answer or is put away.</summary>
    /// <param name="wide">No wider than this, or 0 for as it is.</param>
    public static BitmapSource? Of(IntPtr window, int wide = 0)
    {
        if (Native.IsIconic(window) || IsHungAppWindow(window) || !Native.GetWindowRect(window, out var all)) return null;
        if (DwmGetWindowAttribute(window, 9, out var seen, 16) != 0) seen = all; // without the invisible edge around it
        if (Draw(all.R - all.L, all.B - all.T, (dc, _) => PrintWindow(window, dc, 2)) is not { } b) return null;
        int l = Math.Clamp(seen.L - all.L, 0, b.PixelWidth - 1), t = Math.Clamp(seen.T - all.T, 0, b.PixelHeight - 1);
        BitmapSource part = new CroppedBitmap(b, new(l, t, Math.Min(seen.R - seen.L, b.PixelWidth - l), Math.Min(seen.B - seen.T, b.PixelHeight - t)));
        if (wide > 0 && part.PixelWidth > wide) { double k = (double)wide / part.PixelWidth; part = new TransformedBitmap(part, new ScaleTransform(k, k)); }
        part = new WriteableBitmap(part); // so that the large one can go
        part.Freeze();
        return Blank(part) ? null : part;
    }

    /// <summary>Some windows give nothing but black, like one that was never drawn yet, or a protected film.</summary>
    static bool Blank(BitmapSource b)
    {
        var line = new byte[b.PixelWidth * 4];
        for (int y = 0; y < b.PixelHeight; y += Math.Max(1, b.PixelHeight / 60))
        {
            b.CopyPixels(new(0, y, b.PixelWidth, 1), line, line.Length, 0);
            for (int i = 0; i < line.Length; i++) if (i % 4 != 3 && line[i] != 0) return false;
        }
        return true;
    }

    /// <summary>The window as it is on the screen, with whatever is in front of it.</summary>
    static BitmapSource? Seen(IntPtr window) => DwmGetWindowAttribute(window, 9, out var r, 16) == 0 || Native.GetWindowRect(window, out r) ? Of(r) : null;

    /// <summary>Where Windows keeps screenshots itself. The notch notices everything that comes there.</summary>
    static string Folder
    {
        get
        {
            string path = SHGetKnownFolderPath(new("b7bede81-df94-4682-a7d8-57a52620b86f"), 0, 0, out string p) == 0 ? p : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
            return Directory.CreateDirectory(path).FullName;
        }
    }

    /// <summary>Saves a picture of this window, or of the whole screen for 0, and copies it.</summary>
    public static async Task Keep(IntPtr window)
    {
        try
        {
            var area = Display.Area;
            var b = await Task.Run(() =>
            {
                var picture = window != 0 ? Of(window) ?? Seen(window) : Of(area);
                if (picture != null) Save(picture, Path.Combine(Folder, $"Screenshot {DateTime.Now:yyyy-MM-dd HHmmss}.png"));
                return picture;
            });
            if (b != null) Clipboard.SetImage(b); else Log.Write("There was nothing to take a picture of");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException) { Log.Write("Screenshot: " + ex.Message); }
    }

    internal static void Save(BitmapSource b, string path)
    {
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(b) } };
        using var f = File.Create(path);
        png.Save(f);
    }
}

/// <summary>The pixels around the mouse, large, with the colour of the middle one below them.</summary>
sealed class Magnifier : FrameworkElement
{
    const int Around = 5;
    const double Cell = 13, R = (2 * Around + 1) * Cell / 2;
    readonly BitmapSource _all;
    readonly double _scale;
    int _x = -1, _y = -1;
    public Color Colour { get; private set; }
    public string Said { get; private set; } = "";

    public Magnifier(BitmapSource all, double scale)
    {
        (_all, _scale, IsHitTestVisible) = (all, scale, false);
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
    }

    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    /// <param name="p">In the units of the window.</param>
    public void At(Point p)
    {
        int x = Math.Clamp((int)(p.X * _scale), 0, _all.PixelWidth - 1), y = Math.Clamp((int)(p.Y * _scale), 0, _all.PixelHeight - 1);
        if ((x, y) == (_x, _y)) return;
        (_x, _y) = (x, y);
        var one = new byte[4];
        _all.CopyPixels(new(x, y, 1, 1), one, 4, 0);
        Colour = Color.FromRgb(one[2], one[1], one[0]);
        Said = Hex(Colour);
        InvalidateVisual();
    }
    public void Say(string s) { Said = s; InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        if (_x < 0) return;
        var c = new Point((_x + 0.5) / _scale, (_y + 0.5) / _scale);
        dc.DrawEllipse(Skin.Dark["Face"], null, c, R + 5, R + 5);
        dc.PushClip(new EllipseGeometry(c, R, R));
        int l = Math.Max(0, _x - Around), t = Math.Max(0, _y - Around), r = Math.Min(_all.PixelWidth, _x + Around + 1), b = Math.Min(_all.PixelHeight, _y + Around + 1);
        dc.DrawImage(new CroppedBitmap(_all, new(l, t, r - l, b - t)), new(c.X - R + (l - _x + Around) * Cell, c.Y - R + (t - _y + Around) * Cell, (r - l) * Cell, (b - t) * Cell));
        dc.Pop();
        dc.DrawEllipse(null, new(Skin.Dark["Rim"], 1), c, R + 5, R + 5);
        var middle = new Rect(c.X - Cell / 2, c.Y - Cell / 2, Cell, Cell);
        dc.DrawRoundedRectangle(null, new(Skin.Dark["Face"], 3.5), middle, 3, 3);
        dc.DrawRoundedRectangle(null, new(Skin.Dark["Strong"], 1.8), middle, 3, 3);

        var words = new FormattedText(Said, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 13.5, Skin.Dark["Text"], VisualTreeHelper.GetDpi(this).PixelsPerDip);
        // Above the lens when there is no room below it.
        double wide = words.Width + 50, tall = 34, y = c.Y + R + 14 + tall > ActualHeight ? c.Y - R - 14 - tall : c.Y + R + 14, x = Math.Clamp(c.X - wide / 2, 8, Math.Max(8, ActualWidth - wide - 8));
        dc.DrawRoundedRectangle(Skin.Dark["Face"], new(Skin.Dark["Rim"], 1), new(x, y, wide, tall), tall / 2, tall / 2);
        dc.DrawEllipse(new SolidColorBrush(Colour), new(Skin.Dark["Rim"], 1), new(x + 18, y + tall / 2), 8, 8);
        dc.DrawText(words, new(x + 34, y + (tall - words.Height) / 2));
    }
}

/// <summary>A still picture of the screen under a lens. A click copies the colour in its middle, Esc or a right-click leaves it.</summary>
public sealed class ColourPicker : FullScreen
{
    static ColourPicker? _open;
    internal static ColourPicker? Now => _open;
    readonly Magnifier _lens;
    readonly IntPtr _before = Native.GetForegroundWindow();
    bool _done;

    public static void Open()
    {
        if (_open != null || ScreenPicture.Of(Display.Area) is not { } all) return;
        _open = new(all);
        _open.Show();
    }

    ColourPicker(BitmapSource all) : base("Pick a colour", true)
    {
        _lens = new(all, Display.Scale);
        var still = new Image { Source = all, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(still, BitmapScalingMode.NearestNeighbor);
        Content = new Grid { Children = { still, _lens } };
        Cursor = Cursors.None;
        Native.Covered = true; // the notch and the dock are on the picture already
        ContentRendered += (_, _) => { FadeIn(60); Native.TakeFocus(Handle); Focus(); _lens.At(Mouse.GetPosition(this)); };
        MouseMove += (_, e) => { if (!_done) _lens.At(e.GetPosition(this)); };
        MouseLeftButtonUp += (_, e) => { _lens.At(e.GetPosition(this)); Take(); };
        MouseRightButtonUp += (_, _) => Leave();
        PreviewKeyDown += (_, e) => { if (e.Key is Key.Escape) Leave(); else if (e.Key is Key.Enter or Key.Space) Take(); };
        Deactivated += (_, _) => Leave();
        Closed += (_, _) => { Native.Covered = false; _open = null; };
    }

    async void Take()
    {
        if (_done) return;
        _done = true;
        try { Clipboard.SetDataObject(Magnifier.Hex(_lens.Colour), true); _lens.Say("Copied"); }
        catch (COMException ex) { Log.Write("Copy: " + ex.Message); _lens.Say("Couldn't copy"); }
        await Task.Delay(700);
        Leave();
    }

    bool _leaving;
    internal void Leave()
    {
        if (_leaving) return;
        _leaving = _done = true;
        if (Native.GetForegroundWindow() == Handle && _before != 0) Native.SetForegroundWindow(_before);
        FadeOut(0, 120);
    }
}
