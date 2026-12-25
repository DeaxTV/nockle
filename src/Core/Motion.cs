using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NockleApp;

/// <summary>A real damped spring. Lower damping bounces more; 1 doesn't bounce at all.</summary>
public sealed class Spring : EasingFunctionBase
{
    public static readonly DependencyProperty DampingProperty = DependencyProperty.Register(nameof(Damping), typeof(double), typeof(Spring), new(0.72));
    public double Damping { get => (double)GetValue(DampingProperty); set => SetValue(DampingProperty, value); }
    public Spring() => EasingMode = EasingMode.EaseIn; // the curve below already is the whole motion

    protected override double EaseInCore(double t)
    {
        if (t >= 1) return 1;
        double z = Math.Clamp(Motion.Bounce(Damping), 0.1, 0.999), w = 6.2 / z, wd = w * Math.Sqrt(1 - z * z);
        return 1 - Math.Exp(-z * w * t) * (Math.Cos(wd * t) + z * w / wd * Math.Sin(wd * t));
    }
    protected override Freezable CreateInstanceCore() => new Spring();
}

public static class Motion
{
    /// <summary>Everything jumps straight to its end state.</summary>
    public static bool Off { get => _off || Still; set => _off = value; }
    static bool _off;
    /// <summary>Everything takes this many times as long.</summary>
    public static double Slow { get; set; } = 1;

    /// <summary>How lively everything is, as you chose it.</summary>
    public static readonly (string Id, string Name)[] All = [("off", "Off"), ("calm", "Calm"), ("normal", "Normal"), ("lively", "Lively")];
    public static string Mood { get; set; } = "normal";
    /// <summary>Windows was told to show no animations, and that counts for us too.</summary>
    internal static Func<bool> NotInWindows { get; set; } = () => !SystemParameters.ClientAreaAnimation;
    /// <summary>Nothing is to move, not even the characters.</summary>
    public static bool Still => Mood == "off" || NotInWindows();
    internal static double Bounce(double damping) => Mood switch { "calm" => 1 - (1 - damping) * 0.3, "lively" => Math.Min(damping, Math.Max(0.3, 1 - (1 - damping) * 1.2)), _ => damping };
    internal static double Time => Slow * Mood switch { "calm" => 1.2, "lively" => 0.92, _ => 1 };

    public static void To(IAnimatable on, DependencyProperty p, double value, int ms, double damping = 1, int delay = 0, double? from = null, Action? then = null)
    {
        if (Off)
        {
            on.BeginAnimation(p, null);
            ((DependencyObject)on).SetValue(p, value);
            then?.Invoke();
            return;
        }
        var a = new DoubleAnimation(value, TimeSpan.FromMilliseconds(ms * Time)) { From = from, BeginTime = TimeSpan.FromMilliseconds(delay * Time), EasingFunction = new Spring { Damping = damping } };
        if (then != null) a.Completed += (_, _) => then();
        // While waiting for its turn, the element already sits at the start value.
        if (from is { } f && delay > 0) { on.BeginAnimation(p, null); ((DependencyObject)on).SetValue(p, f); }
        on.BeginAnimation(p, a);
    }

    /// <summary>One move after the other: each goes to a value in so many milliseconds.</summary>
    public static void Steps(IAnimatable on, DependencyProperty p, params (double To, int Ms, IEasingFunction? How)[] steps) => Steps(on, p, null, steps);
    public static void Steps(IAnimatable on, DependencyProperty p, Action? then, params (double To, int Ms, IEasingFunction? How)[] steps)
    {
        if (Off) { To(on, p, steps[^1].To, 0, then: then); return; }
        var a = new DoubleAnimationUsingKeyFrames();
        int at = 0;
        foreach (var (to, ms, how) in steps)
            a.KeyFrames.Add(ms == 0 ? new DiscreteDoubleKeyFrame(to, TimeSpan.FromMilliseconds(at * Time)) : new EasingDoubleKeyFrame(to, TimeSpan.FromMilliseconds((at += ms) * Time)) { EasingFunction = how });
        if (then != null) a.Completed += (_, _) => then();
        on.BeginAnimation(p, a);
    }

    public static void Fade(UIElement e, double to, int ms, int delay = 0, Action? then = null) => To(e, UIElement.OpacityProperty, to, ms, 1, delay, then: then);

    /// <summary>Fades in while springing into place from (dx, dy).</summary>
    public static void Enter(FrameworkElement e, double dx, double dy, int delay = 0)
    {
        var (move, scale) = Parts(e);
        To(e, UIElement.OpacityProperty, 1, 260, 1, delay, 0);
        if (dx != 0) To(move, TranslateTransform.XProperty, 0, 480, 0.74, delay, dx);
        if (dy != 0) To(move, TranslateTransform.YProperty, 0, 520, 0.7, delay, dy);
        if (dy != 0) To(scale, ScaleTransform.ScaleXProperty, 1, 520, 0.7, delay, 0.94);
        if (dy != 0) To(scale, ScaleTransform.ScaleYProperty, 1, 520, 0.7, delay, 0.94);
    }

    static readonly QuadraticEase Falling = new() { EasingMode = EasingMode.EaseIn };
    static Spring Bouncy(double damping) => new() { Damping = damping };

    /// <summary>Falls in from above and lands with a small squash, on its feet. How heavy it is decides how much.</summary>
    public static void Drop(FrameworkElement e, double from, int fall, double heavy = 0.2, int delay = 0)
    {
        var (move, scale) = Parts(e);
        e.RenderTransformOrigin = new Point(0.5, 1);
        move.BeginAnimation(TranslateTransform.XProperty, null);
        To(e, UIElement.OpacityProperty, 1, 60, 1, delay, 0);
        Steps(move, TranslateTransform.YProperty, (-from, 0, null), (-from, delay, null), (0, fall, Falling));
        Steps(scale, ScaleTransform.ScaleYProperty, (1 + heavy * 0.4, 0, null), (1 + heavy * 0.4, delay + fall, null), (1 - heavy, 80, null), (1, 560, Bouncy(0.42)));
        Steps(scale, ScaleTransform.ScaleXProperty, (1 - heavy * 0.25, 0, null), (1 - heavy * 0.25, delay + fall, null), (1 + heavy * 0.65, 80, null), (1, 560, Bouncy(0.42)));
    }

    /// <summary>A small hop on the spot.</summary>
    public static void Hop(FrameworkElement e, double high, int up)
    {
        var (move, scale) = Parts(e);
        e.RenderTransformOrigin = new Point(0.5, 1);
        move.BeginAnimation(TranslateTransform.XProperty, null);
        To(e, UIElement.OpacityProperty, 1, 60);
        Steps(move, TranslateTransform.YProperty, (0, 90, null), (-high, up, new QuadraticEase { EasingMode = EasingMode.EaseOut }), (0, up, Falling));
        Steps(scale, ScaleTransform.ScaleYProperty, (0.82, 90, null), (1.08, up, null), (1.08, up, null), (0.82, 80, null), (1, 520, Bouncy(0.42)));
        Steps(scale, ScaleTransform.ScaleXProperty, (1.12, 90, null), (0.96, up, null), (0.96, up, null), (1.12, 80, null), (1, 520, Bouncy(0.42)));
    }

    public static void Pop(FrameworkElement e, double from = 0.7)
    {
        var (_, scale) = Parts(e);
        To(scale, ScaleTransform.ScaleXProperty, 1, 560, 0.45, 0, from);
        To(scale, ScaleTransform.ScaleYProperty, 1, 560, 0.45, 0, from);
    }

    public static void Grow(FrameworkElement e, double to, int ms, double damping)
    {
        var (_, scale) = Parts(e);
        To(scale, ScaleTransform.ScaleXProperty, to, ms, damping);
        To(scale, ScaleTransform.ScaleYProperty, to, ms, damping);
    }

    /// <summary>For the sign on a button: it grows a little while the mouse is anywhere on the button.</summary>
    public static readonly DependencyProperty PerkProperty = DependencyProperty.RegisterAttached("Perk", typeof(bool), typeof(Motion), new(false, (d, e) =>
    {
        if (d is not FrameworkElement f || e.NewValue is not true) return;
        bool known = false;
        f.Loaded += (_, _) =>
        {
            if (known || f.TemplatedParent is not FrameworkElement on) return;
            known = true;
            on.MouseEnter += (_, _) => Grow(f, 1.18, 380, 0.42);
            on.MouseLeave += (_, _) => Grow(f, 1, 380, 0.7);
        };
    }));
    public static bool GetPerk(DependencyObject d) => (bool)d.GetValue(PerkProperty);
    public static void SetPerk(DependencyObject d, bool v) => d.SetValue(PerkProperty, v);

    internal static (TranslateTransform, ScaleTransform) Parts(FrameworkElement e)
    {
        if (e.RenderTransform is TransformGroup { IsFrozen: false } g && g.Children is [ScaleTransform s, TranslateTransform t]) return (t, s);
        s = new(); t = new();
        e.RenderTransformOrigin = new Point(0.5, 0.5);
        e.RenderTransform = new TransformGroup { Children = { s, t } };
        return (t, s);
    }

    /// <summary>Makes anything clickable feel physical: it grows a touch on hover and dips when pressed.</summary>
    public static readonly DependencyProperty PressProperty = DependencyProperty.RegisterAttached("Press", typeof(bool), typeof(Motion), new(false, (d, e) =>
    {
        if (d is not FrameworkElement f || e.NewValue is not true) return;
        void Size(double v, int ms)
        {
            var (_, s) = Parts(f);
            To(s, ScaleTransform.ScaleXProperty, v, ms, 0.5);
            To(s, ScaleTransform.ScaleYProperty, v, ms, 0.5);
        }
        bool Small() => f.ActualWidth <= 40; // on a small thing the same share would not be seen
        f.MouseEnter += (_, _) => Size(Small() ? 1.08 : 1.03, 380);
        f.MouseLeave += (_, _) => Size(1, 380);
        f.PreviewMouseLeftButtonDown += (_, _) => Size(Small() ? 0.86 : 0.95, 160);
        f.PreviewMouseLeftButtonUp += (_, _) => Size(!f.IsMouseOver ? 1 : Small() ? 1.08 : 1.03, 480);
    }));
    public static bool GetPress(DependencyObject d) => (bool)d.GetValue(PressProperty);
    public static void SetPress(DependencyObject d, bool v) => d.SetValue(PressProperty, v);
}
