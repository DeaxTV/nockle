using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NockleApp;

/// <param name="When">When it got there or was last changed, whichever is later.</param>
/// <param name="Here">False for a file that OneDrive and the like would have to download first.</param>
public sealed record FanFile(string Path, bool IsFolder, DateTime When, bool Here = true)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>A folder that is kept in the dock, and what is newest in it.</summary>
public static class DockFolder
{
    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(in Guid id, uint f, nint token, [MarshalAs(UnmanagedType.LPWStr)] out string path);

    public const string Prefix = "folder:";
    static readonly HashSet<string> Unfinished = new(StringComparer.OrdinalIgnoreCase) { ".crdownload", ".part", ".partial", ".download", ".opdownload", ".tmp" };

    static string? Downloads => SHGetKnownFolderPath(new("374DE290-123F-4565-9164-39C4925E467B"), 0, 0, out string p) == 0 ? p : null;
    /// <summary>The ones in the dock. Downloads until you choose otherwise.</summary>
    public static List<string> In(Settings s) => s.DockFolders ??= Downloads is { } d ? [d] : [];
    /// <summary>Puts it in the dock, or takes it out.</summary>
    public static void Switch(Settings s, string path) { if (In(s).RemoveAll(p => Same(p, path)) == 0) In(s).Add(path); }
    public static bool Has(Settings s, string path) => In(s).Exists(p => Same(p, path));
    static bool Same(string a, string b) => a.TrimEnd('\\').Equals(b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    public static string NameOf(string path) => Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path;

    /// <summary>The newest first, and how many there are altogether. Null when the folder can't be read.</summary>
    public static (List<FanFile> Newest, int All)? Read(string path, int most)
    {
        try
        {
            DateTime limit = DateTime.Now.AddMinutes(5);
            var all = new DirectoryInfo(path).EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = FileAttributes.Hidden | FileAttributes.System })
                .Where(f => f is DirectoryInfo || !Unfinished.Contains(f.Extension))
                .Select(f => new FanFile(f.FullName, f is DirectoryInfo, Later(f.CreationTime, f.LastWriteTime), ((int)f.Attributes & (0x1000 | 0x40000 | 0x400000)) == 0)).ToList(); // OFFLINE, RECALL_ON_OPEN, RECALL_ON_DATA_ACCESS
            return ([.. all.OrderByDescending(f => f.When).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).Take(most)], all.Count);
            // A date in the future is a mistake and would keep a file on top for ever.
            DateTime Later(DateTime made, DateTime changed) => changed > made && changed < limit || made > limit ? changed : made;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Log.Write($"{NameOf(path)}: {ex.Message}"); return null; }
    }
}

/// <summary>Small pictures of what is in a file, where Windows can make one. On a thread of its own, because a film can take a while.</summary>
public static class FilePictures
{
    static readonly BlockingCollection<Action> _work = [];
    static readonly ConcurrentDictionary<(string, DateTime), Task<BitmapSource?>> _all = [];
    static FilePictures()
    {
        var t = new Thread(() => { foreach (var a in _work.GetConsumingEnumerable()) a(); }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "File pictures" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    public static Task<BitmapSource?> Of(FanFile f)
    {
        if (f.IsFolder) return Task.FromResult<BitmapSource?>(null);
        if (_all.Count > 60) _all.Clear();
        return _all.GetOrAdd((f.Path, f.When), _ =>
        {
            var done = new TaskCompletionSource<BitmapSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _work.Add(() => { try { done.SetResult(Icons.Picture(f.Path, 128, !f.Here)); } catch (Exception ex) { Log.Write($"Picture of a {Path.GetExtension(f.Path)} file: {ex.Message}"); done.SetResult(null); } });
            return done.Task;
        });
    }
}

/// <summary>One file in the fan: its name, and its picture on the curve.</summary>
sealed class FanRow : Border
{
    public const double Box = 52, Tall = 56;
    static readonly Brush Hit = B(1, 0, 0, 0), Bubble = Skin.Dock["Menu"], Lit = Skin.Dock["MenuOver"], Edge = Skin.Dock["Line"];
    readonly ScaleTransform _scale = new();
    readonly RotateTransform _turn = new();
    readonly TranslateTransform _move = new();
    readonly Grid _picture = new() { Width = Box, Height = Box };
    readonly Border _bubble;
    readonly double _x, _y;
    readonly int _k, _n;

    /// <param name="k">Its place, from the bottom.</param>
    /// <param name="n">The place of the last one.</param>
    public FanRow(string name, int k, int n)
    {
        (_x, _y, double angle) = FanView.At(k);
        (_k, _n) = (k, n);
        Panel.SetZIndex(this, -k);
        Height = Tall;
        Background = Hit; // the gap between name and picture belongs to it
        var bubble = _bubble = new Border
        {
            Background = Bubble, BorderBrush = Edge, BorderThickness = new(1), CornerRadius = new(Math.Min(16, Skin.Of(10))), Padding = new(12, 6, 12, 7), Margin = new(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = name, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Skin.Dock["Text"], MaxWidth = 230, TextTrimming = TextTrimming.CharacterEllipsis },
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { bubble, _picture } };
        Child = row;
        Motion.SetPress(row, true);
        MouseEnter += (_, _) => bubble.Background = Lit;
        MouseLeave += (_, _) => bubble.Background = Bubble;
        // Everything turns and grows around the middle of the picture.
        RenderTransformOrigin = new(1, 0.5);
        RenderTransform = new TransformGroup { Children = { new TranslateTransform(Box / 2, 0), _scale, _turn, new TranslateTransform(-Box / 2, 0), _move } };
        _turn.Angle = angle;
    }

    public void Picture(FrameworkElement e, bool soft = false)
    {
        var old = _picture.Children.Cast<UIElement>().ToList();
        _picture.Children.Add(e);
        if (!soft || old.Count == 0) { foreach (var o in old) _picture.Children.Remove(o); return; }
        e.Opacity = 0;
        Motion.Fade(e, 1, 180);
        foreach (var o in old) Motion.Fade(o, 0, 180, then: () => _picture.Children.Remove(o));
    }

    /// <summary>A picture of the file with rounded corners, in its own proportions.</summary>
    public static FrameworkElement Photo(BitmapSource b)
    {
        double k = Math.Min((Box - 2) / b.PixelWidth, (Box - 4) / b.PixelHeight);
        var fill = new ImageBrush(b) { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(fill, BitmapScalingMode.HighQuality);
        return new Border { Width = Math.Max(14, b.PixelWidth * k), Height = Math.Max(14, b.PixelHeight * k), CornerRadius = new(6), Background = fill, BorderBrush = Edge, BorderThickness = new(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    }

    /// <summary>Where it is on the curve, counted in files: 0 is the lowest one's place, below that it is inside the icon.</summary>
    static readonly DependencyProperty AtProperty = DependencyProperty.Register("At", typeof(double), typeof(FanRow), new(0.0, (d, e) => ((FanRow)d).Go((double)e.NewValue)));
    static double Inside => -(FanView.First + DockView.PillH / 2) / FanView.Step;

    void Go(double at)
    {
        var (x, y, angle) = FanView.At(Math.Max(0, at));
        if (at < 0) y = FanView.First + FanView.Step * at; // straight up out of the icon
        (_move.X, _move.Y, _turn.Angle) = (x - _x, _y - y, angle);
    }

    /// <summary>One after the other from the bottom, each along the curve from behind the one below it, the lowest out of the icon.</summary>
    public void Out()
    {
        int wait = _k * 34;
        Motion.To(this, AtProperty, _k, 380, 0.74, wait, _k == 0 ? Inside : _k - 0.8);
        Motion.To(_scale, ScaleTransform.ScaleXProperty, 1, 380, 0.74, wait, 0.6);
        Motion.To(_scale, ScaleTransform.ScaleYProperty, 1, 380, 0.74, wait, 0.6);
        Motion.To(this, OpacityProperty, 1, 130, 1, wait, 0);
        Motion.To(_bubble, OpacityProperty, 1, 180, 1, wait + 70, 0);
    }

    /// <summary>How long it takes until the last one is gone.</summary>
    public const int Gone = 240;
    /// <summary>The top one goes first.</summary>
    public void Back()
    {
        IsHitTestVisible = false;
        int wait = (_n - _k) * 12;
        Motion.To(this, AtProperty, _k - 0.6, 150, 1, wait);
        Motion.Fade(this, 0, 110, wait);
    }

    internal static SolidColorBrush B(byte a, byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }
}

/// <summary>The newest files of a folder on a curve above its icon, the newest one at the bottom, and a way to the whole folder at the top.</summary>
public sealed class FanView : Canvas
{
    internal const double Step = 60, First = 40;
    const double Bend = 0.9, NameRoom = 340, Spare = 44;
    public const int Most = 8;
    readonly List<FanRow> _rows = [];

    /// <summary>Where the dock's icon is, from the left edge.</summary>
    public double Anchor => NameRoom;
    public Action<string> Open = _ => { }, MenuFor = _ => { };
    public Action<string, UIElement> Drag = (_, _) => { };
    public Action OpenFolder = () => { };

    /// <summary>How many files fit under a screen edge that is this far above the dock.</summary>
    public static int Fits(double tall) => Math.Clamp((int)((tall - First - 120) / Step), 1, Most);
    internal static (double X, double Y, double Angle) At(double k) => (Bend * k * k, First + Step * k, Math.Atan(2 * Bend * k / Step) * 180 / Math.PI);

    public FanView(IReadOnlyList<FanFile> files, int all, bool readable)
    {
        int n = files.Count;
        Width = NameRoom + At(n).X + Spare;
        Height = At(n).Y + Spare + NameRoom * Math.Sin(At(n).Angle * Math.PI / 180); // names near the top point upwards
        for (int k = 0; k < n; k++)
        {
            var f = files[k];
            var row = Put(f.Name, k, n);
            Fill(row, f);
            Point? down = null;
            row.MouseLeftButtonDown += (_, e) => down = e.GetPosition(this);
            row.MouseLeave += (_, e) => { if (e.LeftButton != MouseButtonState.Pressed) down = null; };
            row.MouseLeftButtonUp += (_, _) => { if (down != null) Open(f.Path); down = null; };
            row.MouseMove += (_, e) =>
            {
                if (down is not { } d || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(this) - d).Length < 6) return;
                down = null;
                Drag(f.Path, row);
            };
            row.MouseRightButtonUp += (_, _) => MenuFor(f.Path);
        }
        var last = Put(!readable ? "Can't be opened" : n == 0 ? "Nothing here yet" : all > n ? $"{all - n} more" : "Open folder", n, n);
        last.Picture(new Border
        {
            Width = 40, Height = 40, CornerRadius = new(20), Background = Skin.Dock["Menu"], BorderBrush = Skin.Dock["Line"], BorderThickness = new(1),
            Child = new TextBlock { Text = readable ? "\uE8A7" : "\uE783", FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 15, Foreground = Skin.Dock["Text"], HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        });
        last.MouseLeftButtonUp += (_, _) => OpenFolder();
    }

    FanRow Put(string name, int k, int n)
    {
        var (x, y, _) = At(k);
        var row = new FanRow(name, k, n);
        SetRight(row, Width - NameRoom - x - FanRow.Box / 2);
        SetBottom(row, y - FanRow.Tall / 2);
        Children.Add(row);
        _rows.Add(row);
        return row;
    }

    static async void Fill(FanRow row, FanFile f)
    {
        var photo = FilePictures.Of(f);
        if (photo.IsCompletedSuccessfully && photo.Result is { } ready) { row.Picture(FanRow.Photo(ready)); return; }
        var icon = await AppIcons.ForFile(f.Path, f.IsFolder);
        if (icon == null) row.Picture(StartRow.Sign(f.IsFolder ? "\uE8B7" : "\uE8A5"));
        else
        {
            var i = new Image { Source = icon, Width = 46, Height = 46 };
            RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
            row.Picture(i);
        }
        if (await photo is { } b) row.Picture(FanRow.Photo(b), true);
    }

    public void Out() { foreach (var r in _rows) r.Out(); }
    public void Back() { foreach (var r in _rows) r.Back(); }
}

/// <summary>Holds the fan above the dock.</summary>
public sealed class FanWindow : DockPopup
{
    readonly FanView _view;
    bool _dragging;

    /// <param name="x">The middle of the dock's icon on the screen.</param>
    public FanWindow(string id, FanView view, double x, IntPtr owner) : base(id, owner)
    {
        string folder = id[DockFolder.Prefix.Length..];
        Content = _view = view;
        (Width, Height) = (view.Width, view.Height);
        Display.Keep(this, () =>
        {
            Left = Math.Clamp(x - view.Anchor, Display.Left, Math.Max(Display.Left, Display.Right - Width));
            Top = Display.Bottom - DockView.PillH - DockView.Gap - Height;
        });
        view.Open = p => Go("a file", () => Run(p));
        view.OpenFolder = () => Go("a folder", () => Run(folder));
        view.Drag = Drag;
        view.MenuFor = p =>
        {
            var menu = new ContextMenu { PlacementTarget = view, Placement = PlacementMode.MousePoint };
            void Add(string text, Action does) { var m = new MenuItem { Header = text }; m.Click += (_, _) => does(); menu.Items.Add(m); }
            Add("Open", () => view.Open(p));
            Add("Show in its folder", () => Go("a folder", () => Process.Start("explorer.exe", $"/select,\"{p}\"")?.Dispose()));
            menu.IsOpen = true;
        };
    }

    static void Run(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();

    void Go(string what, Action open)
    {
        StartView.AllowFront();
        try { open(); }
        catch (Exception ex) { Log.Write($"The dock couldn't open {what}: {ex.Message}"); }
        Leave();
    }

    /// <summary>The real file, as if it was dragged from its folder. The fan is out of the way until it is dropped.</summary>
    void Drag(string path, UIElement from)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) { Leave(); return; }
        _dragging = true;
        Motion.Fade(_view, 0, 160);
        try { DragDrop.DoDragDrop(from, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); }
        catch (COMException ex) { Log.Write("Dragging out of the dock: " + ex.Message); }
        finally { _dragging = false; }
        Leave();
    }

    protected override bool Busy => _dragging || Menus.IsOpen;
    protected override bool Covers(Point screen) => _view.InputHitTest(_view.PointFromScreen(screen)) != null;
    protected override void Enter() => _view.Out();
    protected override void Exit(Action then)
    {
        _view.Back();
        Motion.Fade(this, 0, 60, FanRow.Gone - 60, then);
    }
}
