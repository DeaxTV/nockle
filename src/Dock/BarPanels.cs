using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>What one icon of the top bar opens.</summary>
public abstract class BarPage : StackPanel
{
    public Action Done = () => { };
    /// <summary>It moves the keyboard focus around itself, so a change of focus doesn't mean the user went elsewhere.</summary>
    public virtual bool MovesFocus => false;
    public virtual bool Over => false;
    public virtual void Start() { }
    public virtual void Stop() { }
    public virtual void Show(Status s) { }

    protected static Brush Res(string name) => (Brush)Application.Current.Resources[name];

    protected static TextBlock Text(string s, double size = 13, bool strong = false, bool dim = false) => new()
    {
        Text = s, FontSize = size, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, Foreground = Res(dim ? "Dim" : "Text"),
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
    };
    protected static TextBlock Glyph(string s, double size = 16, bool dim = false)
    {
        var t = Text(s, size, false, dim);
        t.FontFamily = (FontFamily)Application.Current.Resources["Icons"];
        t.TextTrimming = TextTrimming.None;
        t.HorizontalAlignment = HorizontalAlignment.Center;
        return t;
    }

    /// <summary>One line to click: something small on the left, words, something small on the right.</summary>
    protected static Button Row(UIElement? left, UIElement words, UIElement? right, Action does)
    {
        var line = new DockPanel();
        if (left != null) { var box = new Grid { Width = 24, Margin = new(0, 0, 12, 0), Children = { left } }; DockPanel.SetDock(box, Dock.Left); line.Children.Add(box); }
        if (right != null) { DockPanel.SetDock(right, Dock.Right); if (right is FrameworkElement { Margin.Left: 0 } r) r.Margin = new(10, 0, 0, 0); line.Children.Add(right); }
        line.Children.Add(words);
        var b = new Button { Content = line, Style = (Style)Application.Current.Resources["PanelRow"] };
        b.Click += (_, _) => does();
        return b;
    }

    protected void Settings(string text, string page)
    {
        Children.Add(new Border { Height = 1, Background = Res("CardHover"), Margin = new(10, 8, 10, 6) });
        Children.Add(Row(null, Text(text, dim: true), null, () => { Go(page); Done(); }));
    }

    protected static void Go(string what)
    {
        try { Process.Start(new ProcessStartInfo(what) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Log.Write($"Couldn't open {what}: {ex.Message}"); }
    }

    /// <summary>Runs a slow thing in the background; if it fails, that is only written down.</summary>
    protected static async Task<T?> Ask<T>(string what, Func<T> f)
    {
        try { return await Task.Run(f); }
        catch (Exception ex) { Log.Write($"{what}: {ex.Message}"); return default; }
    }
}

/// <summary>A thick slider with its icon inside, like the ones on a Mac.</summary>
public sealed class Slide : FrameworkElement
{
    static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(Slide), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public Action<double> Moved = _ => { };
    double _value;
    string _glyph = "";

    public Slide() { Height = 32; Cursor = Cursors.Hand; }

    /// <summary>What it really is now. Ignored while the user is holding it.</summary>
    public void Set(double value, string glyph)
    {
        if (_glyph != glyph) { _glyph = glyph; InvalidateVisual(); }
        if (IsMouseCaptured || Math.Abs(value - _value) < 0.004) return;
        _value = value;
        if (IsLoaded) Motion.To(this, ShownProperty, value, 260); else { BeginAnimation(ShownProperty, null); SetValue(ShownProperty, value); }
    }

    void To(double value)
    {
        value = Math.Round(Math.Clamp(value, 0, 1), 2);
        if (value == _value) return;
        _value = value;
        BeginAnimation(ShownProperty, null);
        SetValue(ShownProperty, value);
        Moved(value);
    }
    void Follow(MouseEventArgs e) => To((e.GetPosition(this).X - ActualHeight / 2) / (ActualWidth - ActualHeight));
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { CaptureMouse(); Follow(e); e.Handled = true; }
    protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) Follow(e); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
    protected override void OnMouseWheel(MouseWheelEventArgs e) => To(_value + (e.Delta > 0 ? 0.04 : -0.04));

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, fill = h + (w - h) * (double)GetValue(ShownProperty);
        dc.DrawRoundedRectangle((Brush)FindResource("Track"), null, new(0, 0, w, h), h / 2, h / 2);
        dc.DrawRoundedRectangle((Brush)FindResource("Strong"), null, new(0, 0, fill, h), h / 2, h / 2);
        var icon = new FormattedText(_glyph, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface((FontFamily)Application.Current.Resources["Icons"], FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 15, (Brush)FindResource("OnStrong"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(icon, new((h - icon.Width) / 2 + 1, (h - icon.Height) / 2));
    }
}

/// <summary>The volume, and where the sound comes out.</summary>
public sealed class SoundPage : BarPage
{
    readonly Slide _slide = new() { Margin = new(4, 4, 4, 8) };
    readonly StackPanel _outputs = new();

    public SoundPage()
    {
        Width = 290;
        _slide.Moved = v => Volume.Set(v);
        Children.Add(_slide);
        Children.Add(_outputs);
        Settings("Sound settings", "ms-settings:sound");
    }

    public override async void Start() => ShowOutputs(await Ask("Sound outputs", Volume.Outputs) ?? []);
    public override void Show(Status s) { if (s.Sound is { } v) _slide.Set(v.Muted ? 0 : v.Level, BarView.GlyphFor(v)); }

    public void ShowOutputs(List<Output> all)
    {
        _outputs.Children.Clear();
        foreach (var o in all)
        {
            // Two that are both called Speakers are told apart by who made them.
            string name = all.Count(x => x.Name == o.Name) > 1 || o.Name.Length == 0 ? o.Maker : o.Name;
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Text(name, strong: o.Now) } };
            if (name != o.Maker) { var by = Text(o.Maker, 11.5, dim: true); by.Margin = new(0, 1, 0, 0); words.Children.Add(by); }
            _outputs.Children.Add(Row(Glyph(o.OnEars ? "\uE7F6" : "\uE7F5", 16, !o.Now), words, o.Now ? Glyph("\uE73E", 13) : null, async () =>
            {
                if (o.Now) return;
                if (!await Task.Run(() => Volume.SendTo(o.Id))) { Go("ms-settings:sound"); Done(); return; }
                ShowOutputs([.. all.Select(x => x with { Now = x.Id == o.Id })]);
            }));
        }
    }
}

/// <summary>Wi-Fi and Bluetooth switches, and the networks nearby.</summary>
public sealed class NetworkPage : BarPage
{
    readonly PadTile _wifi = new("\uE701", "Wi-Fi"), _bluetooth = new("\uE702", "Bluetooth");
    readonly StackPanel _networks = new() { Margin = new(0, 8, 0, 0) };
    readonly DispatcherTimer _again = new() { Interval = TimeSpan.FromSeconds(2.5) };
    string _joining = "";
    DateTime _joiningUntil;
    Net _net = new(false, false, 0, "");
    List<WifiNetwork>? _found = [];
    bool? _on;

    public NetworkPage()
    {
        Width = 290;
        var tiles = new Grid { ColumnDefinitions = { new(), new() { Width = new(8) }, new() }, Children = { _wifi, _bluetooth } };
        Grid.SetColumn(_bluetooth, 2);
        Children.Add(tiles);
        Children.Add(_networks);
        Settings("Network settings", "ms-settings:network");
        _wifi.Click += (_, _) => Switch(_wifi, RadioKind.Wifi);
        _bluetooth.Click += (_, _) => Switch(_bluetooth, RadioKind.Bluetooth);
        _again.Tick += (_, _) => Look();
    }

    async void Switch(PadTile t, RadioKind kind)
    {
        if (t.On is not { } was) return;
        t.On = !was; // answers right away, and is corrected if Windows refuses
        await Ask($"Switching {kind}", () => { Radios.Turn(kind, !was); return true; });
        t.On = await Ask(kind.ToString(), () => Radios.IsOn(kind));
        Look();
    }

    public override void Start()
    {
        _ = Ask("Wi-Fi", () => { Wifi.LookAround(); return true; });
        Look();
        _again.Start();
    }
    public override void Stop() => _again.Stop();

    async void Look()
    {
        var (found, wifi, bluetooth) = await Ask("Wi-Fi", () => (Wifi.Nearby(), Radios.IsOn(RadioKind.Wifi), Radios.IsOn(RadioKind.Bluetooth)));
        ShowAll(found, wifi, bluetooth);
    }

    public override void Show(Status s) { if (_net != s.Net) { _net = s.Net; ShowAll(_found, _on, _bluetooth.On); } }

    public void ShowAll(List<WifiNetwork>? found, bool? wifi, bool? bluetooth)
    {
        (_found, _on) = (found, wifi);
        _wifi.On = wifi;
        _bluetooth.On = bluetooth;
        _networks.Children.Clear();
        if (_net is { Online: true, Wifi: false }) _networks.Children.Add(Row(Glyph("\uE839"), Text("Cable", strong: true), Glyph("\uE73E", 13), () => Go("ms-settings:network")));
        if (wifi != true) return;
        if (found == null)
        {
            var why = Text("Windows only shows networks while location is on. Click to change that.", 12.5, dim: true);
            why.TextWrapping = TextWrapping.Wrap;
            _networks.Children.Add(Row(null, why, null, () => { Go("ms-settings:privacy-location"); Done(); }));
            return;
        }
        if (found.Any(n => n.Connected && n.Name == _joining) || DateTime.Now > _joiningUntil) _joining = "";
        foreach (var n in found.Take(6))
        {
            var bars = new Grid { Children = { Faint(Glyph("\uE701")), Glyph(BarView.GlyphFor(n.Bars)) } };
            UIElement? right = n.Connected ? Glyph("\uE73E", 13) : n.Name == _joining ? Text("Connecting...", 12, dim: true) : n.Locked && !n.Saved ? Glyph("\uE72E", 12, true) : null;
            _networks.Children.Add(Row(bars, Text(n.Name, strong: n.Connected), right, () => Join(n)));
        }
        static TextBlock Faint(TextBlock t) { t.Opacity = 0.3; return t; }
    }

    async void Join(WifiNetwork n)
    {
        if (n.Connected) { Go("ms-settings:network-wifi"); Done(); return; }
        if (!n.Saved) { Go("ms-availablenetworks:"); Done(); return; } // Windows asks for the password itself
        (_joining, _joiningUntil) = (n.Name, DateTime.Now.AddSeconds(15));
        ShowAll(_found, _on, _bluetooth.On);
        await Ask("Joining a network", () => Wifi.Connect(n.Name));
    }
}

/// <summary>How full the battery is, and how bright the screen.</summary>
public sealed class BatteryPage : BarPage
{
    readonly BatteryIcon _icon = new() { LayoutTransform = new ScaleTransform(1.6, 1.6) };
    readonly TextBlock _percent = Text("", 20, true), _left = Text("", 12.5, dim: true);
    readonly Slide _light = new() { Margin = new(4, 14, 4, 4) };
    int _wanted = -1;
    bool _setting;

    public BatteryPage(int? brightness)
    {
        Width = 270;
        _percent.Margin = new(16, 0, 0, 0);
        _left.HorizontalAlignment = HorizontalAlignment.Right;
        _left.Margin = new(0, 2, 8, 0);
        var top = new DockPanel { Margin = new(8, 4, 4, 0), Children = { _icon, _percent, _left } };
        Children.Add(top);
        _light.Set((brightness ?? 0) / 100.0, "\uE706");
        _light.Moved = v => { _wanted = (int)Math.Round(v * 100); if (!_setting) Apply(); };
        if (brightness != null) Children.Add(_light);
        Settings("Battery settings", "ms-settings:powersleep");
    }

    /// <summary>The screen takes a moment, so while dragging only the newest value counts.</summary>
    async void Apply()
    {
        _setting = true;
        for (int now = -1; now != _wanted;) { now = _wanted; await Ask("Brightness", () => Brightness.Set(now)); }
        _setting = false;
    }

    public override void Show(Status s) { if (s.Battery is { } b) ShowAll(b.Percent, b.Plugged, Power.Left()); }

    public void ShowAll(int percent, bool plugged, TimeSpan? left)
    {
        _icon.Set(percent / 100.0, plugged);
        _percent.Text = percent + "%";
        _left.Text = plugged ? percent >= 100 ? "Full" : "Charging" : left is { } t ? t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min left" : $"{(int)t.TotalMinutes} min left" : "On battery";
    }
}

/// <summary>The apps that run in the background. A click does what it does in Windows, a right-click opens the app's menu.</summary>
public sealed class AppsPage : BarPage
{
    static List<TrayItem> _known = [];
    readonly WrapPanel _icons = new() { Width = 5 * 48 };
    bool _open, _started;
    /// <summary>How many of these want Windows' list open. The next one can be there before the last has closed it.</summary>
    static int _users;
    string? _names;

    public AppsPage() { Children.Add(_icons); ShowAll(_known); }
    public override bool MovesFocus => true;
    public override bool Over => _open && !Tray.IsOpen;

    /// <summary>Opens Windows' hidden list first, so there is something to show. False if that didn't work.</summary>
    public static async Task<bool> Ready() => await Ask("Background apps", () =>
    {
        if (!Tray.Open()) return false;
        _known = Tray.Read();
        return true;
    });
    public static bool Known => _known.Count > 0;

    public override async void Start()
    {
        _started = true;
        Interlocked.Increment(ref _users);
        if (!await Ready()) { Done(); return; }
        _open = true;
        ShowAll(_known);
        await Task.Delay(250); // a list that was still appearing has its final icons now
        if (await Ask("Background apps", () => Tray.IsOpen ? Tray.Read() : null) is { Count: > 0 } now) ShowAll(_known = now);
    }
    public override void Stop()
    {
        if (!_started) return;
        _started = false;
        Interlocked.Decrement(ref _users);
        LetGo();
    }
    /// <summary>Closes Windows' list, unless another page shows it.</summary>
    public static void LetGo() => Task.Run(() => Panels.Guarded("Background apps", () => Tray.Close(() => _users == 0)));

    static UIElement Face(TrayItem i) => i.Icon is { } picture ? new Image { Source = picture, Width = 20, Height = 20, Stretch = Stretch.Uniform } : Glyph("\uE737");

    public void ShowAll(List<TrayItem> items)
    {
        string names = string.Join('\n', items.Select(i => i.Name));
        if (names == _names) // only the pictures may be new, so nothing flickers under the mouse
        {
            for (int i = 0; i < items.Count; i++) ((Button)_icons.Children[i]).Content = Face(items[i]);
            return;
        }
        _names = names;
        _icons.Children.Clear();
        for (int i = 0; i < items.Count; i++)
        {
            int at = i;
            var b = new Button { Style = (Style)Application.Current.Resources["PanelRow"], Width = 48, Height = 46, Padding = new(0), ToolTip = items[i].Name.Length > 0 ? items[i].Name : null };
            b.Content = Face(items[i]);
            b.Click += (_, _) => Task.Run(() => Panels.Guarded("Background app", () => Tray.Click(at, false)));
            b.MouseRightButtonUp += (_, _) => Task.Run(() => Panels.Guarded("Background app menu", () => Tray.Click(at, true)));
            _icons.Children.Add(b);
        }
    }
}

/// <summary>The month, and what apps had to say.</summary>
public sealed class CalendarPage : BarPage
{
    readonly Settings _settings;
    readonly Grid _days = new() { Margin = new(0, 6, 0, 0) };
    readonly TextBlock _month = Text("", 15, true);
    readonly StackPanel _toasts = new();
    readonly Button _clear;
    readonly DateTime _today;
    readonly DispatcherTimer _again = new() { Interval = TimeSpan.FromSeconds(2) };
    DateTime _shown;
    AppList? _apps;
    string? _have;
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ImageSource?> Pictures = [];

    public CalendarPage(Settings settings, DateTime today)
    {
        (_settings, _today, _shown) = (settings, today.Date, new(today.Year, today.Month, 1));
        Width = 320;
        var arrows = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var (glyph, by) in new[] { ("\uE76B", -1), ("\uE76C", 1) })
        {
            var b = new Button { Style = (Style)Application.Current.Resources["Round"], Content = glyph, FontSize = 11, Width = 30, Height = 30 };
            b.Click += (_, _) => { _shown = _shown.AddMonths(by); ShowMonth(); Motion.Enter(_days, 24 * by, 0); };
            arrows.Children.Add(b);
        }
        _month.Margin = new(12, 0, 0, 0);
        _month.Cursor = Cursors.Hand;
        _month.MouseLeftButtonUp += (_, _) => { _shown = new(_today.Year, _today.Month, 1); ShowMonth(); }; // back to today
        Children.Add(new Grid { Children = { _month, arrows } });
        if (Local.From.WeekNumbers) { Width += WeekWide; _days.ColumnDefinitions.Add(new() { Width = new(WeekWide) }); }
        for (int i = 0; i < 7; i++) { _days.ColumnDefinitions.Add(new()); _days.RowDefinitions.Add(new() { Height = new(i == 0 ? 26 : 34) }); }
        Children.Add(_days);
        ShowMonth();

        _clear = Row(null, Text("Clear", 12.5, dim: true), null, Clear);
        _clear.HorizontalAlignment = HorizontalAlignment.Right;
        _clear.ToolTip = "Hides these here. Windows keeps its own list.";
        var title = Text("Notifications", strong: true);
        title.Margin = new(12, 0, 0, 0);
        Children.Add(new Border { Height = 1, Background = Res("CardHover"), Margin = new(10, 10, 10, 6) });
        Children.Add(new Grid { Height = 34, Children = { title, _clear } });
        Children.Add(new Glider { Upright = true, MaxHeight = 330, Child = _toasts });
        _again.Tick += (_, _) => Look();
    }

    public override async void Start()
    {
        _again.Start();
        if (_have != null) return; // it came with everything
        _apps = await AppList.Shared;
        Look();
    }
    public override void Stop() => _again.Stop();
    /// <summary>Where they come from, except in tests.</summary>
    internal static Func<List<Toast>?> Source { get; set; } = () => ToastLog.Read();
    async void Look() => ShowToasts(await Task.Run(Source), DateTime.Now);

    /// <summary>
    /// Everything slow about it, done before it opens: what apps had to say, and their icons. So it slides in finished,
    /// instead of stopping to load and growing on the way.
    /// </summary>
    public static async Task<(List<Toast>? Toasts, AppList Apps)> Ready() => (await Task.Run(() =>
    {
        var all = Source();
        foreach (string app in all?.Select(t => t.App).Distinct() ?? []) Pictures.GetOrAdd(app, Icons.ForApp);
        return all;
    }), await AppList.Shared);

    public void Begin((List<Toast>? Toasts, AppList Apps) with) { _apps = with.Apps; ShowToasts(with.Toasts, DateTime.Now); }

    void Clear()
    {
        _settings.ToastsCleared = _newest;
        try { _settings.Save(); } catch (System.IO.IOException ex) { Log.Write("Settings: " + ex.Message); }
        ShowToasts([], DateTime.Now);
    }
    long _newest;

    public void ShowToasts(List<Toast>? all, DateTime now)
    {
        var list = all?.Where(t => t.Id > _settings.ToastsCleared).ToList();
        string have = string.Join(",", list?.Select(t => t.Id + Toast.Ago(now - t.At)) ?? ["?"]);
        if (have == _have) return;
        _have = have;
        if (list is { Count: > 0 }) _newest = list[0].Id;
        _toasts.Children.Clear();
        _clear.Visibility = list is { Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        if (list is not { Count: > 0 })
        {
            var none = Text(list == null ? "Can't read them right now" : "Nothing new", dim: true);
            none.Margin = new(12, 2, 0, 10);
            _toasts.Children.Add(none);
            return;
        }
        foreach (var t in list)
        {
            var body = Text(t.Body, 12.5, dim: true);
            (body.TextWrapping, body.MaxHeight, body.Margin) = (TextWrapping.Wrap, 34, new(0, 2, 0, 0));
            var words = new StackPanel { Children = { Text(t.Title, strong: true), body } };
            if (t.Body.Length == 0) (body.Visibility, words.VerticalAlignment) = (Visibility.Collapsed, VerticalAlignment.Center);
            var ago = Text(Toast.Ago(now - t.At), 11.5, dim: true);
            (ago.VerticalAlignment, ago.Margin) = (t.Body.Length == 0 ? VerticalAlignment.Center : VerticalAlignment.Top, new(10, 1, 0, 0));
            var face = PictureOf(t.App);
            face.VerticalAlignment = VerticalAlignment.Top;
            var row = Row(face, words, ago, () => { if (_apps?.ById(t.App) != null) AppList.Launch(t.App); Done(); });
            row.ToolTip = Toast.NameOf(t.App, _apps);
            _toasts.Children.Add(row);
        }
    }

    internal static FrameworkElement PictureOf(string app, double size = 24)
    {
        var p = Pictures.GetOrAdd(app, Icons.ForApp);
        if (p == null) return Glyph("\uEA8F", size * 0.75);
        var image = new Image { Source = p, Width = size, Height = size };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    const double WeekWide = 30;

    void ShowMonth()
    {
        var c = CultureInfo.CurrentCulture;
        _month.Text = _shown.ToString("MMMM yyyy", c);
        _days.Children.Clear();
        int weeks = Local.From.WeekNumbers ? 1 : 0;
        void Put(UIElement e, int row, int column) { Grid.SetRow(e, row); Grid.SetColumn(e, column + weeks); _days.Children.Add(e); }
        int first = (int)Local.FirstDay, before = ((int)_shown.DayOfWeek - first + 7) % 7;
        for (int i = 0; i < 7; i++) { var t = Text(c.DateTimeFormat.ShortestDayNames[(first + i) % 7], 11.5, dim: true); t.HorizontalAlignment = HorizontalAlignment.Center; Put(t, 0, i); }
        for (int i = 0; i < 6 * weeks; i++) { var t = Text(Local.Week(_shown.AddDays(i * 7 - before)).ToString(c), 11, dim: true); (t.HorizontalAlignment, t.Opacity) = (HorizontalAlignment.Center, 0.6); Put(t, 1 + i, -1); }
        for (int i = 0; i < 42; i++)
        {
            var day = _shown.AddDays(i - before);
            bool now = day == _today;
            var t = Text(day.Day.ToString(c), 13, now);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.Opacity = day.Month == _shown.Month ? 1 : 0.28;
            if (now) t.Foreground = Brushes.White;
            Put(now ? new Border { Width = 30, Height = 30, CornerRadius = new(15), Background = Res("Accent"), Child = t } : t, 1 + i / 7, i % 7);
        }
    }
}

/// <summary>Opens the panels for the dock or the top bar, one at a time.</summary>
public sealed class PanelHost(Settings settings, Func<IntPtr> owner, bool up)
{
    DockPopup? _drop;
    int _asked;
    public Status? Last { get; private set; }
    public bool IsOpen => _drop != null;
    public string? OpenId => _drop?.Id;
    /// <summary>One opened or closed.</summary>
    public Action Changed = () => { };
    /// <summary>The top bar has some of its own. Null for one of those here.</summary>
    public Func<string, double, Task<BarPage?>> Make { get; init; } = (_, _) => Task.FromResult<BarPage?>(null);

    /// <summary>What was open when the mouse went down.</summary>
    string? _pressed;

    public void Show(Status s)
    {
        if (Last == null) _ = CalendarPage.Ready(); // its icons are there then, the first time it is opened
        Last = s;
        _drop?.Show(s);
    }
    public void Leave() { _asked++; _drop?.Leave(); }
    /// <summary>
    /// The mouse went down on the dock or the bar. The background apps' list may close from that alone, before the click is
    /// complete, and then the click must not open it again.
    /// </summary>
    public void Pressed() => _pressed = OpenId;

    /// <summary>Clicking the same icon again closes its panel, another one swaps it.</summary>
    /// <param name="x">Where its middle should be on the screen.</param>
    public async void Open(string id, double x)
    {
        string? was = OpenId ?? _pressed;
        _pressed = null;
        Leave();
        int mine = ++_asked;
        if (was == id) return;
        if (id.StartsWith(DockFolder.Prefix))
        {
            string path = id[DockFolder.Prefix.Length..];
            int most = FanView.Fits(Display.H - DockView.PillH - DockView.Gap);
            var found = await Task.Run(() => DockFolder.Read(path, most));
            if (mine != _asked) return; // something else was clicked meanwhile
            Show(new FanWindow(id, new FanView(found?.Newest ?? [], found?.All ?? 0, found != null), x, owner()));
            return;
        }
        if (id == "apps" && !AppsPage.Known) // the first time there is nothing to show yet
        {
            bool ready = await AppsPage.Ready();
            if (mine != _asked && OpenId != "apps") AppsPage.LetGo();
            if (!ready) return;
        }
        // Slower than this it opens without them, and they come later.
        var toasts = id == "clock" ? CalendarPage.Ready() : null;
        if (toasts != null) await Task.WhenAny(toasts, Task.Delay(300));
        if (mine != _asked) return;
        var own = await Make(id, x);
        if (mine != _asked) return;
        BarPage page = own ?? id switch
        {
            "apps" => new AppsPage(), "network" => new NetworkPage(), "sound" => new SoundPage(),
            "battery" => new BatteryPage(Brightness.Read()), _ => (BarPage)new CalendarPage(settings, DateTime.Now),
        };
        if (Last != null) page.Show(Last);
        if (page is CalendarPage c && toasts is { IsCompletedSuccessfully: true }) c.Begin(toasts.Result);
        Show(new DropWindow(id, page, x, owner(), up));
    }

    void Show(DockPopup d)
    {
        d.Gone = () => { if (_drop == d) { _drop = null; Changed(); } };
        (_drop = d).Show();
        Changed();
    }
}

/// <summary>
/// Something that opens above the dock or below the top bar and goes away again when you click elsewhere, press Esc or
/// turn to another app. It never takes the focus itself.
/// </summary>
public abstract class DockPopup : Window
{
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint with, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(30) };
    readonly IntPtr _owner;
    readonly Stopwatch _open = Stopwatch.StartNew();
    IntPtr _front, _hwnd;
    bool _leaving, _wasBusy, _ours;
    public string Id { get; }
    public Action Gone = () => { };

    /// <param name="owner">The window with the icon that opened it. That one deals with clicks on itself.</param>
    protected DockPopup(string id, IntPtr owner)
    {
        (Id, _owner) = (id, owner);
        Title = "Dock panel";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = ShowActivated = false;
        UseLayoutRounding = true;
        FontFamily = new("Segoe UI Variable Text, Segoe UI");
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Native.MakeOverlay(_hwnd);
            // Esc closes it and goes no further, or the app in front would act on it too.
            // The background apps have the focus themselves, and their menus need the key.
            if (!MovesFocus) RegisterHotKey(_hwnd, 1, 0x4000, 0x1B); // NOREPEAT
            HwndSource.FromHwnd(_hwnd)!.AddHook((IntPtr h, int m, IntPtr w, IntPtr l, ref bool handled) => { if (m == 0x312) Leave(); return IntPtr.Zero; });
        };
        Loaded += (_, _) =>
        {
            _front = Native.GetForegroundWindow();
            Pressed();
            Enter();
            _watch.Start();
        };
        PreviewMouseDown += (_, _) => _ours = true;
        _watch.Tick += (_, _) => Watch();
        Closed += (_, _) => { _watch.Stop(); if (!_leaving) { UnregisterHotKey(_hwnd, 1); Ended(); Gone(); } };
    }

    public virtual void Show(Status s) { }
    /// <summary>It gives the focus to another window on purpose.</summary>
    protected virtual bool MovesFocus => false;
    /// <summary>It has nothing left to show.</summary>
    protected virtual bool Over => false;
    /// <summary>In the middle of something that clicks elsewhere are part of.</summary>
    protected virtual bool Busy => false;
    protected virtual void Ended() { }
    protected abstract bool Covers(Point screen);
    protected abstract void Enter();
    protected abstract void Exit(Action then);

    static bool Pressed() => (GetAsyncKeyState(1) | GetAsyncKeyState(2)) != 0; // also a click since the last look

    /// <summary>The real mouse and the app in front don't count.</summary>
    internal static bool Alone { get; set; }
    static bool Held() => ((GetAsyncKeyState(1) | GetAsyncKeyState(2)) & 0x8000) != 0;

    void Watch()
    {
        if (Over) { Leave(); return; }
        if (Alone) return;
        // Asking for a click also uses it up, and an open menu waits for the same one.
        if (Busy) { _wasBusy = true; return; }
        bool click = Pressed();
        if (_wasBusy) { _wasBusy = click; return; } // the click that ended it, until it is let go
        // Pressed on the panel itself. What that sets off can take a moment, and the mouse may be elsewhere by the time this looks.
        bool ours = _ours;
        if (!Held()) _ours = false;
        if (click && !ours && Native.GetCursorPos(out var p) && Native.WindowFromPoint(p) != _owner && !IsMouseCaptureWithin && !Covers(new(p.X, p.Y))) { Leave(); return; }
        if (MovesFocus || Native.GetForegroundWindow() is not (var now and not 0) || now == _front) return;
        if (_open.ElapsedMilliseconds < 800) _front = now; // the panel before this one is still handing it back
        else Leave();
    }

    public void Leave()
    {
        if (_leaving) return;
        _leaving = true;
        _watch.Stop();
        UnregisterHotKey(_hwnd, 1);
        Ended();
        Gone();
        Exit(Close);
    }
}

/// <summary>
/// Slides out from behind the dock or the top bar, right at what was clicked.
/// The window itself never changes size, so a panel that grows does so without a flicker.
/// </summary>
public sealed class DropWindow : DockPopup
{
    const double Side = 14, Gap = 8, Spare = 26;
    readonly TranslateTransform _move = new();
    readonly Border _card;
    readonly GlassPane _pane = new();
    readonly BarPage _page;
    readonly double _x;
    readonly bool _up;
    public override void Show(Status s) => _page.Show(s);

    /// <param name="x">Where its middle should be.</param>
    public DropWindow(string id, BarPage page, double x, IntPtr owner, bool up) : base(id, owner)
    {
        (_page, _x, _up) = (page, x, up);
        SizeToContent = SizeToContent.Width;
        double from = up ? DockView.PillH + DockView.Gap : BarView.Reach;
        Height = Math.Min(840, Display.H - from);
        _card = Card(page);
        Content = new Grid { Children = { _pane, _card } };
        _card.VerticalAlignment = up ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        if (up) _card.Margin = new(Side, Spare, Side, Gap);
        _card.RenderTransform = _move;
        page.Done = Leave;
        Display.Keep(this, Place);
        SizeChanged += (_, _) => Place();
        _card.SizeChanged += (_, _) => Glass();
        LocationChanged += (_, _) => _pane.Moved();
    }

    internal double CardTall => _card.ActualHeight;
    void Glass()
    {
        double h = _card.ActualHeight, top = _up ? Height - Gap - h : Gap;
        _pane.Follow(_card, Skin.Of(25), new(0, Math.Max(0, top - 30), ActualWidth, Math.Min(Height, h + 38)));
    }

    /// <summary>How far it has to move to be out of sight.</summary>
    double Hidden => (_card.ActualHeight + Gap + 2) * (_up ? 1 : -1);

    internal static Border Card(BarPage page) => new()
    {
        Margin = new(Side, Gap, Side, Spare), Padding = new(12), CornerRadius = new(Skin.Of(20)), Background = Skin.Dock["Face"], Child = page,
        BorderThickness = new(1), BorderBrush = Skin.Dock["Rim"],
    };

    void Place()
    {
        double from = _up ? DockView.PillH + DockView.Gap : BarView.Reach, left = Display.Left;
        Top = _up ? Display.Bottom - from - Height : Display.Top + from;
        // The menus of the top bar start where their word does.
        if (!_up && BarView.IsLeft(Id)) Left = Math.Max(left - Side + 8, _x - Side);
        else Left = Math.Clamp(_x - ActualWidth / 2, left, Math.Max(left, Display.Right - ActualWidth));
    }

    protected override bool MovesFocus => _page.MovesFocus;
    protected override bool Over => _page.Over;
    protected override bool Covers(Point screen) => new Rect(_card.RenderSize).Contains(_card.PointFromScreen(screen));
    protected override void Ended() => _page.Stop();
    protected override void Enter()
    {
        Place();
        Glass();
        Motion.To(_move, TranslateTransform.YProperty, 0, 460, 0.8, 0, Hidden);
        _page.Start();
    }
    protected override void Exit(Action then)
    {
        Glass();
        Motion.To(_move, TranslateTransform.YProperty, Hidden, 260, then: then);
        Motion.Fade(this, 0, 120, 110);
    }
}
