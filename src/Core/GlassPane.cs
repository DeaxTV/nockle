using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace NockleApp;

/// <summary>Hands the graphics card its numbers and pictures. What it does with them is in Glass.hlsl.</summary>
sealed class GlassEffect : ShaderEffect
{
    static readonly PixelShader Program = new() { UriSource = new("pack://application:,,,/Nockle;component/Core/Glass.ps") };
    static DependencyProperty Number(string name, int at) => DependencyProperty.Register(name, typeof(Point4D), typeof(GlassEffect), new UIPropertyMetadata(new Point4D(), PixelShaderConstantCallback(at)));
    static DependencyProperty Picture(string name, int at) => RegisterPixelShaderSamplerProperty(name, typeof(GlassEffect), at, SamplingMode.Bilinear);
    static readonly DependencyProperty[] Numbers = [Number("Pane", 0), Number("Box", 1), Number("Form", 2), Number("Map", 3), Number("Tune", 4), Number("Tone", 5), Number("Fine", 6)];
    static readonly DependencyProperty[] Pictures = [Picture("Sharp", 1), Picture("Soft", 2), Picture("Wide", 3)];

    public GlassEffect() { PixelShader = Program; foreach (var n in Numbers) UpdateShaderValue(n); foreach (var p in Pictures) UpdateShaderValue(p); }
    public void Set(int at, double x, double y = 0, double z = 0, double w = 0) { var v = new Point4D(x, y, z, w); if ((Point4D)GetValue(Numbers[at]) != v) SetValue(Numbers[at], v); }
    public void Set(int at, Brush picture) => SetValue(Pictures[at], picture);
}

/// <summary>One piece of glass, behind the content of a window. It shows what is behind that window, bent by its round edge.</summary>
public sealed class GlassPane : FrameworkElement
{
    /// <summary>What the graphics card paints on. The pane around it keeps the finished picture, so that something small moving on the glass doesn't make all of it anew.</summary>
    sealed class Sheet : FrameworkElement
    {
        public Action<DrawingContext> Draw = _ => { };
        protected override void OnRender(DrawingContext dc) => Draw(dc);
    }
    readonly Sheet _sheet = new();
    readonly BitmapCache _kept = new() { SnapsToDevicePixels = true };
    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _sheet;
    protected override Size MeasureOverride(Size room) { _sheet.Measure(room); return new(); }
    protected override Size ArrangeOverride(Size size) { _sheet.Arrange(_at.IsEmpty ? new(size) : _at); return size; }
    /// <summary>The part of the pane that is painted: no more than the glass needs.</summary>
    Rect _at = Rect.Empty;

    /// <summary>What it is a part of. Only some looks have glass there.</summary>
    internal Suit Of { get; set; } = Skin.Dock;
    internal static bool Able => RenderCapability.IsPixelShaderVersionSupported(3, 0);

    readonly GlassEffect _glass = new();
    readonly WriteableBitmap?[] _pictures = new WriteableBitmap?[3];
    GlassEye? _eye;
    Rect _shape = Rect.Empty, _reach;
    double _round, _brow;
    bool _hangs;
    Native.RECT _area, _seen;

    public GlassPane()
    {
        Card.Renew();
        IsHitTestVisible = false;
        AddVisualChild(_sheet);
        _sheet.Draw = Draw;
        CacheMode = _kept;
        Loaded += (_, _) => { Skin.Changed -= Rewear; Skin.Changed += Rewear; Renew(); };
        Unloaded += (_, _) => { Skin.Changed -= Rewear; Blind(); };
        IsVisibleChanged += (_, _) => Renew();
        SizeChanged += (_, _) => Renew();
    }

    /// <summary>Where the glass is, in the units of the pane. Empty for none.</summary>
    /// <param name="brow">How far down the bar goes that it is one piece with, or 0.</param>
    /// <param name="reach">What is captured, when the glass is going to move within that. Else it is the glass and a little around it.</param>
    public void Put(Rect shape, double round, bool hangs = false, Rect? reach = null, double brow = 0)
    {
        if (!Of.Clear) shape = Rect.Empty;
        var around = reach ?? (shape.IsEmpty ? shape : Around(shape));
        if (shape == _shape && round == _round && hangs == _hangs && around == _reach && brow == _brow) return;
        (_shape, _round, _hangs, _reach, _brow) = (shape, round, hangs, around, brow);
        Renew();
    }
    /// <summary>In steps, so that it isn't a new one for every bit that the glass moves.</summary>
    static Rect Around(Rect r)
    {
        const double more = 36, step = 64;
        double l = Math.Floor((r.Left - more) / step) * step, t = Math.Floor((r.Top - more) / step) * step;
        return new(l, t, Math.Ceiling((r.Right + more - l) / step) * step, Math.Ceiling((r.Bottom + more - t) / step) * step);
    }

    void Rewear(Fresh what) { if ((what & (Fresh.Made | Fresh.Glass)) != 0) Renew(); }

    /// <summary>The window moved.</summary>
    public void Moved() => Renew();

    void Renew()
    {
        bool on = !_shape.IsEmpty && _shape.Height > 2 && IsVisible && IsLoaded && ActualWidth > 1 && Of.Clear;
        if (!Able) { _sheet.InvalidateVisual(); return; }
        if (!on)
        {
            Blind();
            // Only out of sight: the last picture is a better start than none.
            if (_sheet.Effect != null && (!Of.Clear || _shape.IsEmpty)) { _sheet.Effect = null; _sheet.InvalidateVisual(); }
            return;
        }

        double k = PresentationSource.FromVisual(this)?.CompositionTarget.TransformToDevice.M11 ?? 1;
        if (_kept.RenderAtScale != k) _kept.RenderAtScale = k;
        var corner = PointToScreen(new());
        var part = Rect.Intersect(_reach, new(RenderSize));
        if (part.IsEmpty) { Blind(); return; }
        var screen = Display.Area;
        _area = new()
        {
            L = Math.Max(screen.L, (int)Math.Floor(corner.X + part.Left * k)), T = Math.Max(screen.T, (int)Math.Floor(corner.Y + part.Top * k)),
            R = Math.Min(screen.R, (int)Math.Ceiling(corner.X + part.Right * k)), B = Math.Min(screen.B, (int)Math.Ceiling(corner.Y + part.Bottom * k)),
        };
        var at = Rect.Intersect(Around(_shape), new(RenderSize));
        if (at.IsEmpty) { Blind(); return; }
        if (at != _at) { _at = at; InvalidateArrange(); }
        double h = _shape.Height, bezel = Math.Min(30, h * 0.39);
        _glass.Set(0, at.Width, at.Height, _brow);
        _glass.Set(1, _shape.Left - at.X, _shape.Top - at.Y, _shape.Right - at.X, _shape.Bottom - at.Y);
        _glass.Set(2, Math.Min(_round, _hangs || _brow > 0 ? h : h / 2), bezel, bezel * 1.13, _hangs ? 1 : 0);
        _glass.Set(4, h < 50 ? 4 : 1.5, Skin.Frost, 0.4 * (Skin.Frost - Skin.Frosted / 100), Of.Made == Made.Milk ? 1 : 0);
        if (Skin.Tint is { } t) _glass.Set(5, t.R / 255.0, t.G / 255.0, t.B / 255.0, 0.38); else _glass.Set(5, 0);
        _glass.Set(6, Skin.Bent, Skin.Shine, Skin.Shadow);
        if (_pictures[0] != null) Place(corner, k);
        if (_area.R - _area.L < 8 || _area.B - _area.T < 8) { Blind(); return; } // out of sight
        (_eye ??= GlassEye.Open(this)).Look(_area, h < 50);
    }

    /// <summary>Tells where the pictures lie, which were taken of a certain part of the screen.</summary>
    void Place(Point corner, double k) => _glass.Set(3, (_seen.L - corner.X) / k - _at.X, (_seen.T - corner.Y) / k - _at.Y, (_seen.R - _seen.L) / k, (_seen.B - _seen.T) / k);

    void Blind() { _eye?.Close(); _eye = null; }

    /// <summary>New pictures of what is behind.</summary>
    internal void Take(GlassEye eye, Native.RECT seen, (byte[] Pixels, int W, int H)[] pictures)
    {
        if (eye != _eye || PresentationSource.FromVisual(this) is not { } source) return;
        for (int i = 0; i < 3; i++)
        {
            var (px, w, h) = pictures[i];
            if (_pictures[i] is not { } b || b.PixelWidth != w || b.PixelHeight != h)
            {
                _pictures[i] = b = new(w, h, 96, 96, PixelFormats.Bgr32, null);
                _glass.Set(i, new ImageBrush(b) { Stretch = Stretch.Fill });
            }
            b.WritePixels(new(0, 0, w, h), px, w * 4, 0);
        }
        _seen = seen;
        Place(PointToScreen(new()), source.CompositionTarget.TransformToDevice.M11);
        if (_sheet.Effect == null) { _sheet.Effect = _glass; _sheet.InvalidateVisual(); }
        Pictures++;
    }
    /// <summary>How many pictures it was given so far.</summary>
    internal int Pictures { get; private set; }

    void Draw(DrawingContext dc)
    {
        if (_sheet.Effect != null) { dc.DrawRectangle(Of["Plain"], null, new(_sheet.RenderSize)); return; } // the effect paints over all of this
        if (Able) return; // the first picture is only a moment away, and something dark until then would be a flash
        if (_shape.IsEmpty || !Of.Clear) return;
        double r = Math.Min(_round * 0.8, _shape.Height / 2);
        var s = _hangs ? new Rect(_shape.Left, _shape.Top - r - 2, _shape.Width, _shape.Height + r + 2) : _shape;
        if (!_at.IsEmpty) s.Offset(-_at.X, -_at.Y);
        dc.PushClip(new RectangleGeometry(new(_sheet.RenderSize)));
        dc.DrawRoundedRectangle(Of["Plain"], new(Of["Line"], 1), s, r, r);
        dc.Pop();
    }

    // ---------- behind a card that moves by itself ----------

    readonly System.Diagnostics.Stopwatch _still = new();
    (FrameworkElement Card, double Round, Rect? Reach)? _followed;
    bool _following;

    /// <summary>Stays exactly behind this card, through its animations, until it has come to rest.</summary>
    public void Follow(FrameworkElement card, double round, Rect? reach = null)
    {
        _followed = (card, round, reach);
        _still.Restart();
        if (_following || !Of.Clear) return;
        _following = true;
        CompositionTarget.Rendering += Frame;
    }

    void Frame(object? sender, EventArgs e)
    {
        var (card, round, reach) = _followed!.Value;
        if (IsVisible && card.IsVisible && card.ActualWidth > 1)
        {
            var now = card.TransformToVisual(this).TransformBounds(new(card.RenderSize));
            if (now != _shape || Opacity != card.Opacity) _still.Restart();
            Opacity = card.Opacity;
            Put(now, round, false, reach);
        }
        if (_still.ElapsedMilliseconds < 900) return;
        CompositionTarget.Rendering -= Frame;
        _following = false;
    }
}
