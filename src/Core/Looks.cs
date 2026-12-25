using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>A small desktop with the notch and the dock on it, in any look. Everything is laid out on 720 x 450 units and then made to fit.</summary>
public sealed class Desk : FrameworkElement
{
    public const double W = 720, H = 450;

    /// <summary>What all the pictures share: the wallpaper, sharp and in as many soft ones as were needed, and the icons.</summary>
    public sealed class Things(ImageSource? wall, ImageSource[] icons)
    {
        public ImageSource? Wall => wall;
        /// <summary>Start, some apps, and the bin at the end, which always stays as Windows has it.</summary>
        public ImageSource[] Icons => icons;
        readonly Dictionary<int, ImageSource> _soft = [];

        /// <summary>This PC's own.</summary>
        public static Things Load(Settings s)
        {
            var apps = (s.DockApps ?? []).Append(AppList.Explorer).Distinct().Take(6).Select(AppIcons.For).ToArray();
            Task.WaitAll(apps, 700); // they are there already, unless this is the first thing you do
            return new(Backdrop.Plain(1440), [NockleApp.Icons.Start(), .. apps.Where(a => a.IsCompletedSuccessfully).Select(a => a.Result).OfType<ImageSource>().Take(5), .. new[] { NockleApp.Icons.RecycleBin() }.OfType<ImageSource>()]);
        }
        BitmapSource? _small;
        readonly Dictionary<(ImageSource, string, Color), ImageSource> _painted = [];

        public ImageSource? Soft(int radius)
        {
            if (wall is not BitmapSource b) return null;
            _small ??= new TransformedBitmap(b, new ScaleTransform(480.0 / b.PixelWidth, 480.0 / b.PixelWidth));
            return _soft.TryGetValue(radius, out var s) ? s : _soft[radius] = Backdrop.Soften(_small, radius, 1);
        }
        public ImageSource Painted(ImageSource icon, string how, Color accent)
        {
            if (how == "normal" || icon == icons[^1]) return icon;
            var key = (icon, how, how == "tinted" ? accent : default);
            return _painted.TryGetValue(key, out var p) ? p : _painted[key] = IconPaint.Of(icon, how, accent);
        }
    }

    static readonly DependencyProperty DownProperty = DependencyProperty.Register("Down", typeof(double), typeof(Desk), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    readonly Things _with;
    /// <summary>Too small for words: only the shapes and a few icons.</summary>
    readonly bool _tiny;
    readonly Suit _notch = new(), _dock = new();
    Outfit _look = Outfit.All[0];
    bool _floats, _bar;
    string _style = BarStyle.Islands;
    double _round = Skin.Rounded, _size = Skin.Usual, _frost = Skin.Frosted / 100;
    Color? _tint;
    string _icons = "normal";
    double _bent = 1, _shine = 1, _shadow = 1, _grow = Skin.Growing / 100;
    static readonly DependencyProperty NearProperty = DependencyProperty.Register("Near", typeof(double), typeof(Desk), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>As if the mouse were on the dock, to show how its icons grow.</summary>
    public void Near(bool on) => Motion.To(this, NearProperty, on ? 1 : 0, 420, 0.8);

    static readonly DependencyProperty WideProperty = Size("Wide"), TallProperty = Size("Tall"), CurveProperty = Size("Curve");
    static DependencyProperty Size(string name) => DependencyProperty.Register(name, typeof(double), typeof(Desk), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    bool _alone;
    /// <summary>Only the notch, empty and in this size. Somebody else puts something on it.</summary>
    public void Alone(double wide, double tall, double corner, bool glide)
    {
        _alone = true;
        Motion.To(this, WideProperty, wide, glide ? 560 : 1, 0.72);
        Motion.To(this, TallProperty, tall, glide ? 560 : 1, 0.72);
        Motion.To(this, CurveProperty, corner, glide ? 400 : 1);
    }
    /// <summary>How far below the top a floating notch is on this picture.</summary>
    public const double Hang = 12;

    public Desk(Things with, bool tiny) { (_with, _tiny) = (with, tiny); RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); }

    public void Wear(Settings s, bool glide = false)
    {
        Wear(Outfit.Of(s.Look), s.Floating, s.TopBar, s.Round, glide, s.BarStyle);
        (_size, _frost, _tint, _icons) = (s.IconSize, s.Frost / 100, s.Tint.Length > 0 ? Skin.Rgb(s.Tint) : null, s.IconStyle);
        (_bent, _shine, _shadow, _grow) = (s.Bend / 50, s.Shine / 50, s.Shadow / 50, s.Grow / 100);
        _notch.Accent(Skin.Rgb(s.Accent));
        _dock.Accent(Skin.Rgb(s.Accent));
        InvalidateVisual();
    }
    public void Wear(Outfit look, bool floats, bool bar, double round, bool glide, string? style = null)
    {
        if (style != null) _style = BarStyle.Mend(style);
        (_look, _bar, _round) = (look, bar, round);
        _notch.Wear(look.Notch);
        _dock.Wear(look.Dock);
        if (_floats != floats || !glide) Motion.To(this, DownProperty, floats ? 1 : 0, glide ? 460 : 1, 0.7);
        _floats = floats;
        InvalidateVisual();
    }

    static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    static FormattedText Text(string s, double size, Brush b) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, b, 1.5);
    internal static readonly Brush Cover = new LinearGradientBrush([new(Color.FromRgb(0x7D, 0x2F, 0x7E), 0), new(Color.FromRgb(0xF0, 0x56, 0x7F), 0.45), new(Color.FromRgb(0xFF, 0xB2, 0x7A), 0.62), new(Color.FromRgb(0x5B, 0x2A, 0x66), 0.63), new(Color.FromRgb(0x2B, 0x14, 0x40), 1)], 90),
        Shade = new LinearGradientBrush([new(Color.FromArgb(0, 0, 0, 0), 0.3), new(Color.FromArgb(0x90, 0, 0, 0), 1)], 90);
    static readonly Pen Rim = new(new LinearGradientBrush([new(Color.FromArgb(0xD0, 255, 255, 255), 0), new(Color.FromArgb(0x38, 255, 255, 255), 0.5), new(Color.FromArgb(0xB0, 255, 255, 255), 1)], new Point(0, 0), new Point(1, 1)), 1.3);
    static Brush B(double a, Color c) => new SolidColorBrush(Color.FromArgb((byte)(255 * Math.Clamp(a, 0, 1)), c.R, c.G, c.B));

    static void Scene(DrawingContext dc, ImageSource? wall)
    {
        if (wall == null) { PartsPicture.Scene(dc, W, H); return; }
        double k = Math.Max(W / wall.Width, H / wall.Height), w = wall.Width * k, h = wall.Height * k;
        dc.DrawImage(wall, new((W - w) / 2, (H - h) / 2, w, h));
    }

    protected override Geometry GetLayoutClip(Size s) => new RectangleGeometry(new(RenderSize));

    protected override void OnRender(DrawingContext dc)
    {
        double k = ActualWidth / W, down = (double)GetValue(DownProperty);
        dc.PushTransform(new ScaleTransform(k, k));
        dc.PushClip(new RectangleGeometry(new(0, 0, W, H), (_tiny ? 16 : 26) / k, (_tiny ? 16 : 26) / k));
        Scene(dc, _with.Wall);
        if (_bar)
        {
            double tall = _tiny ? 36 : 24, y = _style == BarStyle.Clear ? 0 : down * (_tiny ? 20 : Hang), side = _tiny ? 190 : 0;
            var ink = _style == BarStyle.Clear ? Skin.Dark : _notch;
            var (app, time) = (Text(_alone ? "Files" : "Files     Places", 11.5, ink["Text"]), Text(_alone ? "9:41" : "Thu 24 Dec   9:41", 11.5, ink["Text"]));
            double left = side > 0 ? side : app.Width + 30, right = side > 0 ? side : time.Width + 30;
            if (OneSheet) Sheet(dc, down);
            else BarSketch.Ground(dc, _style, ink, new(0, y, W, tall), left, right, _floats ? 8 : 0, _tiny ? 2 : 1);
            if (!_tiny)
            {
                double in_ = _floats && _style != BarStyle.Clear ? 8 : 0;
                dc.DrawText(app, new(16 + in_, y + (tall - app.Height) / 2));
                dc.DrawText(time, new(W - 16 - in_ - time.Width, y + (tall - time.Height) / 2));
            }
        }
        Notch(dc, down);
        if (!_alone) Dock(dc);
        dc.Pop();
        dc.Pop();
    }

    void Notch(DrawingContext dc, double down)
    {
        double w = _tiny ? 230 : 440, h = _tiny ? 58 : 150, y = down * (_tiny ? 20 : Hang), corner = _tiny ? 28 : Skin.OpenCorner(_round);
        if (_alone) (w, h, corner) = (Math.Max(0, (double)GetValue(WideProperty)), Math.Max(0, (double)GetValue(TallProperty)), Math.Max(0, (double)GetValue(CurveProperty)));
        // Between hanging and floating its upper corners grow out of the edge of the screen.
        double top = down > 0.02 ? y : -corner - 2;
        if (OneSheet) { } // already there, with the bar
        else if (_bar && _style == BarStyle.One)
        {
            // Out of the bar, as in reality.
            Geometry Form(bool closed) => Grown(w, h, corner, down > 0.02 ? 1 : -2, closed);
            dc.PushTransform(new TranslateTransform(W / 2 - w / 2 - Island.Flare, y));
            dc.DrawGeometry(_notch["Face"], null, Form(true));
            dc.DrawGeometry(null, new(_notch["Rim"], _tiny ? 3 : 1), Form(false));
            dc.Pop();
        }
        else Surface(dc, _notch, new(W / 2 - w / 2, top, w, y + h - top), corner);
        if (_tiny || _alone) return;
        double x = W / 2 - w / 2 + 12, t = y + 12, all = w - 34, song = all * 1.6 / 2.6, tall = h - 24, r = Math.Max(3, _round * 0.72);
        var card = new Rect(x, t, song, tall);
        dc.DrawRoundedRectangle(Cover, null, card, r, r);
        dc.DrawRoundedRectangle(Shade, null, card, r, r);
        dc.DrawText(Text("Midnight Drive", 15, Brushes.White), new(x + 14, t + tall - 60));
        dc.PushOpacity(0.8);
        dc.DrawText(Text("The Example Band", 12, Brushes.White), new(x + 14, t + tall - 40));
        dc.Pop();
        dc.DrawRoundedRectangle(B(0.33, Colors.White), null, new(x + 14, t + tall - 16, song - 28, 4), 2, 2);
        dc.DrawRoundedRectangle(Brushes.White, null, new(x + 14, t + tall - 16, (song - 28) * 0.39, 4), 2, 2);
        var sky = new Rect(x + song + 10, t, all - song, tall);
        dc.DrawRoundedRectangle(_notch["Tile"], null, sky, r, r);
        var (degrees, place) = (Text(Local.Degrees(18), 30, _notch["Text"]), Text("Lisbon", 12, _notch["Dim"]));
        double middle = sky.X + sky.Width / 2;
        dc.DrawText(degrees, new(middle - degrees.Width / 2 + 3, sky.Y + sky.Height / 2 - 32));
        dc.DrawText(place, new(middle - place.Width / 2, sky.Y + sky.Height / 2 + 12));
    }

    void Dock(DrawingContext dc)
    {
        double size = _tiny ? 54 : _size, gap = _tiny ? 17 : 9, side = _tiny ? 34 : 13, pad = _tiny ? 11 : 9;
        ImageSource[] all = _tiny ? [.. _with.Icons.Take(5)] : _with.Icons;
        double w = all.Length * (size + gap) - gap + 2 * side, h = size + 2 * pad, x = W / 2 - w / 2, y = H - (_tiny ? 26 : 14) - h;
        // The mouse is on the middle one.
        double near = (double)GetValue(NearProperty), slot = size + gap, first = x + side - gap / 2, mouse = first + slot * ((all.Length - 1) / 2 + 0.5);
        double At(double at) => near == 0 ? at : Lens.At(at, mouse, near, _grow);
        double left = At(x);
        Surface(dc, _dock, new(left, y, At(x + w) - left, h), Math.Min(_tiny ? _round * 1.4 : _round, h / 2));
        for (int i = 0; i < all.Length; i++)
        {
            double a = At(first + i * slot), b = At(first + (i + 1) * slot), wide = (b - a) * size / slot;
            dc.DrawImage(_with.Painted(all[i], _tiny ? "normal" : _icons, _dock.Colour("Accent")), new((a + b - wide) / 2, y + pad + size - wide, wide, wide));
        }
    }

    /// <summary>Black, white, or glass that shows the wallpaper behind it, bent at its edge.</summary>
    Geometry Grown(double w, double h, double corner, double top, bool closed) => Island.Form(new(w + 2 * Island.Flare, h), corner / 1.3, false, top, closed, _tiny ? 36 : 24);
    /// <summary>Bar and notch of the same glass, in one piece.</summary>
    bool OneSheet => _bar && _style == BarStyle.One && _notch.Clear;
    void Sheet(DrawingContext dc, double down)
    {
        var (w, h, corner) = _alone ? ((double)GetValue(WideProperty), (double)GetValue(TallProperty), (double)GetValue(CurveProperty)) : _tiny ? (230, 58, 28) : (440, 150, Skin.OpenCorner(_round));
        double tall = _tiny ? 36 : 24, y = down * (_tiny ? 20 : Hang), side = 8 * down;
        var notch = Grown(Math.Max(0, w), Math.Max(0, h), corner, 1, true).Clone();
        notch.Transform = new TranslateTransform(W / 2 - w / 2 - Island.Flare, y);
        // One that hangs goes on beyond the edges of the screen, where its line isn't seen.
        Geometry bar = down > 0.02 ? new RectangleGeometry(new(side, y, W - 2 * side, tall), tall * 0.42, tall * 0.42) : new RectangleGeometry(new(-9, -9, W + 18, tall + 9));
        var all = Geometry.Combine(bar, notch, GeometryCombineMode.Union, null);
        dc.PushClip(all);
        Scene(dc, _with.Soft(Math.Clamp((int)Math.Round((1 + 15 * _frost * _frost + 5 * _frost) * 0.67), 1, 14)));
        dc.DrawRectangle(B(0.20 + 0.40 * _frost, Color.FromRgb(18, 19, 26)), null, new(0, 0, W, H));
        if (_tint is { } t) dc.DrawRectangle(B(0.36, t), null, new(0, 0, W, H));
        dc.Pop();
        dc.PushOpacity(Math.Min(1, _shine) * 0.75);
        dc.DrawGeometry(null, new(_notch["Line"], _tiny ? 3 : 1.4), all);
        dc.Pop();
    }

    void Surface(DrawingContext dc, Suit of, Rect r, double corner)
    {
        if (!of.Clear) { dc.DrawRoundedRectangle(of["Face"], new(of["Rim"], _tiny ? 3 : 1), r, corner, corner); return; }
        if (!_tiny && _shadow > 0)
            for (int i = 1; i <= 6; i++) dc.DrawRoundedRectangle(B(0.035 * _shadow, Colors.Black), null, Rect.Offset(Rect.Inflate(r, i * 1.6, i * 1.6), 0, 4), corner + i * 1.6, corner + i * 1.6);
        var soft = _with.Soft(Math.Clamp((int)Math.Round((1 + 15 * _frost * _frost + 5 * _frost) * 0.67), 1, 14));
        const int steps = 8;
        double wide = Math.Min(22, r.Height * 0.3);
        Point c = new(r.X + r.Width / 2, r.Y + r.Height / 2);
        for (int i = 0; i <= steps; i++)
        {
            double inset = wide * i / steps, more = 1 - (double)i / steps, push = 26 * more * more * _bent;
            var part = Rect.Inflate(r, -inset, -inset);
            dc.PushClip(new RectangleGeometry(part, Math.Max(1, corner - inset), Math.Max(1, corner - inset)));
            dc.PushTransform(new ScaleTransform(1 + 2 * push / r.Width, 1 + 2 * push / r.Height, c.X, c.Y));
            Scene(dc, soft);
            dc.Pop();
            dc.Pop();
        }
        // Smoked, or milky, and then its own colour.
        dc.DrawRoundedRectangle(of.Made == Made.Milk ? B(0.42 + 0.30 * _frost, Color.FromRgb(0xA4, 0xAC, 0xBE)) : B(0.20 + 0.40 * _frost, Color.FromRgb(18, 19, 26)), null, r, corner, corner);
        if (_tint is { } t) dc.DrawRoundedRectangle(B(0.36, t), null, r, corner, corner);
        // More light than usual spills over to the inside, and fades there.
        if (_shine > 1) for (double i = 0.5; i < 7; i++) dc.DrawRoundedRectangle(null, new(B((_shine - 1) * 0.42 * Math.Pow(1 - i / 7, 2), Colors.White), 1.05), Rect.Inflate(r, -i, -i), Math.Max(1, corner - i), Math.Max(1, corner - i));
        dc.PushOpacity(Math.Min(1, _shine));
        dc.DrawRoundedRectangle(null, Rim, Rect.Inflate(r, -0.6, -0.6), corner, corner);
        dc.Pop();
    }
}

/// <summary>The top bar as a small drawing: a screen with only that and the notch.</summary>
sealed class BarSketch(string style) : FrameworkElement
{
    static readonly Brush Sky = new LinearGradientBrush(Color.FromRgb(0x5B, 0x6C, 0xD8), Color.FromRgb(0xC5, 0x6F, 0x9E), 25);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        const double tall = 9;
        dc.PushClip(new RectangleGeometry(new(0, 0, w, h), 7, 7));
        dc.DrawRectangle(Sky, null, new(0, 0, w, h));
        if (style != "") Ground(dc, style, Skin.Dark, new(0, 0, w, tall), 27, 27, 0, 0);
        double deep = style == BarStyle.One ? tall + 4 : tall;
        dc.DrawRoundedRectangle(Skin.Dark["Face"], null, new(w / 2 - 13, -5, 26, deep + 5), 4, 4);
        if (style != "") foreach (double x in new[] { 5.0, 13, w - 21, w - 11 }) dc.DrawRoundedRectangle(Skin.Dark["Text"], null, new(x, 3.4, 6, 2.2), 1.1, 1.1);
        dc.Pop();
    }

    /// <summary>What the bar lies on, in any size.</summary>
    /// <param name="off">How far a floating one is from the sides.</param>
    internal static void Ground(DrawingContext dc, string style, Suit suit, Rect r, double left, double right, double off, double line)
    {
        if (style == BarStyle.Clear) { dc.DrawRectangle(BarGround.Shade(Skin.Dark), null, r); return; }
        var fill = suit.Clear ? suit["Plain"] : suit["Face"];
        var rim = line > 0 ? new Pen(suit[suit.Clear ? "Line" : "Rim"], line) : null;
        double corner = r.Height * 0.42;
        dc.PushClip(new RectangleGeometry(new(r.X, r.Y - 2, r.Width, r.Height * 2)));
        if (style == BarStyle.One && off == 0)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new(r.Left, r.Bottom + corner), true, false);
                c.QuadraticBezierTo(new(r.Left, r.Bottom), new(r.Left + corner, r.Bottom), true, true);
                c.LineTo(new(r.Right - corner, r.Bottom), true, true);
                c.QuadraticBezierTo(new(r.Right, r.Bottom), new(r.Right, r.Bottom + corner), true, true);
                c.LineTo(new(r.Right, r.Top - 1), false, false);
                c.LineTo(new(r.Left, r.Top - 1), false, false);
            }
            dc.DrawGeometry(fill, rim, g);
        }
        else if (style == BarStyle.One) dc.DrawRoundedRectangle(fill, rim, new(r.X + off, r.Y, r.Width - 2 * off, r.Height), corner, corner);
        else
        {
            // Those at the edge of the screen go on beyond it.
            double more = off > 0 ? 0 : corner + 3, up = off > 0 ? 0 : corner + 3;
            dc.DrawRoundedRectangle(fill, rim, new(r.X + off - more, r.Y - up, left + more, r.Height + up), corner, corner);
            dc.DrawRoundedRectangle(fill, rim, new(r.Right - off - right, r.Y - up, right + more, r.Height + up), corner, corner);
        }
        dc.Pop();
    }
}

/// <summary>One of a few to choose from, which paints itself new whenever something about it changes.</summary>
public sealed class Choice : RadioButton
{
    public string Id { get; }
    /// <param name="paint">Told whether it is the chosen one, and whether the mouse or the keyboard is on it.</param>
    public Choice(string group, string id, string name, FrameworkElement face, Action chosen, Action<bool, bool> paint)
    {
        (GroupName, Id, Content) = (group, id, face);
        Style = (Style)Application.Current.Resources["Bare"];
        System.Windows.Automation.AutomationProperties.SetName(this, name);
        void Paint() => paint(IsChecked == true, IsMouseOver || IsKeyboardFocused);
        Checked += (_, _) => { Paint(); if (!Reading) chosen(); };
        Unchecked += (_, _) => Paint();
        MouseEnter += (_, _) => Paint();
        MouseLeave += (_, _) => Paint();
        IsKeyboardFocusedChanged += (_, _) => Paint();
        Paint();
    }
    /// <summary>It is only being shown how things are.</summary>
    internal bool Reading { get; set; }
    internal void Show(bool on) { Reading = true; IsChecked = on; Reading = false; }
}

/// <summary>A look as a small file, to give to somebody else.</summary>
public static partial class LookFile
{
    public const string Kind = ".nocklelook";
    [GeneratedRegex("^#[0-9a-fA-F]{6}$")] private static partial Regex Hex();
    sealed record Kept(string Look, bool Floating, bool TopBar, double Frost, string Tint, string Accent, double Round, double IconSize, string IconStyle, double Bend = 50, double Shine = 50, double Shadow = 50, double Grow = Skin.Growing, string? BarStyle = null);

    public static string Write(Settings s) => JsonSerializer.Serialize(new Kept(s.Look, s.Floating, s.TopBar, s.Frost, s.Tint, s.Accent, s.Round, s.IconSize, s.IconStyle, s.Bend, s.Shine, s.Shadow, s.Grow, s.BarStyle), new JsonSerializerOptions { WriteIndented = true });

    /// <summary>False if that isn't a look. It may come from anybody, so nothing of it is taken on trust.</summary>
    public static bool Read(string text, Settings into)
    {
        Kept? k;
        try { k = text.Length > 4000 ? null : JsonSerializer.Deserialize<Kept>(text); }
        catch (JsonException) { return false; }
        if (k == null || Outfit.All.All(o => o.Id != k.Look) || !IconPaint.All.Any(i => i.Id == k.IconStyle) || k.Accent == null || !Hex().IsMatch(k.Accent) || k.Tint == null || k.Tint.Length > 0 && !Hex().IsMatch(k.Tint)) return false;
        (into.Look, into.Floating, into.TopBar, into.Tint, into.Accent, into.IconStyle) = (k.Look, k.Floating, k.TopBar, k.Tint.ToLowerInvariant(), k.Accent.ToLowerInvariant(), k.IconStyle);
        if (k.BarStyle != null) into.BarStyle = BarStyle.Mend(k.BarStyle);
        (into.Frost, into.Round, into.IconSize) = (Math.Clamp(k.Frost, 0, 100), Math.Clamp(k.Round, 6, 34), Math.Clamp(k.IconSize, 36, 64));
        (into.Bend, into.Shine, into.Shadow, into.Grow) = (Math.Clamp(k.Bend, 0, 100), Math.Clamp(k.Shine, 0, 100), Math.Clamp(k.Shadow, 0, 100), Math.Clamp(k.Grow, 0, 100));
        Daylight.Chosen(into);
        return true;
    }
}

/// <summary>The page for how Nockle looks: a large picture, four looks to start from, and what can be changed about them. The real notch and dock change along.</summary>
public sealed class LooksView : Grid
{
    readonly Settings _s;
    readonly Desk _big;
    readonly StackPanel[] _glass;
    readonly SettingRow _floating, _follow;
    /// <summary>The usual things, and the finer ones in their place.</summary>
    readonly StackPanel _first, _second;
    readonly Button _more;
    internal bool Deep { get; private set; }
    internal SettingRow Follow => _follow;
    /// <summary>What was changed by pulling something, to be saved once it is let go.</summary>
    string? _loose;
    readonly DispatcherTimer _later = new() { Interval = TimeSpan.FromMilliseconds(350) };
    internal List<Choice> Choices { get; } = [];
    internal Dictionary<string, Slider> Sliders { get; } = [];
    readonly Dictionary<string, Func<double>> _now = [];
    public Action Done = () => { };

    public LooksView(Settings s, Desk.Things with)
    {
        _s = s;
        Width = 1240;
        ColumnDefinitions.Add(new() { Width = new(Desk.W) });
        ColumnDefinitions.Add(new() { Width = new(40) });
        ColumnDefinitions.Add(new());

        _big = new(with, false) { Width = Desk.W, Height = Desk.H };
        var outline = new Border { CornerRadius = new(26), BorderBrush = StartTile.Tint(0x40), BorderThickness = new(1), IsHitTestVisible = false };
        var looks = new UniformRow(16);
        foreach (var o in Outfit.All) looks.Children.Add(Card(o, with));
        looks.Margin = new(0, 18, 0, 0);
        _follow = new("Light and dark follow Windows", "daylight", () => s.FollowWindows, on => Set(nameof(Settings.FollowWindows), () => Daylight.Turn(s, on)));
        Children.Add(new StackPanel { Children = { new Grid { Children = { _big, outline } }, looks, Plate(_follow, new(0, 20, 0, 0)) } });

        _floating = new("Floating notch", "floating", () => s.Floating, on => Set(nameof(Settings.Floating), () => s.Floating = on));
        var tints = Dots("tint", ["", .. Outfit.Accents], c => Set(nameof(Settings.Tint), () => s.Tint = c));
        var glass = SettingsView.Box("Glass", new StackPanel { Margin = new(14, 8, 14, 10), Children =
        {
            Line("Clear", Slide("Glass", 0, 100, () => s.Frost, v => s.Frost = v, nameof(Settings.Frost)), "Frosted"),
            Line("Tint", tints),
        } });
        var colour = SettingsView.Box("Colour", new Border { Padding = new(14, 12, 14, 12), Child = Dots("accent", Outfit.Accents, c => Set(nameof(Settings.Accent), () => s.Accent = c)) });
        var shape = SettingsView.Box("Shape", new StackPanel { Children =
        {
            new StackPanel { Margin = new(14, 6, 14, 2), Children =
            {
                Line("Roundness", Slide("Roundness", 6, 34, () => s.Round, v => s.Round = v, nameof(Settings.Round))),
                Line("Icon size", Slide("Icon size", 36, 64, () => s.IconSize, v => s.IconSize = v, nameof(Settings.IconSize))),
            } },
            _floating,
        } });
        var kinds = new UniformRow(8) { Margin = new(6, 4, 6, 4) };
        foreach (var (id, name) in IconPaint.All) kinds.Children.Add(IconKind(id, name, with));
        var icons = SettingsView.Box("Icons in the dock", kinds);
        _first = new() { Children = { glass, colour, shape, icons } };

        var finer = SettingsView.Box("Glass", new StackPanel { Margin = new(14, 8, 14, 10), Children =
        {
            Line("Bend", Slide("How much the edge bends", 0, 100, () => s.Bend, v => s.Bend = v, nameof(Settings.Bend))),
            Line("Shine", Slide("Light on the edge", 0, 100, () => s.Shine, v => s.Shine = v, nameof(Settings.Shine))),
            Line("Shadow", Slide("Shadow", 0, 100, () => s.Shadow, v => s.Shadow = v, nameof(Settings.Shadow))),
        } });
        var dock = SettingsView.Box("Icons under the mouse", new StackPanel { Margin = new(14, 6, 14, 6), Children = { Line("Grow", Slide("How much icons grow", 0, 100, () => s.Grow, v => s.Grow = v, nameof(Settings.Grow))) } });
        var moods = new UniformRow(8) { Margin = new(6, 4, 6, 4) };
        foreach (var (id, name) in Motion.All) moods.Children.Add(MoodKind(id, name));
        bool never = Motion.NotInWindows();
        var moves = SettingsView.Box(never ? "Animations: switched off in Windows" : "Animations", moods);
        if (never) (moods.IsEnabled, moods.Opacity) = (false, 0.38);
        var forms = new UniformRow(8) { Margin = new(6, 4, 6, 4) };
        foreach (var (id, name) in BarStyle.All.Prepend(("", "Off"))) forms.Children.Add(BarKind(id, name));
        var bar = SettingsView.Box("Top bar", forms);
        if (!s.Dock) (forms.IsEnabled, forms.Opacity) = (false, 0.38); // it comes with the dock
        _second = new() { Visibility = Visibility.Hidden, Children = { bar, finer, dock, moves } };
        foreach (var g in new[] { glass, colour, shape, icons, bar, finer, dock, moves }) g.Margin = new(0, 0, 0, 16);
        _glass = [glass, finer];

        _more = SettingsView.Press("More", () => Deeper(!Deep));
        _more.Margin = new();
        _more.HorizontalAlignment = HorizontalAlignment.Left;
        var foot = new Grid { Margin = new(0, 4, 0, 0), Children = { _more, new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 0, -6, 0), Children =
        {
            SettingsView.Press("Open a look", OpenFile), SettingsView.Press("Share this look", ShareFile), SettingsView.Press("Done", () => Done(), true),
        } } } };
        var side = new StackPanel { Children = { new Grid { Children = { _first, _second } }, foot } };
        SetColumn(side, 2);
        Children.Add(side);

        _later.Tick += (_, _) => Keep();
        // Windows may turn light or dark while the page is open.
        void Heard(string what) { if (what == nameof(Settings.Look)) Read(true); }
        s.Changed += Heard;
        Unloaded += (_, _) => { Keep(); s.Changed -= Heard; };
        Read(false);
    }

    /// <summary>Turns over to the finer things, and back.</summary>
    internal void Deeper(bool on)
    {
        if (Deep == on) return;
        Deep = on;
        var (come, go) = on ? (_second, _first) : (_first, _second);
        go.Visibility = Visibility.Hidden;
        come.Visibility = Visibility.Visible;
        if (IsLoaded) Motion.Enter(come, on ? 40 : -40, 0);
        _more.Content = on ? "Less" : "More";
        _big.Near(on);
    }

    // ---------- the pieces ----------

    static Border Plate(UIElement inside, Thickness around) => new() { CornerRadius = new(22), Background = StartTile.Tint(0x1A), BorderBrush = StartTile.Tint(0x2C), BorderThickness = new(1), Padding = new(6), Margin = around, Child = inside };

    static DockPanel Line(string before, FrameworkElement what, string? after = null)
    {
        static TextBlock Word(string t, double wide) => new() { Text = t, FontSize = 14.5, Foreground = Brushes.White, Width = wide, VerticalAlignment = VerticalAlignment.Center };
        var row = new DockPanel { Height = 46, LastChildFill = true, Children = { Word(before, after == null ? 92 : 54) } };
        if (after != null) { var end = Word(after, 58); end.TextAlignment = TextAlignment.Right; DockPanel.SetDock(end, System.Windows.Controls.Dock.Right); row.Children.Add(end); }
        what.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(what);
        return row;
    }

    Slider Slide(string name, double least, double most, Func<double> now, Action<double> set, string what)
    {
        _now[what] = now;
        var l = Sliders[what] = new() { Minimum = least, Maximum = most, SmallChange = (most - least) / 28, LargeChange = (most - least) / 7, IsMoveToPointEnabled = true, Style = (Style)Application.Current.Resources["Slide"] };
        System.Windows.Automation.AutomationProperties.SetName(l, name);
        l.ValueChanged += (_, e) =>
        {
            if (_reading) return;
            set(Math.Round(e.NewValue, 1));
            if (_loose != null && _loose != what) Keep();
            _loose = what;
            _later.Stop();
            _later.Start();
            Skin.Apply(_s);
            _big.Wear(_s, true);
        };
        return l;
    }

    UniformRow Dots(string group, string[] colours, Action<string> chosen)
    {
        var row = new UniformRow(0) { Height = 34 };
        foreach (string c in colours)
        {
            var ring = new System.Windows.Shapes.Ellipse { Width = 34, Height = 34, StrokeThickness = 2.5, Stroke = Brushes.White };
            var dot = new System.Windows.Shapes.Ellipse { Width = 24, Height = 24, Fill = c.Length > 0 ? new SolidColorBrush(Skin.Rgb(c)) : StartTile.Tint(0x30) };
            var face = new Grid { Width = 34, Height = 34, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Center, Children = { ring, dot } };
            // None of them: a line through it.
            if (c.Length == 0) face.Children.Add(new System.Windows.Shapes.Line { X1 = 10, Y1 = 24, X2 = 24, Y2 = 10, Stroke = Brushes.White, StrokeThickness = 2, Opacity = 0.85 });
            Add(row, new(group, c, c.Length == 0 ? "No " + group : ColourName(c) + " " + group, face, () => chosen(c), (on, over) => ring.Opacity = on ? 1 : over ? 0.4 : 0));
        }
        return row;
    }
    static string ColourName(string c) => Array.IndexOf(Outfit.Accents, c) switch { 0 => "Blue", 1 => "Violet", 2 => "Pink", 3 => "Red", 4 => "Orange", 5 => "Green", _ => "Grey" };

    void Add(Panel to, Choice c) { Choices.Add(c); to.Children.Add(c); }

    /// <summary>The four small pictures, which have your bar and your notch too.</summary>
    readonly List<Desk> _small = [];
    Choice Card(Outfit o, Desk.Things with)
    {
        const double wide = (Desk.W - 3 * 16) / 4, tall = wide / 1.6;
        var desk = new Desk(with, true) { Width = wide, Height = tall };
        _small.Add(desk);
        desk.Wear(o, _s.Floating, _s.TopBar, o.Round, false, _s.BarStyle);
        var frame = new Border { CornerRadius = new(19), BorderThickness = new(3), Margin = new(-3) };
        var name = new TextBlock { Text = o.Name, FontSize = 14.5, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 10, 0, 0) };
        var c = new Choice("look", o.Id, o.Name, new StackPanel { Background = Brushes.Transparent, Children = { new Grid { Width = wide, Height = tall, Children = { desk, frame } }, name } }, () => Choose(o), (on, over) =>
        {
            frame.BorderBrush = on ? Skin.Dark["Accent"] : over ? StartTile.Tint(0x70) : Brushes.Transparent;
            name.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        });
        Choices.Add(c);
        return c;
    }

    readonly List<(Image At, string How, ImageSource Icon)> _samples = [];
    Choice IconKind(string id, string name, Desk.Things with)
    {
        var icon = with.Icons[Math.Min(1, with.Icons.Length - 1)];
        var picture = new Image { Width = 42, Height = 42, Margin = new(0, 0, 0, 5) };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        _samples.Add((picture, id, icon));
        var words = new TextBlock { Text = name, FontSize = 13, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
        var box = new Border { CornerRadius = new(15), BorderThickness = new(1.5), Padding = new(6, 9, 6, 8), Child = new StackPanel { Children = { picture, words } } };
        var c = new Choice("icons", id, name + " icons", box, () => Set(nameof(Settings.IconStyle), () => _s.IconStyle = id), (on, over) =>
        {
            box.Background = StartTile.Tint((byte)(on ? 0x2B : over ? 0x18 : 0x01));
            box.BorderBrush = on ? Brushes.White : Brushes.Transparent;
        });
        Choices.Add(c);
        return c;
    }

    /// <summary>The bar is there from then on, if it wasn't yet. Without an id it is gone, and its style is kept for the next time.</summary>
    Choice BarKind(string id, string name)
    {
        var picture = new BarSketch(id) { Width = 84, Height = 44, Margin = new(0, 0, 0, 7) };
        var words = new TextBlock { Text = name, FontSize = 13, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
        var box = new Border { CornerRadius = new(15), BorderThickness = new(1.5), Padding = new(6, 9, 6, 8), Child = new StackPanel { Children = { picture, words } } };
        var c = new Choice("bar", id, name + " top bar", box, () =>
        {
            if (id == "") { Set(nameof(Settings.TopBar), () => _s.TopBar = false); return; }
            Set(nameof(Settings.BarStyle), () => _s.BarStyle = id);
            if (!_s.TopBar) Set(nameof(Settings.TopBar), () => _s.TopBar = true);
        }, (on, over) =>
        {
            box.Background = StartTile.Tint((byte)(on ? 0x2B : over ? 0x18 : 0x01));
            box.BorderBrush = on ? Brushes.White : Brushes.Transparent;
        });
        Choices.Add(c);
        return c;
    }

    /// <summary>With a little ball that goes from one side to the other the way everything will.</summary>
    Choice MoodKind(string id, string name)
    {
        var move = new TranslateTransform(-19, 0);
        var ball = new System.Windows.Shapes.Ellipse { Width = 16, Height = 16, Fill = Brushes.White, RenderTransform = move };
        var track = new Border { Width = 58, Height = 22, CornerRadius = new(11), Background = StartTile.Tint(0x2A), Margin = new(0, 4, 0, 9), Child = ball };
        var words = new TextBlock { Text = name, FontSize = 13, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
        var box = new Border { CornerRadius = new(15), BorderThickness = new(1.5), Padding = new(6, 9, 6, 8), Child = new StackPanel { Children = { track, words } } };
        var c = new Choice("moves", id, name + " animations", box, () => Set(nameof(Settings.Moves), () => _s.Moves = id), (on, over) =>
        {
            box.Background = StartTile.Tint((byte)(on ? 0x2B : over ? 0x18 : 0x01));
            box.BorderBrush = on ? Brushes.White : Brushes.Transparent;
        });
        c.Checked += (_, _) => Motion.To(move, TranslateTransform.XProperty, 19, 620, 0.5, 0, IsLoaded ? -19 : null);
        c.Unchecked += (_, _) => Motion.To(move, TranslateTransform.XProperty, -19, 420, 0.8);
        Choices.Add(c);
        return c;
    }

    // ---------- choosing ----------

    /// <summary>A look is what things are made of, and how round they are. Where the notch is, the top bar, and what you chose for the glass, the colour and the icons stay.</summary>
    void Choose(Outfit o) => Set(nameof(Settings.Look), () => { (_s.Look, _s.Round) = (o.Id, o.Round); Daylight.Chosen(_s); });

    void Set(string what, Action how)
    {
        Keep();
        _s.Change(what, how);
        if (what == nameof(Settings.FollowWindows)) Daylight.Match(_s);
        Skin.Apply(_s);
        Read(true);
    }

    void Keep()
    {
        _later.Stop();
        if (_loose is not { } what) return;
        _loose = null;
        _s.Change(what, () => { });
    }

    bool _reading;
    /// <summary>Shows everything as it is now.</summary>
    internal void Read(bool glide)
    {
        _reading = true;
        foreach (var c in Choices) if ((c.GroupName switch { "look" => _s.Look, "tint" => _s.Tint, "accent" => _s.Accent, "moves" => _s.Moves, "bar" => _s.TopBar ? BarStyle.Mend(_s.BarStyle) : "", _ => _s.IconStyle }) == c.Id != (c.IsChecked == true)) c.Show(c.IsChecked != true);
        foreach (var (what, now) in _now) Sliders[what].Value = now();
        _reading = false;
        _floating.Read(glide);
        foreach (var (desk, look) in _small.Zip(Outfit.All)) desk.Wear(look, _s.Floating, _s.TopBar, look.Round, glide, _s.BarStyle);
        _follow.Read(glide);
        var o = Outfit.Of(_s.Look);
        bool clear = o.Notch is Made.Glass or Made.Milk || o.Dock is Made.Glass or Made.Milk;
        foreach (var g in _glass)
        {
            g.IsEnabled = clear;
            if (glide) Motion.Fade(g, clear ? 1 : 0.38, 200); else g.Opacity = clear ? 1 : 0.38;
        }
        foreach (var (at, how, icon) in _samples) at.Source = IconPaint.Of(icon, how, Skin.Rgb(_s.Accent));
        _big.Wear(_s, glide);
    }

    // ---------- giving it to somebody ----------

    const string Filter = "Nockle look|*" + LookFile.Kind;
    void ShareFile()
    {
        Keep();
        var ask = new Microsoft.Win32.SaveFileDialog { Title = "Share this look", FileName = "My look", DefaultExt = LookFile.Kind, Filter = Filter };
        if (ask.ShowDialog(Window.GetWindow(this)) != true) return;
        try { File.WriteAllText(ask.FileName, LookFile.Write(_s)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write("Look: " + ex.Message); }
    }
    void OpenFile()
    {
        var ask = new Microsoft.Win32.OpenFileDialog { Title = "Open a look", DefaultExt = LookFile.Kind, Filter = Filter };
        if (ask.ShowDialog(Window.GetWindow(this)) != true) return;
        try { if (new FileInfo(ask.FileName).Length < 8000) Take(File.ReadAllText(ask.FileName)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write("Look: " + ex.Message); }
    }
    internal bool Take(string text)
    {
        bool bar = _s.TopBar, right = false;
        string form = _s.BarStyle;
        Set(nameof(Settings.Look), () => right = LookFile.Read(text, _s));
        if (right && _s.BarStyle != form) Set(nameof(Settings.BarStyle), () => { });
        if (right && _s.TopBar != bar) Set(nameof(Settings.TopBar), () => { });
        return right;
    }
}

/// <summary>All of them as wide as each other, with this much between them.</summary>
public sealed class UniformRow(double gap) : Panel
{
    protected override Size MeasureOverride(Size room)
    {
        int n = Math.Max(1, InternalChildren.Count);
        double each = double.IsInfinity(room.Width) ? double.PositiveInfinity : Math.Max(0, (room.Width - gap * (n - 1)) / n), wide = 0, tall = 0;
        foreach (UIElement e in InternalChildren) { e.Measure(new(each, room.Height)); (wide, tall) = (Math.Max(wide, e.DesiredSize.Width), Math.Max(tall, e.DesiredSize.Height)); }
        return new(double.IsInfinity(room.Width) ? wide * n + gap * (n - 1) : room.Width, tall);
    }
    protected override Size ArrangeOverride(Size size)
    {
        int n = Math.Max(1, InternalChildren.Count), i = 0;
        double each = (size.Width - gap * (n - 1)) / n;
        foreach (UIElement e in InternalChildren) e.Arrange(new(i++ * (each + gap), 0, Math.Max(0, each), size.Height));
        return size;
    }
}
