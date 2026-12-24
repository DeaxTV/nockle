using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>How much of Nockle somebody wants.</summary>
public enum Amount { Notch, Dock, All }

/// <summary>What was chosen at the first start. Nothing of it is saved before the end.</summary>
public sealed class Choices
{
    public Amount Amount { get; set; } = Amount.Notch;
    public bool Glass { get; set; }
    public bool Floating { get; set; }
    public bool StartsUp { get; set; }
    /// <summary>The AI apps that were found, and whether each one is wanted.</summary>
    public Dictionary<string, bool> Ais { get; } = [];

    public void Keep(Settings s, Action<bool> dock, Action<bool> startUp)
    {
        bool all = Amount == Amount.All;
        foreach (var k in AiApps.All(s).Where(k => Ais.ContainsKey(k.Id) && AiApps.IsOn(s, k) != Ais[k.Id]))
            (s.Ais.TryGetValue(k.Id, out var x) ? x : s.Ais[k.Id] = new()).On = Ais[k.Id];
        s.Change(nameof(Settings.Off), () => s.Turn(AiApps.Part, Ais.ContainsValue(true)));
        s.Change(nameof(Settings.Glass), () => s.Glass = Glass);
        s.Change(nameof(Settings.Floating), () => s.Floating = Floating);
        s.Change(nameof(Settings.NotchAlerts), () => s.NotchAlerts = all);
        s.Change(nameof(Settings.Copies), () => s.Copies = all);
        s.Change(nameof(Settings.WinKey), () => s.WinKey = all);
        s.Change(nameof(Settings.AltTab), () => s.AltTab = all);
        s.Change(nameof(Settings.Welcomed), () => s.Welcomed = true);
        startUp(StartsUp);
        dock(Amount != Amount.Notch);
    }
}

/// <summary>A small drawing of a screen with Nockle on it. Close up, it shows what the notch is made of and how it sits.</summary>
public sealed class TinyScreen : FrameworkElement
{
    public Amount? Shows { get; init; }
    bool _glass, _floating;
    public void Wear(bool glass, bool floating) { (_glass, _floating) = (glass, floating); InvalidateVisual(); }

    static readonly Pen Edge = Line(new SolidColorBrush(Color.FromArgb(0x48, 255, 255, 255)), 1),
        Rim = Line(new LinearGradientBrush([new(Color.FromArgb(0xD0, 255, 255, 255), 0), new(Color.FromArgb(0x38, 255, 255, 255), 0.5), new(Color.FromArgb(0xB0, 255, 255, 255), 1)], new Point(0, 0), new Point(1, 1)), 1.2);
    static Pen Line(Brush b, double thick) { var p = new Pen(b, thick); p.Freeze(); return p; }
    static Brush B(uint argb) { var b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)); b.Freeze(); return b; }
    static readonly Brush Bar = B(0xF01C1C20), Pane = B(0xFFEDEEF2), PaneTop = B(0xFFD2D5DD), Words = B(0xFFB9BDC8), Smoke = B(0x48101018);
    static readonly Brush[] Apps = [B(0xFF5AA5FF), B(0xFFFFB340), B(0xFF5FD98A), B(0xFFFF6F91), B(0xFFB48CFF)];
    static readonly Brush Sky = new LinearGradientBrush(Color.FromRgb(0x24, 0x2C, 0x5C), Color.FromRgb(0x7A, 0x45, 0x86), 60),
        Wave = new LinearGradientBrush(Color.FromRgb(0xF2, 0x7A, 0x4E), Color.FromRgb(0xC9, 0x3C, 0x78), 20), Front = new LinearGradientBrush(Color.FromRgb(0x4E, 0x7B, 0xE8), Color.FromRgb(0x2B, 0x3F, 0x9E), 60);

    static void Scene(DrawingContext dc, double w, double h)
    {
        dc.DrawRectangle(Sky, null, new(-w, -h, 3 * w, 3 * h));
        dc.DrawEllipse(Wave, null, new(w * 0.2, h * 1.06), w * 0.52, h * 0.88);
        dc.DrawEllipse(Sky, null, new(w * 0.13, h * 1.12), w * 0.42, h * 0.72);
        dc.DrawEllipse(Front, null, new(w * 0.95, h * 1.02), w * 0.52, h * 0.74);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.PushClip(new RectangleGeometry(new(0, 0, w, h), 13, 13));
        Scene(dc, w, h);
        if (Shows is { } amount) Desktop(dc, w, h, amount); else CloseUp(dc, w, h);
        dc.Pop();
    }

    void Desktop(DrawingContext dc, double w, double h, Amount amount)
    {
        if (amount == Amount.All)
            for (int i = 0; i < 3; i++)
            {
                double x = w / 2 + (i - 1) * 76 - 33;
                if (i == 1) dc.DrawRoundedRectangle(StartTile.Tint(0x50), null, new(x - 5, 49, 76, 58), 8, 8);
                Window(dc, new(x, 54, 66, 48));
            }
        else Window(dc, new(w / 2 - 62, 36, 124, 78));
        Notch(dc, w, 0, amount == Amount.All ? 86 : 62, 12, 4.5);
        if (amount == Amount.All)
        {
            // Something is being turned up.
            dc.DrawRoundedRectangle(StartTile.Tint(0x40), null, new(w / 2 - 24, 4.5, 48, 3), 1.5, 1.5);
            dc.DrawRoundedRectangle(Brushes.White, null, new(w / 2 - 24, 4.5, 31, 3), 1.5, 1.5);
        }
        if (amount == Amount.Notch) dc.DrawRectangle(Bar, null, new(0, h - 14, w, 14));
        else dc.DrawRoundedRectangle(Brushes.Black, Edge, new(w / 2 - 47.5, h - 24.5, 95, 18), 7, 7);
        double top = amount == Amount.Notch ? h - 11 : h - 20;
        for (int i = 0; i < Apps.Length; i++) dc.DrawRoundedRectangle(Apps[i], null, new(w / 2 - 40 + i * 17.5, top, amount == Amount.Notch ? 8 : 10, amount == Amount.Notch ? 8 : 10), 2.5, 2.5);
    }

    static void Window(DrawingContext dc, Rect r)
    {
        dc.DrawRoundedRectangle(Pane, null, r, 5, 5);
        dc.PushClip(new RectangleGeometry(r, 5, 5));
        dc.DrawRectangle(PaneTop, null, new(r.X, r.Y, r.Width, 9));
        dc.Pop();
        for (int i = 0; i < 3 && r.Y + 20 + i * 11 < r.Bottom - 4; i++) dc.DrawRoundedRectangle(Words, null, new(r.X + 9, r.Y + 17 + i * 11, (r.Width - 18) * (i == 2 ? 0.55 : i == 1 ? 1 : 0.8), 3.5), 1.7, 1.7);
    }

    void CloseUp(DrawingContext dc, double w, double h)
    {
        double wide = 112, tall = 38, y = _floating ? 16 : 0;
        Notch(dc, w, y, wide, tall, 15);
        double mid = y + tall / 2, x = w / 2 - wide / 2 + 14;
        dc.DrawRoundedRectangle(Wave, null, new(x, mid - 9, 18, 18), 5, 5);
        double[] high = [6, 11, 15, 10];
        for (int i = 0; i < 4; i++) dc.DrawRoundedRectangle(Brushes.White, null, new(w / 2 + wide / 2 - 36 + i * 6, mid - high[i] / 2, 3.4, high[i]), 1.7, 1.7);
    }

    void Notch(DrawingContext dc, double w, double y, double wide, double tall, double corner)
    {
        // Small ones have no room for the flares at the top.
        bool small = tall < 14 + Island.Flare;
        Geometry Form(double inset)
        {
            double ww = wide - 2 * inset, hh = tall - inset * (_floating ? 2 : 1);
            var g = small ? new RectangleGeometry(new(0, -corner, ww, hh + corner), corner, corner) : Island.Form(new(ww + 2 * Island.Flare, hh), Math.Max(4, corner - inset), _floating, 0, true);
            var at = Geometry.Combine(g, Geometry.Empty, GeometryCombineMode.Union, new TranslateTransform((w - ww) / 2 - (small ? 0 : Island.Flare), y + (_floating ? inset : -1))); // hanging, its top edge is out of sight
            at.Freeze();
            return at;
        }
        var all = Form(0);
        if (!_glass || small) { dc.DrawGeometry(Brushes.Black, Edge, all); return; }
        // The nearer to the edge, the more it bends what is behind it.
        const int steps = 9;
        for (int i = 0; i <= steps; i++)
        {
            double k = 0.5 + 0.5 * Math.Sqrt((double)i / steps);
            dc.PushClip(Form(i));
            dc.PushTransform(new ScaleTransform(1 / k, 1 / k, w / 2, y + tall / 2));
            Scene(dc, w, ActualHeight);
            dc.Pop();
            dc.Pop();
        }
        dc.DrawGeometry(Smoke, Rim, all);
    }
}

/// <summary>One of a few to choose from: a picture, its name and what you get.</summary>
public sealed class PickCard : RadioButton
{
    readonly Border _frame;
    internal TinyScreen Picture { get; }

    public PickCard(string group, string name, string line, TinyScreen picture, bool on, Action chosen)
    {
        (GroupName, Picture) = (group, picture);
        Style = (Style)Application.Current.Resources["Bare"];
        System.Windows.Automation.AutomationProperties.SetName(this, line.Length > 0 ? $"{name}. {line}" : name);
        var words = new StackPanel { Children = { picture, new TextBlock { Text = name, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new(2, 13, 0, 0) } } };
        if (line.Length > 0) words.Children.Add(new TextBlock { Text = line, FontSize = 13.5, Foreground = StartTile.Tint(0xB8), TextWrapping = TextWrapping.Wrap, Width = picture.Width - 4, Height = 40, Margin = new(2, 5, 0, 0), HorizontalAlignment = HorizontalAlignment.Left });
        Content = _frame = new Border { CornerRadius = new(24), Padding = new(12, 12, 12, 13), BorderThickness = new(2), Child = words };
        IsChecked = on;
        Checked += (_, _) => { Paint(); chosen(); };
        Unchecked += (_, _) => Paint();
        MouseEnter += (_, _) => Paint();
        MouseLeave += (_, _) => Paint();
        IsKeyboardFocusedChanged += (_, _) => Paint();
        Paint();
    }

    void Paint()
    {
        bool on = IsChecked == true, over = IsMouseOver || IsKeyboardFocused;
        _frame.Background = StartTile.Tint((byte)(on ? 0x30 : over ? 0x28 : 0x18));
        _frame.BorderBrush = on ? Brushes.White : StartTile.Tint((byte)(over ? 0x48 : 0x24));
    }
}

/// <summary>An AI app that was found. Awake when you want it, asleep when not.</summary>
public sealed class AiTile : CheckBox
{
    readonly Border _frame;
    readonly StackPanel _inside;
    internal Critter Figure { get; }

    public AiTile(Settings s, AiKind k, bool on, Action<bool> chosen)
    {
        Style = (Style)Application.Current.Resources["Bare"];
        System.Windows.Automation.AutomationProperties.SetName(this, k.Name);
        Figure = new() { Look = AiApps.LookOf(s, k), Tint = AiApps.ColourOf(s, k), Width = 88, Height = 66, Pace = 1.5 };
        _inside = new() { VerticalAlignment = VerticalAlignment.Center, Children = { Figure, new TextBlock { Text = k.Name, FontSize = 15, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0, 16, 0, 0) } } };
        Content = _frame = new Border { Width = 160, Height = 160, CornerRadius = new(24), Padding = new(12), BorderThickness = new(2), Child = _inside };
        IsChecked = on;
        void Turned() { Paint(); chosen(IsChecked == true); }
        Checked += (_, _) => Turned();
        Unchecked += (_, _) => Turned();
        MouseEnter += (_, _) => Paint();
        MouseLeave += (_, _) => Paint();
        IsKeyboardFocusedChanged += (_, _) => Paint();
        Paint();
    }

    void Paint()
    {
        bool on = IsChecked == true, over = IsMouseOver || IsKeyboardFocused;
        Figure.Mood = on ? Mood.Working : Mood.Off;
        _inside.Opacity = on ? 1 : 0.55;
        _frame.Background = StartTile.Tint((byte)(on ? 0x30 : over ? 0x28 : 0x18));
        _frame.BorderBrush = on ? Brushes.White : StartTile.Tint((byte)(over ? 0x48 : 0x24));
    }
}

/// <summary>The questions of the first start, one at a time.</summary>
public sealed class WelcomeView : Grid
{
    internal enum Step { Amount, Look, Ais, Ready }

    readonly Settings _s;
    readonly bool _tryOut;
    readonly StackPanel _page = new(), _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 34, 0, 0) };
    readonly StackPanel _foot = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 24, 0, 0) };
    List<AiKind> _found = [];
    internal List<PickCard> Cards { get; } = [];
    internal List<AiTile> Tiles { get; } = [];

    public Choices Chosen { get; private set; } = new();
    /// <summary>The look is shown on the real notch while you choose.</summary>
    public Action<Choices> Try = _ => { };
    /// <summary>The end: what was chosen counts.</summary>
    public Action Done = () => { };
    internal Step Now { get; private set; }

    public WelcomeView(Settings s, ImageSource? wall, double w, double h, bool tryOut = false)
    {
        (_s, _tryOut, Width, Height, ClipToBounds) = (s, tryOut, w, h, true);
        Background = wall != null ? new ImageBrush(wall) { Stretch = Stretch.UniformToFill } : new LinearGradientBrush(Color.FromRgb(0x2A, 0x33, 0x4A), Color.FromRgb(0x12, 0x14, 0x1C), 90);
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        var all = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Children = { _page, _dots, _foot } };
        Children.Add(new Viewbox { Child = all, StretchDirection = StretchDirection.DownOnly, Margin = new(24, 72, 24, 40) });
        Look();
        Go(Step.Amount);
    }

    /// <summary>Which AI apps are here. The Start menu's list takes a moment, so it is asked again on the way.</summary>
    void Look()
    {
        _found = [.. AiApps.All(_s).Where(AiApps.Installed)];
        foreach (var k in _found) Chosen.Ais.TryAdd(k.Id, _s.Ais.GetValueOrDefault(k.Id)?.On ?? (k.Usual || k.Own != null));
    }
    Step[] Steps => _found.Count > 0 ? [Step.Amount, Step.Look, Step.Ais, Step.Ready] : [Step.Amount, Step.Look, Step.Ready];

    internal void Go(Step to)
    {
        int way = to.CompareTo(Now);
        Now = to;
        Cards.Clear();
        Tiles.Clear();
        var (title, line, body) = to switch
        {
            Step.Amount => ("Welcome to Nockle", "How much of it would you like?", Amounts()),
            Step.Look => ("Choose a look", "The notch above changes as you choose.", Looks()),
            Step.Ais => (_found.Count == 1 ? "1 AI app found" : $"{_found.Count} AI apps found", "The notch shows what they are doing. Click one to switch it on or off.", AiPage()),
            _ => ("All set", _tryOut ? "This was only a try-out. Your settings stay as they were." : "You can change all of this in the settings.", Ready()),
        };
        _page.Children.Clear();
        _page.Children.Add(new TextBlock { Text = title, FontSize = 32, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center });
        _page.Children.Add(new TextBlock { Text = line, FontSize = 16, Foreground = StartTile.Tint(0xC0), HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 8, 0, 34) });
        // As tall on every page, so that the buttons stay where they are.
        _page.Children.Add(new Grid { MinHeight = 290, MinWidth = 960, Children = { body } });
        body.HorizontalAlignment = HorizontalAlignment.Center;
        body.VerticalAlignment = VerticalAlignment.Center;

        _dots.Children.Clear();
        foreach (var s in Steps) _dots.Children.Add(new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Margin = new(5, 0, 5, 0), Fill = s == to ? Brushes.White : StartTile.Tint(0x50) });
        _foot.Children.Clear();
        _foot.Children.Add(to == Step.Amount ? SettingsView.Press("Skip", Skip) : SettingsView.Press("Back", Back));
        _foot.Children.Add(SettingsView.Press(to == Step.Ready ? "Done" : "Continue", Next, true));
        foreach (Button b in _foot.Children) b.MinWidth = 124;

        if (!IsLoaded) return;
        if (way != 0) Motion.Enter(_page, 40 * way, 0);
        for (int i = 0; i < Tiles.Count; i++) Motion.Drop(Tiles[i].Figure, 26, 170, 0.16, 160 + 70 * i);
    }

    internal void Next()
    {
        if (Now == Step.Ready) { Done(); return; }
        if (Now == Step.Amount) Look();
        Go(Steps[Array.IndexOf(Steps, Now) + 1]);
    }
    internal void Back() { if (Now != Step.Amount) Go(Steps[Array.IndexOf(Steps, Now) - 1]); }
    /// <summary>The least there is: just the notch, black, with the AI apps that were found.</summary>
    internal void Skip()
    {
        Chosen = new();
        Look();
        Try(Chosen);
        Done();
    }

    public bool Press(Key k)
    {
        if (k == Key.Escape) { Back(); return true; }
        if (k == Key.Enter) { Next(); return true; }
        return false; // Tab, the arrows and Space work by themselves
    }

    // ---------- the pages ----------

    static StackPanel Row(params (UIElement What, double Before)[] all)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (what, before) in all) { ((FrameworkElement)what).Margin = new(before, 0, 0, 0); row.Children.Add(what); }
        return row;
    }

    FrameworkElement Amounts()
    {
        PickCard Card(Amount a, string name, string line)
        {
            var c = new PickCard("amount", name, line, new() { Shows = a, Width = 274, Height = 160 }, Chosen.Amount == a, () => Chosen.Amount = a);
            Cards.Add(c);
            return c;
        }
        return Row((Card(Amount.Notch, "Just the notch", "Music, AI apps, files and notes at the top. Your taskbar stays."), 0),
            (Card(Amount.Dock, "Notch and dock", "A dock takes the place of the taskbar, with its own Start and search."), 24),
            (Card(Amount.All, "Everything", "Also the Windows key, Alt+Tab, volume, notifications and what you copied."), 24));
    }

    FrameworkElement Looks()
    {
        PickCard Card(string group, string name, bool on, Action choose)
        {
            var c = new PickCard(group, name, "", new() { Width = 190, Height = 128 }, on, () => { choose(); Dress(); Try(Chosen); });
            Cards.Add(c);
            return c;
        }
        // Each one shows the other choice too, so it is always what you would get.
        void Dress() { for (int i = 0; i < 4; i++) Cards[i].Picture.Wear(i < 2 ? i == 1 : Chosen.Glass, i < 2 ? Chosen.Floating : i == 3); }
        var row = Row((Card("made", "Black", !Chosen.Glass, () => Chosen.Glass = false), 0), (Card("made", "Liquid glass", Chosen.Glass, () => Chosen.Glass = true), 16),
            (Card("sits", "Hanging", !Chosen.Floating, () => Chosen.Floating = false), 44), (Card("sits", "Floating", Chosen.Floating, () => Chosen.Floating = true), 16));
        Dress();
        return row;
    }

    FrameworkElement AiPage()
    {
        var rows = new StackPanel();
        foreach (var some in _found.Chunk(5))
        {
            var row = Row([.. some.Select((k, i) => { var t = new AiTile(_s, k, Chosen.Ais[k.Id], on => Chosen.Ais[k.Id] = on); Tiles.Add(t); return ((UIElement)t, i == 0 ? 0.0 : 20); })]);
            (row.HorizontalAlignment, row.Margin) = (HorizontalAlignment.Center, new(0, rows.Children.Count == 0 ? 0 : 20, 0, 0));
            rows.Children.Add(row);
        }
        return rows;
    }

    FrameworkElement Ready()
    {
        static Border Box(params UIElement[] rows)
        {
            var list = new StackPanel();
            foreach (var r in rows) list.Children.Add(r);
            return new() { Width = 456, CornerRadius = new(22), Background = StartTile.Tint(0x1A), BorderBrush = StartTile.Tint(0x2C), BorderThickness = new(1), Padding = new(6), Child = list };
        }
        static Border Tip(int glyph, string text) => new()
        {
            Height = 54, Padding = new(12, 0, 14, 0), Child = new StackPanel { Orientation = Orientation.Horizontal, Children =
            {
                new Border { Width = 32, Height = 32, CornerRadius = new(9), Background = StartTile.Tint(0x26), VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 14, 0),
                    Child = new TextBlock { Text = ((char)glyph).ToString(), FontFamily = (FontFamily)Application.Current.Resources["Icons"], FontSize = 16, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } },
                new TextBlock { Text = text, FontSize = 15, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 0, 1) },
            } },
        };
        var tips = Box(Tip(0xE8B0, "Rest the mouse on the notch to open it"), Tip(0xE713, "Right-click it for the settings"));
        if (Chosen.Amount != Amount.Notch) ((StackPanel)tips.Child).Children.Add(Tip(0xE7E8, "Quit Nockle and your taskbar comes back"));
        var up = Box(new SettingRow("Start with Windows", "\uE7E8", Color.FromRgb(0x5F, 0xD9, 0x8A), Color.FromRgb(0x2F, 0xB4, 0x63), () => Chosen.StartsUp, on => Chosen.StartsUp = on));
        up.Margin = new(0, 16, 0, 0);
        return new StackPanel { Children = { tips, up } };
    }
}

/// <summary>Holds them over the whole screen, below the notch. It waits until you are done, but stays out of the way of whatever else you open.</summary>
public sealed class WelcomeScreen : FullScreen
{
    static WelcomeScreen? _open;
    /// <summary>It is what you are looking at, so the dock stays away.</summary>
    public static bool InFront => _open is { _leaving: false } o && o.IsVisible && Native.GetForegroundWindow() == o.Handle;

    readonly WelcomeView _view;
    readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(60) };
    readonly Stopwatch _since = Stopwatch.StartNew();
    bool _leaving, _focused;

    protected override bool Flows => true;

    /// <param name="tryOut">Only to look at: nothing is changed at the end.</param>
    public static void Open(Settings settings, bool tryOut)
    {
        if (_open is { _leaving: false }) { _open.Focus_(); return; }
        (_open = new(settings, tryOut)).Show();
    }

    static IntPtr Notch => Application.Current.Windows.OfType<NotchWindow>().FirstOrDefault(n => n.IsVisible) is { } n ? new WindowInteropHelper(n).Handle : 0;

    WelcomeScreen(Settings settings, bool tryOut) : base("Welcome to Nockle", true)
    {
        ShowInTaskbar = true; // a way back to it
        SourceInitialized += (_, _) => Native.MakeOrdinary(Handle);
        if (Notch is var above and not 0) Native.KeepOnTop(above);
        Behind = () => Topmost ? Notch : 0;
        bool done = false;
        Content = _view = new(settings, Backdrop.Now(), Width, Height, tryOut)
        {
            Try = c => Skin.Apply(new() { Glass = c.Glass, Floating = c.Floating }),
            Done = () => { done = true; Leave(); },
        };
        PreviewKeyDown += (_, e) => e.Handled = _view.Press(e.Key);
        ContentRendered += (_, _) => { FadeIn(300); Focus_(); _watch.Start(); };
        _watch.Tick += (_, _) => Watch();
        Closed += (_, _) =>
        {
            _watch.Stop();
            _leaving = true;
            if (_open == this) _open = null;
            // Only now, because starting the dock would make the fading stutter.
            if (done && !tryOut) _view.Chosen.Keep(settings, on => { if (on || settings.Dock) App.ShowDock(settings, on); }, on => { if (on) Startup.On = true; });
            else Skin.Apply(settings);
        };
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
        else if (!_focused && _since.ElapsedMilliseconds < 1200) { Panels.Press(0xE8); Focus_(); return; } // refused to whoever didn't cause the last key press: this key means nothing
        // Above the taskbar while you look at it, and below everything you open instead.
        bool top = now == Handle || now == 0 || Native.IsOurs(now);
        if (Topmost != top) Topmost = top;
    }

    void Leave()
    {
        if (_leaving) return;
        _leaving = true;
        _watch.Stop();
        FadeOut(ms: 260);
    }
}
