using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace NockleApp;

/// <summary>The three forms of the top bar. What is in it is always the same.</summary>
public static class BarStyle
{
    public const string Clear = "clear", Islands = "islands", One = "one";
    public static readonly (string Id, string Name)[] All = [(Clear, "Clear"), (Islands, "Islands"), (One, "One piece")];
    public static string Mend(string? id) => All.Any(s => s.Id == id) ? id! : Islands;
}

/// <summary>
/// What the bar lies on: nothing but a little shade, two islands in the corners that match the notch, or one piece that the
/// notch grows out of, with round corners below it like those of a screen.
/// </summary>
sealed class BarGround : FrameworkElement
{
    static readonly DependencyProperty LeftProperty = Side("LeftWide"), RightProperty = Side("RightWide");
    static DependencyProperty Side(string name) => DependencyProperty.Register(name, typeof(double), typeof(BarGround), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>How far a floating bar is from the sides of the screen.</summary>
    public static double Edge => Skin.Floating ? 8 : 0;
    /// <summary>The round corners below the bar in one piece.</summary>
    public const double Below = 16;

    readonly string _style;
    readonly Suit _suit;
    readonly Pen _rim;
    readonly Brush _shade = Shade(Skin.Dark);
    public Action Drawn = () => { };
    public BarGround(string style, Suit suit) { (_style, _suit, _rim) = (style, suit, new(suit["Rim"], 1)); IsHitTestVisible = true; }

    public double LeftWide => (double)GetValue(LeftProperty);
    public double RightWide => (double)GetValue(RightProperty);
    /// <summary>It grows and shrinks with what is on it.</summary>
    public void Fit(bool left, double wide)
    {
        var p = left ? LeftProperty : RightProperty;
        if (IsLoaded && (double)GetValue(p) > 0) Motion.To(this, p, wide, 420, 0.82);
        else { BeginAnimation(p, null); SetValue(p, wide); }
    }

    /// <summary>Dark enough at the top for white words on any wallpaper, and gone where the bar ends.</summary>
    internal static Brush Shade(Suit suit)
    {
        GradientStop Stop(string name, double at) { var s = new GradientStop { Offset = at }; BindingOperations.SetBinding(s, GradientStop.ColorProperty, new Binding("Color") { Source = suit[name] }); return s; }
        return new LinearGradientBrush([Stop("BarTop", 0), Stop("BarLow", 0.55), Stop("BarEnd", 1)], 90);
    }

    static double Corner => Math.Clamp(Skin.Of(13), 6, 17);
    static double Round => Corner * (Skin.Floating ? 1.3 : 1.14);
    /// <summary>Where the glass is, if it is made of that. The parts out of sight have no edge.</summary>
    public (Rect Left, Rect Right, double Round) Glass()
    {
        double w = ActualWidth, y = Skin.Gap, tall = BarView.Tall, e = Edge, more = Skin.Floating ? 0 : 60;
        if (_style == BarStyle.One) return (new(e - more, y, Math.Max(0, w - 2 * e + 2 * more), tall), Rect.Empty, Round);
        return (new(e - more, y, LeftWide + more, tall), new(w - e - RightWide, y, RightWide + more, tall), Round);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, y = Skin.Gap, tall = BarView.Tall;
        if (w < 1) return;
        if (_style == BarStyle.Clear) { dc.DrawRectangle(_shade, null, new(0, 0, w, y + tall)); return; }
        if (_style == BarStyle.One && !Skin.Floating)
        {
            // The notch lies over the middle of this, and its own line goes on where this one meets it.
            if (_suit.Clear) dc.DrawRectangle(_suit["Face"], null, new(0, 0, w, tall));
            else Rimmed(dc, Whole(w, tall, true), Whole(w, tall, false));
        }
        else if (_style == BarStyle.One) Piece(dc, Edge, w - 2 * Edge);
        else { Piece(dc, Edge, LeftWide); Piece(dc, w - Edge - RightWide, RightWide); }
        Drawn();
    }

    /// <summary>The same form as the notch. One that starts at the side of the screen goes on beyond it.</summary>
    void Piece(DrawingContext dc, double x, double wide)
    {
        if (wide < 1) return;
        const double more = 60;
        bool floats = Skin.Floating, left = x < 1;
        double from = floats ? x : left ? -more : x, all = floats ? wide : wide + more;
        dc.PushTransform(new TranslateTransform(from - Island.Flare, Skin.Gap));
        var form = Island.Form(new(all + 2 * Island.Flare, BarView.Tall), Corner, floats, -1, true);
        Rimmed(dc, form, form);
        dc.Pop();
    }

    /// <summary>Only the half of the line that is inside, like at the notch.</summary>
    void Rimmed(DrawingContext dc, Geometry form, Geometry line)
    {
        dc.DrawGeometry(_suit["Face"], null, form);
        dc.PushClip(form);
        dc.DrawGeometry(null, _rim, line);
        dc.Pop();
    }

    /// <summary>From one side of the screen to the other, with round corners below it. Or only the edge at its bottom.</summary>
    static Geometry Whole(double w, double y, bool closed)
    {
        double r = Math.Clamp(Skin.Of(Below - 1), 4, Below);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new(0, y + r), closed, closed);
            c.BezierTo(new(0, y + r * 0.4), new(r * 0.4, y), new(r, y), true, true);
            c.LineTo(new(w - r, y), true, true);
            c.BezierTo(new(w - r * 0.4, y), new(w, y + r * 0.4), new(w, y + r), true, true);
            if (closed) { c.LineTo(new(w, -2), true, false); c.LineTo(new(0, -2), true, false); }
        }
        g.Freeze();
        return g;
    }
}

/// <summary>A sign of a few lines, as strong as the others next to it. The icon font is too thin for this size.</summary>
sealed class LineSign : FrameworkElement
{
    readonly Geometry _form;
    readonly Pen _pen;
    public LineSign(Brush ink, string form, double wide, double tall)
    {
        (_form, Width, Height, VerticalAlignment) = (Geometry.Parse(form), wide, tall, VerticalAlignment.Center);
        _pen = new(ink, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
    }
    protected override void OnRender(DrawingContext dc) => dc.DrawGeometry(null, _pen, _form);
}

/// <summary>Two little switches: the sign for what can be turned on and off.</summary>
sealed class SwitchSign : FrameworkElement
{
    readonly Brush _ink;
    readonly Pen _pen;
    public SwitchSign(Brush ink) { (_ink, _pen, Width, Height, VerticalAlignment) = (ink, new(ink, 1.3), 16, 14, VerticalAlignment.Center); }
    protected override void OnRender(DrawingContext dc)
    {
        foreach (var (y, x) in new[] { (0.0, 13.0), (8.0, 3.0) })
        {
            dc.DrawRoundedRectangle(null, _pen, new(0.65, y + 0.65, 14.7, 4.7), 2.35, 2.35);
            dc.DrawEllipse(_ink, null, new(x, y + 3), 3, 3);
        }
    }
}

/// <summary>Our own face, which blinks when the mouse comes to it.</summary>
sealed class FaceSign : Border
{
    readonly ScaleTransform[] _eyes = [new(1, 1), new(1, 1)];
    public FaceSign(Suit suit)
    {
        (Width, Height, CornerRadius, Background, VerticalAlignment) = (26, 16, new(8), suit["Strong"], VerticalAlignment.Center);
        var both = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        foreach (var e in _eyes) both.Children.Add(new Border { Width = 3.5, Height = 7.5, CornerRadius = new(1.75), Background = suit["OnStrong"], Margin = new(2.4, 0, 2.4, 0), RenderTransform = e, RenderTransformOrigin = new(0.5, 0.5) });
        Child = both;
        SnapsToDevicePixels = false;
        UseLayoutRounding = false;
    }
    public void Blink() { if (!Motion.Off) foreach (var e in _eyes) Motion.Steps(e, ScaleTransform.ScaleYProperty, (0.12, 80, null), (1, 260, new Spring { Damping = 0.5 })); }
}

/// <summary>
/// What the top bar shows. On the left our face, the app in use, places and pictures of the screen; on the right the
/// background apps, search, the switches, the battery and the time. The notch is between them.
/// </summary>
public sealed class BarView : Grid
{
    public const double Tall = 34;
    /// <summary>As far down as it goes. A floating one starts a little below the edge, in line with the notch.</summary>
    public static double Reach => Tall + Skin.Gap;
    /// <summary>These open a menu under their left end, the others a panel under their middle.</summary>
    static readonly string[] OnLeft = ["face", "app", "places", "capture"];
    public static bool IsLeft(string id) => OnLeft.Contains(id);

    /// <summary>What was clicked, or came under the mouse, and where its panel should open.</summary>
    public Action<string, double>? Clicked, Entered;
    public Action<double>? Scrolled;

    readonly Suit _suit;
    readonly BarGround _ground;
    readonly GlassPane[] _panes;
    readonly StackPanel _left = Line(HorizontalAlignment.Left), _right = Line(HorizontalAlignment.Right);
    readonly RectangleGeometry _leftClip = new(), _rightClip = new();
    readonly TextBlock _app, _date, _time;
    readonly BatteryIcon _battery;
    readonly Dictionary<string, Button> _items = [];
    static StackPanel Line(HorizontalAlignment at) => new() { Orientation = Orientation.Horizontal, HorizontalAlignment = at, VerticalAlignment = VerticalAlignment.Top, Height = Tall };

    public BarView(string style = BarStyle.Islands)
    {
        // On the bare wallpaper words are always white. Otherwise it is made of the same as the notch.
        _suit = style == BarStyle.Clear ? Skin.Dark : Skin.Notch;
        Resources.MergedDictionaries.Add(_suit.Book);
        _ground = new(style, _suit) { Drawn = Drawn };
        _panes = style == BarStyle.Clear ? [] : [new() { Of = _suit }, new() { Of = _suit }];
        foreach (var p in _panes) Children.Add(p);
        Children.Add(_ground);

        Button Add(StackPanel to, string id, string tip, params UIElement[] parts)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var p in parts) row.Children.Add(p);
            var b = _items[id] = new() { Content = row, ToolTip = tip.Length > 0 ? tip : null, Style = (Style)Application.Current.Resources["BarItem"] };
            System.Windows.Automation.AutomationProperties.SetName(b, tip.Length > 0 ? tip : id);
            ToolTipService.SetInitialShowDelay(b, 700);
            double At() => b.TranslatePoint(new(IsLeft(id) ? 0 : b.ActualWidth / 2, 0), this).X;
            b.Click += (_, _) => Clicked?.Invoke(id, At());
            b.MouseEnter += (_, _) => Entered?.Invoke(id, At());
            to.Children.Add(b);
            return b;
        }
        var face = new FaceSign(_suit);
        Add(_left, "face", "", face).MouseEnter += (_, _) => face.Blink();
        Add(_left, "app", "", _app = Text("Desktop", true));
        (_app.MaxWidth, _app.TextTrimming) = (220, TextTrimming.CharacterEllipsis);
        Add(_left, "places", "", Text("Places"));
        Add(_left, "capture", "", Text("Capture"));

        Add(_right, "apps", "Background apps", new LineSign(_suit["Text"], "M 1,1 L 5.25,5.25 L 9.5,1", 10.5, 6.5));
        Add(_right, "find", "Search", new LineSign(_suit["Text"], "M 10.9,6.1 A 4.9,4.9 0 1 1 1.1,6.1 A 4.9,4.9 0 1 1 10.9,6.1 M 9.7,9.7 L 13.6,13.6", 14.5, 14.5));
        Add(_right, "control", "Wi-Fi, sound and more", new SwitchSign(_suit["Text"])).MouseWheel += (_, e) => Scrolled?.Invoke(e.Delta > 0 ? 0.02 : -0.02);
        Add(_right, "battery", "Battery", _battery = new(_suit)).Visibility = Visibility.Collapsed;
        Add(_right, "clock", "Calendar and notifications", _date = Text(""), _time = Text("", true));
        System.Windows.Documents.Typography.SetNumeralAlignment(_time, FontNumeralAlignment.Tabular); // it stands still while the seconds run
        _date.Margin = new(0, 0, 8, 0);
        Children.Add(_left);
        Children.Add(_right);

        if (style == BarStyle.Clear) foreach (var side in new[] { _left, _right }) side.Effect = new DropShadowEffect { BlurRadius = 5, ShadowDepth = 1, Direction = 270, Opacity = 0.55 };
        else if (style == BarStyle.Islands) (_left.Clip, _right.Clip) = (_leftClip, _rightClip);
        _left.SizeChanged += (_, e) => _ground.Fit(true, e.NewSize.Width + _left.Margin.Left - BarGround.Edge + 8);
        _right.SizeChanged += (_, e) => _ground.Fit(false, e.NewSize.Width + _right.Margin.Right - BarGround.Edge + 8);
        Refit();
    }

    /// <summary>The notch floats now, or no longer: the bar stays in line with it.</summary>
    public void Refit()
    {
        Height = Reach + BarGround.Below;
        double e = BarGround.Edge + 6;
        (_left.Margin, _right.Margin) = (new(e, Skin.Gap, 0, 0), new(0, Skin.Gap, e, 0));
        _ground.InvalidateVisual();
    }

    /// <summary>The words never stick out while an island is still on its way to its new size.</summary>
    void Drawn()
    {
        double lead = _left.Margin.Left - BarGround.Edge, tail = _right.Margin.Right - BarGround.Edge;
        _leftClip.Rect = new(-lead, 0, Math.Max(0, _ground.LeftWide), Tall);
        _rightClip.Rect = new(_right.ActualWidth + tail - _ground.RightWide, 0, Math.Max(0, _ground.RightWide), Tall);
        if (_panes.Length == 0) return;
        var (left, right, round) = _ground.Glass();
        _panes[0].Put(left, round, !Skin.Floating);
        _panes[1].Put(right, round, !Skin.Floating);
    }
    /// <summary>The bar slides: glass shows something else then.</summary>
    public void Slides() { if (_suit.Clear) foreach (var p in _panes) p.Moved(); }

    /// <summary>The one whose panel is open stays lit.</summary>
    public void Light(string? open)
    {
        if (open is "network" or "sound") open = "control"; // they open from there
        foreach (var (id, b) in _items) b.Tag = id == open ? "open" : null;
    }
    internal Button Item(string id) => _items[id];

    public static string GlyphFor(int bars) => bars switch { <= 1 => "\uE872", 2 => "\uE873", 3 => "\uE874", _ => "\uE701" };
    public static string GlyphFor(Sound v) => v.Muted ? "\uE74F" : v.Level switch { <= 0 => "\uE992", < 0.34 => "\uE993", < 0.67 => "\uE994", _ => "\uE995" };

    /// <summary>Whether a window reaches into the space along the top of the screen.</summary>
    public static bool NeededBy(IEnumerable<Win> windows, int tall, Native.RECT screen) =>
        windows.Any(w => !w.Minimized && w.Where.T < screen.T + tall - 2 && w.Where.B > screen.T && w.Where.L < screen.R && w.Where.R > screen.L);

    public void ShowApp(string name) { if (_app.Text != name) { _app.Text = name; if (!Motion.Off) Motion.To(_app, OpacityProperty, 1, 260, 1, 0, 0); } }

    public static string GlyphFor(Net n) => !n.Online ? "\uF384" : !n.Wifi ? "\uE839" : GlyphFor(n.Bars);
    public static string NameFor(Net n) => n.Online ? $"{(n.Wifi ? "Wi-Fi" : "Cable")}: {n.Name}" : "Not connected";
    public static string NameFor(Sound v) => v.Muted ? "Muted" : $"Volume {v.Level:0%}";

    public void ShowTime(DateTime now)
    {
        string date = Local.ClockDate(now), time = Local.Time(now, true);
        if (_date.Text != date) { _date.Text = date; _date.Visibility = date.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }
        if (_time.Text != time) _time.Text = time;
    }

    public void Show(Status s)
    {
        _items["battery"].Visibility = s.Battery == null ? Visibility.Collapsed : Visibility.Visible;
        if (s.Battery is not { } b) return;
        _battery.Set(b.Percent / 100.0, b.Plugged);
        _items["battery"].ToolTip = $"{b.Percent}%, {(b.Plugged ? "plugged in" : "on battery")}";
    }

    TextBlock Text(string s, bool strong = false) => new() { Text = s, FontSize = 13, FontWeight = strong ? FontWeights.Bold : FontWeights.Medium, Foreground = _suit["Text"], VerticalAlignment = VerticalAlignment.Center };
}

sealed class BatteryIcon : FrameworkElement
{
    double _level = 1;
    bool _plugged;
    readonly Suit _suit;
    static readonly Geometry Bolt = Geometry.Parse("M 7.2,0 L 1.4,7 L 5,7 L 3.8,12 L 9.6,5 L 6,5 Z");

    public BatteryIcon(Suit? suit = null) { (_suit, Width, Height, VerticalAlignment) = (suit ?? Skin.Dock, W, H, VerticalAlignment.Center); }
    public void Set(double level, bool plugged) { if ((level, plugged) == (_level, _plugged)) return; (_level, _plugged) = (level, plugged); InvalidateVisual(); }

    public const double W = 27, H = 13;
    protected override void OnRender(DrawingContext dc) => Draw(dc, _level, _plugged, _suit);

    public static void Draw(DrawingContext dc, double level, bool plugged, Suit? suit = null)
    {
        suit ??= Skin.Dock;
        Brush fill = plugged ? new SolidColorBrush(Color.FromRgb(0x4C, 0xD9, 0x64)) : level <= 0.2 ? new SolidColorBrush(UsedBar.Colour(0.95)) : suit["Text"];
        dc.DrawRoundedRectangle(null, new(suit["Outline"], 1), new(0.5, 0.5, 23, 12), 3.8, 3.8);
        dc.DrawRoundedRectangle(suit["Outline"], null, new(25, 4.2, 1.8, 4.6), 0.9, 0.9);
        dc.DrawRoundedRectangle(fill, null, new(2.5, 2.5, Math.Max(2, 19 * level), 8), 2.2, 2.2);
        if (!plugged) return;
        dc.PushTransform(new TranslateTransform(6.5, 0.5));
        dc.DrawGeometry(Brushes.White, new Pen(Brushes.Black, 1.2) { LineJoin = PenLineJoin.Round }, Bolt);
        dc.DrawGeometry(Brushes.White, null, Bolt);
        dc.Pop();
    }
}
