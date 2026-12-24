using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>What the top bar looks like: the app in use on the left, the state of the PC on the right, room for the notch between.</summary>
public sealed class BarView : Grid
{
    public const double Tall = 34;
    /// <summary>Clicked, with the middle of what was clicked, so its panel can open right under it.</summary>
    public Action<double>? Apps, Network, Sound, Battery, Clock;
    public Action<double>? Scrolled;

    readonly TextBlock _app = Text(13, true), _net = Glyph(), _netFull = Glyph(), _sound = Glyph(), _percent = Text(12), _date = Text(13), _time = Text(13);
    readonly BatteryIcon _battery = new() { Margin = new(0, 0, 6, 0) };
    readonly Button _netItem, _soundItem, _batteryItem;

    public BarView()
    {
        Height = Tall;
        // Just dark enough for white text on any wallpaper.
        Background = new LinearGradientBrush(Color.FromArgb(0x8C, 0, 0, 0), Color.FromArgb(0x59, 0, 0, 0), 90);
        _app.Margin = new(18, 0, 0, 0);
        _app.HorizontalAlignment = HorizontalAlignment.Left;
        _app.MaxWidth = 420;
        _app.TextTrimming = TextTrimming.CharacterEllipsis;
        Children.Add(_app);

        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 0, 8, 0) };
        Button Add(string tip, Action<double> does, params UIElement[] parts)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var p in parts) row.Children.Add(p);
            var b = new Button { Content = row, ToolTip = tip, Style = (Style)Application.Current.Resources["BarItem"] };
            ToolTipService.SetInitialShowDelay(b, 500);
            b.Click += (_, _) => does(b.TranslatePoint(new(b.ActualWidth / 2, 0), this).X);
            right.Children.Add(b);
            return b;
        }
        var arrow = Glyph();
        arrow.Text = "\uE70D";
        arrow.FontSize = 11;
        Add("Background apps", x => Apps?.Invoke(x), arrow);
        _netItem = Add("", x => Network?.Invoke(x), new Grid { Children = { _netFull, _net } });
        _netFull.Text = "\uE701";
        _netFull.Opacity = 0.35;
        _soundItem = Add("", x => Sound?.Invoke(x), _sound);
        _soundItem.MouseWheel += (_, e) => Scrolled?.Invoke(e.Delta > 0 ? 0.02 : -0.02);
        _batteryItem = Add("", x => Battery?.Invoke(x), _battery, _percent);
        _date.Margin = new(0, 0, 9, 0);
        Add("Notifications and calendar", x => Clock?.Invoke(x), _date, _time);
        Children.Add(right);
    }

    public static string GlyphFor(int bars) => bars switch { <= 1 => "\uE872", 2 => "\uE873", 3 => "\uE874", _ => "\uE701" };
    public static string GlyphFor(Sound v) => v.Muted ? "\uE74F" : v.Level switch { <= 0 => "\uE992", < 0.34 => "\uE993", < 0.67 => "\uE994", _ => "\uE995" };

    /// <summary>Whether a window reaches into the space along the top of the screen.</summary>
    public static bool NeededBy(IEnumerable<Win> windows, int tall, Native.RECT screen) =>
        windows.Any(w => !w.Minimized && w.Where.T < screen.T + tall - 2 && w.Where.B > screen.T && w.Where.L < screen.R && w.Where.R > screen.L);

    public void ShowApp(string name) { if (_app.Text != name) { _app.Text = name; if (!Motion.Off) Motion.Fade(_app, 1, 220); } }

    public static string DateOf(DateTime now) { var c = CultureInfo.CurrentCulture; return now.ToString("ddd ", c) + now.ToString(c.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM"), c); }
    public static string GlyphFor(Net n) => !n.Online ? "\uF384" : !n.Wifi ? "\uE839" : GlyphFor(n.Bars);
    public static string NameFor(Net n) => n.Online ? $"{(n.Wifi ? "Wi-Fi" : "Cable")}: {n.Name}" : "Not connected";
    public static string NameFor(Sound v) => v.Muted ? "Muted" : $"Volume {v.Level:0%}";

    public void ShowTime(DateTime now)
    {
        var c = CultureInfo.CurrentCulture;
        string date = DateOf(now), time = now.ToString("t", c);
        if (_date.Text != date) _date.Text = date;
        if (_time.Text != time) _time.Text = time;
    }

    public void Show(Status s)
    {
        _net.Text = GlyphFor(s.Net);
        _netFull.Visibility = s.Net is { Online: true, Wifi: true } ? Visibility.Visible : Visibility.Hidden; // the missing bars, faintly
        _netItem.ToolTip = NameFor(s.Net);
        _soundItem.Visibility = s.Sound == null ? Visibility.Collapsed : Visibility.Visible;
        if (s.Sound is { } v)
        {
            _sound.Text = GlyphFor(v);
            _soundItem.ToolTip = NameFor(v);
        }
        _batteryItem.Visibility = s.Battery == null ? Visibility.Collapsed : Visibility.Visible;
        if (s.Battery is { } b)
        {
            _battery.Set(b.Percent / 100.0, b.Plugged);
            _percent.Text = b.Percent + "%";
            _batteryItem.ToolTip = b.Plugged ? "Plugged in" : "On battery";
        }
    }

    static TextBlock Text(double size, bool strong = false) => new() { FontSize = size, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Medium, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
    static TextBlock Glyph() => new() { FontFamily = (FontFamily)Application.Current.Resources["Icons"], FontSize = 15, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
}

sealed class BatteryIcon : FrameworkElement
{
    double _level = 1;
    bool _plugged;
    static readonly Pen Outline = new(new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255)), 1);
    static readonly Geometry Bolt = Geometry.Parse("M 7.2,0 L 1.4,7 L 5,7 L 3.8,12 L 9.6,5 L 6,5 Z");

    public BatteryIcon() { Width = W; Height = H; VerticalAlignment = VerticalAlignment.Center; }
    public void Set(double level, bool plugged) { if ((level, plugged) == (_level, _plugged)) return; (_level, _plugged) = (level, plugged); InvalidateVisual(); }

    public const double W = 27, H = 13;
    protected override void OnRender(DrawingContext dc) => Draw(dc, _level, _plugged);

    public static void Draw(DrawingContext dc, double level, bool plugged)
    {
        Brush fill = plugged ? new SolidColorBrush(Color.FromRgb(0x4C, 0xD9, 0x64)) : level <= 0.2 ? new SolidColorBrush(UsedBar.Colour(0.95)) : Brushes.White;
        dc.DrawRoundedRectangle(null, Outline, new(0.5, 0.5, 23, 12), 3.8, 3.8);
        dc.DrawRoundedRectangle(Outline.Brush, null, new(25, 4.2, 1.8, 4.6), 0.9, 0.9);
        dc.DrawRoundedRectangle(fill, null, new(2.5, 2.5, Math.Max(2, 19 * level), 8), 2.2, 2.2);
        if (!plugged) return;
        dc.PushTransform(new TranslateTransform(6.5, 0.5));
        dc.DrawGeometry(Brushes.White, new Pen(Brushes.Black, 1.2) { LineJoin = PenLineJoin.Round }, Bolt);
        dc.DrawGeometry(Brushes.White, null, Bolt);
        dc.Pop();
    }
}

/// <summary>
/// When the bar shows. It gives way to windows that need its space, and comes back when the mouse is pushed against the top
/// edge for a moment. Clicking there right away means something else, like a browser's tab, so then it stays away.
/// </summary>
public sealed class Reveal
{
    static readonly TimeSpan Push = TimeSpan.FromMilliseconds(220), Linger = TimeSpan.FromMilliseconds(350);
    DateTime? _since;
    bool _clicked;
    DateTime _until;
    public bool Shown { get; private set; } = true;

    /// <param name="needed">A window needs the space.</param>
    /// <param name="edge">The mouse is against the top edge.</param>
    /// <param name="over">The mouse is where the bar is, or would be.</param>
    public bool Step(DateTime now, bool needed, bool edge, bool over, bool pressed)
    {
        if (edge) { _since ??= now; _clicked |= pressed; }
        else (_since, _clicked) = (null, false);
        bool asked = _since is { } since && !_clicked && now - since >= Push;
        if (!needed || asked || (over && Shown)) _until = now + Linger;
        return Shown = now < _until;
    }
}

/// <summary>The bar along the top of the screen, and the panels that drop from it. It makes way for fullscreen games and videos.</summary>
public sealed class BarWindow : Window
{
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    readonly Settings _settings;
    readonly BarView _view = new();
    readonly TranslateTransform _move = new();
    readonly Reveal _reveal = new();
    readonly DispatcherTimer _beat = new() { Interval = TimeSpan.FromMilliseconds(500) }, _edge = new() { Interval = TimeSpan.FromMilliseconds(40) };
    readonly CancellationTokenSource _stop = new();
    IntPtr _hwnd;
    Room? _room;
    readonly PanelHost _panels;
    bool _menuOpen, _shown = true;

    /// <summary>A window reaches into the bar's space.</summary>
    public bool Needed { get; set; }

    /// <param name="toDock">Move all of this into the dock.</param>
    public BarWindow(Settings settings)
    {
        _settings = settings;
        _panels = new(settings, () => _hwnd, false);
        Title = "Top bar";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = ShowActivated = false;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Content = _view;
        Height = BarView.Tall;
        _view.RenderTransform = _move;
        _view.ContextMenu = Menu();

        _view.Apps = x => _panels.Open("apps", Left + x);
        _view.Network = x => _panels.Open("network", Left + x);
        _view.Sound = x => _panels.Open("sound", Left + x);
        _view.Battery = x => _panels.Open("battery", Left + x);
        _view.Clock = x => _panels.Open("clock", Left + x);
        _view.Scrolled = async by => { if (await Task.Run(() => Volume.Nudge(by)) is { } s && _panels.Last is { } last) Show(last with { Sound = s }); };
        _view.MouseLeftButtonDown += (_, _) => _panels.Leave(); // on the bar, but on nothing in particular
        _beat.Tick += (_, _) => Beat();
        _edge.Tick += (_, _) => Edge();
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Native.MakeOverlay(_hwnd);
            _room = new(_hwnd, Room.Top);
        };
        Display.Keep(this, () => Place());
        Loaded += (_, _) =>
        {
            Beat();
            _beat.Start();
            _edge.Start();
            _ = Status.Watch(Show, _stop.Token);
        };
        Closed += (_, _) => { _beat.Stop(); _edge.Stop(); _stop.Cancel(); _panels.Leave(); _room?.Give(); };
    }

    static int Px(double dip) => (int)Math.Round(dip * Display.Scale);
    static NotchWindow? Notch => Application.Current.Windows.OfType<NotchWindow>().FirstOrDefault(n => n.IsVisible);
    public void ShowApp(string name) => _view.ShowApp(name);
    void Show(Status s) { _view.Show(s); _panels.Show(s); }

    /// <param name="again">Explorer restarted and has forgotten the space that was kept.</param>
    public void Place(bool again = false)
    {
        _panels.Leave();
        (Left, Top, Width) = (Display.Left, Display.Top, Display.W);
        if (again) _room?.Forget();
        if (_settings.BarHides) _room?.Give(); else _room?.Take(Px(BarView.Tall));
    }

    ContextMenu Menu()
    {
        var windows = new MenuItem { Header = "Windows' quick settings" };
        windows.Click += (_, _) => Panels.QuickSettings(Px(Width - 200), Px(BarView.Tall + 6));
        var center = new MenuItem { Header = "Windows' notifications" };
        center.Click += (_, _) => Panels.Notifications();
        var settings = new MenuItem { Header = "Settings" };
        settings.Click += (_, _) => SettingsScreen.Open(_settings);
        var menu = new ContextMenu { Items = { windows, center, settings } };
        menu.Opened += (_, _) => _menuOpen = true;
        menu.Closed += (_, _) => _menuOpen = false;
        return menu;
    }

    void Edge()
    {
        if (!IsVisible || !Native.GetCursorPos(out var p)) return;
        var a = Display.Area;
        bool here = p.X >= a.L && p.X < a.R && p.Y >= a.T;
        bool edge = here && p.Y == a.T && Notch?.Covers(p.X) != true, pressed = ((GetAsyncKeyState(1) | GetAsyncKeyState(2)) & 0x8000) != 0;
        bool needed = Needed && _settings.BarHides && !_panels.IsOpen && !_menuOpen;
        bool show = _reveal.Step(DateTime.Now, needed, edge, here && p.Y < a.T + Px(BarView.Tall), pressed);
        if (show == _shown) return;
        _shown = show;
        Motion.To(_move, TranslateTransform.YProperty, show ? 0 : -BarView.Tall - 2, show ? 420 : 300, show ? 0.85 : 1);
    }

    void Beat()
    {
        _view.ShowTime(DateTime.Now);
        bool hide = Native.FullscreenAppInFront(_hwnd);
        if (hide && IsVisible) { _panels.Leave(); Hide(); }
        else if (!hide && !IsVisible) Show();
        // Always right behind the notch, never over it.
        if (Notch is { } notch) Native.PutBehind(_hwnd, new WindowInteropHelper(notch).Handle);
        else if (IsVisible) Native.KeepOnTop(_hwnd);
    }
}
