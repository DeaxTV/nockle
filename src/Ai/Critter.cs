using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>The little pixel characters, drawn in code on a 16 x 12 grid so it stays sharp at any size.</summary>
public sealed class Critter : FrameworkElement
{
    const double W = 16, H = 12;
    static readonly Brush Grey = B(0x6E, 0x6A, 0x68), GreyShade = B(0x57, 0x53, 0x51),
        Ink = B(0x1B, 0x14, 0x12), Lid = B(0xD5, 0xD8, 0xDE), LidEdge = B(0x9A, 0x9F, 0xA8), Logo = B(0x8A, 0x8F, 0x99),
        Yellow = B(0xFF, 0xD1, 0x4D), Green = B(0x5B, 0xD6, 0x8A), Blue = B(0x6C, 0xB6, 0xFF), Pale = B(0xB8, 0xB8, 0xC2), White = B(0xFF, 0xFF, 0xFF), Shadow = B(0x3A, 0x3A, 0x44), Pink = B(0xF2, 0x8F, 0xA8);
    static readonly Brush[] Arch = [B(0x5F, 0xD3, 0xB4), B(0x4F, 0xB8, 0xE8), B(0x4B, 0x92, 0xF7), B(0x5A, 0x78, 0xF5), B(0x7D, 0x68, 0xEE)];

    readonly DispatcherTimer _timer = new();
    Mood _mood = Mood.Off;
    Look _look;
    public Look Look { get => _look; set { _look = value; Paint(); } }
    Color? _tint;
    /// <summary>Its colour. Null for its own.</summary>
    public Color? Tint { get => _tint; set { _tint = value; Paint(); } }

    Brush Body = B(0xD9, 0x77, 0x57), Shade = B(0xB9, 0x5D, 0x40), Light = B(0xE9, 0x9B, 0x80);
    Brush[] _arch = Arch;
    void Paint()
    {
        var c = _tint ?? Color.FromRgb(0xD9, 0x77, 0x57);
        // Lighter towards white, darker towards black.
        Brush Mix(double by) { double to = by > 0 ? 255 : 0, k = Math.Abs(by); byte M(byte v) => (byte)(v + (to - v) * k); return B(M(c.R), M(c.G), M(c.B)); }
        (Body, Shade, Light) = (Mix(0), Mix(-0.18), Mix(0.3));
        _arch = _tint == null ? Arch : [Mix(0.4), Mix(0.25), Mix(0.1), Mix(0), Mix(-0.15)];
        InvalidateVisual();
    }
    public int Frame { get; set; }
    /// <summary>Slows the animation down; the small one in the closed notch is always on screen.</summary>
    public double Pace { get; set; } = 1;

    public Mood Mood
    {
        get => _mood;
        set
        {
            if (_mood == value) return;
            _waking = value == Mood.Working && _mood is Mood.Idle or Mood.Off && !Motion.Off && !Rest && IsVisible;
            _mood = value;
            Frame = 0;
            SetSpeed();
            InvalidateVisual();
        }
    }

    /// <summary>Set when nobody is at the PC: everyone holds still.</summary>
    public static bool Rest { get; set; }
    /// <summary>Set on battery: half the frames.</summary>
    public static bool Slow { get; set; }

    /// <summary>The first moments of work after a nap: it ducks, stretches, and pulls up its laptop.</summary>
    bool _waking;
    internal bool Waking => _waking;
    static readonly double[] Stretch = [0.96, 0.9, 0.9, 1.06, 1.16, 1.18, 1.1, 0.95, 0.98, 1];
    static readonly double[] Pull = [6, 6, 6, 6, 6, 5, 2.5, 0.5, -0.5, 0];

    void SetSpeed()
    {
        double ms = _waking ? 75 : _mood switch { Mood.Idle => 450, Mood.Off => 2000, _ => 120 } * Pace * (Slow ? 2 : 1);
        ms *= Motion.Slow;
        if (Math.Abs(_timer.Interval.TotalMilliseconds - ms) > 1) _timer.Interval = TimeSpan.FromMilliseconds(ms);
    }

    public Critter()
    {
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
        _timer.Interval = TimeSpan.FromSeconds(2);
        _timer.Tick += (_, _) => { SetSpeed(); if (Rest || Motion.Still) { _waking = false; return; } Frame++; if (_waking && Frame >= Stretch.Length) { _waking = false; SetSpeed(); } InvalidateVisual(); };
        IsVisibleChanged += (_, _) => _timer.IsEnabled = IsVisible;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double u = Math.Min(ActualWidth / W, ActualHeight / H);
        if (u <= 0) return;
        dc.PushTransform(new ScaleTransform(u, u));
        if (_waking) dc.PushTransform(new ScaleTransform(2 - Stretch[Math.Min(Frame, Stretch.Length - 1)] * 0.5 - 0.5, Stretch[Math.Min(Frame, Stretch.Length - 1)], W / 2, 11.5));
        if (Look == Look.Floater) Floater(dc);
        else if (Look != Look.Crab) Friend(dc);
        else switch (_mood)
        {
            case Mood.Working: Working(dc); break;
            case Mood.Waiting: Waiting(dc); break;
            case Mood.Done: Done(dc); break;
            default: Sleeping(dc); break;
        }
        if (_waking) dc.Pop();
        dc.Pop();
    }

    void Working(DrawingContext dc)
    {
        double bob = Frame / 3 % 2 * 0.5;
        Torso(dc, 1.5 + bob, Body);
        Legs(dc, 7.5 + bob, 10.5, Body);
        double look = (Frame / 14 % 3 - 1) * 0.5; // eyes follow the code
        bool blink = Frame % 34 == 0;
        Eyes(dc, 3 + bob, look, blink ? 0.5 : 1.5);
        // hands take turns on the keys
        bool left = Frame % 2 == 0;
        R(dc, Body, 1.5, left ? 6.5 : 7.5, 2.5, 1.5);
        R(dc, Body, 12, left ? 7.5 : 6.5, 2.5, 1.5);
        Laptop(dc);
    }

    void Laptop(DrawingContext dc)
    {
        if (_waking)
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, -3, W, H + 3)));
            dc.PushTransform(new TranslateTransform(0, Pull[Math.Min(Frame, Pull.Length - 1)]));
        }
        // seen from behind
        R(dc, Lid, 4, 6, 8, 4.5);
        R(dc, Logo, 7.5, 7.5, 1, 1.5);
        R(dc, LidEdge, 3, 10.5, 10, 1);
        if (_waking) { dc.Pop(); dc.Pop(); return; }
        // bits of code float off
        Brush[] code = [Blue, Green, Yellow];
        for (int i = 0; i < 3; i++)
        {
            int p = (Frame + i * 5) % 15;
            if (p < 9) R(dc, code[i], i == 1 ? 0 : 14.5, 6 - p * 0.6 - i * 0.2, i == 2 ? 1.5 : 1, 0.5);
        }
    }

    void Waiting(DrawingContext dc)
    {
        Torso(dc, 3, Body);
        Legs(dc, 9, 11.5, Body);
        Eyes(dc, 4.5, 0, Frame % 30 == 0 ? 0.5 : 1.5);
        R(dc, Body, 1.5, 6, 1.5, 1.5);
        bool up = Frame / 2 % 2 == 0;
        R(dc, Body, 13, up ? 2.5 : 3.5, 1.5, up ? 4 : 3);
        if (!up) R(dc, Body, 14, 2.5, 1.5, 1.5);
        if (Frame / 4 % 4 != 3) { R(dc, Yellow, 7.5, 0, 1, 1.5); R(dc, Yellow, 7.5, 2, 1, 0.5); }
    }

    void Done(DrawingContext dc)
    {
        double hop = new[] { 0, 1, 1.5, 1.5, 1, 0 }[Frame % 6];
        Torso(dc, 3 - hop, Body);
        Legs(dc, 9 - hop, 11.5 - hop, Body);
        R(dc, Body, 1.5, 2.5 - hop, 1.5, 4);
        R(dc, Body, 13, 2.5 - hop, 1.5, 4);
        foreach (double x in new[] { 4.5, 9.5 }) // happy ^ ^
        {
            R(dc, Ink, x, 5 - hop, 0.5, 0.5); R(dc, Ink, x + 0.5, 4.5 - hop, 1, 0.5); R(dc, Ink, x + 1.5, 5 - hop, 0.5, 0.5);
        }
        Sparkles(dc);
    }

    void Sparkles(DrawingContext dc)
    {
        Brush[] c = [Yellow, Green, Blue, Yellow];
        double[] sx = [0, 15, 0.5, 14.5], sy = [1, 0.5, 8.5, 8];
        for (int i = 0; i < 4; i++) if ((Frame + i) % 4 < 2) R(dc, c[i], sx[i], sy[i], 1, 1);
    }

    void Sleeping(DrawingContext dc)
    {
        bool off = _mood == Mood.Off;
        Brush b = off ? Grey : Body, s = off ? GreyShade : Shade;
        double breathe = off ? 0 : Frame / 2 % 2 * 0.5;
        R(dc, b, 3, 5 + breathe, 10, 6 - breathe);
        R(dc, s, 3, 10.5, 10, 1);
        R(dc, b, 1.5, 9, 1.5, 1.5); R(dc, b, 13, 9, 1.5, 1.5);
        R(dc, Ink, 4.5, 7.5 + breathe, 2, 0.5); R(dc, Ink, 9.5, 7.5 + breathe, 2, 0.5);
        if (!off) Snore(dc);
    }

    void Snore(DrawingContext dc)
    {
        for (int i = 0; i < 2; i++)
        {
            int p = (Frame + i * 3) % 6;
            Z(dc, (Look != Look.Crab ? 12 : 11) + p * 0.35 + i * 0.5, (Look != Look.Crab ? 3.5 : 3) - p * 0.6, i == 0 ? 0.5 : 0.375);
        }
    }

    /// <summary>Antigravity's arch: it hovers while awake and only touches the ground to sleep.</summary>
    void Floater(DrawingContext dc)
    {
        bool off = _mood == Mood.Off, asleep = off || _mood == Mood.Idle;
        double y = _mood switch
        {
            Mood.Working => new[] { 0.5, 0.5, 1, 1, 1.5, 1.5, 1, 1 }[Frame / 2 % 8],
            Mood.Waiting => new[] { 1.5, 2, 2.5, 2 }[Frame / 3 % 4],
            Mood.Done => new[] { 2, 1, 0.5, 0.5, 1, 2 }[Frame % 6],
            Mood.Idle => 2.5 + Frame / 2 % 2 * 0.5,
            _ => 3,
        };
        Brush[] band = off ? [Grey, Grey, Grey, Grey, GreyShade] : _arch;

        // the arch: a dome on two feet
        R(dc, band[0], 6, y, 4, 1);
        R(dc, band[1], 4.5, y + 1, 7, 1);
        R(dc, band[2], 3.5, y + 2, 9, 2);
        R(dc, band[3], 3.5, y + 4, 9, 2);
        double feet = asleep ? 11.5 : y + 8.5;
        R(dc, band[4], 3.5, y + 6, 3, feet - y - 6);
        R(dc, band[4], 9.5, y + 6, 3, feet - y - 6);
        if (!asleep && _mood != Mood.Working) R(dc, Shadow, 5.5 - (2 - y) * 0.25, 11.5, 5 + (2 - y) * 0.5, 0.5);

        if (asleep) { R(dc, Ink, 5, y + 4, 2, 0.5); R(dc, Ink, 9, y + 4, 2, 0.5); }
        else if (_mood == Mood.Done)
            foreach (double x in new[] { 5, 9.0 })
            {
                R(dc, White, x, y + 3.5, 0.5, 0.5); R(dc, White, x + 0.5, y + 3, 1, 0.5); R(dc, White, x + 1.5, y + 3.5, 0.5, 0.5);
            }
        else
        {
            double look = _mood == Mood.Working ? (Frame / 14 % 3 - 1) * 0.5 : 0, h = Frame % 34 == 0 ? 0.5 : 1.5;
            R(dc, White, 5.5 + look, y + 2.5 + (1.5 - h) / 2, 1, h);
            R(dc, White, 9.5 + look, y + 2.5 + (1.5 - h) / 2, 1, h);
        }

        switch (_mood)
        {
            case Mood.Working:
                bool left = Frame % 2 == 0;
                R(dc, _arch[4], 1.5, left ? 6.5 : 7.5, 2.5, 1.5);
                R(dc, _arch[4], 12, left ? 7.5 : 6.5, 2.5, 1.5);
                Laptop(dc);
                break;
            case Mood.Waiting:
                bool up = Frame / 2 % 2 == 0;
                R(dc, _arch[3], 12.5, y + (up ? 1 : 2), 1.5, 3);
                if (!up) R(dc, _arch[3], 13.5, y + 1, 1.5, 1.5);
                if (Frame / 4 % 4 != 3) { R(dc, Yellow, 0.5, 1, 1, 2.5); R(dc, Yellow, 0.5, 4, 1, 1); }
                break;
            case Mood.Done: Sparkles(dc); break;
            case Mood.Idle: Snore(dc); break;
        }
    }

    /// <summary>The cloud, the robot, the ghost and the cat: each has a body of its own and shares how it moves.</summary>
    void Friend(DrawingContext dc)
    {
        bool off = _mood == Mood.Off, asleep = off || _mood == Mood.Idle;
        Brush b = off ? Grey : Body, s = off ? GreyShade : Shade, l = off ? Grey : Light;
        double y = _mood switch
        {
            Mood.Working => 1.5 + Frame / 3 % 2 * 0.5,
            Mood.Waiting => 2.5,
            Mood.Done => 3 - new[] { 0, 1, 1.5, 1.5, 1, 0 }[Frame % 6],
            Mood.Idle => 4 + Frame / 2 % 2 * 0.5,
            _ => 4.5,
        };
        double floor = _mood == Mood.Done ? 11.5 - (3 - y) : 11.5;
        Brush eye = Ink;
        double eyes = y + 2;
        switch (Look)
        {
            case Look.Cloud:
                R(dc, l, 6, y - 0.5, 4, 1); R(dc, b, 4.5, y + 0.5, 7, 1); R(dc, l, 4.5, y + 0.5, 2, 1);
                R(dc, b, 3, y + 1.5, 10.5, 1.5); R(dc, b, 2, y + 3, 12, 3);
                R(dc, s, 2.5, y + 6, 11, 0.5);
                eyes = y + 2.5;
                if (asleep) R(dc, b, 2, y + 3, 12, floor - y - 4); // settles down
                else if (_mood != Mood.Working) for (int i = 0; i < 3; i++) R(dc, Blue, 4.5 + i * 3, y + 7 + (Frame / 2 + i) % 3 * 0.5, 0.5, 1);
                break;
            case Look.Robot:
                bool lit = _mood is Mood.Working or Mood.Waiting && Frame / 4 % 2 == 0;
                R(dc, s, 7.5, y - 1, 1, 1.5); R(dc, lit ? Yellow : l, 7, y - 2, 2, 1);
                R(dc, b, 3, y, 10, asleep ? floor - y : 6.5); R(dc, s, 2, y + 2, 1, 2); R(dc, s, 13, y + 2, 1, 2);
                R(dc, Ink, 4, y + 1, 8, 3.5);
                if (!asleep) { R(dc, s, 4.5, y + 6.5, 2, floor - y - 6.5); R(dc, s, 9.5, y + 6.5, 2, floor - y - 6.5); }
                eye = off ? Pale : B(0x8F, 0xF0, 0xD0);
                break;
            case Look.Ghost:
                R(dc, l, 5.5, y - 0.5, 5, 1); R(dc, b, 4, y + 0.5, 8, 1); R(dc, b, 3, y + 1.5, 10, floor - y - 2.5);
                for (int i = 0; i < 3; i++) R(dc, i % 2 == 0 ? b : s, 3 + i * 3.5, floor - 1, 3, !asleep && (Frame / 2 + i) % 2 == 0 ? 0.5 : 1); // the hem flutters
                break;
            case Look.Cat:
                R(dc, b, 3, y - 1.5, 1, 1.5); R(dc, b, 4, y - 0.5, 1.5, 0.5); R(dc, b, 12, y - 1.5, 1, 1.5); R(dc, b, 10.5, y - 0.5, 1.5, 0.5);
                R(dc, b, 3, y, 10, asleep ? floor - y : 6);
                if (!asleep) { foreach (double x in new[] { 4, 11.0 }) R(dc, b, x, y + 6, 1.5, floor - y - 6); R(dc, s, 6, y + 6, 4, 0.5); }
                double wag = asleep ? 2 : Frame / 3 % 2 * 1.0;
                if (_mood != Mood.Working) R(dc, s, 13, floor - 2.5 - (asleep ? 0 : 2), 1, asleep ? 2 : 2); // the tail
                if (_mood is not Mood.Working and not Mood.Waiting) R(dc, s, 14, floor - 3 - (asleep ? 0 : 2) + wag, 1, 1);
                R(dc, off ? GreyShade : Pink, 7.5, y + 3.5, 1, 0.5);
                break;
        }

        if (asleep) { R(dc, eye, 5, eyes + 1, 2, 0.5); R(dc, eye, 9, eyes + 1, 2, 0.5); }
        else if (_mood == Mood.Done)
            foreach (double x in new[] { 5, 9.0 }) { R(dc, eye, x, eyes + 0.5, 0.5, 0.5); R(dc, eye, x + 0.5, eyes, 1, 0.5); R(dc, eye, x + 1.5, eyes + 0.5, 0.5, 0.5); }
        else
        {
            double look = _mood == Mood.Working ? (Frame / 14 % 3 - 1) * 0.5 : 0, h = Frame % 34 == 0 ? 0.5 : 1.5;
            R(dc, eye, 5.5 + look, eyes - 0.5 + (1.5 - h) / 2, 1, h);
            R(dc, eye, 9.5 + look, eyes - 0.5 + (1.5 - h) / 2, 1, h);
        }

        switch (_mood)
        {
            case Mood.Working:
                bool left = Frame % 2 == 0;
                R(dc, s, 1.5, left ? 6.5 : 7.5, 2.5, 1.5);
                R(dc, s, 12, left ? 7.5 : 6.5, 2.5, 1.5);
                Laptop(dc);
                break;
            case Mood.Waiting:
                bool up = Frame / 2 % 2 == 0;
                R(dc, s, 13, up ? 2.5 : 3.5, 1.5, up ? 4 : 3);
                if (!up) R(dc, s, 14, 2.5, 1.5, 1.5);
                if (Frame / 4 % 4 != 3) { R(dc, Yellow, 0.5, 0.5, 1, 2.5); R(dc, Yellow, 0.5, 3.5, 1, 1); }
                break;
            case Mood.Done: Sparkles(dc); break;
            case Mood.Idle: Snore(dc); break;
        }
    }

    static void Z(DrawingContext dc, double x, double y, double s)
    {
        R(dc, Pale, x, y, 4 * s, s); R(dc, Pale, x + 2 * s, y + s, s, s);
        R(dc, Pale, x + s, y + 2 * s, s, s); R(dc, Pale, x, y + 3 * s, 4 * s, s);
    }

    static void Torso(DrawingContext dc, double y, Brush b) => R(dc, b, 3, y, 10, 6);
    static void Legs(DrawingContext dc, double y, double bottom, Brush b)
    {
        foreach (double x in new[] { 4.0, 6, 9, 11 }) R(dc, b, x, y, 1, bottom - y);
    }
    static void Eyes(DrawingContext dc, double y, double dx, double h)
    {
        double top = y + (1.5 - h) / 2;
        R(dc, Ink, 5 + dx, top, 1, h); R(dc, Ink, 10 + dx, top, 1, h);
    }
    static void R(DrawingContext dc, Brush b, double x, double y, double w, double h) => dc.DrawRectangle(b, null, new Rect(x, y, w, h));
    static Brush B(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
}
