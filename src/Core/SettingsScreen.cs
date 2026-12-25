using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NockleApp;

/// <summary>Whether Windows starts Nockle when you sign in.</summary>
public static class Startup
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static bool On
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("Nockle") is not null; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue("Nockle", $"\"{Environment.ProcessPath}\""); else k.DeleteValue("Nockle", false);
        }
    }
}

/// <summary>The pill with the knob that slides over.</summary>
public sealed class Toggle : FrameworkElement
{
    static readonly DependencyProperty AtProperty = DependencyProperty.Register("At", typeof(double), typeof(Toggle), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    static readonly Brush Off = StartTile.Tint(0x38), On = Skin.Dark["Accent"];

    public Toggle() => (Width, Height) = (46, 28);
    public void Set(bool on, bool glide) { if (glide) Motion.To(this, AtProperty, on ? 1 : 0, 260, 0.9); else { BeginAnimation(AtProperty, null); SetValue(AtProperty, on ? 1.0 : 0.0); } }

    protected override void OnRender(DrawingContext dc)
    {
        double at = (double)GetValue(AtProperty);
        var all = new Rect(0, 0, 46, 28);
        dc.DrawRoundedRectangle(Off, null, all, 14, 14);
        dc.PushOpacity(Math.Clamp(at, 0, 1));
        dc.DrawRoundedRectangle(On, null, all, 14, 14);
        dc.Pop();
        dc.DrawEllipse(Brushes.White, null, new(14 + 18 * at, 14), 11, 11);
    }
}

/// <summary>The drawn icons of the settings. They are made with Icon\settings.html.</summary>
public static class Sign
{
    /// <summary>In the order of the picture, 6 across.</summary>
    internal static readonly string[] Names = ["glass", "floating", "dock", "dockhides", "badges", "topbar", "barhides", "ai", "music", "alerts", "shelf", "screenshots", "copies", "notes", "winkey", "alttab", "power", "updates", "daylight", "backup", "restore", "over", "weather", "timer", "extensions", "local", "launcher"];
    const int Side = 128;
    static BitmapSource? _all;

    /// <summary>One of them as a picture that takes up this much; what is around it is its shadow.</summary>
    public static Image Of(string name, double size = 32)
    {
        if (_all == null) { _all = BitmapFrame.Create(new Uri("pack://application:,,,/Nockle;component/Core/Settings.png"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad); _all.Freeze(); }
        int at = Array.IndexOf(Names, name);
        if (at < 0) throw new ArgumentException("There is no icon for " + name);
        var one = new CroppedBitmap(_all, new(at % 6 * Side, at / 6 * Side, Side, Side));
        one.Freeze();
        var i = new Image { Source = one, Width = size * 1.125, Height = size * 1.125, Margin = new(-size / 16) };
        RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
        return i;
    }
}

/// <summary>One thing that can be on or off. The whole row is the switch, also for the keyboard and for screen readers.</summary>
public sealed class SettingRow : CheckBox
{
    readonly Action? _pick;
    bool _onlyPicks;
    readonly Toggle _toggle = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly Func<bool> _read;
    readonly Func<bool> _usable, _there;
    bool _reading;

    /// <param name="setup">Opens its own page, for one that has more to choose.</param>
    /// <param name="pick">For a list where something is shown about the chosen one: the row chooses it, and only the pill switches.</param>
    public SettingRow(string name, string icon, Func<bool> read, Action<bool> change, Func<bool>? usable = null, Func<bool>? there = null, Action? setup = null, Action? pick = null)
    {
        _pick = pick;
        if (pick != null) GotKeyboardFocus += (_, _) => pick();
        (_read, _usable, _there) = (read, usable ?? (() => true), there ?? (() => true));
        Style = (Style)Application.Current.Resources["SettingRow"];
        System.Windows.Automation.AutomationProperties.SetName(this, name);
        var sign = new Border { Width = 32, Height = 32, Margin = new(0, 0, 14, 0), Child = icon.Length > 0 ? Sign.Of(icon) : null };
        if (icon.Length == 0) (sign.Width, sign.Margin) = (4, new());
        DockPanel.SetDock(sign, Dock.Left);
        DockPanel.SetDock(_toggle, Dock.Right);
        var more = new Button { Style = (Style)Application.Current.Resources["Flat"], Content = "Set up", FontSize = 13, Foreground = Brushes.White, Background = StartTile.Tint(0x22), Padding = new(13, 5, 13, 6), Margin = new(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = setup == null ? Visibility.Collapsed : Visibility.Visible };
        System.Windows.Automation.AutomationProperties.SetName(more, "Set up " + name);
        more.Click += (_, e) => { e.Handled = true; setup?.Invoke(); };
        DockPanel.SetDock(more, Dock.Right);
        Content = new DockPanel { Children = { sign, _toggle, more, new TextBlock { Text = name, FontSize = 15, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 16, 1), TextTrimming = TextTrimming.CharacterEllipsis } } };
        Read(false);
        void Turned()
        {
            _toggle.Set(IsChecked == true, true);
            if (_reading) return;
            try { change(IsChecked == true); }
            catch (Exception ex) { Log.Write($"Settings, {name}: {ex.Message}"); Read(true); } // shows how it really is
        }
        Checked += (_, _) => Turned();
        Unchecked += (_, _) => Turned();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        _onlyPicks = _pick != null && !OnPill(e.GetPosition(this));
        try { base.OnMouseLeftButtonUp(e); } finally { _onlyPicks = false; }
    }
    /// <summary>On the pill or right next to it.</summary>
    internal bool OnPill(Point at) => new Rect(-12, -13, _toggle.ActualWidth + 26, _toggle.ActualHeight + 26).Contains(TranslatePoint(at, _toggle));
    protected override void OnClick() { _pick?.Invoke(); base.OnClick(); }
    protected override void OnToggle() { if (!_onlyPicks) base.OnToggle(); }

    public void Read(bool glide)
    {
        _reading = true;
        bool on = _read();
        IsChecked = on;
        _toggle.Set(on, glide);
        IsEnabled = _usable();
        Visibility = _there() ? Visibility.Visible : Visibility.Collapsed;
        _reading = false;
    }
}

/// <summary>Everything that can be switched on or off, in the look of Start.</summary>
public sealed class SettingsView : Grid
{
    const double Wide = 456;
    internal List<SettingRow> Rows { get; } = [];
    public Action Done = () => { }, Quit = () => { };

    public SettingsView(Settings s, ImageSource? wall, double w, double h, Action<bool> dock, Func<bool>? startsUp = null, Action<bool>? startUp = null)
    {
        (Width, Height, ClipToBounds, Focusable) = (w, h, true, false);
        Background = wall != null ? new ImageBrush(wall) { Stretch = Stretch.UniformToFill } : new LinearGradientBrush(Color.FromRgb(0x2A, 0x33, 0x4A), Color.FromRgb(0x12, 0x14, 0x1C), 90);
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

        SettingRow Row(string name, string icon, string what, Func<bool> read, Action<bool> set, Func<bool>? usable = null, Func<bool>? there = null, Action? setup = null) =>
            new(name, icon, read, on => { s.Change(what, () => set(on)); Refresh(); }, usable, there, setup);

        _looks = Link("Looks", "glass", _look, () => Open(LooksPart));
        _local = Link("Time and weather", "local", new(), () => Open(LocalPart));
        _extensions = Link("Extensions", "extensions", _on, () => Open(Extension.Page));
        _lookNow = () => (_look.Text, _on.Text, _extensions!.IsEnabled, _extensions.Opacity) = (Outfit.Of(s.Look).Name, s.Notch ? Extension.Count(s) : "", s.Notch, s.Notch ? 1 : 0.38);
        _lookNow();
        var show = new SettingRow("Show the dock", "dock", () => s.Dock, on => { dock(on); Refresh(); });
        var up = new SettingRow("Start with Windows", "power", startsUp ?? (() => Startup.On), startUp ?? (on => Startup.On = on));

        var notch = Group("Notch", Row("Show the notch", "floating", nameof(Settings.Notch), () => s.Notch, on => s.Notch = on));
        ((StackPanel)((Border)notch.Children[1]).Child).Children.Add(_extensions);

        var left = Column(
            Box("Look", new StackPanel { Children = { _looks, _local } }),
            Group("Dock", show,
                Row("Hide it when a window needs the space", "dockhides", nameof(Settings.DockHides), () => s.DockHides, on => s.DockHides = on, () => s.Dock),
                Row("Number of new notifications on icons", "badges", nameof(Settings.Badges), () => s.Badges, on => s.Badges = on, () => s.Dock),
                Row("Show the top bar", "topbar", nameof(Settings.TopBar), () => s.TopBar, on => s.TopBar = on, () => s.Dock, setup: () => { Open(LooksPart); (Page as LooksView)?.Deeper(true); }),
                Row("Hide the bar when a window needs it", "barhides", nameof(Settings.BarHides), () => s.BarHides, on => s.BarHides = on, () => s.Dock, () => s.TopBar)));
        var right = Column(
            notch,
            Group("Start and Alt+Tab",
                Row("Windows key opens our Start", "winkey", nameof(Settings.WinKey), () => s.WinKey, on => s.WinKey = on),
                Row("Start button on Windows' taskbar", "launcher", nameof(Settings.StartButton), () => s.StartButton, on => s.StartButton = on, () => !s.Dock),
                Row("Alt+Tab with large pictures", "alttab", nameof(Settings.AltTab), () => s.AltTab, on => s.AltTab = on)));
        right.Children.Add(Group($"Nockle {Updates.Mine}", up,
                Row("Tell me about new versions", "updates", nameof(Settings.Updates), () => s.Updates, on => s.Updates = on)));
        _keep = Link("Back up and start over", "backup", new(), () => Open(BackupPart));
        ((StackPanel)((Border)((StackPanel)right.Children[^1]).Children[1]).Child).Children.Add(_keep);
        // Only with more than one screen is there anything to choose.
        var screens = new ScreenPicker(Wide - 36, x => { s.Change(nameof(Settings.Screen), () => s.Screen = x.Main ? null : x.Id); Display.Choose(s.Screen); }) { Margin = new(12) };
        var where = Box("Screen", screens);
        right.Children.Add(where);
        _screens = found =>
        {
            where.Visibility = found.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            screens.Show(found, Display.Pick(found, s.Screen));
        };
        void Look() => Dispatcher.BeginInvoke(() => ShowScreens(Display.All()));
        ShowScreens(Display.All());
        Loaded += (_, _) => Display.Changed += Look;
        Unloaded += (_, _) => Display.Changed -= Look;

        var both = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { left, right } };
        right.Margin = new(28, 0, 0, 0);
        var foot = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 30, 0, 0), Children =
        {
            Press("Open my notes and shelf", () => { Directory.CreateDirectory(Paths.Data); Process.Start(new ProcessStartInfo(Paths.Data) { UseShellExecute = true })?.Dispose(); }),
            Press("Quit Nockle", () => Quit()),
            Press("Done", () => Done(), true),
        } };
        if (Updates.Waiting(s) is { } newer) foot.Children.Insert(0, Press($"Get Nockle {newer}", () => { Process.Start(new ProcessStartInfo(Updates.Page) { UseShellExecute = true })?.Dispose(); }));
        var all = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 0, 0, DockView.PillH), Children =
        {
            new TextBlock { Text = "Settings", FontSize = 32, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 0, 0, 26) }, both, foot,
        } };
        // Shrinks on a small screen, never grows.
        _main = new Viewbox { Child = all, StretchDirection = StretchDirection.DownOnly, Margin = new(24, 40, 24, 16) };
        Children.Add(_main);
        _setup = part => part switch
        {
            AiApps.Part => ("AI apps", new AiSetupView(s, NotchWindow.UserHome)),
            LooksPart => ("Looks", new LooksView(s, Things?.Invoke() ?? Desk.Things.Load(s)) { Done = Back }),
            BackupPart => ("Back up", new BackupView(s)),
            LocalPart => ("Time and weather", new LocalView(s, Open)),
            Extension.Page => ("Extensions", new ExtensionsView(s, Things?.Invoke() ?? new(Backdrop.Plain(1440), [])) { SetUp = Open }),
            Extension.City => ("Weather", new CityView(s)),
            _ => null,
        };
        MouseLeftButtonUp += (_, e) => { if (e.OriginalSource == this) Done(); };
    }

    /// <summary>The page for how everything looks.</summary>
    public const string LooksPart = "looks";
    public const string BackupPart = "backup";
    public const string LocalPart = "local";
    /// <summary>For pictures with invented apps.</summary>
    internal Func<Desk.Things>? Things { get; set; }
    readonly Button _looks, _local, _extensions, _keep;
    readonly TextBlock _on = new() { FontSize = 14, Foreground = StartTile.Tint(0xA8), VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 10, 1) };
    readonly TextBlock _look = new() { FontSize = 14, Foreground = StartTile.Tint(0xA8), VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 10, 1) };
    readonly Action _lookNow;

    internal static Button Link(string name, string icon, TextBlock now, Action open)
    {
        var sign = new Border { Width = 32, Height = 32, Margin = new(0, 0, 14, 0), Child = icon.Length > 0 ? Sign.Of(icon) : null };
        if (icon.Length == 0) (sign.Width, sign.Margin) = (4, new());
        var more = new TextBlock { Text = "\uE76C", FontFamily = (FontFamily)Application.Current.Resources["Icons"], FontSize = 12, Foreground = StartTile.Tint(0xA8), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(sign, Dock.Left);
        DockPanel.SetDock(more, Dock.Right);
        DockPanel.SetDock(now, Dock.Right);
        var b = new Button { Style = (Style)Application.Current.Resources["SettingLink"], Content = new DockPanel { Children = { sign, more, now, new TextBlock { Text = name, FontSize = 15, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 16, 1) } } } };
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        b.Click += (_, _) => open();
        return b;
    }

    readonly Viewbox _main;
    readonly Action<List<Screen>> _screens;
    internal void ShowScreens(List<Screen> all) => _screens(all);
    readonly Func<string, (string Name, FrameworkElement View)?> _setup;
    /// <summary>The setup pages that are open, one over the other.</summary>
    readonly Stack<(string Part, Viewbox All, FrameworkElement View)> _pages = [];
    internal FrameworkElement? Page => _pages.TryPeek(out var p) ? p.View : null;

    /// <summary>Shows the setup page of one part in place of the switches.</summary>
    public void Open(string part)
    {
        if (_pages.Any(o => o.Part == part) || _setup(part) is not { } p) return;
        var back = Press("Back", Back, true);
        back.HorizontalAlignment = HorizontalAlignment.Center;
        back.Margin = new(0, 30, 0, 0);
        var all = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 0, DockView.PillH), Children =
        {
            new TextBlock { Text = p.Name, FontSize = 32, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 0, 0, 26) }, p.View,
        } };
        if (p.View is not LooksView) all.Children.Add(back); // that one has its own
        var page = new Viewbox { Child = all, StretchDirection = StretchDirection.DownOnly, Margin = _main.Margin };
        (_pages.TryPeek(out var below) ? below.All : _main).Visibility = Visibility.Collapsed;
        _pages.Push((part, page, p.View));
        Children.Add(page);
        if (IsLoaded) Motion.Enter(page, 40, 0);
    }

    public void Back()
    {
        if (!_pages.TryPop(out var gone)) return;
        Children.Remove(gone.All);
        var back = _pages.TryPeek(out var below) ? below.All : _main;
        back.Visibility = Visibility.Visible;
        Refresh();
        if (IsLoaded) Motion.Enter(back, -40, 0);
    }

    StackPanel Column(params UIElement[] groups) { var c = new StackPanel { Width = Wide }; foreach (var g in groups) c.Children.Add(g); return c; }

    StackPanel Group(string name, params SettingRow[] rows)
    {
        var list = new StackPanel();
        foreach (var r in rows) { list.Children.Add(r); Rows.Add(r); }
        return Box(name, list);
    }

    internal static StackPanel Box(string name, UIElement inside) =>
        new() { Margin = new(0, 0, 0, 22), Children =
        {
            new TextBlock { Text = name, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = StartTile.Tint(0xA8), Margin = new(20, 0, 0, 8) },
            new Border { CornerRadius = new(22), Background = StartTile.Tint(0x1A), BorderBrush = StartTile.Tint(0x2C), BorderThickness = new(1), Padding = new(6), Child = inside },
        } };

    internal static Button Press(string text, Action does, bool main = false)
    {
        var b = new Button { Style = (Style)Application.Current.Resources["Flat"], Content = text, FontSize = 14, Background = main ? Brushes.White : StartTile.Tint(0x26), Foreground = main ? Brushes.Black : Brushes.White, Margin = new(6, 0, 6, 0), Padding = new(20, 9, 20, 10) };
        if (main) b.Style = (Style)Application.Current.Resources["Main"];
        b.Click += (_, _) => does();
        return b;
    }

    /// <summary>One switch can make another one useless, or change it.</summary>
    public void Refresh() { foreach (var r in Rows) r.Read(true); _lookNow(); (Page as ExtensionsView)?.Refresh(); (Page as LocalView)?.Read(true); }

    public bool Press(Key k)
    {
        if (k == Key.Escape) { if (_pages.Count > 0) Back(); else Done(); return true; }
        if (_pages.Count > 0) return Page is ExtensionsView x && x.Press(k);
        if (k is not (Key.Up or Key.Down)) return false; // Tab and Space work by themselves
        List<Control> on = [.. new Control[] { _looks, _local, _extensions }.Where(c => c.IsEnabled), .. Rows.Where(r => r.IsEnabled && r.Visibility == Visibility.Visible), _keep];
        int at = on.FindIndex(r => r.IsKeyboardFocused);
        on[at < 0 ? 0 : Math.Clamp(at + (k == Key.Down ? 1 : -1), 0, on.Count - 1)].Focus();
        return true;
    }
}

/// <summary>Holds them over the whole screen, under the dock and the notch, so that you see at once what a switch does.</summary>
public sealed class SettingsScreen : FullScreen
{
    static SettingsScreen? _open;
    public static bool IsUp => _open is { _leaving: false };

    readonly SettingsView _view;
    readonly IntPtr _before = Native.GetForegroundWindow();
    readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(60) };
    readonly Stopwatch _since = Stopwatch.StartNew();
    bool _leaving, _focused;

    /// <param name="part">Goes straight to this part's setup page.</param>
    public static void Open(Settings settings, string? part = null)
    {
        if (IsUp) { _open!.Focus_(); if (part != null) _open._view.Open(part); return; }
        _open = new(settings);
        if (part != null) _open._view.Open(part);
        _open.Show();
    }
    /// <param name="opened">Something else should be in front now, not the app from before.</param>
    public static void Shut(bool opened) { if (IsUp) _open!.Leave(opened); }

    static IntPtr[] Above => [.. Application.Current.Windows.OfType<Window>().Where(w => w is DockWindow && w.IsVisible).Select(w => new WindowInteropHelper(w).Handle), .. BarWindow.WithNotch];

    protected override bool Flows => true;

    SettingsScreen(Settings settings) : base("Nockle settings", true)
    {
        foreach (var h in Above) Native.KeepOnTop(h);
        Behind = () => Above is { Length: > 0 } all ? Native.Lowest(all) : 0;
        Content = _view = new(settings, Backdrop.Now(), Width, Height, on => App.ShowDock(settings, on))
        {
            Done = () => Leave(false),
            Quit = () => { Leave(false); Application.Current.Windows.OfType<NotchWindow>().First().Quit(); },
        };
        PreviewKeyDown += (_, e) => e.Handled = _view.Press(e.Key);
        ContentRendered += (_, _) => { FadeIn(); Focus_(); _watch.Start(); };
        _watch.Tick += (_, _) => Watch();
        Closed += (_, _) => { _watch.Stop(); _leaving = true; if (_open == this) _open = null; };
    }

    void Focus_()
    {
        Native.TakeFocus(Handle);
        _focused = Native.GetForegroundWindow() == Handle;
        Focus();
    }

    void Watch()
    {
        IntPtr now = Native.GetForegroundWindow();
        if (now == Handle) _focused = true;
        else if (!_focused && _since.ElapsedMilliseconds < 1200) { Panels.Press(0xE8); Focus_(); } // refused to whoever didn't cause the last key press: this key means nothing
        else if (now != 0 && !Native.IsOurs(now)) Leave(true); // you went somewhere else
        else if (now != 0 && !Menus.IsOpen && Above.Contains(now) && !Application.Current.Windows.OfType<NotchWindow>().Any(n => n.IsActive)) Focus_(); // the dock's menu had the keyboard
    }

    void Leave(bool opened)
    {
        if (_leaving) return;
        _leaving = true;
        _watch.Stop();
        if (!opened && _before != 0 && Native.IsOurs(Native.GetForegroundWindow())) Native.SetForegroundWindow(_before);
        FadeOut();
    }
}
