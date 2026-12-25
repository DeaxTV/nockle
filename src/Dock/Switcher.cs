using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>Our own Alt+Tab. A quick tap goes straight to the window before; whoever holds Alt gets to see them all.</summary>
public sealed class Switcher
{
    [DllImport("user32.dll")] static extern void SwitchToThisWindow(IntPtr h, bool alt);
    [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr h);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    const int Patience = 90;

    readonly Func<List<Win>> _read;
    readonly Func<IntPtr[]> _above;
    readonly DispatcherTimer _soon = new(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(Patience) }, _watch = new() { Interval = TimeSpan.FromMilliseconds(120) };
    List<Win> _all = [];
    int _at;
    bool _on;
    SwitchScreen? _screen;
    public bool IsUp => _screen != null;
    /// <summary>The screen came or went.</summary>
    public Action Changed = () => { };

    /// <param name="read">All windows, the one in front first.</param>
    /// <param name="above">What stays in view above the screen.</param>
    public Switcher(Func<List<Win>> read, Func<IntPtr[]> above)
    {
        (_read, _above) = (read, above);
        _soon.Tick += (_, _) => Show();
        _watch.Tick += (_, _) => Watch();
    }

    /// <summary>The one in use first, then the ones used before it. Those put away come last.</summary>
    internal static (List<Win> All, int At) Line(List<Win> windows, IntPtr front, bool back)
    {
        List<Win> all = [.. windows.OrderBy(w => w.Handle == front ? 0 : w.Minimized ? 2 : 1).Take(60)];
        if (all.Count == 0) return (all, 0);
        bool inUse = all[0].Handle == front;
        return (all, back ? all.Count - 1 : inUse && all.Count > 1 ? 1 : 0);
    }

    public void Key(SwitchKey k)
    {
        if (!_on)
        {
            if (k is not (SwitchKey.Next or SwitchKey.Back)) return;
            (_all, _at) = Line(_read(), Native.GetForegroundWindow(), k == SwitchKey.Back);
            if (_all.Count == 0) return;
            _on = true;
            _soon.Start();
            _watch.Start();
            return;
        }
        switch (k)
        {
            case SwitchKey.Take: End(true); return;
            case SwitchKey.Stop: End(false); return;
        }
        Show();
        if (_screen == null) return;
        if (k == SwitchKey.Close) { Close(_at); return; }
        Go(k switch { SwitchKey.Next or SwitchKey.Right => (_at + 1) % _all.Count, SwitchKey.Back or SwitchKey.Left => (_at + _all.Count - 1) % _all.Count, _ => _screen.View.Beside(_at, k == SwitchKey.Up) });
    }

    void Go(int i) { _at = i; _screen?.View.Select(i); }

    void Show()
    {
        _soon.Stop();
        if (!_on || _screen != null) return;
        var s = _screen = new(_all, _at) { Picked = i => { _at = i; End(true); }, CloseAsked = Close, Missed = () => End(false) };
        var above = _above();
        foreach (var h in above) Native.KeepOnTop(h);
        s.Behind = () => Native.Lowest(above);
        s.Show();
        Changed();
    }

    void Close(int i) => Native.PostMessageW(_all[i].Handle, 0x10, 0, 0); // it may ask to save first, so it only goes once it is really gone

    void Watch()
    {
        if (GetAsyncKeyState(0x12) >= 0) { End(false); return; } // Alt was let go out of sight, like on the lock screen
        if (_screen == null) return;
        var now = _read().Select(w => w.Handle).ToHashSet();
        if (_all.All(w => now.Contains(w.Handle))) return;
        var at = _all[_at].Handle;
        int before = _all.Take(_at).Count(w => now.Contains(w.Handle));
        _all = [.. _all.Where(w => now.Contains(w.Handle))];
        if (_all.Count == 0) { End(false); return; }
        _at = _all.FindIndex(w => w.Handle == at) is >= 0 and var same ? same : Math.Min(before, _all.Count - 1);
        _screen.Fill(_all, _at);
    }

    void End(bool take)
    {
        if (!_on) return;
        _on = false;
        _soon.Stop();
        _watch.Stop();
        var to = _all[_at];
        if (take) SwitchTo(to.Handle);
        if (_screen is { } s) { _screen = null; s.Leave(take ? _at : -1); }
        Changed();
    }

    static async void SwitchTo(IntPtr h)
    {
        for (int i = 0; i < 3; i++)
        {
            Panels.Press(0xE8); // only who caused the last key press may choose what is in front; this key means nothing
            SwitchToThisWindow(h, true); // like Alt+Tab: also brings back what was put away, and a question that waits in front of it
            await Task.Delay(70);
            if (Native.GetForegroundWindow() is var now && (now == h || now == GetLastActivePopup(h))) return;
            if (Native.IsIconic(h)) Native.ShowWindowAsync(h, 9);
            Native.SetForegroundWindow(h);
        }
    }
}

/// <summary>One window: its app's icon, its title, and a frame that Windows paints the live picture into.</summary>
sealed class SwitchTile : Grid
{
    public const double Pad = 14, Head = 44;
    readonly Button _close;
    public Border Frame { get; }

    public SwitchTile(string title, Task<ImageSource?> icon, Rect picture, bool empty, Action pick, Action close)
    {
        Background = Brushes.Transparent;
        var small = Icon(icon, 24);
        var name = new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new(10, 0, 6, 1) };
        _close = new() { Style = (Style)Application.Current.Resources["Round"], Content = "\uE8BB", FontSize = 10, Width = 26, Height = 26, Opacity = 0 };
        _close.Click += (_, _) => close();
        DockPanel.SetDock(small, Dock.Left);
        DockPanel.SetDock(_close, Dock.Right);
        Children.Add(new DockPanel { Height = Head, Margin = new(Pad, 0, Pad - 4, 0), VerticalAlignment = VerticalAlignment.Top, Children = { small, _close, name } });
        // The big icon is only seen when there is no picture to cover it.
        Frame = new()
        {
            Width = picture.Width, Height = picture.Height, Margin = new(picture.X, picture.Y, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            CornerRadius = new(8), Background = StartTile.Tint(empty ? (byte)0x18 : (byte)0), Child = empty ? Icon(icon, Math.Min(72, picture.Height * 0.5)) : null,
        };
        Children.Add(Frame);
        MouseEnter += (_, _) => Motion.Fade(_close, 1, 120);
        MouseLeave += (_, _) => Motion.Fade(_close, 0, 120);
        MouseLeftButtonUp += (_, _) => pick();
    }

    static Image Icon(Task<ImageSource?> icon, double size)
    {
        var i = new Image { Width = size, Height = size };
        RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
        if (icon.IsCompletedSuccessfully) i.Source = icon.Result; else _ = Later();
        return i;
        async Task Later() => i.Source = await icon;
    }
}

public sealed record SwitchItem(string Title, Task<ImageSource?> Icon, Size Size);

/// <summary>All windows as large as they fit, with a light frame that glides to the chosen one.</summary>
public sealed class SwitchView : Canvas
{
    const double Side = 64, Above = 72, Below = 56, Gap = 16, Least = 44;
    /// <summary>How high a picture may get on a screen this high: a larger part of a small screen than of a large one.</summary>
    static double Most(double h) => Math.Round(150 + h * 0.12);
    readonly Border _mark = new() { CornerRadius = new(18), Background = StartTile.Tint(0x30), BorderBrush = StartTile.Tint(0xB0), BorderThickness = new(2), IsHitTestVisible = false };
    readonly Canvas _stage = new();
    List<Rect> _where = [];
    internal List<SwitchTile> Tiles { get; } = [];
    public Action<int> Picked = _ => { }, CloseAsked = _ => { };
    public Action Missed = () => { };

    public SwitchView(ImageSource? wall, double w, double h)
    {
        (Width, Height) = (w, h);
        Background = wall == null ? new SolidColorBrush(Color.FromRgb(0x1A, 0x1C, 0x24)) : new ImageBrush(wall) { Stretch = Stretch.UniformToFill };
        (_stage.Width, _stage.Height) = (w, h);
        Children.Add(_stage);
        MouseLeftButtonUp += (_, e) => { if (e.OriginalSource == this || e.OriginalSource == _stage) Missed(); };
    }

    static double Shape(Size s) => s.Width < 1 || s.Height < 1 ? 1.6 : Math.Clamp(s.Width / s.Height, 0.2, 6);
    /// <summary>How wide the place for a picture is. Very narrow and very wide windows get some room around them.</summary>
    static double Wide(Size s, double tall) => Math.Round(Math.Max(Math.Min(120, tall * 1.2), Math.Clamp(Shape(s), 0.6, 2.2) * tall));

    /// <summary>The largest size at which all of them fit, in rows of about the same length.</summary>
    /// <returns>Where each tile goes on the screen, and where the picture is inside of it.</returns>
    public static List<(Rect Tile, Rect Picture)> Fit(IReadOnlyList<Size> windows, double w, double h)
    {
        double wide = w - 2 * Side, high = h - Above - Below;
        double tall = Most(h);
        while (tall > Least && (Rows(tall, wide) is not { } r || r.Count * Tile(tall) + (r.Count - 1) * Gap > high)) tall -= 4;
        double[] each = [.. windows.Select(s => Wide(s, tall) + 2 * SwitchTile.Pad)];
        int count = Rows(tall, wide)?.Count ?? 1;
        // The narrowest limit that doesn't need another row spreads them evenly.
        double least = each.Max(), limit = wide;
        while (limit - least > 1) { double half = (limit + least) / 2; if (Rows(tall, half) is { } r && r.Count <= count) limit = half; else least = half; }
        var rows = Rows(tall, limit) ?? [windows.Count];
        var all = new List<(Rect, Rect)>();
        double y = Above + (high - rows.Count * Tile(tall) - (rows.Count - 1) * Gap) / 2;
        foreach (int n in rows)
        {
            int from = all.Count;
            double x = (w - each.Skip(from).Take(n).Sum() - (n - 1) * Gap) / 2;
            for (int i = from; i < from + n; i++)
            {
                double box = each[i] - 2 * SwitchTile.Pad, k = Math.Min(box / Shape(windows[i]), tall), pw = Math.Round(k * Shape(windows[i])), ph = Math.Round(k);
                all.Add((new(Math.Round(x), Math.Round(y), each[i], Tile(tall)), new(Math.Round(SwitchTile.Pad + (box - pw) / 2), Math.Round(SwitchTile.Head + (tall - ph) / 2), pw, ph)));
                x += each[i] + Gap;
            }
            y += Tile(tall) + Gap;
        }
        return all;

        static double Tile(double tall) => SwitchTile.Head + tall + SwitchTile.Pad;
        List<int>? Rows(double tall, double limit)
        {
            var rows = new List<int> { 0 };
            double x = 0;
            foreach (var s in windows)
            {
                double one = Wide(s, tall) + 2 * SwitchTile.Pad;
                if (one > limit) return null;
                if (x > 0 && x + Gap + one > limit) { rows.Add(0); x = 0; }
                x += (x > 0 ? Gap : 0) + one;
                rows[^1]++;
            }
            return rows;
        }
    }

    public void Fill(IReadOnlyList<SwitchItem> items, int at)
    {
        bool first = Tiles.Count == 0;
        _stage.Children.Clear();
        Tiles.Clear();
        var fit = Fit([.. items.Select(i => i.Size)], Width, Height);
        _where = [.. fit.Select(f => f.Tile)];
        _stage.Children.Add(_mark);
        for (int i = 0; i < items.Count; i++)
        {
            int n = i;
            var t = new SwitchTile(items[i].Title, items[i].Icon, fit[i].Picture, items[i].Size.Width < 1, () => Picked(n), () => CloseAsked(n)) { Width = fit[i].Tile.Width, Height = fit[i].Tile.Height };
            SetLeft(t, fit[i].Tile.X);
            SetTop(t, fit[i].Tile.Y);
            Tiles.Add(t);
            _stage.Children.Add(t);
        }
        Select(at, first);
    }

    public void Select(int i, bool at_once = false)
    {
        var r = _where[i];
        foreach (var (p, v) in new[] { (LeftProperty, r.X), (TopProperty, r.Y), (WidthProperty, r.Width), (HeightProperty, r.Height) })
            if (at_once) { _mark.BeginAnimation(p, null); _mark.SetValue(p, v); } else Motion.To(_mark, p, v, 300, 0.82, 0, (double)_mark.GetValue(p));
    }

    /// <summary>The nearest one in the row above or below, or the same if there is no such row.</summary>
    public int Beside(int i, bool up)
    {
        var from = _where[i];
        var rows = _where.Select((r, n) => (r, n)).Where(x => up ? x.r.Y < from.Y : x.r.Y > from.Y).ToList();
        if (rows.Count == 0) return i;
        double y = up ? rows.Max(x => x.r.Y) : rows.Min(x => x.r.Y), middle = from.X + from.Width / 2;
        return rows.Where(x => x.r.Y == y).MinBy(x => Math.Abs(x.r.X + x.r.Width / 2 - middle)).n;
    }
}

/// <summary>Holds the pictures over the whole screen. It never takes the focus, so the app behind doesn't notice a thing until you choose.</summary>
public sealed class SwitchScreen : FullScreen
{
    readonly SwitchView _view;
    readonly List<LivePicture> _live = [];
    readonly Stopwatch _since = Stopwatch.StartNew();
    List<Win> _all;
    int _going = -1;
    Rect _from, _to;
    bool _leaving, _moving;
    public SwitchView View => _view;
    public Action<int> Picked { set => _view.Picked = value; }
    public Action<int> CloseAsked { set => _view.CloseAsked = value; }
    public Action Missed { set => _view.Missed = value; }

    public SwitchScreen(List<Win> all, int at) : base("Windows", true)
    {
        _all = all;
        ShowActivated = false;
        Content = _view = new(Backdrop.Now(), Width, Height);
        SourceInitialized += (_, _) => Fill(all, at);
        ContentRendered += (_, _) => { if (_leaving) return; FadeIn(180); Follow(); };
        Closed += (_, _) => { Still(); Forget(); };
    }

    public void Fill(List<Win> all, int at)
    {
        Forget();
        _all = all;
        foreach (var w in all) _live.Add(new(Handle, w.Handle));
        _view.Fill([.. all.Select((w, i) => new SwitchItem(Native.TitleOf(w.Handle), AppIcons.For(w.App), _live[i].Size))], at);
        Follow();
    }

    void Forget() { foreach (var l in _live) l.Dispose(); _live.Clear(); }

    /// <param name="to">The chosen one, whose picture grows to where its window is. -1 for none.</param>
    public void Leave(int to)
    {
        if (_leaving) return;
        _leaving = true;
        if (to >= 0 && to < _live.Count && !_all[to].Minimized && _live[to].Size.Width > 0 && Place(to) is { } r)
        {
            // Registered last, so it is painted over the others.
            _live[to].Dispose();
            _live[to] = new(Handle, _all[to].Handle);
            double k = 1 / Display.Scale;
            var (w, a) = (_all[to].Where, Display.Area);
            (_from, _to, _going) = (r, new((w.L - a.L) * k, (w.T - a.T) * k, Math.Max(1, (w.R - w.L) * k), Math.Max(1, (w.B - w.T) * k)), to);
        }
        Follow();
        FadeOut(_going >= 0 ? 70 : 0, 170);
    }

    Rect? Place(int i) => _view.Tiles[i].Frame is { IsLoaded: true, ActualWidth: > 0 } f ? f.TransformToAncestor(this).TransformBounds(new(f.RenderSize)) : null;

    void Follow()
    {
        _since.Restart();
        if (_moving) return;
        _moving = true;
        CompositionTarget.Rendering += Frame;
    }
    void Still() { if (_moving) CompositionTarget.Rendering -= Frame; _moving = false; }

    void Frame(object? sender, EventArgs e)
    {
        double ms = _since.Elapsed.TotalMilliseconds;
        for (int i = 0; i < _live.Count; i++)
        {
            if (i == _going)
            {
                double p = 1 - Math.Pow(1 - Math.Clamp(ms / 200, 0, 1), 3);
                _live[i].Put(new(_from.X + (_to.X - _from.X) * p, _from.Y + (_to.Y - _from.Y) * p, _from.Width + (_to.Width - _from.Width) * p, _from.Height + (_to.Height - _from.Height) * p), 1);
            }
            else if (Place(i) is { } r) _live[i].Put(r, _going >= 0 ? 1 - ms / 90 : 1);
        }
        if (ms > 700 && !_leaving) Still(); // everything has come to rest
    }
}
