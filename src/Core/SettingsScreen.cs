using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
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
    static readonly Brush Off = StartTile.Tint(0x38), On = Solid(0x0A, 0x84, 0xFF);
    static Brush Solid(byte r, byte g, byte b) { var s = new SolidColorBrush(Color.FromRgb(r, g, b)); s.Freeze(); return s; }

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

/// <summary>One thing that can be on or off. The whole row is the switch, also for the keyboard and for screen readers.</summary>
public sealed class SettingRow : CheckBox
{
    readonly Toggle _toggle = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly Func<bool> _read;
    readonly Func<bool> _usable, _there;
    bool _reading;

    /// <param name="setup">Opens its own page, for one that has more to choose.</param>
    public SettingRow(string name, string glyph, Color a, Color b, Func<bool> read, Action<bool> change, Func<bool>? usable = null, Func<bool>? there = null, Action? setup = null)
    {
        (_read, _usable, _there) = (read, usable ?? (() => true), there ?? (() => true));
        Style = (Style)Application.Current.Resources["SettingRow"];
        System.Windows.Automation.AutomationProperties.SetName(this, name);
        var sign = new Border
        {
            Width = 32, Height = 32, CornerRadius = new(9), Background = new LinearGradientBrush(a, b, 90), Margin = new(0, 0, 14, 0),
            Child = new TextBlock { Text = glyph, FontFamily = (FontFamily)Application.Current.Resources["Icons"], FontSize = 16, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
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

        Color C(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        SettingRow Row(string name, int glyph, int a, int b, string what, Func<bool> read, Action<bool> set, Func<bool>? usable = null, Func<bool>? there = null, Action? setup = null) =>
            new(name, ((char)glyph).ToString(), C(a), C(b), read, on => { s.Change(what, () => set(on)); Refresh(); }, usable, there, setup);
        SettingRow Part(string name, int glyph, int a, int b, string part, Action? setup = null) => Row(name, glyph, a, b, nameof(Settings.Off), () => s.Has(part), on => s.Turn(part, on), setup: setup);

        var show = new SettingRow("Show the dock", "\uE90E", C(0x5AB0FF), C(0x1E86F5), () => s.Dock, on => { dock(on); Refresh(); });
        var up = new SettingRow("Start with Windows", "\uE7E8", C(0x5FD98A), C(0x2FB463), startsUp ?? (() => Startup.On), startUp ?? (on => Startup.On = on));

        var left = Column(
            Group("Look",
                Row("Liquid glass", 0xEB42, 0x7FD8F7, 0x4A9BEA, nameof(Settings.Glass), () => s.Glass, on => s.Glass = on),
                Row("Floating notch", 0xE7F4, 0xB48CFF, 0x8656EE, nameof(Settings.Floating), () => s.Floating, on => s.Floating = on)),
            Group("Dock", show,
                Row("Hide it when a window needs the space", 0xE70D, 0x8E8E98, 0x66666E, nameof(Settings.DockHides), () => s.DockHides, on => s.DockHides = on, () => s.Dock),
                Row("Number of new notifications on icons", 0xE7E7, 0xFF7A6E, 0xF0483E, nameof(Settings.Badges), () => s.Badges, on => s.Badges = on, () => s.Dock),
                Row("Time and status in a bar at the top", 0xE823, 0xFFB65C, 0xF58E1E, nameof(Settings.TopBar), () => s.TopBar, on => s.TopBar = on, () => s.Dock),
                Row("Hide that bar when a window needs it", 0xE70E, 0x8E8E98, 0x66666E, nameof(Settings.BarHides), () => s.BarHides, on => s.BarHides = on, () => s.Dock, () => s.TopBar)));
        var right = Column(
            Group("In the notch",
                Part("AI apps", 0xE99A, 0xF09A78, 0xD9704E, AiApps.Part, () => Open(AiApps.Part)),
                Part("Music", 0xEC4F, 0xFF6F91, 0xF23D63, "music"),
                Row("Volume and notifications", 0xE767, 0xFF7FB0, 0xE84C8A, nameof(Settings.NotchAlerts), () => s.NotchAlerts, on => s.NotchAlerts = on),
                Part("Shelf", 0xE7B8, 0xFFC44D, 0xF09A1E, "shelf"),
                Row("New screenshots", 0xE722, 0xB48CFF, 0x8656EE, nameof(Settings.Screenshots), () => s.Screenshots, on => s.Screenshots = on, () => s.Has("shelf")),
                Row("The last things I copied", 0xE8C8, 0x5CD5E0, 0x24A9B8, nameof(Settings.Copies), () => s.Copies, on => s.Copies = on),
                Part("Notes", 0xE70B, 0xF7DC6A, 0xE8BE2E, "notes")));
        left.Children.Add(Group("Keyboard",
                Row("Windows key opens our Start", 0xE765, 0x5AB0FF, 0x1E86F5, nameof(Settings.WinKey), () => s.WinKey, on => s.WinKey = on, () => s.Dock),
                Row("Alt+Tab with large pictures", 0xE7C4, 0x8C93FF, 0x5A62EE, nameof(Settings.AltTab), () => s.AltTab, on => s.AltTab = on, () => s.Dock)));
        right.Children.Add(Group($"Nockle {Updates.Mine}", up,
                Row("Tell me about new versions", 0xE896, 0x5AB0FF, 0x1E86F5, nameof(Settings.Updates), () => s.Updates, on => s.Updates = on)));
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
        _setup = part => part == AiApps.Part ? ("AI apps", new AiSetupView(s, NotchWindow.UserHome)) : null;
        MouseLeftButtonUp += (_, e) => { if (e.OriginalSource == this) Done(); };
    }

    readonly Viewbox _main;
    readonly Action<List<Screen>> _screens;
    internal void ShowScreens(List<Screen> all) => _screens(all);
    readonly Func<string, (string Name, FrameworkElement View)?> _setup;
    Viewbox? _page;
    /// <summary>The setup page that is open, if any.</summary>
    internal FrameworkElement? Page { get; private set; }

    /// <summary>Shows the setup page of one part in place of the switches.</summary>
    public void Open(string part)
    {
        if (_page != null || _setup(part) is not { } p) return;
        Page = p.View;
        var back = Press("Back", Back, true);
        back.HorizontalAlignment = HorizontalAlignment.Center;
        back.Margin = new(0, 30, 0, 0);
        var all = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 0, DockView.PillH), Children =
        {
            new TextBlock { Text = p.Name, FontSize = 32, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 0, 0, 26) }, p.View, back,
        } };
        _page = new Viewbox { Child = all, StretchDirection = StretchDirection.DownOnly, Margin = _main.Margin };
        _main.Visibility = Visibility.Collapsed;
        Children.Add(_page);
        if (IsLoaded) Motion.Enter(_page, 40, 0);
    }

    public void Back()
    {
        if (_page == null) return;
        Children.Remove(_page);
        (_page, Page) = (null, null);
        _main.Visibility = Visibility.Visible;
        Refresh();
        if (IsLoaded) Motion.Enter(_main, -40, 0);
    }

    StackPanel Column(params UIElement[] groups) { var c = new StackPanel { Width = Wide }; foreach (var g in groups) c.Children.Add(g); return c; }

    StackPanel Group(string name, params SettingRow[] rows)
    {
        var list = new StackPanel();
        foreach (var r in rows) { list.Children.Add(r); Rows.Add(r); }
        return Box(name, list);
    }

    static StackPanel Box(string name, UIElement inside) =>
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
    public void Refresh() { foreach (var r in Rows) r.Read(true); }

    public bool Press(Key k)
    {
        if (k == Key.Escape) { if (_page != null) Back(); else Done(); return true; }
        if (_page != null) return false;
        if (k is not (Key.Up or Key.Down)) return false; // Tab and Space work by themselves
        var on = Rows.Where(r => r.IsEnabled && r.Visibility == Visibility.Visible).ToList();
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

    static IntPtr[] Above => [.. Application.Current.Windows.OfType<Window>().Where(w => w is DockWindow or BarWindow or NotchWindow && w.IsVisible).Select(w => new WindowInteropHelper(w).Handle)];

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
