using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>What was chosen at the first start. Nothing of it is saved before the end.</summary>
public sealed class Choices
{
    public Parts Parts { get; set; } = new();
    public bool Glass { get; set; }
    public bool Floating { get; set; }
    public bool Alerts { get; set; }
    public bool Copies { get; set; }
    public bool StartsUp { get; set; }
    /// <summary>The AI apps that were found, and whether each one is wanted.</summary>
    public Dictionary<string, bool> Ais { get; } = [];

    public void Keep(Settings s, Action<bool> dock, Action<bool> startUp)
    {
        bool notch = Parts.Notch;
        foreach (var k in AiApps.All(s).Where(k => Ais.ContainsKey(k.Id) && AiApps.IsOn(s, k) != Ais[k.Id]))
            (s.Ais.TryGetValue(k.Id, out var x) ? x : s.Ais[k.Id] = new()).On = Ais[k.Id];
        s.Change(nameof(Settings.Off), () => s.Turn(AiApps.Part, notch && Ais.ContainsValue(true)));
        s.Change(nameof(Settings.Glass), () => s.Glass = Glass);
        s.Change(nameof(Settings.Floating), () => s.Floating = Floating);
        s.Change(nameof(Settings.NotchAlerts), () => s.NotchAlerts = notch && Alerts);
        s.Change(nameof(Settings.Copies), () => s.Copies = notch && Copies);
        s.Change(nameof(Settings.WinKey), () => s.WinKey = Parts.Start);
        s.Change(nameof(Settings.AltTab), () => s.AltTab = Parts.AltTab);
        s.Change(nameof(Settings.Notch), () => s.Notch = notch);
        s.Change(nameof(Settings.Welcomed), () => s.Welcomed = true);
        startUp(StartsUp);
        dock(Parts.Dock);
        Forget();
    }

    static string Left => Paths.File(Parts.FileName);
    /// <summary>What was already picked in the setup, until the first start is finished. Null when it wasn't asked there.</summary>
    public static Parts? Given()
    {
        try { return File.Exists(Left) ? Parts.Read(File.ReadAllText(Left)) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write("Picked in the setup: " + ex.Message); return null; }
    }
    static void Forget()
    {
        try { File.Delete(Left); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write("Picked in the setup: " + ex.Message); }
    }
}

/// <summary>A small drawing of the top of a screen: what the notch is made of, and how it sits.</summary>
public sealed class TinyScreen : FrameworkElement
{
    bool _glass, _floating;
    public void Wear(bool glass, bool floating) { (_glass, _floating) = (glass, floating); InvalidateVisual(); }

    static readonly Pen Edge = Line(new SolidColorBrush(Color.FromArgb(0x48, 255, 255, 255)), 1),
        Rim = Line(new LinearGradientBrush([new(Color.FromArgb(0xD0, 255, 255, 255), 0), new(Color.FromArgb(0x38, 255, 255, 255), 0.5), new(Color.FromArgb(0xB0, 255, 255, 255), 1)], new Point(0, 0), new Point(1, 1)), 1.2);
    static Pen Line(Brush b, double thick) { var p = new Pen(b, thick); p.Freeze(); return p; }
    static Brush B(uint argb) { var b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)); b.Freeze(); return b; }
    static readonly Brush Smoke = B(0x48101018);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.PushClip(new RectangleGeometry(new(0, 0, w, h), 13, 13));
        PartsPicture.Scene(dc, w, h);
        CloseUp(dc, w, h);
        dc.Pop();
    }

    void CloseUp(DrawingContext dc, double w, double h)
    {
        double wide = 112, tall = 38, y = _floating ? 16 : 0;
        Notch(dc, w, y, wide, tall, 15);
        double mid = y + tall / 2, x = w / 2 - wide / 2 + 14;
        dc.DrawRoundedRectangle(PartsPicture.Wave, null, new(x, mid - 9, 18, 18), 5, 5);
        double[] high = [6, 11, 15, 10];
        for (int i = 0; i < 4; i++) dc.DrawRoundedRectangle(Brushes.White, null, new(w / 2 + wide / 2 - 36 + i * 6, mid - high[i] / 2, 3.4, high[i]), 1.7, 1.7);
    }

    void Notch(DrawingContext dc, double w, double y, double wide, double tall, double corner)
    {
        Geometry Form(double inset)
        {
            double ww = wide - 2 * inset, hh = tall - inset * (_floating ? 2 : 1);
            var g = Island.Form(new(ww + 2 * Island.Flare, hh), Math.Max(4, corner - inset), _floating, 0, true);
            var at = Geometry.Combine(g, Geometry.Empty, GeometryCombineMode.Union, new TranslateTransform((w - ww) / 2 - Island.Flare, y + (_floating ? inset : -1))); // hanging, its top edge is out of sight
            at.Freeze();
            return at;
        }
        var all = Form(0);
        if (!_glass) { dc.DrawGeometry(Brushes.Black, Edge, all); return; }
        // The nearer to the edge, the more it bends what is behind it.
        const int steps = 9;
        for (int i = 0; i <= steps; i++)
        {
            double k = 0.5 + 0.5 * Math.Sqrt((double)i / steps);
            dc.PushClip(Form(i));
            dc.PushTransform(new ScaleTransform(1 / k, 1 / k, w / 2, y + tall / 2));
            PartsPicture.Scene(dc, w, ActualHeight);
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
    internal enum Step { Parts, Look, Ais, Ready }

    readonly Settings _s;
    readonly bool _tryOut;
    readonly Parts? _given;
    Button? _next;
    readonly StackPanel _page = new(), _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 34, 0, 0) };
    readonly StackPanel _foot = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 24, 0, 0) };
    List<AiKind> _found = [];
    internal List<PickCard> Cards { get; } = [];
    internal List<AiTile> Tiles { get; } = [];
    internal PartsPage? Picks { get; private set; }

    public Choices Chosen { get; private set; } = new();
    /// <summary>The look is shown on the real notch while you choose.</summary>
    public Action<Choices> Try = _ => { };
    /// <summary>The end: what was chosen counts.</summary>
    public Action Done = () => { };
    internal Step Now { get; private set; }

    /// <param name="given">The parts that were already picked in the setup.</param>
    public WelcomeView(Settings s, ImageSource? wall, double w, double h, bool tryOut = false, Parts? given = null)
    {
        (_s, _tryOut, _given, Width, Height, ClipToBounds) = (s, tryOut, given, w, h, true);
        if (given != null) Chosen.Parts = given;
        PartsPage.Glide = (on, p, to, ms, bounces) => Motion.To(on, p, to, ms, bounces ? 0.7 : 1);
        Background = wall != null ? new ImageBrush(wall) { Stretch = Stretch.UniformToFill } : new LinearGradientBrush(Color.FromRgb(0x2A, 0x33, 0x4A), Color.FromRgb(0x12, 0x14, 0x1C), 90);
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        var all = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Children = { _page, _dots, _foot } };
        Children.Add(new Viewbox { Child = all, StretchDirection = StretchDirection.DownOnly, Margin = new(24, 72, 24, 40) });
        Look();
        Go(Steps[0]);
    }

    /// <summary>Which AI apps are here. The Start menu's list takes a moment, so it is asked again on the way.</summary>
    void Look()
    {
        _found = [.. AiApps.All(_s).Where(AiApps.Installed)];
        foreach (var k in _found) Chosen.Ais.TryAdd(k.Id, _s.Ais.GetValueOrDefault(k.Id)?.On ?? (k.Usual || k.Own != null));
    }
    /// <summary>Only what there is to ask: the look and the AI apps are about the notch.</summary>
    Step[] Steps => [.. Enum.GetValues<Step>().Where(x => x switch
    {
        Step.Parts => _given == null,
        Step.Look => Chosen.Parts.Notch,
        Step.Ais => Chosen.Parts.Notch && _found.Count > 0,
        _ => true,
    })];

    internal void Go(Step to)
    {
        int way = to.CompareTo(Now);
        Now = to;
        Cards.Clear();
        Tiles.Clear();
        var (title, line, body) = to switch
        {
            Step.Parts => ("Welcome to Nockle", "What would you like?", Picks = new(Chosen.Parts, Feet)),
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

        _foot.Children.Clear();
        if (to != Steps[0]) _foot.Children.Add(SettingsView.Press("Back", Back));
        else if (to != Step.Ready) _foot.Children.Add(SettingsView.Press("Skip", Skip));
        _foot.Children.Add(_next = SettingsView.Press(to == Step.Ready ? "Done" : "Continue", Next, true));
        foreach (Button b in _foot.Children) b.MinWidth = 124;
        Feet();

        if (!IsLoaded) return;
        if (way != 0) Motion.Enter(_page, 40 * way, 0);
        for (int i = 0; i < Tiles.Count; i++) Motion.Drop(Tiles[i].Figure, 26, 170, 0.16, 160 + 70 * i);
    }

    /// <summary>How many pages there are depends on the parts, and it takes at least one of them to go on.</summary>
    void Feet()
    {
        _dots.Children.Clear();
        if (Steps.Length > 1) foreach (var s in Steps) _dots.Children.Add(new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Margin = new(5, 0, 5, 0), Fill = s == Now ? Brushes.White : StartTile.Tint(0x50) });
        if (_next == null) return;
        _next.IsEnabled = Chosen.Parts.Any;
        _next.Opacity = _next.IsEnabled ? 1 : 0.4;
    }

    internal void Next()
    {
        if (!Chosen.Parts.Any) return;
        if (Now == Step.Ready) { Done(); return; }
        if (Now == Steps[0]) Look();
        Go(Steps[Array.IndexOf(Steps, Now) + 1]);
    }
    internal void Back() { if (Now != Steps[0]) Go(Steps[Array.IndexOf(Steps, Now) - 1]); }
    /// <summary>The least there is: just the notch, or what was picked in the setup, black, with the AI apps that were found.</summary>
    internal void Skip()
    {
        Chosen = new() { Parts = _given ?? new() { Dock = false, Start = false } };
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
            return new() { Width = 456, CornerRadius = new(22), Background = StartTile.Tint(0x1A), BorderBrush = StartTile.Tint(0x2C), BorderThickness = new(1), Padding = new(6), VerticalAlignment = VerticalAlignment.Top, Child = list };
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
        var parts = Chosen.Parts;
        List<UIElement> tips = [];
        if (parts.Notch) tips.Add(Tip(0xE8B0, "Rest the mouse on the notch to open it"));
        if (parts.Start) tips.Add(Tip(0xE71D, "Press the Windows key for all your apps"));
        if (parts.AltTab && tips.Count < 2) tips.Add(Tip(0xE8A9, "Hold Alt and press Tab to change windows"));
        tips.Add(parts.Notch ? Tip(0xE713, "The gear in the notch opens the settings") : parts.Dock ? Tip(0xE713, "Right-click the dock for the settings") : Tip(0xE713, "Start Nockle again to get to the settings"));
        if (parts.Dock) tips.Add(Tip(0xE7E8, "Quit Nockle and your taskbar comes back"));
        List<UIElement> more = [new SettingRow("Start with Windows", "power", () => Chosen.StartsUp, on => Chosen.StartsUp = on)];
        // These two change what Windows does or keep what you copy, so nobody gets them without being asked.
        if (parts.Notch) more.AddRange([new SettingRow("Volume and notifications in the notch", "alerts", () => Chosen.Alerts, on => Chosen.Alerts = on), new SettingRow("Keep the last things I copied", "copies", () => Chosen.Copies, on => Chosen.Copies = on)]);
        return Row((Box([.. tips]), 0), (Box([.. more]), 24));
    }
}

/// <summary>Holds them over the whole screen, below the notch. It waits until you are done, but stays out of the way of whatever else you open.</summary>
public sealed class WelcomeScreen : FullScreen
{
    static WelcomeScreen? _open;
    /// <summary>It is what you are looking at, so the dock stays away.</summary>
    public static bool IsUp => _open is { _leaving: false };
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

    WelcomeScreen(Settings settings, bool tryOut) : base("Welcome to Nockle", true)
    {
        ShowInTaskbar = true; // a way back to it
        SourceInitialized += (_, _) => Native.MakeOrdinary(Handle);
        foreach (var h in BarWindow.WithNotch) Native.KeepOnTop(h);
        Behind = () => Topmost ? Native.Lowest(BarWindow.WithNotch) : 0;
        bool done = false;
        Content = _view = new(settings, Backdrop.Now(), Width, Height, tryOut, tryOut ? null : Choices.Given())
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
