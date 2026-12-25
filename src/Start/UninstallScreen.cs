using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;

namespace NockleApp;

/// <summary>
/// The app on the left, the Recycle Bin on the right. Dragging one onto the other is the "yes". Later the same for what was
/// left behind. It only draws and tells what was dropped: <see cref="UninstallScreen"/> does the work.
/// </summary>
public sealed class UninstallView : Canvas
{
    /// <summary>Something that can move and shrink.</summary>
    sealed class Mover
    {
        public readonly TranslateTransform Move = new();
        public readonly ScaleTransform Size = new(1, 1);
        public Mover(FrameworkElement e) { e.RenderTransformOrigin = new(0.5, 0.5); e.RenderTransform = new TransformGroup { Children = { Size, Move } }; }
        public void Put(double x, double y) { foreach (var (p, v) in new[] { (TranslateTransform.XProperty, x), (TranslateTransform.YProperty, y) }) { Move.BeginAnimation(p, null); Move.SetValue(p, v); } }
        public void To(double x, double y, int ms, double damping = 1, int delay = 0) { Motion.To(Move, TranslateTransform.XProperty, x, ms, damping, delay); Motion.To(Move, TranslateTransform.YProperty, y, ms, damping, delay); }
        public void Scale(double s, int ms, double damping = 1, int delay = 0) { Motion.To(Size, ScaleTransform.ScaleXProperty, s, ms, damping, delay); Motion.To(Size, ScaleTransform.ScaleYProperty, s, ms, damping, delay); }
    }

    const double Icon = 148, BinSize = 156, Reach = 150, PileWide = 370;
    readonly double _w, _mid, _appX, _binX;
    readonly string _name;
    readonly TextBlock _title = Line(32, 1, true), _text = Line(16, 0.72), _also = Line(15, 1);
    readonly StackPanel _app = new() { Width = 260 }, _pile = new() { Width = PileWide }, _with = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 14, 0, 0) };
    readonly Image _icon, _ghost, _binIcon = Picture(null, BinSize);
    readonly Grid _bin = new() { Width = 260, Height = 260 };
    readonly TextBlock _binName = Line(15, 1), _label = Line(15, 1);
    static readonly Brush Glass = StartTile.Tint(0x26), Solid = Frozen(Color.FromRgb(0x4A, 0x4C, 0x58));
    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    readonly Ellipse _glow;
    readonly Path _arrow;
    readonly Border _button;
    readonly TextBlock _buttonText = Line(14, 1);
    readonly Mover _appMove, _binMove, _binPop;
    sealed record Row(Border Box, Mover At, Left Left, TextBlock Mark, Border Tick) { public bool On = true; }
    readonly List<Row> _rows = [];

    Action<List<Left>>? _drop;
    Action _leave = () => { };
    /// <summary>What the button does, when that isn't the same as leaving.</summary>
    Action? _press;
    static void OpenList()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true })?.Dispose(); }
        catch (Win32Exception ex) { Log.Write("List of apps: " + ex.Message); }
    }
    bool _showPile;
    /// <summary>Where the mouse went down: on something to drag, or on nothing at all.</summary>
    Point? _down, _nothing;
    bool _onButton;
    bool _dragging, _near;
    Row? _held;

    static Image Picture(ImageSource? s, double size)
    {
        var i = new Image { Source = s, Width = size, Height = size, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
        return i;
    }
    static TextBlock Line(double size, double light, bool strong = false) => new()
    {
        FontSize = size, Foreground = StartTile.Tint((byte)(255 * light)), FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, LineHeight = size * 1.5,
    };
    void Add(FrameworkElement e, double left, double top) { SetLeft(e, left); SetTop(e, top); Children.Add(e); }

    public UninstallView(string name, ImageSource? icon, ImageSource? bin, ImageSource? backdrop, double w, double h)
    {
        (_name, _w, _mid) = (name, w, Math.Round(h * 0.53));
        double apart = Math.Min(290, w * 0.2);
        (_appX, _binX) = (w / 2 - apart, w / 2 + apart);
        (Width, Height, ClipToBounds, Focusable, FocusVisualStyle) = (w, h, true, true, null);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        Background = backdrop != null ? new ImageBrush(backdrop) { Stretch = Stretch.UniformToFill } : new LinearGradientBrush(Color.FromRgb(0x2A, 0x33, 0x4A), Color.FromRgb(0x12, 0x14, 0x1C), 90);
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

        var top = new StackPanel { Width = Math.Min(720, w - 80), Children = { _title, _text, _also } };
        _text.Margin = new(0, 6, 0, 0);
        _also.Margin = new(0, 4, 0, 0);
        _also.FontWeight = FontWeights.SemiBold;
        Add(top, (w - top.Width) / 2, Math.Round(h * 0.14));

        _arrow = new()
        {
            Data = Geometry.Parse("M 0,18 C 50,-4 110,-4 158,16 M 138,-4 L 160,17 L 134,30"), Stroke = StartTile.Tint(0x80), StrokeThickness = 5,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false,
        };
        Add(_arrow, w / 2 - 80, _mid - 14);

        _glow = new() { Width = 340, Height = 340, Margin = new(-40), Opacity = 0, IsHitTestVisible = false, Fill = new RadialGradientBrush(Color.FromArgb(0x66, 255, 255, 255), Color.FromArgb(0, 255, 255, 255)) };
        _binIcon.Source = bin;
        _bin.Children.Add(_glow);
        _bin.Children.Add(_binIcon);
        _binName.Text = "Recycle Bin";
        _binName.VerticalAlignment = VerticalAlignment.Bottom;
        _binName.Margin = new(0, 0, 0, 22);
        _bin.Children.Add(_binName);
        Add(_bin, _binX - 130, _mid - 130);
        (_binMove, _binPop) = (new(_bin), new(_binIcon));

        _ghost = Picture(icon, Icon);
        _ghost.Opacity = 0;
        Add(_ghost, _appX - Icon / 2, _mid - Icon / 2);
        _icon = Picture(icon, Icon);
        (_label.Text, _label.Margin, _label.TextWrapping, _label.TextTrimming) = (name, new(0, 12, 0, 0), TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        foreach (var e in new FrameworkElement[] { _icon, _label, _with }) _app.Children.Add(e);
        _app.Cursor = Cursors.Hand;
        Add(_app, _appX - 130, _mid - Icon / 2);
        _appMove = new(_app);
        Children.Add(_pile);

        _button = new() { Background = StartTile.Tint(0x26), CornerRadius = new(17), Padding = new(24, 6, 24, 7), Cursor = Cursors.Hand, Child = _buttonText };
        _button.MouseEnter += (_, _) => _button.Background = StartTile.Tint(0x3A);
        _button.MouseLeave += (_, _) => _button.Background = StartTile.Tint(0x26);
        Add(new Grid { Width = w, Children = { _button } }, 0, Math.Round(h * 0.84));
        _button.HorizontalAlignment = HorizontalAlignment.Center;

        PreviewMouseLeftButtonDown += (_, e) => { _onButton = _button.IsMouseOver; if (Hit(e.GetPosition(this)) && _drop != null) CaptureMouse(); Press(e.GetPosition(this)); };
        PreviewMouseMove += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed) Drag(e.GetPosition(this)); };
        PreviewMouseLeftButtonUp += (_, e) =>
        {
            bool chosen = _onButton && _button.IsMouseOver;
            _onButton = false;
            if (chosen) { _down = _nothing = null; (_press ?? _leave)(); return; }
            Release(e.GetPosition(this)); // before letting go of the mouse, which would count as giving up
            if (IsMouseCaptured) ReleaseMouseCapture();
        };
        LostMouseCapture += (_, _) => { if (_dragging) { _down = null; Back(); } };
    }

    // ---------- what it says ----------

    internal string Said => string.Join(" ", new[] { _title.Text, _text.Text, _also.Text }.Where(t => t != ""));
    internal string Button => _buttonText.Text;
    internal bool CanDrag => _drop != null;
    internal Point Grip => _showPile && _rows.Count > 0 ? new(_w / 2 - 300, _mid) : new(_appX, _mid);
    internal Point BinAt => new(_binX, _mid);
    bool _outside;

    /// <param name="button">Its text, or "" for none. Esc does the same.</param>
    /// <param name="outside">Whether a click on nothing leaves too.</param>
    void Say(string title, string text, string button, Action leave, bool outside = false, string also = "")
    {
        (_title.Text, _text.Text, _also.Text, _buttonText.Text, _leave, _outside) = (title, text, also, button, leave, outside);
        _also.Visibility = also == "" ? Visibility.Collapsed : Visibility.Visible;
        _button.Visibility = button == "" ? Visibility.Hidden : Visibility.Visible;
        Motion.Enter((FrameworkElement)_title.Parent, 0, 14);
        (_drop, _press) = (null, null);
        Waiting(false);
    }

    /// <summary>The app or its leftovers on the left, the bin on the right.</summary>
    void Stand(bool app, bool pile, bool bin, Action<List<Left>>? drop)
    {
        _showPile = pile;
        _drop = drop;
        foreach (var (e, on) in new (FrameworkElement, bool)[] { (_app, app), (_pile, pile), (_bin, bin), (_arrow, drop != null) }) { e.IsHitTestVisible = on; Motion.Fade(e, on ? 1 : 0, 260); }
        _ghost.Opacity = 0;
        _app.Cursor = drop != null ? Cursors.Hand : Cursors.Arrow;
        // Halfway between what you drag and the bin.
        double from = pile ? GetLeft(_pile) + PileWide * _pile.LayoutTransform.Value.M11 : _appX + Icon / 2;
        SetLeft(_arrow, (from + _binX - BinSize / 2) / 2 - 80);
        Motion.Fade(_label, 1, 200);
        if (app) { _appMove.To(app && !bin ? _w / 2 - _appX : 0, 0, 520, 0.7); _appMove.Scale(1, 520, 0.7); }
        _binMove.To(app || pile ? 0 : _w / 2 - _binX, 0, 620, 0.8);
        if (drop != null && !Motion.Off) Nudge();
    }

    /// <summary>A small pull to the right, to show that it can be dragged.</summary>
    void Nudge()
    {
        var a = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(900) };
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(26, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(260)), new CubicEase { EasingMode = EasingMode.EaseOut }));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(900)), new Spring { Damping = 0.5 }));
        foreach (var m in _showPile ? _rows.Select(r => r.At) : [_appMove]) m.Move.BeginAnimation(TranslateTransform.XProperty, a);
    }

    void Waiting(bool on)
    {
        if (on && !Motion.Off) _glow.BeginAnimation(OpacityProperty, new DoubleAnimation(0.15, 0.9, TimeSpan.FromMilliseconds(900)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        else Motion.To(_glow, OpacityProperty, on ? 0.6 : 0, 200);
    }

    public ImageSource? Bin { set => _binIcon.Source = value; }

    public void Looking(Action leave) { Say($"Uninstall {_name}", "", "Cancel", leave, true); Stand(true, false, true, null); }

    /// <param name="with">Pictures of the apps that go too. They hang on to the icon.</param>
    public void Ask(Removal r, IEnumerable<ImageSource?> with, Action drop, Action leave)
    {
        if (r.How == How.Refused)
        {
            Say($"{_name} can't be uninstalled here", r.Why, "Look in Windows' settings", leave, true);
            _press = () => { leave(); OpenList(); };
            Stand(true, false, false, null);
            return;
        }
        // Dragging Excel must not surprise you by taking Word along.
        string also = r.Also.Count == 0 ? "" : $"{Names(r.Also)} {(r.Also.Count == 1 ? "goes" : "go")} too.";
        Say($"Uninstall {_name}", r.How switch
        {
            How.Store => "Drag it to the bin. Its settings and saved data are deleted for good.",
            How.Java => "Drag it to the bin. Java itself stays.",
            _ => "Drag it to the bin. Its own uninstaller opens then.",
        }, "Cancel", leave, true, also);
        _with.Children.Clear();
        foreach (var i in with.Take(6)) { var p = Picture(i, 30); p.Margin = new(4, 0, 4, 0); _with.Children.Add(p); }
        Stand(true, false, true, _ => drop());
    }

    internal static string Names(IReadOnlyList<string> names)
    {
        int show = names.Count > 5 ? 4 : names.Count;
        if (names.Count > show) return $"{string.Join(", ", names.Take(show))} and {names.Count - show} more";
        return names.Count < 2 ? string.Concat(names) : string.Join(", ", names.Take(show - 1)) + " and " + names[show - 1];
    }

    public void Busy(bool ownWindow, Action hide)
    {
        Say($"Uninstalling {_name}", ownWindow ? "Follow the steps in its own window." : "This takes a moment.", ownWindow ? "Hide" : "", hide);
        Stand(false, false, true, null);
        Waiting(true);
    }

    /// <summary>What was left behind, or everything there is when it has to go without its uninstaller.</summary>
    public void Leftovers(string title, string text, List<Left> left, string button, Action<List<Left>> drop, Action leave)
    {
        Say(title, text, button, leave);
        _rows.Clear();
        _pile.Children.Clear();
        foreach (var l in left)
        {
            var glyph = new TextBlock { Text = l.Kind == LeftKind.Shortcut && !Directory.Exists(l.Path) ? "\uE71B" : "\uE8B7", FontFamily = (FontFamily)Application.Current.Resources["Icons"], FontSize = 24, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 16, 0) };
            var mark = new TextBlock { Text = "\uE73E", FontFamily = glyph.FontFamily, FontSize = 11, Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var tick = new Border { Width = 20, Height = 20, CornerRadius = new(10), Background = Brushes.White, Child = mark, VerticalAlignment = VerticalAlignment.Center, Margin = new(14, 0, 0, 0) };
            var name = Line(14, 1);
            (name.TextAlignment, name.TextWrapping, name.Text) = (TextAlignment.Left, TextWrapping.NoWrap, l.Kind switch { LeftKind.Program => "The program", LeftKind.Data => "Settings and data", _ => Directory.Exists(l.Path) ? "Start menu folder" : "Shortcut" });
            var size = Line(12, 0.6);
            (size.Text, size.VerticalAlignment, size.Margin) = (Bytes(l.Size), VerticalAlignment.Center, new(12, 0, 0, 0));
            var path = Line(11, 0.6);
            (path.TextAlignment, path.TextWrapping, path.TextTrimming, path.Text) = (TextAlignment.Left, TextWrapping.NoWrap, TextTrimming.CharacterEllipsis, l.Path);
            DockPanel.SetDock(glyph, Dock.Left);
            DockPanel.SetDock(tick, Dock.Right);
            DockPanel.SetDock(size, Dock.Right);
            var box = new Border { Background = Glass, BorderBrush = StartTile.Tint(0x30), BorderThickness = new(1), CornerRadius = new(18), Padding = new(18, 10, 16, 11), Margin = new(0, 5, 0, 5), Cursor = Cursors.Hand, ToolTip = l.Path, Child = new DockPanel { Children = { glyph, tick, size, new StackPanel { Children = { name, path } } } } };
            _pile.Children.Add(box);
            _rows.Add(new(box, new(box), l, mark, tick));
        }
        _pile.LayoutTransform = Transform.Identity;
        _pile.Measure(new(PileWide, double.PositiveInfinity));
        double fit = Math.Min(1, Height * 0.5 / _pile.DesiredSize.Height);
        if (fit < 1) _pile.LayoutTransform = new ScaleTransform(fit, fit);
        SetLeft(_pile, _w / 2 - 300 - PileWide * fit / 2 + (_w < 1500 ? 40 : 0));
        SetTop(_pile, _mid - _pile.DesiredSize.Height * fit / 2);
        Stand(false, true, true, l => drop(l!));
        for (int i = 0; i < _rows.Count; i++) Motion.Fade(_rows[i].Box, 1, 200);
    }

    internal static string Bytes(long n) => n >= 1L << 30 ? $"{n / (double)(1L << 30):0.0} GB" : n >= 1 << 20 ? $"{n >> 20} MB" : n >= 1024 ? $"{n >> 10} KB" : n > 0 ? "1 KB" : "empty";

    /// <summary>The app jumps out of the bin again.</summary>
    public void StillHere(Action leave) { Say($"{_name} is still here", "Its uninstaller stopped early or isn't finished.", "Close", leave); Stand(true, false, true, null); }

    public void End(string title, string text, string button, Action leave) { Say(title, text, button, leave, true); Stand(false, false, true, null); }

    /// <summary>How long the bin takes to drop into the dock.</summary>
    public const int Landing = 620;

    /// <summary>The way out. Once the app is gone, the bin hops and drops into the dock's own bin. Otherwise everything steps back to where it came from.</summary>
    public void Depart(Point? dockBin)
    {
        _drop = null;
        Waiting(false);
        var top = (FrameworkElement)_title.Parent;
        if (top.RenderTransform is TransformGroup { IsFrozen: false } g && g.Children is [_, TranslateTransform t]) Motion.To(t, TranslateTransform.YProperty, -46, 300);
        foreach (var (e, ms) in new (UIElement, int)[] { (top, 220), (_button, 160), (_arrow, 120), (_binName, 120), (_ghost, 100) }) Motion.Fade(e, 0, ms);
        if (dockBin is { } to)
        {
            Along(_binMove.Move, TranslateTransform.XProperty, 0, to.X - _binX);
            Along(_binMove.Move, TranslateTransform.YProperty, -54, to.Y - _mid);
            foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) Along(_binMove.Size, p, 0.1, DockView.Icon / BinSize);
            foreach (var e in new UIElement[] { _app, _pile }) Motion.Fade(e, 0, 200);
            return;
        }
        _appMove.To(_bin.Opacity > 0.5 ? -90 : _w / 2 - _appX, 0, 320);
        _appMove.Scale(0.72, 320);
        _binMove.To(_binMove.Move.X + 90, 0, 320);
        _binMove.Scale(0.72, 320);
        foreach (var r in _rows) { r.At.To(-90, 0, 320); r.At.Scale(0.86, 320); }
        foreach (var e in new UIElement[] { _app, _pile, _bin }) Motion.Fade(e, 0, 260);
    }

    /// <summary>First a hop by <paramref name="hop"/>, then a fall to <paramref name="end"/>.</summary>
    static void Along(Animatable on, DependencyProperty p, double hop, double end)
    {
        if (Motion.Off) { on.BeginAnimation(p, null); on.SetValue(p, end); return; }
        double from = (double)on.GetValue(p);
        var a = new DoubleAnimationUsingKeyFrames();
        a.KeyFrames.Add(new EasingDoubleKeyFrame(from + hop, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(210)), new CubicEase { EasingMode = EasingMode.EaseOut }));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(end, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(Landing)), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        on.BeginAnimation(p, a);
    }
    internal Point BinNow => new(_binX + _binMove.Move.X, _mid + _binMove.Move.Y);

    public void Zoom() { foreach (FrameworkElement e in new FrameworkElement[] { _app, _bin }) if (e.RenderTransform is TransformGroup g) foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) Motion.To(g.Children[0], p, 1, 560, 0.7, 0, 1.25); }

    // ---------- dragging ----------

    bool Hit(Point p) => _showPile ? RowAt(p) != null : Math.Abs(p.X - _appX) < Icon / 2 + 10 && Math.Abs(p.Y - _mid) < Icon / 2 + 44;
    Row? RowAt(Point p) => _rows.Find(r => new Rect(0, 0, r.Box.ActualWidth, r.Box.ActualHeight).Contains(TranslatePoint(p, r.Box)));

    internal void Press(Point p)
    {
        _down = _drop != null && Hit(p) ? p : null;
        _held = _down != null && _showPile ? RowAt(p) : null;
        _nothing = Hit(p) || OverBin(p) || _button.IsMouseOver ? null : p;
    }

    List<Row> Going => [.. _rows.Where(r => r.On)];

    internal void Drag(Point p)
    {
        if (_down is not { } from) return;
        double dx = p.X - from.X, dy = p.Y - from.Y;
        if (!_dragging)
        {
            if (Math.Abs(dx) + Math.Abs(dy) < 8 || _held is { On: false }) return;
            _dragging = true;
            if (_showPile) foreach (var r in Going) { SetZIndex(r.Box, r == _held ? 2 : 1); r.Box.Background = Solid; r.At.Scale(0.94, 200); }
            else { _ghost.Opacity = 0.28; _appMove.Scale(0.92, 200); Motion.Fade(_label, 0, 120); }
            Motion.Fade(_arrow, 0, 160);
        }
        if (_showPile)
        {
            // They gather under the hand on the way.
            double near = Math.Min(1, Math.Sqrt(dx * dx + dy * dy) / 170), at = Middle(_held!).Y;
            foreach (var r in Going) r.At.Put(dx, dy + (at - Middle(r).Y) * near * 0.82);
        }
        else _appMove.Put(dx, dy);
        bool over = OverBin(p);
        if (over == _near) return;
        _near = over;
        _binPop.Scale(over ? 1.16 : 1, 340, 0.55);
        Motion.To(_glow, OpacityProperty, over ? 1 : 0, 180);
        Motion.Fade(_binName, over ? 0 : 1, 140);
    }

    /// <summary>Where a row belongs, not where it was dragged to.</summary>
    Point Middle(Row r)
    {
        double k = _pile.LayoutTransform.Value.M11;
        var slot = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(r.Box);
        return new(GetLeft(_pile) + (slot.X + slot.Width / 2) * k, GetTop(_pile) + (slot.Y + slot.Height / 2) * k);
    }

    bool OverBin(Point p) => Math.Pow(p.X - _binX, 2) + Math.Pow(p.Y - _mid, 2) < Reach * Reach;

    internal void Release(Point p)
    {
        if (_nothing is { } n && _outside && (p - n).Length < 8) { _nothing = null; _leave(); return; }
        _nothing = null;
        bool dragged = _dragging, there = dragged && OverBin(p);
        var clicked = _down is { } d && !dragged && Math.Abs(p.X - d.X) + Math.Abs(p.Y - d.Y) < 8 ? _held : null;
        _down = null;
        if (clicked != null) Toggle(clicked);
        if (!dragged) return;
        if (there) Swallow(); else Back();
    }

    internal void Toggle(int i) => Toggle(_rows[i]);
    void Toggle(Row r)
    {
        r.On = !r.On;
        r.Mark.Visibility = r.On ? Visibility.Visible : Visibility.Hidden;
        r.Tick.Background = r.On ? Brushes.White : StartTile.Tint(0x30);
        Motion.Fade(r.Box, r.On ? 1 : 0.5, 160);
    }

    void Calm()
    {
        (_dragging, _near) = (false, false);
        _binPop.Scale(1, 520, 0.4);
        Motion.To(_glow, OpacityProperty, 0, 260);
        Motion.Fade(_binName, 1, 260);
    }

    void Back()
    {
        Calm();
        _ghost.Opacity = 0;
        Motion.Fade(_arrow, 1, 260);
        if (_showPile) foreach (var r in _rows) { r.Box.Background = Glass; SetZIndex(r.Box, 0); r.At.To(0, 0, 520, 0.62); r.At.Scale(1, 300); }
        else { _appMove.To(0, 0, 520, 0.62); _appMove.Scale(1, 300); Motion.Fade(_label, 1, 260); }
    }

    /// <summary>Into the bin, which gulps. Also for the Delete key.</summary>
    internal void Swallow()
    {
        if (_drop is not { } drop) return;
        var going = _showPile ? Going : [];
        if (_showPile && going.Count == 0) { Back(); return; }
        _drop = null;
        _ghost.Opacity = 0;
        const int Fall = 260;
        if (_showPile)
            for (int i = 0; i < going.Count; i++) { var r = going[i]; var m = Middle(r); r.At.To(_binX - m.X, _mid - m.Y, Fall, 1, i * 40); r.At.Scale(0.12, Fall, 1, i * 40); Motion.Fade(r.Box, 0, 90, Fall - 60 + i * 40); }
        else { _appMove.To(_binX - _appX, 0, Fall); _appMove.Scale(0.12, Fall); Motion.Fade(_app, 0, 90, Fall - 60); }
        Motion.Fade(_arrow, 0, 160);
        Calm();
        _binPop.Scale(1, 620, 0.32);
        var left = going.Select(r => r.Left).ToList();
        if (Motion.Off) { drop(left); return; }
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Fall + 40 * going.Count + 160) };
        t.Tick += (_, _) => { t.Stop(); drop(left); };
        t.Start();
    }

    internal bool Press(Key k)
    {
        if (k == Key.Escape) { if (_dragging) { _down = null; Back(); } else if (_buttonText.Text != "") _leave(); return true; }
        if (k == Key.Delete) { Swallow(); return true; }
        return false;
    }
    internal bool At(string where) => where == "bin" ? _appMove.Move.X == _binX - _appX : _appMove.Move is { X: 0, Y: 0 };
}

/// <summary>Fills the screen like Start while an app is removed, but lets the app's own uninstaller stand in front.</summary>
public sealed class UninstallScreen : FullScreen
{
    readonly UninstallView _view;
    readonly AppInfo _app;
    readonly AppList _apps;
    readonly CancellationTokenSource _stop = new();
    readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(120) };
    readonly System.Diagnostics.Stopwatch _since = System.Diagnostics.Stopwatch.StartNew();
    readonly Action _gone;
    readonly Func<Point?> _dockBin;
    bool _done;
    int[] _programs = [];
    /// <summary>What was open before its uninstaller started. Null while none runs.</summary>
    HashSet<IntPtr>? _before;
    /// <summary>Windows that came since then. Some uninstallers leave the question to a program that was already running, as Steam does.</summary>
    List<IntPtr> _asked = [];
    bool _asking = true, _focused, _leaving;
    static UninstallScreen? _open;

    /// <summary>It is what you are looking at, so the dock stays away.</summary>
    public static bool InFront => _open is { _leaving: false } o && o.IsVisible && Native.GetForegroundWindow() == o.Handle;

    /// <param name="dockBin">Brings the dock up and says where its bin is.</param>
    /// <param name="gone">Called when the app is removed, so that Start and the dock can forget it.</param>
    public static async void Open(AppInfo app, AppList apps, Action gone, Func<Point?> dockBin)
    {
        _open?.Close();
        var pictures = Task.Run(() => (Icons.Large(app.Id), Icons.LargeBin(), Backdrop.Now()));
        var (icon, bin, back) = await pictures;
        _open?.Close();
        _open = new(app, apps, gone, dockBin, icon, bin, back);
        _open.Show();
    }

    UninstallScreen(AppInfo app, AppList apps, Action gone, Func<Point?> dockBin, ImageSource? icon, ImageSource? bin, ImageSource? back) : base("Uninstall", false)
    {
        (_app, _apps, _gone, _dockBin) = (app, apps, gone, dockBin);
        Content = _view = new(app.Name, icon, bin, back, Width, Height);
        PreviewKeyDown += (_, e) => e.Handled = _view.Press(e.Key);
        ContentRendered += async (_, _) => { FadeIn(); _view.Zoom(); Focus_(); _watch.Start(); await Work(); };
        _watch.Tick += (_, _) => Watch();
        Closed += (_, _) => { _leaving = true; _watch.Stop(); _stop.Cancel(); if (_open == this) _open = null; };
    }

    void Focus_()
    {
        Native.TakeFocus(Handle);
        _focused = Native.GetForegroundWindow() == Handle;
        _view.Focus();
    }

    void Watch()
    {
        IntPtr now = Native.GetForegroundWindow();
        if (now == Handle) _focused = true;
        else if (!_focused && _since.ElapsedMilliseconds < 1200) { Panels.Press(0xE8); Focus_(); } // refused to whoever didn't cause the last key press: this key means nothing
        else if (_asking && now != 0 && !Native.IsOurs(now)) Leave(); // you went somewhere else before deciding
        if (_programs.Length > 0 && Native.LowestBelow(Handle, _programs) is var hidden and not 0) Native.PutBehind(Handle, hidden);
        if (_before != null)
        {
            _asked = [.. Native.Others().Where(w => !_before.Contains(w))];
            if (_asked.FindLast(w => Native.IsBelow(w, Handle)) is var under and not 0) Native.PutBehind(Handle, under);
        }
    }

    void Leave() => Leave(0);
    async void Leave(int after)
    {
        try { if (after > 0) await Task.Delay(after, _stop.Token); } catch (OperationCanceledException) { return; }
        if (_leaving) return;
        _leaving = true;
        var to = _done ? _dockBin() : null;
        _view.Depart(to);
        if (to != null) FadeOut(UninstallView.Landing - 200, 260); else FadeOut(110, 260);
    }

    /// <summary>In front again, also when the uninstaller had the screen or you had hidden this.</summary>
    void Return()
    {
        (_programs, _before) = ([], null);
        if (!IsVisible) { Show(); FadeIn(); }
        Panels.Press(0xE8);
        Focus_();
    }

    async Task Work()
    {
        bool gone = false;
        try
        {
            _view.Looking(Leave);
            var plan = await Uninstaller.Plan(_app, _apps);
            _stop.Token.ThrowIfCancellationRequested();
            if (plan.How == How.Folder)
            {
                var all = await Uninstaller.Leftovers(plan, _apps);
                _stop.Token.ThrowIfCancellationRequested();
                _view.Leftovers($"Uninstall {_app.Name}", "It has no uninstaller. Drag these to the bin instead.", all, "Cancel", l => _ = Clean(plan, l), Leave);
                return;
            }
            var dropped = new TaskCompletionSource();
            _view.Ask(plan, plan.Also.Take(6).Select(n => _apps.All.FirstOrDefault(a => a.Name == n)).Where(a => a != null).Select(a => AppIcons.For(a!.Id) is { IsCompletedSuccessfully: true } i ? i.Result : null), () => dropped.TrySetResult(), Leave);
            await dropped.Task.WaitAsync(_stop.Token);
            _asking = false;
            Log.Write($"Uninstall {_app.Name}: {plan.How} {plan.Entry?.Name}");
            bool own = plan.How is How.Own or How.Beside;
            _view.Busy(own, Hide);
            StartView.AllowFront();
            if (own) _before = [.. Native.Others()];
            bool done = await Uninstaller.Run(plan, _stop.Token, p => { _programs = p; return _asked.Count > 0; });
            if (!done && !IsVisible) { Close(); return; } // you had hidden this, and nothing came of it
            if (!done)
            {
                var left = plan.Folder == "" ? [] : await Uninstaller.Leftovers(plan, _apps);
                _stop.Token.ThrowIfCancellationRequested();
                Return();
                List<Left>? forced = null;
                if (left.Count == 0) _view.StillHere(Leave);
                else _view.Leftovers($"{_app.Name} is still here", "Its uninstaller stopped early or isn't finished. Drag these to the bin to remove it anyway.", left, "Close", l => forced = l, Leave);
                // Some hand the work to a program that was already running, so it can still finish.
                while (forced == null && own && !(done = await Task.Run(() => Uninstaller.Gone(plan)))) await Task.Delay(300, _stop.Token);
                _stop.Token.ThrowIfCancellationRequested();
                if (forced != null) { await Clean(plan, forced); return; }
                if (!done) return;
            }
            gone = _done = true;
            _gone();
            var rest = await Uninstaller.Leftovers(plan, _apps);
            _stop.Token.ThrowIfCancellationRequested();
            Return();
            if (rest.Count == 0) { Finish("Nothing was left behind."); return; }
            _view.Leftovers($"{_app.Name} is gone", "This was left behind. Drag it to the bin too, or keep it.", rest, "Keep", l => _ = Clean(plan, l), Leave);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Write($"Uninstall {_app.Name}: {ex}");
            Return();
            _view.End(gone ? $"{_app.Name} is gone" : "That didn't work", gone ? "I couldn't check what it left behind." : "The reason is in the log.", "Close", Leave);
        }
    }

    void Finish(string text) { _view.End($"{_app.Name} is gone", text, "", Leave); Leave(2200); }

    async Task Clean(Removal plan, List<Left> left)
    {
        _asking = false;
        try
        {
            var running = await Task.Run(() => left.Where(l => l.Kind != LeftKind.Shortcut).SelectMany(l => Uninstaller.RunningIn(l.Path)).Distinct().ToList());
            if (running.Count > 0) { _view.Leftovers($"Close {_app.Name} first", $"Still running: {string.Join(", ", running)}. Close it and drag again.", left, "Cancel", l => _ = Clean(plan, l), Leave); return; }
            _view.Busy(false, Leave);
            bool all = await Uninstaller.Bin(Handle, left.Select(l => l.Path));
            Log.Write($"Uninstall {_app.Name}: {left.Count} leftovers to the bin, all {all}");
            _view.Bin = await Task.Run(Icons.LargeBin);
            _gone();
            _done |= all;
            if (all) Finish("You can still get the files back from the Recycle Bin.");
            else _view.End("Not everything could be moved", "Something is still in use, or Windows didn't allow it. The rest is in the Recycle Bin.", "Close", Leave);
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or UnauthorizedAccessException) { Log.Write($"Uninstall {_app.Name}: {ex.Message}"); _view.End("That didn't work", "The reason is in the log.", "Close", Leave); }
    }
}
