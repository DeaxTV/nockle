using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>Anything in Start that can be chosen with the arrow keys and Enter.</summary>
public interface IStartItem
{
    string Key { get; }
    string Label { get; }
    bool Selected { set; }
    Action Go { get; }
}

/// <summary>An app, or the folder: a big picture with the name below.</summary>
public sealed class StartTile : Border, IStartItem
{
    public AppInfo? App { get; }
    public string Key => App?.Id ?? Folder?.Key ?? "other:";
    /// <summary>Which place it has on the pages or in its folder.</summary>
    internal int Slot { get; set; }
    public string Label { get; private set; }
    public Action Go { get; }
    /// <summary>Set when this is a folder of your own.</summary>
    public StartFolder? Folder { get; init; }
    public FrameworkElement Picture { get; }
    readonly Border _behind = new() { Margin = new(-9), Opacity = 0, Background = Tint(0x40), BorderBrush = Tint(0x60), BorderThickness = new(1.5) };
    readonly TextBlock _text;
    static readonly Brush On = Tint(0x2E);
    internal static Brush Tint(byte a) { var b = new SolidColorBrush(Color.FromArgb(a, 255, 255, 255)); b.Freeze(); return b; }

    public StartTile(AppInfo? app, string name, FrameworkElement picture, double wide, Action go, double text = 13)
    {
        (App, Label, Go, Picture) = (app, name, go, picture);
        MouseLeftButtonUp += (_, e) => { e.Handled = true; go(); };
        Width = wide;
        Padding = new(6, 12, 6, 11);
        CornerRadius = new(20);
        Background = Brushes.Transparent;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        _text = new() { Text = name, FontSize = text, Foreground = Brushes.White, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0, 9, 0, 0) };
        Child = new StackPanel { Children = { new Grid { HorizontalAlignment = HorizontalAlignment.Center, Children = { _behind, picture } }, _text } };
        Motion.SetPress(picture, true);
    }

    public void Rename(string name) => _text.Text = Label = name;

    /// <summary>Something is held over it: an app becomes a folder with room for two, a folder grows a little.</summary>
    public void Ready(bool on)
    {
        _behind.CornerRadius = new(Picture.ActualWidth * 0.28);
        if (App != null) Motion.Fade(_behind, on ? 1 : 0, 140);
        Motion.Grow(Picture, !on ? 1 : App != null ? 0.62 : 1.14, 360, 0.6);
        if (on) Picture.RenderTransformOrigin = App != null ? new(0.16, 0.16) : new(0.5, 0.5); // it moves over, so that both can be seen
    }

    public bool Selected { set => Background = value ? On : Brushes.Transparent; }
}

/// <summary>Something else that was found: a file, a page of the settings, or the web.</summary>
public sealed class StartRow : Border, IStartItem
{
    public const double Tall = 54;
    public string Key { get; }
    public string Label { get; }
    public Action Go { get; }
    bool _selected;

    public StartRow(string key, string name, string place, FrameworkElement picture, Action go)
    {
        (Key, Label, Go) = (key, name, go);
        (Height, CornerRadius, Padding, Background) = (Tall, new(14), new(14, 0, 16, 0), Brushes.Transparent);
        picture.Margin = new(0, 0, 14, 0);
        picture.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(picture, Dock.Left);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = name, FontSize = 14, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis } } };
        if (place != "") text.Children.Add(new TextBlock { Text = place, FontSize = 11.5, Foreground = StartTile.Tint(0xA0), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0, 1, 0, 0) });
        Child = new DockPanel { Children = { picture, text } };
        Motion.SetPress(picture, true);
        MouseEnter += (_, _) => Paint();
        MouseLeave += (_, _) => Paint();
        MouseLeftButtonUp += (_, e) => { e.Handled = true; go(); };
    }

    public bool Selected { set { _selected = value; Paint(); } }
    void Paint() => Background = _selected ? StartTile.Tint(0x2E) : IsMouseOver ? StartTile.Tint(0x14) : Brushes.Transparent;

    public static Border Sign(string glyph) => new()
    {
        Width = 32, Height = 32, CornerRadius = new(9), Background = StartTile.Tint(0x26),
        Child = new TextBlock { Text = glyph, FontFamily = (FontFamily)Application.Current.Resources["Icons"], FontSize = 16, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
    };
}

/// <summary>The answer to a sum. Choosing it copies it.</summary>
public sealed class StartSum : Border, IStartItem
{
    public const double Tall = 112;
    public string Key => "sum";
    public string Label { get; }
    public Action Go { get; }

    public StartSum(string asked, string answer, string copy)
    {
        Label = answer;
        var hint = new TextBlock { Text = "Enter copies", FontSize = 12, Foreground = StartTile.Tint(0xA0), VerticalAlignment = VerticalAlignment.Center, Margin = new(20, 0, 0, 0) };
        Go = () =>
        {
            try { Clipboard.SetDataObject(copy, true); hint.Text = "Copied"; hint.Foreground = Brushes.White; Motion.Pop(hint, 0.8); }
            catch (COMException ex) { Log.Write("Copy: " + ex.Message); hint.Text = "Couldn't copy"; }
        };
        (Height, CornerRadius, Padding, BorderBrush, BorderThickness) = (Tall, new(26), new(28, 0, 26, 2), StartTile.Tint(0x30), new(1));
        DockPanel.SetDock(hint, Dock.Right);
        var number = new Viewbox { MaxHeight = 52, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Child = new TextBlock { Text = answer, FontSize = 38, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White } };
        Child = new DockPanel { Children = { hint, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = asked, FontSize = 14, Foreground = StartTile.Tint(0xB0), TextTrimming = TextTrimming.CharacterEllipsis }, number } } } };
        Selected = false;
        MouseLeftButtonUp += (_, e) => { e.Handled = true; Go(); };
    }
    public bool Selected { set => Background = StartTile.Tint((byte)(value ? 0x36 : 0x20)); }
}

/// <summary>
/// Our own Start, like Launchpad: every app on pages over the blurred wallpaper. Type to find one. It knows nothing about
/// windows and focus, so it can be drawn without a screen.
/// </summary>
public sealed partial class StartView : Grid
{
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    public const int Rows = 5;
    /// <summary>Fewer on a narrow or upright screen.</summary>
    public int Columns { get; }
    int PerPage => Columns * Rows;
    const double Top = 112;

    readonly Settings _settings;
    readonly AppList _apps;
    readonly Dictionary<string, double> _windows;
    readonly double _w, _h, _side, _cellW, _cellH, _icon, _name;
    readonly Grid _stage = new() { RenderTransformOrigin = new(0.5, 0.5) };
    readonly Canvas _strip = new(), _hits = new() { Visibility = Visibility.Collapsed };
    readonly TranslateTransform _slide = new();
    readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom };
    readonly Grid _folder = new() { Visibility = Visibility.Collapsed, RenderTransformOrigin = new(0.5, 0.5) }, _power = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, 26, 22) };
    readonly TextBox _box = new() { Background = Brushes.Transparent, BorderThickness = new(0), Foreground = Brushes.White, CaretBrush = Brushes.White, SelectionBrush = Brushes.White, FontSize = 14, Padding = new(0), AllowDrop = false, MaxLines = 1, FocusVisualStyle = null, VerticalContentAlignment = VerticalAlignment.Center };
    readonly TextBlock _hint = new() { Text = "Search", FontSize = 14, Foreground = StartTile.Tint(0x99), VerticalAlignment = VerticalAlignment.Center, Margin = new(3, 0, 0, 1), IsHitTestVisible = false };
    readonly Border _search;
    List<StartTile> _all = [], _inside = [];
    List<IStartItem> _found = [];
    int _pages = 1, _at = -1;
    /// <summary>What the dock takes up at the bottom, or some air without it.</summary>
    readonly double _below;
    bool _menuUp;
    long _menuShut;

    public int Page { get; private set; }
    public int Pages => _pages;
    public bool FolderOpen { get; private set; }
    public bool Searching => _box.Text.Trim().Length > 0;
    public string Selected => _at >= 0 && _at < Current.Count ? Current[_at].Label : "";
    internal int Shown => Current.Count;
    /// <summary>Close. True when an app was opened, which should be in front then.</summary>
    public Action<bool> Done = _ => { };
    public Action PinsChanged = () => { };
    public Action<AppInfo> Uninstall = _ => { };
    public Func<bool> MenuElsewhere = () => false;
    IReadOnlyList<IStartItem> Current => FolderOpen ? _inside : Searching ? _found : _all;
    /// <summary>Looks for files. Null when something newer was asked.</summary>
    public Func<string, Task<List<FoundFile>?>>? FindFiles;

    public StartView(Settings settings, AppList apps, Dictionary<string, double> windows, ImageSource? backdrop, double w, double h)
    {
        (_settings, _apps, _windows, _w, _h) = (settings, apps, windows, w, h);
        _side = Math.Round(w * 0.09);
        Columns = Math.Clamp((int)((w - 2 * _side) / 118), 3, 7);
        _cellW = (w - 2 * _side) / Columns;
        _below = settings.Dock ? DockView.PillH + 2 * DockView.Gap : 26;
        _cellH = (h - Top - (_below + 44)) / Rows;
        _icon = Math.Clamp(Math.Min(_cellH - 58, _cellW - 44), 32, Math.Clamp(h * 0.075, 88, 128)); // smaller on a small screen, larger on a very large one
        _name = Math.Min(148, _cellW - 6);
        (Width, Height, ClipToBounds, Focusable) = (w, h, true, false);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        Background = backdrop != null ? new ImageBrush(backdrop) { Stretch = Stretch.UniformToFill } : new LinearGradientBrush(Color.FromRgb(0x2A, 0x33, 0x4A), Color.FromRgb(0x12, 0x14, 0x1C), 90);
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

        _strip.RenderTransform = _slide;
        var glass = new TextBlock { Text = "\uE721", FontFamily = (FontFamily)Application.Current.Resources["Icons"], FontSize = 13, Foreground = StartTile.Tint(0xB0), VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 1, 9, 0) };
        DockPanel.SetDock(glass, Dock.Left);
        _search = new()
        {
            Width = 270, Height = 36, CornerRadius = new(11), Background = StartTile.Tint(0x22), BorderBrush = StartTile.Tint(0x38), BorderThickness = new(1), Padding = new(12, 0, 12, 0), Cursor = Cursors.IBeam,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 54, 0, 0),
            Child = new DockPanel { Children = { glass, new Grid { Children = { _hint, _box } } } },
        };
        _dots.Margin = new(0, 0, 0, _below + 14);
        _stage.Children.Add(_strip);
        _stage.Children.Add(_hits);
        Children.Add(_stage);
        Children.Add(_dots);
        Children.Add(_folder);
        Children.Add(_search);
        Children.Add(_power);
        Children.Add(_hand);
        _turn.Tick += (_, _) => Further();
        _room.Tick += (_, _) => { if (!Holding) { _room.Stop(); return; } MakeRoom(); Look(); };
        Unloaded += (_, _) => { _turn.Stop(); _room.Stop(); };
        MouseRightButtonUp += (_, e) => { if (FolderOpen || Searching || Holding || Asking || _search.IsMouseOver || _power.IsMouseOver) return; e.Handled = true; OrderMenu(); };
        _box.TextChanged += (_, _) => Typed();
        ShowAll();
        ShowPower();

        PreviewMouseLeftButtonDown += (_, e) => Press(e.GetPosition(this), e.StylusDevice?.TabletDevice?.Type == TabletDeviceType.Touch);
        PreviewMouseMove += (_, e) => { Drag(e.GetPosition(this), e.LeftButton == MouseButtonState.Pressed); if (Holding) e.Handled = true; };
        PreviewMouseLeftButtonUp += (_, e) => e.Handled = Release() || _menuUp || MenuElsewhere() || Environment.TickCount64 - _menuShut < 300; // the click that shuts a menu does nothing else
        LostMouseCapture += (_, e) => { if (_swiping) Release(); if (e.OriginalSource == this) PutBack(); };
        MouseLeftButtonUp += (_, e) =>
        {
            if (_search.IsMouseOver || _power.IsMouseOver || _dots.IsMouseOver) return;
            if (Asking) StopAsking(); else if (FolderOpen) ShowFolder(false); else Done(false); // clicked on nothing
        };
        PreviewMouseWheel += (_, e) => { if (!FolderOpen) { Wheel(-e.Delta); e.Handled = true; } };
    }

    public void Focus_() { _box.Focus(); Keyboard.Focus(_box); }

    /// <summary>Something was installed or removed.</summary>
    public void AppsChanged() { if (Holding || Naming) { _late = true; return; } ShowAll(); Typed(); }

    double Used(string id) => _settings.Opened.GetValueOrDefault(id) + _windows.GetValueOrDefault(id);

    // ---------- the pages ----------

    void ShowAll()
    {
        var kept = _settings.Folders.SelectMany(f => f.Apps).ToHashSet();
        var dock = _settings.Dock ? _settings.DockApps ?? [] : [];
        var (shown, other) = AppSearch.Sort(_apps.All.Where(a => !kept.Contains(a.Id)), dock, _settings.Other, Used, Columns);
        _other = other;
        _all = [.. shown.Select(Tile)];
        // Your own folders come right after the apps you use most.
        _all.InsertRange(Math.Min(Columns, shown.Count(a => Used(a.Id) > 0 && !dock.Contains(a.Id))), _settings.Folders.Where(f => In(f).Count > 0).Select(FolderTile));
        if (other.Count > 0) _all.Add(FolderTile(null));
        _all = InOrder(_all);
        _strip.Children.Clear();
        for (int i = 0; i < _all.Count; i++) Place(_strip, _all[i], i, i / PerPage * _w);
        _pages = Math.Max(1, (_all.Count + PerPage - 1) / PerPage);
        _dots.Children.Clear();
        for (int i = 0; i < _pages; i++)
        {
            int to = i;
            var dot = new Border { Width = 20, Height = 20, Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = new Ellipse { Width = 7, Height = 7, Fill = Brushes.White } };
            dot.MouseLeftButtonUp += (_, e) => { e.Handled = true; Go(to); };
            _dots.Children.Add(dot);
        }
        if (FolderOpen)
        {
            FillFolder();
            if (_inside.Count == 0 || _open != null && !_settings.Folders.Contains(_open)) ShowFolder(false);
        }
        Go(Math.Min(Page, _pages - 1));
    }

    void Place(Canvas on, StartTile t, int i, double x)
    {
        t.Slot = i;
        var cell = new Grid { Width = _cellW, Height = _cellH, Children = { t } };
        Canvas.SetLeft(cell, x + _side + i % Columns * _cellW);
        Canvas.SetTop(cell, Top + i / Columns % Rows * _cellH);
        on.Children.Add(cell);
    }

    StartTile Tile(AppInfo a)
    {
        var t = new StartTile(a, a.Name, Picture(a.Id, _icon), _name, () => Open(a));
        t.MouseRightButtonUp += (_, e) => { e.Handled = true; if (!Holding) Menu(a); };
        return t;
    }

    static Image Picture(string id, double size) => Picture(AppIcons.For(id), size);
    static Image Picture(Task<ImageSource?> icon, double size)
    {
        var i = new Image { Width = size, Height = size, Stretch = Stretch.Uniform };
        if (icon.IsCompletedSuccessfully) i.Source = icon.Result; else _ = Later();
        return i;
        async Task Later() => i.Source = await icon;
    }

    /// <summary>Its icon, or a plain sign when it has none.</summary>
    static FrameworkElement FilePicture(FoundFile f)
    {
        var icon = AppIcons.ForFile(f.Path, f.IsFolder);
        var place = new Grid { Width = 32, Height = 32 };
        if (icon.IsCompletedSuccessfully) Show(); else _ = Later();
        return place;
        void Show() => place.Children.Add(icon.Result != null ? Picture(icon, 32) : StartRow.Sign(f.IsFolder ? "\uE8B7" : "\uE8A5"));
        async Task Later() { await icon; Show(); }
    }

    FrameworkElement Preview(List<AppInfo> apps)
    {
        var few = new UniformGrid { Columns = 3, Rows = 3, Margin = new(_icon * 0.1) };
        foreach (var a in apps.Take(9)) few.Children.Add(Picture(a.Id, _icon * 0.2));
        return new Border { Width = _icon - 6, Height = _icon - 6, Margin = new(3), CornerRadius = new(_icon * 0.23), Background = StartTile.Tint(0x38), Child = few };
    }

    public void Go(int page, bool fromHere = false)
    {
        Page = Math.Clamp(page, 0, _pages - 1);
        Motion.To(_slide, TranslateTransform.XProperty, -Page * _w, 460, 0.88, 0, fromHere ? _slide.X : null);
        for (int i = 0; i < _dots.Children.Count; i++) _dots.Children[i].Opacity = i == Page ? 1 : 0.4;
        _dots.Visibility = _pages > 1 && !Searching && !FolderOpen ? Visibility.Visible : Visibility.Hidden;
    }

    // ---------- turning pages with the mouse ----------

    Point? _down;
    bool _swiping;
    double _from, _wheel;
    readonly Stopwatch _turned = Stopwatch.StartNew(), _held = new();

    /// <summary>On an app or a folder the mouse takes it along, next to it the page goes along. A finger always turns the page.</summary>
    internal void Press(Point p, bool finger = false)
    {
        if (Naming && !_title!.IsMouseOver) StopNaming();
        _ate = false;
        bool elsewhere = Searching || _search.IsMouseOver || _power.IsMouseOver;
        _grab = elsewhere || finger ? null : TileAt(p);
        _down = elsewhere || FolderOpen && _grab == null ? null : p;
    }

    internal void Drag(Point p, bool pressed)
    {
        if (!pressed || _down is not { } from) return;
        if (!Holding && _grab != null)
        {
            if ((p - from).Length < 8) return;
            Lift(_grab, from);
        }
        if (Holding) { Carry(p); return; }
        double dx = p.X - from.X;
        if (!_swiping)
        {
            if (Math.Abs(dx) < 14) return;
            _swiping = true;
            _from = _slide.X;
            _held.Restart();
            if (IsVisible) CaptureMouse();
        }
        double x = _from + dx, least = -(_pages - 1) * _w;
        if (x > 0) x /= 3; else if (x < least) x = least + (x - least) / 3; // pulls back at the ends
        _slide.BeginAnimation(TranslateTransform.XProperty, null);
        _slide.X = x;
    }

    /// <summary>True when something was moved and it wasn't a click.</summary>
    internal bool Release()
    {
        (_down, _grab) = (null, null);
        if (Holding) { LetGo(); return true; }
        if (_ate) { _ate = false; return true; }
        if (!_swiping) return false;
        _swiping = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        double moved = _slide.X + Page * _w;
        bool turn = Math.Abs(moved) > _w * 0.18 || Math.Abs(moved) > 50 && _held.ElapsedMilliseconds < 260;
        Go(Page - (turn ? Math.Sign(moved) : 0), true);
        return true;
    }

    /// <summary>One page per turn of the wheel. A touchpad sends many small steps, which add up to one.</summary>
    internal void Wheel(int by)
    {
        if (Searching || _turned.ElapsedMilliseconds < 380) { _wheel = 0; return; }
        _wheel += by;
        if (Math.Abs(_wheel) < 100) return;
        Go(Page + Math.Sign(_wheel));
        _wheel = 0;
        _turned.Restart();
        Select(-1);
    }

    // ---------- searching ----------

    public void Type(string s) => _box.Text = s;

    const double CardWide = 600;
    const int MostSettings = 3;
    List<FoundFile> _files = [];
    int _typed, _apps_, _above; // how many times something was typed; how many apps were found, and what stands above them
    bool _looking, _moved, _enter, _card;

    async void Typed()
    {
        int mine = ++_typed;
        string text = _box.Text;
        _hint.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        (_moved, _enter) = (false, false);
        if (Searching) ShowFolder(false);
        // Until the new ones are there, the old ones that still fit stay, so that nothing flickers.
        string[] words = [.. FileSearch.Words(text).Select(AppSearch.Fold)];
        _files = Searching ? [.. _files.Where(f => words.All(AppSearch.Fold(f.Name).Contains))] : [];
        _looking = FindFiles != null && text.Trim().Length > 1;
        ShowFound();
        foreach (var t in _all) t.Selected = false;
        SelectBest();
        Go(Page);
        if (!_looking) return;
        List<FoundFile>? found = [];
        try { found = await FindFiles!(text); }
        catch (Exception ex) { Log.Write("Files: " + ex.Message); }
        if (mine != _typed) return;
        _looking = false;
        string was = _at >= 0 && _at < _found.Count ? _found[_at].Key : "";
        _files = found ?? [];
        ShowFound();
        // What you see selected stays selected. Only the web gives way to something of yours.
        int same = was == "web" && !_moved ? -1 : _found.FindIndex(x => x.Key == was);
        if (same >= 0) Select(same); else SelectBest();
        if (_enter && _at >= 0) { _enter = false; _found[_at].Go(); }
    }

    List<(SettingsPage Page, double Fit)> _set = [];

    void ShowFound()
    {
        _hits.Children.Clear();
        _found = [];
        _at = -1;
        _hits.Visibility = Searching ? Visibility.Visible : Visibility.Collapsed;
        _strip.Visibility = Searching ? Visibility.Hidden : Visibility.Visible;
        if (!Searching) { _card = false; return; }
        string text = _box.Text.Trim();
        double y = Top;

        if (Sum.Of(text) is { } sum)
        {
            var card = new StartSum(sum.Asked, sum.Answer, sum.Copy) { Width = CardWide };
            Canvas.SetLeft(card, (_w - CardWide) / 2);
            Canvas.SetTop(card, y + 10);
            _hits.Children.Add(card);
            _found.Add(card);
            y += StartSum.Tall + 26;
        }
        _above = _found.Count;
        if (_above > 0) _files = [.. _files.Where(f => AppSearch.Fold(f.Name).Contains(AppSearch.Fold(text)))]; // "45*12" isn't about every file with a 45 and a 12 in it
        var apps = AppSearch.Find(_apps.All, text, Used).Take(Columns).ToList();
        _apps_ = apps.Count;
        for (int i = 0; i < apps.Count; i++)
        {
            var tile = Tile(apps[i]);
            var cell = new Grid { Width = _cellW, Height = _cellH, Children = { tile } };
            Canvas.SetLeft(cell, _w / 2 + (i - apps.Count / 2.0) * _cellW);
            Canvas.SetTop(cell, y);
            _hits.Children.Add(cell);
            _found.Add(tile);
        }
        if (apps.Count > 0) y += _cellH + 8; else y += 10;

        int room = Math.Clamp((int)((_h - y - _below - 34) / StartRow.Tall), 1, 9);
        _set = SettingsPage.Find(text);
        var web = text.Length > 1 && _above == 0 ? new StartRow("web", $"Search the web for “{text}”", "", StartRow.Sign("\uE774"), () => Leave("the browser", () => WebSearch.Open(text))) : null;
        if (web != null) room--;
        int settings = Math.Min(Math.Min(MostSettings, _set.Count), Math.Max(room - _files.Count, (room + 1) / 2)), files = Math.Min(_files.Count, room - settings);
        var ofSettings = _set.Take(settings).Select(s => new StartRow(s.Page.Open, s.Page.Name, "Settings", StartRow.Sign(s.Page.Glyph), s.Page.Open == SettingsPage.Ours ? OpenSettings : () => Leave("the settings", () => Run(s.Page.Open))));
        var ofFiles = _files.Take(files).Select(f =>
        {
            var r = new StartRow(f.Path, f.Name, f.Place, FilePicture(f), () => Leave("a file", () => Run(f.Path)));
            r.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu(f); };
            return r;
        });
        List<StartRow> rows = _set.Count > 0 && _files.Count > 0 && _files[0].Fit > _set[0].Fit ? [.. ofFiles, .. ofSettings] : [.. ofSettings, .. ofFiles];
        if (web != null) rows.Add(web);
        if (rows.Count > 0)
        {
            var list = new StackPanel();
            foreach (var r in rows) { list.Children.Add(r); _found.Add(r); }
            var card = new Border { Width = CardWide, CornerRadius = new(24), Background = StartTile.Tint(0x20), BorderBrush = StartTile.Tint(0x30), BorderThickness = new(1), Padding = new(9), Child = list };
            card.MouseLeftButtonUp += (_, e) => e.Handled = true;
            Canvas.SetLeft(card, (_w - CardWide) / 2);
            Canvas.SetTop(card, y);
            _hits.Children.Add(card);
            if (!_card) Motion.Enter(card, 0, 18);
        }
        _card = rows.Count > 0;
        if (_found.Count > 0) return;
        var none = new TextBlock { Text = "Nothing found", FontSize = 18, Foreground = StartTile.Tint(0xA0), Width = _w, TextAlignment = TextAlignment.Center };
        Canvas.SetTop(none, _h * 0.42);
        _hits.Children.Add(none);
    }

    /// <summary>The sum, then the first app, unless a page of the settings or a file fits clearly better.</summary>
    void SelectBest()
    {
        if (_found.Count == 0) { Select(-1); return; }
        int row = _above + _apps_;
        var app = _apps_ > 0 ? ((StartTile)_found[_above]).App : null;
        double fits = app == null ? 0 : AppSearch.Fit(app, _box.Text) - (AppSearch.IsExtra(app) ? 60 : 0), best = Math.Max(_set.FirstOrDefault().Fit, _files.FirstOrDefault()?.Fit ?? 0);
        Select(_above > 0 || app != null && best < fits + 15 ? 0 : row);
    }

    /// <summary>Where an arrow key leads: the apps stand side by side, everything else below each other.</summary>
    int Beside(Key k)
    {
        int apps = _above, rows = _above + _apps_, last = _found.Count - 1;
        if (_at < 0) return 0;
        bool among = _at >= apps && _at < rows;
        return k switch
        {
            Key.Right => among ? Math.Min(_at + 1, rows - 1) : _at,
            Key.Left => among ? Math.Max(_at - 1, apps) : _at,
            Key.Down => among ? (rows <= last ? rows : _at) : Math.Min(_at + 1, last),
            _ => among ? (_above > 0 ? 0 : _at) : _at == rows && _apps_ > 0 ? apps : Math.Max(_at - 1, 0),
        };
    }

    void Select(int at)
    {
        var tiles = Current;
        if (_at >= 0 && _at < tiles.Count) tiles[_at].Selected = false;
        _at = at < 0 || tiles.Count == 0 ? -1 : Math.Min(at, tiles.Count - 1);
        if (_at < 0) return;
        tiles[_at].Selected = true;
        if (FolderOpen) ((FrameworkElement)tiles[_at]).BringIntoView();
        else if (!Searching && _at / PerPage != Page) Go(_at / PerPage);
    }

    /// <summary>True when the key was for us and not for the search field.</summary>
    internal bool Press(Key k)
    {
        if (Holding) { if (k == Key.Escape) PutBack(); return true; }
        if (Naming)
        {
            if (k is Key.Enter or Key.Escape) StopNaming(k == Key.Enter);
            return k is Key.Enter or Key.Escape;
        }
        int columns = FolderOpen ? _folderColumns : Columns;
        if (Searching && k is Key.Right or Key.Left or Key.Down or Key.Up) { _moved = true; Select(Beside(k)); return true; }
        void Move(int by) => Select(_at < 0 ? (FolderOpen || Searching ? 0 : Page * PerPage) : Math.Max(0, _at + by));
        switch (k)
        {
            case Key.Right: Move(1); return true;
            case Key.Left: Move(-1); return true;
            case Key.Down: Move(columns); return true;
            case Key.Up: Move(-columns); return true;
            case Key.PageDown: if (!Searching && !FolderOpen) { Select(-1); Go(Page + 1); } return true;
            case Key.PageUp: if (!Searching && !FolderOpen) { Select(-1); Go(Page - 1); } return true;
            case Key.Enter:
                if (_at < 0 || _at >= Current.Count) return true;
                if (_looking && Current[_at].Key == "web") _enter = true; // the files are only a moment away
                else Current[_at].Go();
                return true;
            case Key.Escape:
                if (Asking) StopAsking(); else if (FolderOpen) ShowFolder(false); else if (_box.Text.Length > 0) _box.Text = ""; else Done(false);
                return true;
            default: return false;
        }
    }

    /// <summary>Or an app might open behind everything else.</summary>
    public static void AllowFront() => AllowSetForegroundWindow(-1);

    void Open(AppInfo a)
    {
        AllowFront();
        try { AppList.Launch(a.Id); }
        catch (Exception ex) { Log.Write($"Start couldn't open {a.Name}: {ex.Message}"); }
        Done(true);
    }

    /// <summary>Opens a file, a page of the settings or the web, and gives way to it.</summary>
    void Leave(string what, Action open)
    {
        AllowFront();
        try { open(); }
        catch (Exception ex) { Log.Write($"Start couldn't open {what}: {ex.Message}"); }
        Done(true);
    }
    static void Run(string what) => Process.Start(new ProcessStartInfo(what) { UseShellExecute = true })?.Dispose();

    void Menu(AppInfo a)
    {
        bool inside = _other.Any(o => o.Id == a.Id);
        var own = _settings.Folders.FirstOrDefault(f => f.Apps.Contains(a.Id));
        var menu = new ContextMenu { PlacementTarget = this, Placement = PlacementMode.MousePoint };
        void Add(string text, Action does, bool? ticked = null) => AddTo(menu, text, () => { does(); try { _settings.Save(); } catch (IOException ex) { Log.Write("Start: " + ex.Message); } }, ticked);
        Add("Open", () => Open(a));
        if (_settings.Dock && (_settings.DockApps ??= []) is var pins) Add("Keep in dock", () => { if (!pins.Remove(a.Id)) pins.Add(a.Id); PinsChanged(); }, pins.Contains(a.Id));
        if (own != null) Add($"Take out of {own.Name.Replace("_", "__")}", () => TakeOut(a));
        else Add(inside ? "Take out of Other" : "Move to Other", () => { _settings.Other[a.Id] = !inside; ShowAll(); });
        if (RemovalPlan.Allowed(a)) Add("Uninstall...", () => { Done(true); Uninstall(a); });
        ShowMenu(menu);
    }

    void Menu(FoundFile f)
    {
        var menu = new ContextMenu { PlacementTarget = this, Placement = PlacementMode.MousePoint };
        AddTo(menu, "Open", () => Leave("a file", () => Run(f.Path)));
        AddTo(menu, "Show in its folder", () => Leave("a folder", () => Process.Start("explorer.exe", $"/select,\"{f.Path}\"")?.Dispose()));
        if (f.IsFolder && _settings.Dock) AddTo(menu, "Keep in dock", () => { DockFolder.Switch(_settings, f.Path); try { _settings.Save(); } catch (IOException ex) { Log.Write("Start: " + ex.Message); } PinsChanged(); }, DockFolder.Has(_settings, f.Path));
        ShowMenu(menu);
    }

    static void AddTo(ContextMenu menu, string text, Action does, bool? ticked = null)
    {
        var m = new MenuItem { Header = text, IsCheckable = ticked != null, IsChecked = ticked == true };
        m.Click += (_, _) => does();
        menu.Items.Add(m);
    }

    void ShowMenu(ContextMenu menu)
    {
        menu.Closed += (_, _) => (_menuUp, _menuShut) = (false, Environment.TickCount64);
        menu.IsOpen = _menuUp = true;
    }

    // ---------- sleep, restart, shut down ----------

    readonly StackPanel _signs = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    StackPanel? _ask;
    Button? _asked;
    long _askedAt;
    public bool Asking => _ask != null;

    void ShowPower()
    {
        Button Add(string glyph, string tip)
        {
            var b = new Button { Style = (Style)Application.Current.Resources["Round"], Content = glyph, ToolTip = tip, Margin = new(6, 0, 0, 0) };
            _signs.Children.Add(b);
            return b;
        }
        Add("\uE713", "Settings of Nockle").Click += (_, _) => OpenSettings();
        Add("\uE708", "Sleep").Click += (_, _) => { Done(false); Pc.Do(Pc.Sleep); };
        Add("\uE72C", "Restart").Click += (_, _) => AskFirst("Restart", Pc.Restart);
        Add("\uE7E8", "Shut down").Click += (_, _) => AskFirst("Shut down", Pc.Off);
        _power.Children.Add(_signs);
    }

    void OpenSettings() { Done(true); SettingsScreen.Open(_settings); }

    /// <summary>One wrong click must not close everything. The sign that was clicked moves aside, and the question comes out from behind it.</summary>
    internal void AskFirst(string what, string how)
    {
        while (_power.Children.Count > 1) _power.Children.RemoveAt(1); // also one that is still on its way out
        _asked = _signs.Children.OfType<Button>().First(b => Equals(b.ToolTip, what));
        _askedAt = Environment.TickCount64;
        Button Choice(string text, Action does)
        {
            var b = new Button { Style = (Style)Application.Current.Resources["Flat"], Content = text, Background = StartTile.Tint(0x26), Margin = new(8, 0, 0, 0), Padding = new(16, 7, 16, 8), VerticalAlignment = VerticalAlignment.Center };
            b.Click += (_, _) => does();
            return b;
        }
        var sign = new TextBlock { Text = (string)_asked.Content, FontFamily = _asked.FontFamily, FontSize = _asked.FontSize, Foreground = Brushes.White, Width = 36, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var words = new TextBlock { Text = what + " now?", FontSize = 14, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new(2, 0, 6, 1) };
        // The second click of a double-click lands here as well, and must not count as the answer.
        var yes = Choice(what, () => { if (Environment.TickCount64 - _askedAt < 700) return; Done(false); Pc.Do(how); });
        _ask = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Height = 36, Children = { sign, words, Choice("Cancel", StopAsking), yes } };
        _power.Children.Add(_ask);
        _power.UpdateLayout();

        _signs.IsHitTestVisible = false;
        foreach (Button b in _signs.Children) Motion.Fade(b, 0, b == _asked ? 0 : 70);
        double way = Way(sign);
        var (move, turn) = Turning(sign);
        Motion.To(move, TranslateTransform.XProperty, 0, 400, 0.9, 50, way);
        if (what == "Restart") Motion.To(turn, RotateTransform.AngleProperty, 0, 520, 0.9, 50, 360); // it rolls there
        for (int i = 1; i < _ask.Children.Count; i++) Motion.Enter((FrameworkElement)_ask.Children[i], 14, 0, 190 + i * 40); // once the sign has passed
    }

    /// <summary>The same way back.</summary>
    internal void StopAsking()
    {
        if (_ask is not { } ask || _asked is not { } from) return;
        _ask = null;
        ask.IsHitTestVisible = false;
        _signs.IsHitTestVisible = true;
        var sign = (FrameworkElement)ask.Children[0];
        for (int i = 1; i < ask.Children.Count; i++) Motion.Fade(ask.Children[i], 0, 70);
        var (move, turn) = Turning(sign);
        if (Equals(from.ToolTip, "Restart")) Motion.To(turn, RotateTransform.AngleProperty, 360, 380, 1, 60);
        Motion.To(move, TranslateTransform.XProperty, Way(sign), 380, 1, 60, null, () =>
        {
            if (!_power.Children.Contains(ask)) return; // asked again meanwhile
            _power.Children.Remove(ask);
            Motion.Fade(from, 1, 0);
        });
        foreach (Button b in _signs.Children) if (b != from) Motion.Fade(b, 1, 200, 250);
    }

    /// <summary>How far the sign in the question is from its button.</summary>
    double Way(FrameworkElement sign)
    {
        double Middle(FrameworkElement e) { double x = e.ActualWidth / 2; for (Visual? v = e; v != null && v != _power; v = VisualTreeHelper.GetParent(v) as Visual) x += VisualTreeHelper.GetOffset(v).X; return x; }
        return Middle(_asked!) - Middle(sign);
    }

    static (TranslateTransform, RotateTransform) Turning(FrameworkElement e)
    {
        if (e.RenderTransform is TransformGroup { Children: [RotateTransform r, TranslateTransform t] }) return (t, r);
        (r, t) = (new(), new());
        e.RenderTransformOrigin = new(0.5, 0.5);
        e.RenderTransform = new TransformGroup { Children = { r, t } };
        return (t, r);
    }

    public void Zoom(bool into)
    {
        var s = _stage.RenderTransform as ScaleTransform ?? new ScaleTransform();
        _stage.RenderTransform = s;
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
            if (into) Motion.To(s, p, 1, 520, 0.82, 0, 1.14); else Motion.To(s, p, 1.07, 240);
    }
}

/// <summary>Puts the view over the whole screen, under the dock and the notch, and takes the keyboard while it is there.</summary>
public sealed class StartScreen : FullScreen
{
    readonly StartView _view;
    readonly IntPtr _before = Native.GetForegroundWindow(), _dock;
    readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(40) };
    readonly Stopwatch _open = Stopwatch.StartNew();
    bool _leaving, _focused;
    public Action Gone = () => { };
    /// <summary>The dock has a menu open. A click here only shuts it.</summary>
    public Func<bool> MenuOpen { set => _view.MenuElsewhere = value; }

    /// <summary>Sideways on a touchpad.</summary>
    protected override void Message(int m, IntPtr w) { if (m == 0x20E && !_view.FolderOpen) _view.Wheel((short)((long)w >> 16)); }

    public StartScreen(Settings settings, AppList apps, IntPtr dock, Action pinsChanged, Action<AppInfo> uninstall) : base("Start", true)
    {
        _dock = dock;
        Content = _view = new(settings, apps, AppUse.FromWindows(DateTime.Now), Backdrop.Now(), Width, Height) { Done = Leave, PinsChanged = pinsChanged, Uninstall = uninstall, FindFiles = FileSearch.Find };
        PreviewKeyDown += (_, e) => e.Handled = _view.Press(e.Key);
        ContentRendered += async (_, _) =>
        {
            FadeIn();
            _ = OwnFiles.Renew();
            _view.Zoom(true);
            Focus_();
            _watch.Start();
            if (await apps.Renew() && !_leaving) _view.AppsChanged();
        };
        _watch.Tick += (_, _) => Watch();
        Closed += (_, _) => { _watch.Stop(); if (!_leaving) { _leaving = true; Gone(); } };
    }

    void Focus_()
    {
        Native.TakeFocus(Handle);
        _focused = Native.GetForegroundWindow() == Handle;
        _view.Focus_();
    }

    void Watch()
    {
        IntPtr now = Native.GetForegroundWindow();
        if (now == Handle) _focused = true;
        else if (!_focused && _open.ElapsedMilliseconds < 1200) { Panels.Press(0xE8); Focus_(); } // refused to whoever didn't cause the last key press: this key means nothing
        else if (now != 0 && now == _dock) { if (!Menus.IsOpen && !_view.MenuElsewhere()) Focus_(); } // its menu had the keyboard
        else if (now != 0) Leave(true); // you went somewhere else
    }

    /// <param name="opened">Something else should be in front now, not the app from before.</param>
    public void Leave(bool opened = false)
    {
        if (_leaving) return;
        _leaving = true;
        _watch.Stop();
        if (!opened && _before != 0 && Native.GetForegroundWindow() is var now && (now == Handle || now == _dock)) Native.SetForegroundWindow(_before);
        Gone();
        _view.Zoom(false);
        FadeOut();
    }
}
