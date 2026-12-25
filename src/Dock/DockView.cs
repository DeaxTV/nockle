using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace NockleApp;

public enum DockKind { Start, App, Line, Folder, Bin, Status }

/// <summary>What a small status item at the end of the dock shows: a symbol, a battery, or two lines of text.</summary>
public record StatusFace(string Glyph = "", string Behind = "", string Top = "", string Bottom = "", double? Level = null, bool Plugged = false, double Size = 17, double Strength = 1);

public sealed class DockItem(string id, DockKind kind)
{
    public string Id => id;
    public DockKind Kind => kind;
    public string Name = "";
    public ImageSource? Icon;
    public bool Pinned, Active, Leaving;
    /// <summary>Wants you to look at it, like a blinking taskbar button.</summary>
    public bool Calling;
    public List<Win> Windows = [];
    /// <summary>How much is new in it, on a white badge. 0 for none.</summary>
    public int Count;
    public StatusFace Face = new();
    /// <summary>Its panel is open.</summary>
    public bool Open;
    /// <summary>How wide a status item is.</summary>
    public double Room;

    // Where it is in its own little animations.
    internal double X, Wide, Offset, Lift, Dot, Press, Hot, Badge, Squash;
    internal int Shown; // stays while the badge shrinks away
    internal double BounceTime = -1, BounceUntil;
    internal int Hops;
    internal double Slot => kind switch { DockKind.Line => 17, DockKind.Status => Room, _ => DockView.Slot };
}

/// <summary>
/// The magnifying glass. Every point of the row is pushed away from the mouse, so the spot under the mouse never moves
/// and icons swell and shrink smoothly as it passes.
/// </summary>
public static class Lens
{
    public const double Reach = 150;
    public static double Grow => Skin.Grow;
    public static double At(double x, double mouse, double amount) => At(x, mouse, amount, Grow);
    public static double At(double x, double mouse, double amount, double grow)
    {
        double d = x - mouse, a = Math.Min(Math.Abs(d), Reach);
        return x + amount * grow * Math.Sign(d) * (a / 2 + Reach / (2 * Math.PI) * Math.Sin(Math.PI * a / Reach));
    }
}

/// <summary>Draws the dock and turns mouse movements into what the user meant. It knows nothing about Windows itself.</summary>
public sealed class DockView : FrameworkElement
{
    public const double Gap = 8, Pad = 9, Foot = 11;
    /// <summary>These go with the size of the icons. Tall leaves room for one that has grown under the mouse, and its name.</summary>
    public static double Icon => Skin.Size;
    public static double Slot => Icon * 1.16;
    public static double PillH => Icon + 18;
    public static double Tall => Math.Ceiling(Icon * (1 + Lens.Grow) + 91);
    static readonly Brush Pill = Skin.Dock["Face"], Hit = B(1, 0, 0, 0), Dim = Skin.Dock["Track"], Bubble = Skin.Dock["Menu"], Light = Skin.Dock["Text"], Blank = Skin.Dock["Blank"], DotOn = Skin.Dock["Text"], DotOff = Skin.Dock["Dot"], DotCall = B(0xFF, 0xFF, 0x9F, 0x43), Glow = Skin.Dock["Hover"];
    static readonly Brush Paper = B(0xFF, 0xF6, 0xF6, 0xF8), Ink = B(0xFF, 0x1C, 0x1C, 0x1F), Shade = B(0x50, 0, 0, 0);
    static readonly Pen Edge = new(Skin.Dock["Rim"], 1), BubbleEdge = new(Skin.Dock["Line"], 1);
    static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    /// <summary>Where the surface was just drawn. Empty while it is out of sight.</summary>
    public Action<Rect> Drawn { get; set; } = _ => { };
    public static double Corner => Math.Min(Skin.Round, PillH / 2);

    public List<DockItem> Items { get; } = [];
    public Action<DockItem>? Clicked, MenuFor, Unpinned;
    /// <summary>An app was dragged to this place among the pinned ones.</summary>
    public Action<DockItem, int>? Moved;
    public Action? DragEnded, HoverChanged;
    public Action<string[]>? Recycled;
    /// <summary>A thing from the shelf was dropped on the bin. The shelf takes it away itself.</summary>
    public Action? Caught;
    /// <summary>The mouse wheel turned over this one: up or down.</summary>
    public Action<DockItem, int>? Scrolled;
    /// <summary>A panel is open above, where the names would be in the way.</summary>
    public bool Quiet { get => _quiet; set { if (_quiet == value) return; _quiet = value; Wake(); } }
    bool _quiet;
    /// <summary>A panel stands right above, which a grown icon would stick into.</summary>
    public bool Flat { get => _flat; set { if (_flat == value) return; _flat = value; Wake(); } }
    bool _flat;

    /// <summary>Slid into view, or tucked under the edge of the screen.</summary>
    public bool Shown { get => _shown; set { if (_shown == value) return; _shown = value; Wake(); } }
    /// <summary>It leaves as slowly as the notch and the top bar do for a full screen app, not as fast as for a window.</summary>
    public bool Gently { get; set; }
    /// <summary>Whether the very edge of the screen answers to the dock.</summary>
    public bool EdgeOn { get => _edge; set { if (_edge == value) return; _edge = value; InvalidateVisual(); } }
    public bool Hovered { get; private set; }
    public bool Dragging => _drag != null;
    /// <summary>The mouse moved onto another icon, or off all of them.</summary>
    public Action<DockItem?>? OverChanged;
    public DockItem? Over { get; private set; }
    void Track()
    {
        var now = Hovered && _drag == null && _shown && ItemAt(_at) is { Kind: not DockKind.Line } i ? i : null;
        if (now?.Id == Over?.Id) return;
        Over = now;
        OverChanged?.Invoke(now);
    }
    /// <summary>The middle of an icon as it is drawn right now.</summary>
    public double Middle(DockItem i) { Layout(); var (a, b) = Ends(i); return (a + b) / 2; }

    bool _shown = true, _edge = true, _running;
    double _amount, _mouse, _slide, _speed, _clock;
    Point _at, _pressedAt;
    DockItem? _pressed, _drag;
    TimeSpan _last;

    public DockView()
    {
        AllowDrop = true;
        SnapsToDevicePixels = false;
        MouseEnter += (_, _) => Hover(true);
        MouseLeave += (_, _) => { if (_drag == null) Hover(false); };
        MouseMove += (_, e) => Moving(e.GetPosition(this), e.LeftButton == MouseButtonState.Pressed);
        MouseLeftButtonDown += (_, e) => Down(e.GetPosition(this));
        MouseLeftButtonUp += (_, _) => Up();
        MouseRightButtonUp += (_, e) => { if (ItemAt(e.GetPosition(this)) is { Kind: not DockKind.Line } i) MenuFor?.Invoke(i); };
        MouseWheel += (_, e) => { if (ItemAt(e.GetPosition(this)) is { } i) Scrolled?.Invoke(i, Math.Sign(e.Delta)); };
        LostMouseCapture += (_, _) => { if (_drag != null) Cancel(); };
        DragEnter += (_, e) => { Hover(true); OverBin(e); };
        DragOver += (_, e) => { _at = e.GetPosition(this); Wake(); OverBin(e); };
        DragLeave += (_, _) => { Shelf.OverBin = false; Hover(false); };
        Drop += (_, e) =>
        {
            bool take = OverBin(e);
            Hover(false);
            e.Effects = DragDropEffects.None; // already dealt with here, so the source must not delete anything itself
            if (take && Shelf.InHand != null) { Shelf.Binned = true; Dispatcher.BeginInvoke(() => Caught?.Invoke()); }
            else if (take) { string[] files = (string[])e.Data.GetData(DataFormats.FileDrop); Dispatcher.BeginInvoke(() => Recycled?.Invoke(files)); }
        };
    }

    // ---------- what is in it ----------

    /// <summary>Takes the new line-up. What stayed glides to its new place, new ones open up and old ones close.</summary>
    public void Sync(IReadOnlyList<DockItem> next)
    {
        Layout();
        var old = Items.ToList();
        var line = new List<DockItem>();
        foreach (var n in next)
        {
            var i = old.Find(o => o.Id == n.Id && !o.Leaving) ?? n;
            if (n.Count > i.Count) i.Badge = Math.Min(i.Badge, 0.75); // one more: it swells a little
            if (n.Count > 0) i.Shown = n.Count;
            if (i != n) (i.Name, i.Icon, i.Pinned, i.Active, i.Calling, i.Count, i.Windows, i.Face, i.Open, i.Room) = (n.Name, n.Icon ?? i.Icon, n.Pinned, n.Active, n.Calling, n.Count, n.Windows, n.Face, n.Open, n.Room);
            line.Add(i);
        }
        foreach (var gone in old.Except(line).ToList())
        {
            if (gone == _drag) Cancel();
            gone.Leaving = true;
            line.Insert(Math.Min(old.IndexOf(gone), line.Count), gone);
        }
        var before = old.ToDictionary(o => o, o => o.X + o.Offset);
        Items.Clear();
        Items.AddRange(line);
        Layout();
        foreach (var i in Items) if (before.TryGetValue(i, out double x)) i.Offset = x - i.X;
        Wake();
    }

    /// <summary>Something fell into it: it gives a little.</summary>
    public void Catch(DockItem i) { i.Squash = 1.7; Wake(); }

    /// <summary>Hops until its window is there, or a few times to get your attention.</summary>
    public void Bounce(DockItem i, int hops = 0) { i.BounceTime = 0; i.Hops = hops; i.BounceUntil = hops > 0 ? hops * Hop : 7; Wake(); }

    double RowWidth => Items.Sum(i => i.Slot * i.Wide);
    public double RestWidth => Items.Where(i => !i.Leaving).Sum(i => i.Slot) + 2 * Pad;
    /// <summary>Where a menu goes: its middle over the icon, its lower edge a little above the dock. In the units Windows asks for, which are those of <paramref name="target"/>.</summary>
    internal static Point MenuAt(Size menu, Size target, double middle, double w, double h)
    {
        double k = target.Width / w;
        return new(middle * k - menu.Width / 2, (h - Gap - PillH - 8) * k - menu.Height);
    }

    /// <summary>Its middle while nothing is magnified.</summary>
    public double MiddleOf(DockItem i) { Layout(); return i.X + i.Slot / 2; }
    double Layout()
    {
        double x = (ActualWidth - RowWidth) / 2, start = x;
        foreach (var i in Items) { i.X = x; x += i.Slot * i.Wide; }
        return start;
    }

    // ---------- motion ----------

    void Wake()
    {
        if (_running || !IsLoaded) { InvalidateVisual(); return; }
        _running = true;
        _last = default;
        CompositionTarget.Rendering += Frame;
    }

    void Frame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last) return;
        double dt = _last == default ? 1 / 240.0 : Math.Min(0.05, (now - _last).TotalSeconds);
        _last = now;
        bool more = Step(dt);
        for (int k = 0; k < 400 && more && Motion.Still && _drag == null; k++) more = Step(0.02); // straight to where it ends
        if (!more) { CompositionTarget.Rendering -= Frame; _running = false; }
        InvalidateVisual();
    }

    /// <summary>Moves everything on by a moment. False once nothing moves any more, and then no work is done at all.</summary>
    internal bool Step(double dt)
    {
        bool busy = false;
        void To(ref double v, double to, double rate) { if (Math.Abs(v - to) < 0.002) { v = to; return; } v += (to - v) * (1 - Math.Exp(-rate * dt)); busy = true; }

        _clock += dt;
        double wasMouse = _mouse;
        if (_amount < 0.02) _mouse = _at.X; else To(ref _mouse, _at.X, 45);
        if (_mouse != wasMouse) busy = true;
        To(ref _amount, Hovered && _drag == null && _shown && !_flat ? 1 : 0, Hovered ? 13 : 10);

        // The slide is a real spring, with a touch of bounce on the way in.
        double goal = _shown ? 0 : PillH + Gap + 8, stiff = _shown ? 420 : Gently ? 230 : 520, damp = _shown ? 30 : Gently ? 30.5 : 46;
        for (int k = 0; k < 4; k++) { _speed += ((goal - _slide) * stiff - _speed * damp) * dt / 4; _slide += _speed * dt / 4; }
        if (Math.Abs(goal - _slide) < 0.05 && Math.Abs(_speed) < 1) (_slide, _speed) = (goal, 0); else busy = true;

        var hot = Hovered && _drag == null && _shown ? ItemAt(_at) : null;
        foreach (var i in Items)
        {
            To(ref i.Hot, i.Open || i == hot ? 1 : 0, 16);
            To(ref i.Wide, i.Leaving ? 0 : 1, 13);
            To(ref i.Offset, 0, 15);
            To(ref i.Lift, 0, 15);
            To(ref i.Dot, i.Windows.Count == 0 ? 0 : i.Active || i.Calling ? 1 : 0.45, 14);
            To(ref i.Badge, i.Count > 0 ? 1 : 0, 12);
            To(ref i.Press, i == _pressed && _drag == null ? 1 : 0, 26);
            // Flat for a moment whenever it touches the ground.
            double phase = i.BounceTime / Hop % 1;
            To(ref i.Squash, i.BounceTime >= 0 && Math.Min(phase, 1 - phase) < 0.09 ? 1 : 0, 26);
            if (i.BounceTime < 0) continue;
            double was = i.BounceTime / Hop;
            i.BounceTime += dt;
            // Lands properly before stopping, once the app's window is there or it has clearly taken too long.
            if (Math.Floor(i.BounceTime / Hop) > Math.Floor(was) && (i.Windows.Count > 0 && i.Hops == 0 || i.BounceTime >= i.BounceUntil)) i.BounceTime = -1;
            busy = true;
        }
        if (Items.RemoveAll(i => i.Leaving && i.Wide < 0.02) > 0) busy = true;
        return busy || _drag != null;
    }
    const double Hop = 0.62;

    internal void Settle() { for (int k = 0; k < 400 && Step(0.02); k++) { } InvalidateVisual(); }

    // ---------- drawing ----------

    internal double Floor => ActualHeight - Gap + _slide;
    (double L, double R) Ends(DockItem i) => (Lens.At(i.X + i.Offset, _mouse, _amount), Lens.At(i.X + i.Offset + i.Slot * i.Wide, _mouse, _amount));

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 1 || Items.Count == 0) return;
        double start = Layout(), end = start + RowWidth, floor = Floor;
        double l = Lens.At(start - Pad, _mouse, _amount), r = Lens.At(end + Pad, _mouse, _amount);

        if (_edge) dc.DrawRectangle(Hit, null, new Rect(l, ActualHeight - 2, r - l, 2));
        if (_slide > PillH + Gap + 4) { Drawn(Rect.Empty); return; }
        if (_shown && _edge) dc.DrawRectangle(Hit, null, new Rect(l, Math.Min(floor, ActualHeight - 2), r - l, Math.Max(2, ActualHeight - floor)));

        dc.DrawRoundedRectangle(Pill, Edge, new Rect(l + 0.5, floor - PillH + 0.5, r - l - 1, PillH - 1), Corner, Corner);
        Drawn(new(l, floor - PillH, r - l, PillH));

        DockItem? over = _drag == null && Hovered ? ItemAt(_at) : null;
        foreach (var i in Items)
        {
            var (a, b) = Ends(i);
            if (i.Kind == DockKind.Line) { dc.PushOpacity(i.Wide); dc.DrawRectangle(Dim, null, new Rect((a + b) / 2 - 0.5, floor - PillH * 0.75, 1, PillH * 0.5)); dc.Pop(); continue; }
            if (i.Kind == DockKind.Status) { DrawStatus(dc, i, a, b, floor); continue; }
            double size = (b - a) * Icon / Slot;
            // Nothing between the icons falls through to the window behind.
            dc.DrawRectangle(Hit, null, new Rect(a, floor - Foot - size - 6, Math.Max(0, b - a), size + 6));
            if (i == _drag) continue;
            DrawIcon(dc, i, (a + b) / 2, floor - Foot - Hopped(i) + i.Lift, size, i.Wide);
            if (i.Badge > 0.02) DrawBadge(dc, i, (a + b) / 2, floor - Foot - Hopped(i) + i.Lift, size);
            if (i.Dot > 0.01)
            {
                double w = 4 + 8 * Math.Max(0, (i.Dot - 0.45) / 0.55), h = 4 * Math.Min(1, i.Dot / 0.45);
                dc.DrawRoundedRectangle(i.Active ? DotOn : i.Calling ? DotCall : DotOff, null, new Rect((a + b) / 2 - w / 2, floor - 5.5 - h / 2, w, h), h / 2, h / 2);
            }
        }
        if (over is { Kind: not DockKind.Line, Leaving: false } && _amount > 0.25 && !_quiet)
        {
            var (a, b) = Ends(over);
            Label(dc, over.Name, (a + b) / 2, over.Kind == DockKind.Status ? floor - PillH - 10 : floor - Foot - (b - a) * Icon / Slot - Hopped(over) - 12, Math.Min(1, (_amount - 0.25) * 2.2));
        }
        if (_drag != null)
        {
            double y = Math.Max(_at.Y + Icon / 2, Icon * 1.12 + 40); // leaves room for the label
            DrawIcon(dc, _drag, _at.X, y, Icon * 1.12, Removing ? 0.55 : 1);
            if (Removing) Label(dc, "Remove", _at.X, y - Icon * 1.12 - 8, 1);
        }
    }

    double Hopped(DockItem i) { if (i.BounceTime < 0) return 0; double p = i.BounceTime / Hop % 1; return 26 * 4 * p * (1 - p); }

    static void DrawIcon(DrawingContext dc, DockItem i, double x, double bottom, double size, double opacity)
    {
        size *= 1 - 0.1 * i.Press;
        if (size < 1) return;
        dc.PushOpacity(opacity * (1 - 0.25 * i.Press));
        double flat = 0.13 * i.Squash;
        var where = new Rect(x - size * (1 + flat * 0.6) / 2, bottom - size * (1 - flat), size * (1 + flat * 0.6), size * (1 - flat));
        if (i.Icon != null) dc.DrawImage(i.Icon, where);
        else
        {
            dc.DrawRoundedRectangle(Blank, null, where, size * 0.22, size * 0.22);
            var t = Text(i.Name.Length > 0 ? i.Name[..1] : "?", size * 0.45);
            dc.DrawText(t, new Point(x - t.Width / 2, bottom - size / 2 - t.Height / 2));
        }
        dc.Pop();
    }

    /// <summary>On the upper right corner of the icon, and as much larger as the icon is under the mouse.</summary>
    static void DrawBadge(DrawingContext dc, DockItem i, double x, double bottom, double size)
    {
        double z = size / Icon, k = z * i.Badge, tall = 18 * k;
        var t = new FormattedText(Badges.Text(i.Shown), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, Math.Max(1, 11.5 * k), Ink, 1.5);
        double wide = Math.Max(tall, t.Width + 10 * k), middle = bottom - size + 5 * z;
        var where = new Rect(x + size / 2 + 4 * z - wide, middle - tall / 2, wide, tall);
        var under = Rect.Inflate(where, 0.8 * k, 0.8 * k);
        under.Offset(0, 0.8 * k);
        dc.PushOpacity(Math.Min(1, i.Badge * 1.4) * i.Wide);
        dc.DrawRoundedRectangle(Shade, null, under, under.Height / 2, under.Height / 2); // lifts it off a light icon
        dc.DrawRoundedRectangle(Paper, null, where, tall / 2, tall / 2);
        dc.DrawText(t, new(where.X + (wide - t.Width) / 2, middle - t.Height / 2));
        dc.Pop();
    }

    void Label(DrawingContext dc, string name, double x, double bottom, double opacity)
    {
        var t = Text(name, 13);
        t.MaxTextWidth = 260;
        t.MaxLineCount = 1;
        t.Trimming = TextTrimming.CharacterEllipsis;
        double w = t.Width + 22, left = Math.Clamp(x - w / 2, 2, Math.Max(2, ActualWidth - w - 2));
        dc.PushOpacity(opacity);
        dc.DrawRoundedRectangle(Bubble, BubbleEdge, new Rect(left, bottom - 28, w, 28), Math.Min(14, Skin.Of(9)), Math.Min(14, Skin.Of(9)));
        dc.DrawText(t, new Point(left + 11, bottom - 14 - t.Height / 2));
        dc.Pop();
    }

    /// <summary>These grow only a little under the mouse, because words outside the black would be hard to read.</summary>
    static void DrawStatus(DrawingContext dc, DockItem i, double a, double b, double floor)
    {
        if (i.Wide < 0.05) return;
        double middle = floor - PillH / 2, grown = 1 + ((b - a) / (i.Slot * i.Wide) - 1) * 0.35;
        dc.PushOpacity(i.Wide * (1 - 0.25 * i.Press));
        if (i.Hot > 0.01)
        {
            dc.PushOpacity(i.Hot);
            dc.DrawRoundedRectangle(Glow, null, new Rect(a + 1, middle - Math.Min(46, PillH - 10) / 2, Math.Max(0, b - a - 2), Math.Min(46, PillH - 10)), Skin.Of(12), Skin.Of(12));
            dc.Pop();
        }
        dc.PushTransform(new TranslateTransform((a + b) / 2, middle));
        dc.PushTransform(new ScaleTransform(grown * (1 - 0.1 * i.Press), grown * (1 - 0.1 * i.Press)));
        var f = i.Face;
        void Put(FormattedText t, double y) => dc.DrawText(t, new Point(-t.Width / 2, y - t.Height / 2));
        if (f.Behind.Length > 0) { dc.PushOpacity(0.3); Put(Symbol(f.Behind, f.Size), 0); dc.Pop(); }
        if (f.Glyph.Length > 0) { dc.PushOpacity(f.Strength + (1 - f.Strength) * i.Hot); Put(Symbol(f.Glyph, f.Size), 0); dc.Pop(); }
        if (f.Top.Length > 0) Put(Text(f.Top, 14), f.Bottom.Length > 0 ? -8 : 0);
        if (f.Bottom.Length > 0) { dc.PushOpacity(0.62); Put(Text(f.Bottom, 11.5), 9.5); dc.Pop(); }
        if (f.Level is { } level)
        {
            dc.PushTransform(new TranslateTransform(-BatteryIcon.W / 2, -BatteryIcon.H / 2));
            BatteryIcon.Draw(dc, level, f.Plugged);
            dc.Pop();
        }
        dc.Pop(); dc.Pop(); dc.Pop();
    }

    /// <summary>Wide enough for any time and date, so the dock doesn't twitch every minute.</summary>
    public static double RoomFor(StatusFace f)
    {
        static string Widest(string s) => string.Concat(s.Select(c => char.IsDigit(c) ? '0' : c));
        return Math.Ceiling(Math.Max(Text(Widest(f.Top), 14).Width, Text(Widest(f.Bottom), 11.5).Width) / 4) * 4 + 20;
    }

    static readonly Typeface Symbols = new(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    static FormattedText Symbol(string s, double size) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Symbols, size, Light, 1.5);
    static FormattedText Text(string s, double size) => new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, size, Light, 1.5);

    // ---------- the mouse ----------

    DockItem? ItemAt(Point p) => p.Y > ActualHeight - Tall ? Items.Find(i => !i.Leaving && Ends(i) is var (a, b) && p.X >= a && p.X < b) : null;
    bool Removing => _drag is { Pinned: true } && _at.Y < Floor - PillH - 34;

    internal void Hover(bool on)
    {
        if (!on) _pressed = null;
        if (Hovered == on) return;
        Hovered = on;
        Wake();
        Track();
        HoverChanged?.Invoke();
    }

    internal void Down(Point p) { (_pressedAt, _at) = (p, p); _pressed = ItemAt(p) is { Kind: not DockKind.Line } i ? i : null; Wake(); }

    internal void Moving(Point p, bool pressed)
    {
        _at = p;
        if (pressed && _drag == null && _pressed is { Kind: DockKind.App or DockKind.Folder } && (p - _pressedAt).Length > 6 && _shown)
        {
            _drag = _pressed;
            _pressed = null;
            if (IsLoaded) CaptureMouse();
        }
        if (_drag is { Kind: DockKind.App } && !Removing && _amount < 0.5)
        {
            // Everything in front of the dragged icon's middle stays in front of it.
            var pins = Items.Where(i => i is { Pinned: true, Leaving: false, Kind: DockKind.App } && i != _drag).ToList();
            double lastPin = pins.Count > 0 ? pins[^1].X + Slot : double.MinValue;
            int to = pins.Count(i => i.X + Slot / 2 < p.X);
            int now = _drag.Pinned ? Items.Where(i => i is { Pinned: true, Leaving: false, Kind: DockKind.App }).ToList().IndexOf(_drag) : -1;
            if (to != now && (_drag.Pinned || p.X < lastPin)) Moved?.Invoke(_drag, to);
        }
        Wake();
        Track();
    }

    internal void Up()
    {
        var (pressed, drag) = (_pressed, _drag);
        bool remove = Removing;
        _pressed = _drag = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (drag != null)
        {
            if (remove) Unpinned?.Invoke(drag);
            else { drag.Offset = _at.X - (drag.X + Slot / 2); drag.Lift = _at.Y + Icon / 2 - (Floor - Foot); }
            DragEnded?.Invoke();
            if (!IsMouseOver) Hover(false);
        }
        else if (pressed != null && ItemAt(_at) == pressed) Clicked?.Invoke(pressed);
        Wake();
    }

    void Cancel() { _drag = null; if (IsMouseCaptured) ReleaseMouseCapture(); DragEnded?.Invoke(); if (!IsMouseOver) Hover(false); Wake(); }

    /// <summary>Only files, only over the bin, and only when the source allows them to be moved, or it is our own shelf.</summary>
    bool OverBin(DragEventArgs e)
    {
        bool ok = ItemAt(e.GetPosition(this))?.Kind == DockKind.Bin && e.Data.GetDataPresent(DataFormats.FileDrop) && (Shelf.InHand != null || e.AllowedEffects.HasFlag(DragDropEffects.Move));
        Shelf.OverBin = ok && Shelf.InHand != null;
        e.Effects = !ok ? DragDropEffects.None : Shelf.InHand != null ? DragDropEffects.Copy : DragDropEffects.Move;
        e.Handled = true;
        return ok;
    }

    static SolidColorBrush B(byte a, byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }
}
