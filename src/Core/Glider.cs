using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;

namespace NockleApp;

/// <summary>
/// Something longer than its place, that slides the way it does on a phone: take hold of it with the mouse or a finger
/// and pull, let go and it glides on. The wheel and a touchpad move it too. Soft edges tell that there is more.
/// </summary>
[ContentProperty(nameof(Child))]
public sealed class Glider : FrameworkElement
{
    const double Grip = 6;        // from this far on, a press is a pull and not a click
    const double Glide = 0.32;    // seconds: how long it keeps going after being let go
    const double Soft = 26;       // how wide the soft edges are
    /// <summary>Something is being pulled along right now, so nothing should close under the mouse.</summary>
    public static bool Held { get; private set; }

    readonly Border _rail = new();
    readonly TranslateTransform _move = new();
    double _at, _speed, _to, _pull, _room, _view;
    enum Way { Rest, Spring, Free, Hand }
    Way _way;
    double _stiff;
    bool _ticking, _ate;
    readonly Stopwatch _clock = new();

    public Glider()
    {
        ClipToBounds = true;
        _rail.RenderTransform = _move;
        AddVisualChild(_rail);
        AddLogicalChild(_rail);
        Stylus.SetIsFlicksEnabled(this, false);
        HwndSource? window = null;
        Loaded += (_, _) => { window ??= PresentationSource.FromVisual(this) as HwndSource; window?.AddHook(Sideways); };
        Unloaded += (_, _) => { window?.RemoveHook(Sideways); window = null; Stop(); };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) { Stop(); _hidden = Environment.TickCount64; }
            else if (Environment.TickCount64 - _hidden > 8000) ToStart(); // back so soon means it was only left for a moment
        };
    }
    long _hidden;

    /// <summary>Up and down instead of sideways.</summary>
    public bool Upright { get; set; }
    /// <summary>Whether the mouse can pull it along. Not where it takes things into the hand.</summary>
    public bool ByHand { get; set; } = true;
    public UIElement? Child { get => _rail.Child; set => _rail.Child = value; }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _rail;
    protected override System.Collections.IEnumerator LogicalChildren { get { yield return _rail; } }

    internal double At => _at;
    internal double Room => _room;
    double Most => _room;

    protected override Size MeasureOverride(Size s)
    {
        _rail.Measure(Upright ? new(s.Width, double.PositiveInfinity) : new(double.PositiveInfinity, s.Height));
        var d = _rail.DesiredSize;
        return new(Math.Min(d.Width, s.Width), Math.Min(d.Height, s.Height));
    }

    protected override Size ArrangeOverride(Size s)
    {
        var d = _rail.DesiredSize;
        _rail.Arrange(new(0, 0, Upright ? s.Width : Math.Max(s.Width, d.Width), Upright ? Math.Max(s.Height, d.Height) : s.Height));
        _view = Upright ? s.Height : s.Width;
        _room = Math.Max(0, (Upright ? d.Height : d.Width) - _view);
        if (_room < 1) _room = 0;
        if (_way == Way.Rest && _at > _room) _at = _room; // something was taken out of it
        Put();
        return s;
    }

    /// <summary>So that the gaps between things can be taken hold of too.</summary>
    protected override void OnRender(DrawingContext dc) => dc.DrawRectangle(Brushes.Transparent, null, new(RenderSize));

    public void ToStart() { Stop(); _at = 0; Put(); }

    // ---------- moving ----------

    void Put()
    {
        // Pulled past its end, it follows less and less.
        double over = _at < 0 ? _at : _at > Most ? _at - Most : 0, shown = _at;
        if (over != 0 && _view > 0) shown = _at - over + Math.Sign(over) * (1 - 1 / (Math.Abs(over) * 0.55 / _view + 1)) * _view;
        // At rest on whole pixels, so that text is sharp.
        if (_way == Way.Rest) { double dot = VisualTreeHelper.GetDpi(this).DpiScaleX; shown = Math.Round(shown * dot) / dot; }
        if (Upright) _move.Y = -shown; else _move.X = -shown;
        Edges(Math.Clamp(shown, 0, Most));
    }

    void Edges(double at)
    {
        double before = Math.Min(1, at / Soft), after = Math.Min(1, (Most - at) / Soft);
        if (_view < Soft * 3 || before + after < 0.01) { if (OpacityMask != null) OpacityMask = null; return; }
        if (OpacityMask is not LinearGradientBrush { IsFrozen: false } m)
            OpacityMask = m = new() { MappingMode = BrushMappingMode.Absolute, StartPoint = new(0, 0), GradientStops = { new(), new(Colors.Black, 0), new(Colors.Black, 1), new() } };
        var s = m.GradientStops;
        m.EndPoint = Upright ? new(0, _view) : new(_view, 0);
        (s[0].Offset, s[1].Offset, s[2].Offset, s[3].Offset) = (0, Soft / _view, 1 - Soft / _view, 1);
        s[0].Color = Color.FromArgb((byte)(255 * (1 - before)), 0, 0, 0);
        s[3].Color = Color.FromArgb((byte)(255 * (1 - after)), 0, 0, 0);
    }

    void Stop()
    {
        if (_way == Way.Hand) Held = false;
        _way = Way.Rest;
        _speed = 0;
        _down = null;
        _ate = false;
        _at = Math.Clamp(_at, 0, Most);
        Tick(false);
        Put();
    }

    void Tick(bool on)
    {
        if (_ticking == on) return;
        _ticking = on;
        if (on) { _clock.Restart(); CompositionTarget.Rendering += Frame; } else CompositionTarget.Rendering -= Frame;
    }

    void SpringTo(double to, double stiff)
    {
        (_to, _stiff, _way) = (to, stiff, Way.Spring);
        if (Motion.Off) { _at = to; Stop(); return; }
        Tick(true);
    }

    void Frame(object? sender, EventArgs e)
    {
        double t = _clock.Elapsed.TotalSeconds;
        if (t < 0.0005) return; // told twice about the same picture
        _clock.Restart();
        Step(Math.Min(t, 0.05) / Motion.Slow);
    }

    internal void Step(double t)
    {
        if (_way == Way.Free)
        {
            double left = Math.Exp(-t / Glide);
            _at += _speed * Glide * (1 - left);
            _speed *= left;
            if (_at < 0 || _at > Most) SpringTo(Math.Clamp(_at, 0, Most), 13); // runs into the end and comes back, without a jolt
            else if (Math.Abs(_speed) < 8) { Stop(); return; }
        }
        else if (_way == Way.Spring)
        {
            // The place it goes to can move while it is on its way; its speed carries over.
            double d = _at - _to, c = _speed + _stiff * d, left = Math.Exp(-_stiff * t);
            _at = _to + (d + c * t) * left;
            _speed = (_speed - _stiff * c * t) * left;
            if (Math.Abs(_at - _to) < 0.3 && Math.Abs(_speed) < 8) { _at = _to; Stop(); return; }
        }
        Put();
    }

    // ---------- the wheel and the touchpad ----------

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if (e.Handled || Most <= 0) return;
        e.Handled = true;
        Roll(-e.Delta);
    }

    /// <summary>A wheel sends 120 at a time, which wants smoothing; a touchpad many small steps, which are smooth already.</summary>
    internal void Roll(double by)
    {
        if (Most <= 0 || _way == Way.Hand) return;
        double from = _way == Way.Spring ? _to : _at;
        SpringTo(Math.Clamp(from + by, 0, Most), Math.Abs(by) >= 100 ? 16 : 32);
    }

    /// <summary>Two fingers to the side on a touchpad, or a wheel that tilts. WPF doesn't pass that on.</summary>
    IntPtr Sideways(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message != 0x020E || Upright || Most <= 0 || !IsMouseOver) return 0; // WM_MOUSEHWHEEL
        Roll((short)((long)w >> 16));
        handled = true;
        return 0;
    }

    // ---------- by hand ----------

    Point? _down;
    readonly Queue<(double Time, double Where)> _trail = new();
    double Along(Point p) => Upright ? p.Y : p.X;
    static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!ByHand || e.OriginalSource is DependencyObject on && IsOwnBusiness(on)) return;
        if (Press(e.GetPosition(this))) e.Handled = true;
    }
    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        if (_down != null && e.LeftButton != MouseButtonState.Pressed) { Let(); return; }
        if (Pull(e.GetPosition(this))) e.Handled = true;
    }
    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e) { if (Let()) e.Handled = true; }
    protected override void OnLostMouseCapture(MouseEventArgs e) { if (_way == Way.Hand && e.OriginalSource == this) Let(); }

    /// <summary>In a text box or on a slider the mouse already means something else.</summary>
    bool IsOwnBusiness(DependencyObject? on)
    {
        for (; on != null && on != this; on = on is Visual ? VisualTreeHelper.GetParent(on) : LogicalTreeHelper.GetParent(on))
            if (on is TextBoxBase or RangeBase or Thumb) return true;
        return false;
    }

    /// <summary>True when the press only stops it from gliding on, and isn't meant for what is under the mouse.</summary>
    internal bool Press(Point p)
    {
        if (Most <= 0) return false;
        _down = p;
        _ate = _way != Way.Rest && Math.Abs(_speed) > 60;
        if (_way != Way.Rest) { bool ate = _ate; Stop(); (_down, _ate) = (p, ate); }
        return _ate;
    }

    /// <summary>True while the movement belongs to it, or can't be told yet.</summary>
    internal bool Pull(Point p)
    {
        if (_down is not { } from) return false;
        if (_way != Way.Hand)
        {
            var v = p - from;
            double along = Math.Abs(Upright ? v.Y : v.X), across = Math.Abs(Upright ? v.X : v.Y);
            if (Math.Max(along, across) < Grip) return true;
            // Pulled the other way: out of the notch, for example. That is for the thing under the mouse.
            if (across > along) { _down = null; _ate = false; return false; }
            _way = Way.Hand;
            Held = true;
            Tick(false);
            _pull = _at + Along(p); // from here on, so that it doesn't jump
            _trail.Clear();
            if (IsLoaded) CaptureMouse();
        }
        _at = _pull - Along(p);
        _trail.Enqueue((Now, _at));
        while (_trail.Count > 2 && Now - _trail.Peek().Time > 0.09) _trail.Dequeue();
        Put();
        return true;
    }

    /// <summary>True when it was a pull and not a click.</summary>
    internal bool Let()
    {
        bool ate = _ate;
        _down = null;
        _ate = false;
        if (_way != Way.Hand) return ate;
        // How fast the hand was at the very end. Held still before letting go means it stays.
        var (time, where) = _trail.Count > 0 ? _trail.Peek() : (Now, _at);
        double last = _trail.Count > 0 ? _trail.Last().Time : 0, took = Now - time;
        _speed = took > 0.004 && Now - last < 0.06 ? Math.Clamp((_at - where) / took, -6000, 6000) : 0;
        Held = false;
        _way = Way.Free;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (_at < 0 || _at > Most) SpringTo(Math.Clamp(_at, 0, Most), 13);
        else if (Math.Abs(_speed) < 40 || Motion.Off) Stop();
        else Tick(true);
        return true;
    }
}

/// <summary>Two rows of equal tiles. As long as they fit they fill up line by line; after that they go on to the right, in pairs.</summary>
public sealed class TwoRows : Panel
{
    public double Gap { get; set; } = 10;
    /// <summary>How many are next to each other before it has to slide.</summary>
    public int Across { get; set; } = 4;
    public double Wide { get; set; } = 660;
    public double High { get; set; } = 188;
    Size Cell => new((Wide - Gap * (Across - 1)) / Across, (High - Gap) / 2);

    protected override Size MeasureOverride(Size s)
    {
        foreach (UIElement c in InternalChildren) c.Measure(Cell);
        int n = InternalChildren.Count, columns = Math.Max(Across, (n + 1) / 2);
        return new(columns * (Cell.Width + Gap) - Gap, High);
    }

    protected override Size ArrangeOverride(Size s)
    {
        int n = InternalChildren.Count;
        for (int i = 0; i < n; i++)
        {
            var (x, y) = n > Across * 2 ? (i / 2, i % 2) : (i % Across, i / Across);
            InternalChildren[i].Arrange(new(new(x * (Cell.Width + Gap), y * (Cell.Height + Gap)), Cell));
        }
        return s;
    }
}
