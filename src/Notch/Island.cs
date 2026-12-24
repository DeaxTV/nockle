using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NockleApp;

/// <summary>
/// The black shape, with smooth, squircle-like corners. It flows out of the top edge, or floats, and then all four are round.
/// Of glass, only its form is left here: the pane behind it is what you see.
/// </summary>
public sealed class Island : Decorator
{
    public static readonly DependencyProperty CornerProperty = DependencyProperty.Register(nameof(Corner), typeof(double), typeof(Island),
        new FrameworkPropertyMetadata(13.0, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));
    public double Corner { get => (double)GetValue(CornerProperty); set => SetValue(CornerProperty, value); }

    public static readonly DependencyProperty LightProperty = DependencyProperty.Register(nameof(Light), typeof(double), typeof(Island),
        new FrameworkPropertyMetadata(-1.0, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>Where along the edge a yellow light is, from 0 at the left to 1 at the right. Below 0 there is none.</summary>
    public double Light { get => (double)GetValue(LightProperty); set => SetValue(LightProperty, value); }

    /// <summary>The colour of that light, and how strong it is.</summary>
    public Color LightColour { get; set; } = Color.FromRgb(0xFF, 0xD1, 0x4D);
    public double LightPower { get; set; } = 1;

    /// <summary>How far the top edge flares out on each side.</summary>
    public const double Flare = 10;
    static readonly Pen Edge = MakeEdge();
    /// <summary>It has another form now.</summary>
    public Action Drawn { get; set; } = () => { };
    /// <summary>The visible part, without the flares.</summary>
    public Rect Body => new(Flare, 0, Math.Max(0, RenderSize.Width - 2 * Flare), RenderSize.Height);
    /// <summary>How far a corner reaches along each side.</summary>
    public double Round => Corner * (Skin.Floating ? 1.3 : 1.14);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawGeometry(Skin.Face(Brushes.Black), Skin.Glass ? null : Edge, Shape(RenderSize, -1));
        Drawn();
        if (Light < 0) return;
        // Only the half of the pen inside the shape shows.
        var line = Shape(RenderSize, -1, false);
        for (double thick = 18; thick > 3; thick -= 1.5) dc.DrawGeometry(null, new Pen(Glow(0x12), thick), line);
        dc.DrawGeometry(null, new Pen(Glow(0xFF), 2.5), line);
    }

    Brush Glow(byte strong)
    {
        const double reach = 70;
        double x = Light * RenderSize.Width;
        var none = Color.FromArgb(0, LightColour.R, LightColour.G, LightColour.B);
        strong = (byte)(strong * LightPower);
        return new LinearGradientBrush([new(none, 0), new(Color.FromArgb(strong, LightColour.R, LightColour.G, LightColour.B), 0.65), new(none, 1)], new Point(x - reach, 0), new Point(x + reach * 0.6, 0)) { MappingMode = BrushMappingMode.Absolute };
    }
    protected override Geometry GetLayoutClip(Size slot) => Shape(RenderSize, 0);

    Geometry Shape(Size s, double top, bool closed = true) => Form(s, Corner, Skin.Floating, top, closed);
    internal static Geometry Form(Size s, double corner, bool floating, double top, bool closed)
    {
        var g = new StreamGeometry();
        double w = s.Width, h = s.Height, l = Flare, r = w - Flare;
        if (w < 50 || h < 14) return g;
        double reach = Math.Min(corner * 1.3, Math.Min(floating ? h / 2 : h - Flare, (r - l) / 2)), pull = reach * 0.28;
        using (var c = g.Open())
        {
            if (floating)
            {
                c.BeginFigure(new Point(l + reach, 0), closed, true);
                c.LineTo(new Point(r - reach, 0), true, true);
                c.BezierTo(new Point(r - pull, 0), new Point(r, pull), new Point(r, reach), true, true);
                c.LineTo(new Point(r, h - reach), true, true);
                c.BezierTo(new Point(r, h - pull), new Point(r - pull, h), new Point(r - reach, h), true, true);
                c.LineTo(new Point(l + reach, h), true, true);
                c.BezierTo(new Point(l + pull, h), new Point(l, h - pull), new Point(l, h - reach), true, true);
                c.LineTo(new Point(l, reach), true, true);
                c.BezierTo(new Point(l, pull), new Point(l + pull, 0), new Point(l + reach, 0), true, true);
            }
            else
            {
                c.BeginFigure(new Point(0, top), closed, closed);
                c.BezierTo(new Point(l * 0.7, 0), new Point(l, l * 0.3), new Point(l, l), true, true);
                c.LineTo(new Point(l, h - reach), true, true);
                c.BezierTo(new Point(l, h - pull), new Point(l + pull, h), new Point(l + reach, h), true, true);
                c.LineTo(new Point(r - reach, h), true, true);
                c.BezierTo(new Point(r - pull, h), new Point(r, h - pull), new Point(r, h - reach), true, true);
                c.LineTo(new Point(r, l), true, true);
                c.BezierTo(new Point(r, l * 0.3), new Point(r + l * 0.3, 0), new Point(w, top), true, true);
            }
        }
        g.Freeze();
        return g;
    }

    static Pen MakeEdge()
    {
        var b = new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255));
        b.Freeze();
        var p = new Pen(b, 1);
        p.Freeze();
        return p;
    }
}
