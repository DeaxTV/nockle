using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace NockleApp;

/// <summary>One window in the preview: its title, and an empty frame that Windows paints the live picture into.</summary>
public sealed class PeekTile : Border
{
    public const double Pad = 8, Head = 28;
    public Border Frame { get; }
    readonly TextBlock _title = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Skin.Dock["Text"], TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new(3, 0, 4, 0) };
    public string Title { set { if (_title.Text != value) _title.Text = value; } }

    public PeekTile(string title, Size picture, double width, double tall, Action pick, Action close)
    {
        Title = title;
        Padding = new(Pad, 2, Pad, Pad);
        CornerRadius = new(Skin.Of(13));
        Background = Brushes.Transparent;
        var x = new Button { Style = (Style)Application.Current.Resources["Round"], Content = "\uE8BB", FontSize = 9, Width = 22, Height = 22, Opacity = 0 };
        x.Click += (_, _) => close();
        DockPanel.SetDock(x, Dock.Right);
        Frame = new() { Width = picture.Width, Height = picture.Height, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Child = new StackPanel { Width = width, Children = { new DockPanel { Height = Head, Children = { x, _title } }, new Grid { Height = tall, Children = { Frame } } } };
        MouseEnter += (_, _) => { Background = Skin.Dock["Hover"]; Motion.Fade(x, 1, 120); };
        MouseLeave += (_, _) => { Background = Brushes.Transparent; Motion.Fade(x, 0, 120); };
        MouseLeftButtonUp += (_, _) => pick();
    }
}

/// <summary>A picture of another window that Windows itself paints into one of ours and keeps up to date.</summary>
public sealed class LivePicture : IDisposable
{
    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr on, IntPtr of, out IntPtr thumb);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE size);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb, in PROPS p);
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int W, H; }
    [StructLayout(LayoutKind.Sequential)] struct PROPS { public int Set; public Native.RECT Where, From; public byte Opacity; public int Visible, InsideOnly; }

    IntPtr _thumb;
    PROPS _last;
    /// <summary>Of the window, in pixels. Empty when there is no picture of it.</summary>
    public Size Size { get; }

    public LivePicture(IntPtr on, IntPtr of)
    {
        if (DwmRegisterThumbnail(on, of, out _thumb) != 0) { _thumb = 0; return; }
        if (DwmQueryThumbnailSourceSize(_thumb, out var s) == 0) Size = new(Math.Max(0, s.W), Math.Max(0, s.H));
    }

    /// <param name="r">In the units of WPF, from the corner of our window.</param>
    public void Put(Rect r, double opacity)
    {
        if (_thumb == 0) return;
        double k = Display.Scale;
        var p = new PROPS
        {
            Set = 1 | 4 | 8 | 16, Visible = 1, Opacity = (byte)(255 * Math.Clamp(opacity, 0, 1)),
            Where = new() { L = (int)Math.Round(r.Left * k), T = (int)Math.Round(r.Top * k), R = (int)Math.Round(r.Right * k), B = (int)Math.Round(r.Bottom * k) },
        };
        if (p.Equals(_last)) return;
        DwmUpdateThumbnailProperties(_thumb, _last = p);
    }

    public void Dispose() { if (_thumb != 0) DwmUnregisterThumbnail(_thumb); _thumb = 0; }
}

/// <summary>
/// Live pictures of an app's windows, above its icon in the dock. The window itself is as wide as the screen and never
/// moves; only the card in it does, and Windows' pictures are told to follow it.
/// </summary>
public sealed class Peek : Window
{
    const double Inner = 8, Edge = 8, Most = 250, Least = 110, High = 140;
    /// <summary>Clear of an icon that has grown under the mouse.</summary>
    static double Above => DockView.Gap + DockView.Foot + DockView.Icon * (1 + Lens.Grow) + 8;
    sealed class Shot { public IntPtr Window; public LivePicture Live = null!; public PeekTile Tile = null!; }

    readonly Border _card = Card();
    readonly Canvas _room = new();
    readonly GlassPane _pane = new();
    readonly List<Shot> _shots = [];
    readonly Stopwatch _since = new();
    IntPtr _hwnd;
    bool _following;

    public string Id { get; private set; } = "";
    public bool IsOpen { get; private set; }
    public bool Hovered => IsOpen && _card.IsMouseOver;
    public Action<IntPtr> Picked = _ => { }, CloseAsked = _ => { };
    public Action HoverChanged = () => { };

    public Peek()
    {
        Title = "Window previews";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = ShowActivated = false;
        UseLayoutRounding = true;
        FontFamily = new("Segoe UI Variable Text, Segoe UI");
        Content = new Grid { Children = { _pane, _room } };
        LocationChanged += (_, _) => _pane.Moved();
        _room.Children.Add(_card);
        _card.RenderTransformOrigin = new(0.5, 1);
        _card.MouseEnter += (_, _) => HoverChanged();
        _card.MouseLeave += (_, _) => HoverChanged();
        SourceInitialized += (_, _) => Native.MakeOverlay(_hwnd = new WindowInteropHelper(this).Handle);
        Display.Keep(this, Place);
        Closed += (_, _) => { IsOpen = false; Forget(); };
    }

    void Place()
    {
        const double tallest = High + PeekTile.Head + 2 + PeekTile.Pad + 2 * Inner + 2 + 30;
        (Left, Width, Height, Top) = (Display.Left, Display.W, tallest, Display.Bottom - Above - tallest);
    }

    internal static Border Card() => new()
    {
        Padding = new(Inner), CornerRadius = new(Skin.Of(20)), Background = Skin.Dock["Face"], SnapsToDevicePixels = true,
        BorderThickness = new(1), BorderBrush = Skin.Dock["Rim"],
    };

    /// <summary>How big each picture may be so that they all fit next to each other, all in the same proportions as their windows.</summary>
    /// <returns>The pictures, how wide each tile is inside, how tall the row of pictures is, and how wide the whole card is.</returns>
    public static (List<Size> Pictures, List<double> Wide, double Tall, double Card) Fit(IReadOnlyList<Size> windows, double room)
    {
        const double frame = 2 * Inner + 2; // padding and outline
        double full = windows.Sum(w => Math.Clamp(High * Shape(w), Least, Most)), left = room - frame - windows.Count * 2 * PeekTile.Pad;
        double k = Math.Clamp(left / full, 0.2, 1), tall = Math.Round(High * k);
        var pictures = new List<Size>();
        var wide = new List<double>();
        foreach (var w in windows)
        {
            double most = Math.Floor(Math.Clamp(High * Shape(w), Least, Most) * k), h = Math.Min(tall, most / Shape(w));
            wide.Add(most);
            pictures.Add(new(Math.Round(h * Shape(w)), Math.Round(h)));
        }
        return (pictures, wide, tall, wide.Sum() + windows.Count * 2 * PeekTile.Pad + frame);
        static double Shape(Size s) => s.Width < 1 || s.Height < 1 ? 1.6 : s.Width / s.Height;
    }

    /// <param name="x">The middle of the icon on the screen.</param>
    public void ShowFor(string id, IReadOnlyList<(IntPtr Window, string Title)> windows, double x)
    {
        if (IsOpen && Id == id && _shots.Select(s => s.Window).SequenceEqual(windows.Select(w => w.Window)))
        {
            for (int i = 0; i < _shots.Count; i++) _shots[i].Tile.Title = windows[i].Title;
            return;
        }
        double screen = Display.W;
        x -= Display.Left;
        new WindowInteropHelper(this).EnsureHandle();
        bool fresh = !IsOpen;
        // After closing one of several, the smaller card stays under the mouse, ready for the next one.
        double? mouse = Hovered && Id == id ? Mouse.GetPosition(_room).X : null;
        (Id, IsOpen) = (id, true);

        Forget();
        var sizes = new List<Size>();
        foreach (var (w, _) in windows)
        {
            var live = new LivePicture(_hwnd, w);
            _shots.Add(new() { Window = w, Live = live });
            sizes.Add(live.Size);
        }
        var (pictures, wide, tall, all) = Fit(sizes, screen - 2 * Edge);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        for (int i = 0; i < _shots.Count; i++)
        {
            IntPtr w = windows[i].Window;
            row.Children.Add(_shots[i].Tile = new(windows[i].Title, pictures[i], wide[i], tall, () => Picked(w), () => CloseAsked(w)));
        }
        _card.Child = row;
        _card.CornerRadius = new(Skin.Of(20));
        if (!Skin.Dock.Clear) _pane.Put(Rect.Empty, 0);

        double left = x - all / 2;
        if (mouse is { } at) left = Math.Clamp(left, at + 24 - all, at - 24);
        left = Math.Clamp(left, Edge, Math.Max(Edge, screen - all - Edge));
        Canvas.SetBottom(_card, 1);
        if (fresh)
        {
            _card.BeginAnimation(Canvas.LeftProperty, null);
            _card.BeginAnimation(WidthProperty, null);
            Canvas.SetLeft(_card, left);
            _card.Width = all;
            Show();
            Motion.Enter(_card, 0, 26);
        }
        else
        {
            double was = Canvas.GetLeft(_card), before = _card.ActualWidth;
            Motion.To(_card, Canvas.LeftProperty, left, 380, 0.8, 0, was);
            Motion.To(_card, WidthProperty, all, 380, 0.8, 0, before);
        }
        Follow();
    }

    public void Leave()
    {
        if (!IsOpen) return;
        IsOpen = false;
        Follow();
        Motion.Fade(_card, 0, 150, then: () => { if (!IsOpen) { Forget(); Hide(); } });
    }

    void Forget()
    {
        foreach (var s in _shots) s.Live.Dispose();
        _shots.Clear();
    }

    // ---------- the pictures follow the card ----------

    void Follow()
    {
        _since.Restart();
        _pane.Follow(_card, Skin.Of(25));
        if (_following) return;
        _following = true;
        CompositionTarget.Rendering += Frame;
    }

    void Frame(object? sender, EventArgs e)
    {
        double ms = _since.Elapsed.TotalMilliseconds;
        // They come in once the card has nearly its new shape.
        double shown = IsOpen ? Math.Clamp((ms - 70) / 160, 0, 1) : 1;
        foreach (var s in _shots)
        {
            if (!s.Tile.Frame.IsLoaded || s.Tile.Frame.ActualWidth < 1) continue;
            s.Live.Put(s.Tile.Frame.TransformToAncestor(this).TransformBounds(new(s.Tile.Frame.RenderSize)), shown * _card.Opacity);
        }
        if (ms < 900) return; // everything has come to rest
        CompositionTarget.Rendering -= Frame;
        _following = false;
    }
}
