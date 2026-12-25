using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>A folder of your own in Start.</summary>
public sealed class StartFolder
{
    public const string Mark = "folder:";
    /// <summary>Stays the same when the name changes.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    [System.Text.Json.Serialization.JsonIgnore] public string Key => Mark + Id;
    public string Name { get; set; } = "Folder";
    /// <summary>The ids of the apps, in the order they came in.</summary>
    public List<string> Apps { get; set; } = [];

    /// <summary>Takes an app out of all folders. An empty one goes away.</summary>
    public static void Forget(List<StartFolder> folders, string id)
    {
        foreach (var f in folders) f.Apps.RemoveAll(a => a == id);
        folders.RemoveAll(f => f.Apps.Count == 0);
    }
}

/// <summary>Taking something into the hand: between others for an order of your own, an app onto another one for a new folder, into a folder and out of it, or to the bin.</summary>
public sealed partial class StartView
{
    const double Edge = 46; // this close to the side, the page turns
    readonly Canvas _hand = new() { IsHitTestVisible = false };
    readonly DispatcherTimer _turn = new() { Interval = TimeSpan.FromMilliseconds(600) }, _room = new() { Interval = TimeSpan.FromMilliseconds(130) };
    StartTile? _grab, _source, _over;
    /// <summary>The app in the hand. Null when it is a folder.</summary>
    AppInfo? _carried;
    FrameworkElement? _ghost;
    Border? _bin;
    Vector _off;
    Point _spot;
    int _edge;
    /// <summary>Everything but what is in the hand, and where the gap for it is: now, wanted, and at the beginning.</summary>
    List<StartTile> _rest = [];
    int _gap, _want, _home;
    bool _wasIn, _onBin, _late, _stale, _ate; // the last one: the button is still down, and letting it go means nothing any more

    internal bool Holding => _source != null;

    void Save() { try { _settings.Save(); } catch (IOException ex) { Log.Write("Start: " + ex.Message); } }

    Rect Bounds(FrameworkElement e) => e.TransformToAncestor(this).TransformBounds(new Rect(e.RenderSize));

    /// <summary>What is there, on this page or in the open folder.</summary>
    StartTile? TileAt(Point p)
    {
        if (FolderOpen && (_pane == null || !Bounds(_pane).Contains(p))) return null;
        var there = FolderOpen ? _inside : _all.Skip(Page * PerPage).Take(PerPage);
        return there.FirstOrDefault(t => t.IsDescendantOf(this) && Bounds(t).Contains(p));
    }

    void Lift(StartTile t, Point from)
    {
        (_carried, _source, _wasIn) = (t.App, t, FolderOpen);
        _rest = [.. (FolderOpen ? _inside : _all).Where(o => o != t)];
        _home = _gap = _want = (FolderOpen ? _inside : _all).IndexOf(t);
        Select(-1);
        var at = Bounds(t.Picture);
        _off = new Point(at.X + at.Width / 2, at.Y + at.Height / 2) - from;
        _hand.Children.Clear();
        _ghost = t.App != null ? Picture(t.App.Id, _icon) : Preview(t.Folder == null ? _other : In(t.Folder));
        _ghost.Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 10, Direction = 270, Opacity = 0.45 };
        _hand.Children.Add(_ghost);
        Motion.Grow(_ghost, 1.1, 320, 0.6);
        Motion.Fade(t, 0.22, 140);
        Motion.Fade(_dots, 0, 120);
        if (_carried != null && RemovalPlan.Allowed(_carried))
        {
            _bin ??= MakeBin();
            _bin.Visibility = Visibility.Visible;
            Motion.Enter(_bin, 0, 26);
        }
        if (IsVisible) CaptureMouse(); // last, because it reports a movement at once
    }

    Border MakeBin()
    {
        var picture = new Image { Width = 40, Height = 40 };
        async void Load() => picture.Source = await Task.Run(Icons.LargeBin);
        Load();
        var bin = new Border
        {
            CornerRadius = new(24), Height = 52, Padding = new(15, 0, 22, 0), Margin = new(0, 0, 0, _below), IsHitTestVisible = false,
            Background = new SolidColorBrush(Color.FromArgb(0xD0, 0x1C, 0x1C, 0x22)), BorderBrush = StartTile.Tint(0x40), BorderThickness = new(1),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { picture, new TextBlock { Text = "Drop here to uninstall", FontSize = 15, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new(11, 0, 0, 1) } } },
        };
        Children.Insert(Children.IndexOf(_hand), bin);
        UpdateLayout();
        return bin;
    }

    void Carry(Point p)
    {
        _spot = p;
        Canvas.SetLeft(_ghost!, p.X + _off.X - _icon / 2);
        Canvas.SetTop(_ghost!, p.Y + _off.Y - _icon / 2);
        if (FolderOpen && _pane != null) { var r = Bounds(_pane); r.Inflate(20, 20); if (!r.Contains(p)) Leave(); }
        Look();
        int edge = 0;
        if (!FolderOpen) edge = p.X < Edge ? -1 : p.X > _w - Edge ? 1 : 0;
        else if (_pane is { Child: FrameworkElement list }) { var r = Bounds(list); edge = p.Y < r.Top + 24 ? -1 : p.Y > r.Bottom - 24 ? 1 : 0; }
        if (edge == _edge) return;
        _edge = edge;
        _turn.Stop();
        if (edge != 0) _turn.Start();
    }

    /// <summary>Out of the open folder with it. On the page it gets a place at the end, until you choose one.</summary>
    void Leave()
    {
        ShowFolder(false);
        var t = Tile(_carried!);
        t.Opacity = 0.22;
        _rest = [.. _all];
        _source = t;
        _home = _gap = _want = _all is [.., { App: null, Folder: null }] ? _all.Count - 1 : _all.Count;
        Place(_strip, t, _gap, _gap / PerPage * _w);
        _pages = Math.Max(_pages, _all.Count / PerPage + 1);
        MakeRoom();
    }

    /// <summary>At the edge: the next page, or further down in the folder.</summary>
    void Further()
    {
        if (!Holding) return;
        if (!FolderOpen) Go(Page + _edge);
        else if (_pane?.Child is Glider list)
        {
            int row = (int)Math.Floor((_edge > 0 ? list.At + list.ActualHeight + 4 : list.At - 4) / FolderTall), first = Math.Max(0, row) * _folderColumns;
            if (row >= 0 && first < _inside.Count) _inside.First(t => t.Slot == first).BringIntoView();
        }
        Look();
    }

    /// <summary>What is under the hand now answers to it.</summary>
    void Look()
    {
        bool bin = false;
        if (_bin is { Visibility: Visibility.Visible } && _carried != null) { var r = Bounds(_bin); r.Inflate(14, 14); bin = r.Contains(_spot); }
        if (bin != _onBin)
        {
            _onBin = bin;
            Motion.Grow(_bin!, bin ? 1.09 : 1, 320, 0.6);
            Motion.Grow(_ghost!, bin ? 0.7 : 1.1, 320, 0.7);
        }
        var (over, gap) = bin ? (null, _gap) : Under(_spot);
        if (gap != _want)
        {
            _want = gap;
            _room.Stop();
            if (_want != _gap) _room.Start(); // only once you stay, so that nothing jumps when you just pass
        }
        if (over == _over) return;
        _over?.Ready(false);
        _over = over;
        over?.Ready(true);
    }

    /// <summary>The middle of a tile takes an app in. Left and right of it is the place between two.</summary>
    (StartTile? Over, int Gap) Under(Point p)
    {
        int first = 0, columns = Columns, rows = Rows;
        double wide = _cellW, tall = _cellH;
        Point q;
        if (!FolderOpen) (q, first) = (new(p.X - _side, p.Y - Top), Page * PerPage);
        else if (_open == null || _pane == null || _cells == null || !Bounds(_pane).Contains(p)) return (null, _gap); // "Other" keeps its order
        else (q, columns, rows, wide, tall) = (TransformToDescendant(_cells).Transform(p), _folderColumns, int.MaxValue, FolderWide, FolderTall);
        double row = Math.Floor(q.Y / tall);
        if (row < 0 || row >= rows) return (null, _gap);
        int column = Math.Clamp((int)Math.Floor(q.X / wide), 0, columns - 1), slot = first + (int)row * columns + column;
        if (slot == _gap) return (null, _gap);
        int at = slot < _gap ? slot : slot - 1;
        if (at >= _rest.Count) return (null, _rest.Count);
        double beside = q.X - (column + 0.5) * wide;
        if (!FolderOpen && _carried != null && Math.Abs(beside) < _icon * 0.42) return (_rest[at], _gap);
        return (null, beside < 0 ? at : at + 1);
    }

    /// <summary>All others go to their places around the gap.</summary>
    void MakeRoom()
    {
        _room.Stop();
        _gap = _want;
        for (int i = 0; i <= _rest.Count; i++)
        {
            var t = i == _gap ? _source! : _rest[i < _gap ? i : i - 1];
            if (t.Slot == i || t.Parent is not Grid cell) continue;
            t.Slot = i;
            var to = Spot(i);
            Motion.To(cell, Canvas.LeftProperty, to.X, 340, 0.86);
            Motion.To(cell, Canvas.TopProperty, to.Y, 340, 0.86);
        }
    }

    /// <summary>Where a place is, on the pages side by side or in the open folder.</summary>
    Point Spot(int slot) => FolderOpen ? new(slot % _folderColumns * FolderWide, slot / _folderColumns * FolderTall)
        : new(slot / PerPage * _w + _side + slot % Columns * _cellW, Top + slot / Columns % Rows * _cellH);

    void LetGo()
    {
        var (app, tile, over, bin) = (_carried, _source!, _over, _onBin);
        bool wasIn = _wasIn, open = FolderOpen;
        if (over == null && !bin && _want != _gap) MakeRoom();
        bool moved = _gap != _home;
        List<StartTile> now = [.. _rest];
        now.Insert(_gap, tile);
        Empty();
        if (bin) { _hand.Children.Clear(); Done(true); Uninstall(app!); return; }
        if (over != null && over.Folder?.Apps.Contains(app!.Id) != true && (over.App != null || over.Folder != null || !_other.Contains(app!))) { Land(over, 0.2); Put(app!, over); }
        else if (over != null) { PutAway(tile, wasIn && !open); }
        else if (wasIn && !open) { TakeOut(app!, moved ? now : null); _hand.Children.Clear(); }
        else
        {
            if (moved && open && _open is { } f)
            {
                _inside = now;
                f.Apps = [.. now.Select(t => t.App!.Id), .. f.Apps.Where(id => now.All(t => t.App!.Id != id))];
                _stale = true;
                Save();
            }
            else if (moved) { _all = now; Arrange(now); }
            Land(tile, 1);
            Motion.Fade(tile, 1, 160, 160);
        }
        Later();
    }

    /// <summary>Nothing happens, and it goes back to where it was.</summary>
    internal void PutBack()
    {
        if (_source is not { } tile) return;
        (_down, _grab, _ate) = (null, null, true);
        bool gone = _wasIn && !FolderOpen;
        PutAway(tile, gone);
        Later();
    }

    void PutAway(StartTile tile, bool outOfFolder)
    {
        if (_source != null) { _want = _home; if (!outOfFolder) MakeRoom(); Empty(); }
        else if (!outOfFolder) { (_source, _want) = (tile, _home); MakeRoom(); _source = null; }
        if (outOfFolder) { Fade(); ShowAll(); return; }
        Land(tile, 1);
        Motion.Fade(tile, 1, 160, 160);
    }

    void Empty()
    {
        (_carried, _source, _onBin, _edge) = (null, null, false, 0);
        _turn.Stop();
        _room.Stop();
        _over?.Ready(false);
        _over = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (_bin is { } bin) Motion.Fade(bin, 0, 140, then: () => { if (!Holding) bin.Visibility = Visibility.Collapsed; });
        Motion.Fade(_dots, 1, 200);
    }

    /// <summary>The picture in the hand goes to this tile, or to where that is on its way to, and is gone.</summary>
    void Land(StartTile on, double size)
    {
        if (_ghost is not { } g || on.Parent is not Grid cell) return;
        var r = on.Picture.TransformToAncestor(cell).TransformBounds(new Rect(on.Picture.RenderSize));
        var to = Spot(on.Slot);
        var at = FolderOpen && _cells != null ? _cells.TransformToAncestor(this).Transform(to) : new Point(to.X - Page * _w, to.Y);
        Motion.To(g, Canvas.LeftProperty, at.X + r.X + r.Width / 2 - _icon / 2, 200);
        Motion.To(g, Canvas.TopProperty, at.Y + r.Y + r.Height / 2 - _icon / 2, 200);
        Motion.Grow(g, size, 200, 1);
        Fade(130);
    }

    void Fade(int delay = 0)
    {
        if (_ghost is not { } g) return;
        _ghost = null;
        Motion.Fade(g, 0, 90, delay, () => _hand.Children.Remove(g));
    }

    /// <summary>What had to wait until the hand was empty and the name was written.</summary>
    void Later() { if (!_late || Holding || Naming) return; _late = false; ShowAll(); }

    void Put(AppInfo app, StartTile on)
    {
        if (on.App is { } other)
        {
            Out(other.Id);
            Out(app.Id);
            var made = new StartFolder { Apps = [other.Id, app.Id] };
            _settings.Folders.Add(made);
            int at = _settings.StartOrder.IndexOf(other.Id); // it takes the place of the one below
            if (at >= 0) _settings.StartOrder.Insert(at, made.Key); else if (_settings.OwnOrder) _settings.StartOrder.Add(made.Key);
            Save();
            ShowAll();
            ShowFolder(true, made);
            Name_();
            return;
        }
        Out(app.Id);
        if (on.Folder is { } f) f.Apps.Add(app.Id); else _settings.Other[app.Id] = true;
        Save();
        ShowAll();
        if (_all.FirstOrDefault(t => t.App == null && t.Folder == on.Folder) is { } tile) Motion.Pop(tile.Picture, 0.88);
    }

    void Out(string id) { StartFolder.Forget(_settings.Folders, id); _settings.Other.Remove(id); }

    /// <summary>Back onto the pages, and you see where.</summary>
    /// <param name="now">The new order, when you chose a place.</param>
    void TakeOut(AppInfo app, List<StartTile>? now = null)
    {
        Out(app.Id);
        if (AppSearch.IsHelper(app)) _settings.Other[app.Id] = false;
        if (now != null) Arrange(now); else Save();
        ShowAll();
        int at = _all.FindIndex(t => t.App?.Id == app.Id);
        if (at < 0 || FolderOpen) return;
        Go(at / PerPage);
        Motion.Pop(_all[at].Picture);
    }

    // ---------- your own order ----------

    /// <summary>From now on it is yours. What isn't shown right now, like an app during its update, keeps its place.</summary>
    void Arrange(List<StartTile> now)
    {
        _settings.StartOrder = Merge([.. now.Select(t => t.Key)], _settings.OwnOrder ? [.. _settings.StartOrder.Where(k => !k.StartsWith(StartFolder.Mark) || _settings.Folders.Any(f => f.Key == k))] : []);
        _settings.OwnOrder = true;
        Save();
    }

    internal static List<string> Merge(List<string> now, List<string> before)
    {
        List<string> all = [.. now.Distinct()];
        for (int i = 0; i < before.Count; i++)
            if (!all.Contains(before[i])) all.Insert(i == 0 ? 0 : all.IndexOf(before[i - 1]) + 1, before[i]);
        return all;
    }

    /// <summary>What is new comes at the end.</summary>
    List<StartTile> InOrder(List<StartTile> tiles)
    {
        if (!_settings.OwnOrder) return tiles;
        var place = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (string k in _settings.StartOrder) place.TryAdd(k, place.Count);
        return [.. tiles.OrderBy(t => place.GetValueOrDefault(t.Key, int.MaxValue))];
    }

    /// <summary>On the empty page: back to the usual order, and to your own again.</summary>
    void OrderMenu()
    {
        var menu = new ContextMenu { PlacementTarget = this, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        AddTo(menu, "Most used first", SwitchOrder, !_settings.OwnOrder);
        ShowMenu(menu);
    }

    internal void SwitchOrder()
    {
        if (!_settings.OwnOrder && _settings.StartOrder.Count == 0) Arrange(_all);
        else { _settings.OwnOrder = !_settings.OwnOrder; Save(); }
        ShowAll();
        Go(0);
    }

    // ---------- the open folder ----------

    StartFolder? _open;
    List<AppInfo> _other = [];
    Border? _pane;
    TextBox? _title;
    /// <summary>What holds the icons of the open folder.</summary>
    Canvas? _cells;
    int _folderColumns = 1;
    double FolderWide => _icon + 80;
    double FolderTall => _icon + 72;

    List<AppInfo> In(StartFolder f) => [.. f.Apps.Select(_apps.ById).OfType<AppInfo>().Where(a => !a.Gone)];

    StartTile FolderTile(StartFolder? f)
    {
        var tile = new StartTile(null, f?.Name ?? "Other", Preview(f == null ? _other : In(f)), _name, () => ShowFolder(true, f)) { Folder = f };
        if (f != null) tile.MouseRightButtonUp += (_, e) => { e.Handled = true; if (!Holding) Menu(f); };
        return tile;
    }

    void FillFolder()
    {
        double wide = FolderWide, tall = FolderTall;
        _inside = [.. (_open == null ? _other : In(_open)).Select(Tile)];
        _folderColumns = Math.Clamp(_inside.Count, 2, Math.Clamp((int)((_w - 140) / wide), 2, 5));
        _cells = new() { Width = _folderColumns * wide, Height = Math.Max(1, (_inside.Count + _folderColumns - 1) / _folderColumns) * tall };
        for (int i = 0; i < _inside.Count; i++)
        {
            (_inside[i].Width, _inside[i].Slot) = (wide - 12, i);
            var cell = new Grid { Width = wide, Height = tall, Children = { _inside[i] } };
            Canvas.SetLeft(cell, i % _folderColumns * wide);
            Canvas.SetTop(cell, i / _folderColumns * tall);
            _cells.Children.Add(cell);
        }
        _pane = new Border
        {
            CornerRadius = new(38), Background = StartTile.Tint(0x26), BorderBrush = StartTile.Tint(0x34), BorderThickness = new(1), Padding = new(28, 22, 28, 22), HorizontalAlignment = HorizontalAlignment.Center,
            Child = new Glider { Upright = true, ByHand = false, MaxHeight = Math.Min(tall * 3.3, _h - 330), Child = _cells },
        };
        _pane.MouseLeftButtonUp += (_, e) => e.Handled = true; // between the icons
        _title = null;
        FrameworkElement title = new TextBlock { Text = "Other", FontSize = 28, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 5, 0, 19) };
        if (_open is { } f)
        {
            _title = new()
            {
                Text = f.Name, FontSize = 28, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, CaretBrush = Brushes.White, SelectionBrush = Brushes.White, Background = Brushes.Transparent, BorderThickness = new(0),
                Padding = new(0), MinWidth = 90, MaxWidth = 560, MaxLength = 40, TextAlignment = TextAlignment.Center, FocusVisualStyle = null, AllowDrop = false,
            };
            var around = new Border { CornerRadius = new(14), Padding = new(14, 4, 14, 6), Margin = new(0, 0, 0, 14), Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Center, Cursor = Cursors.IBeam, Child = _title };
            var box = _title;
            void Shade() => around.Background = StartTile.Tint((byte)(box.IsKeyboardFocused ? 0x30 : around.IsMouseOver ? 0x1C : 0));
            around.MouseEnter += (_, _) => Shade();
            around.MouseLeave += (_, _) => Shade();
            around.MouseLeftButtonUp += (_, e) => e.Handled = true;
            box.GotKeyboardFocus += (_, _) => Shade();
            box.LostKeyboardFocus += (_, _) => { Shade(); Named(f, box); };
            title = around;
        }
        _folder.Children.Clear();
        _folder.Children.Add(new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { title, _pane } });
    }

    /// <param name="which">One of your own, or null for "Other".</param>
    public void ShowFolder(bool on, StartFolder? which = null)
    {
        if (FolderOpen == on) return;
        Select(-1);
        if (!on && Naming) StopNaming();
        if (on) { _open = which; FillFolder(); }
        FolderOpen = on;
        if (on) { _folder.Visibility = Visibility.Visible; Motion.Fade(_folder, 1, 200); Motion.Pop(_folder, 0.82); }
        else Motion.Fade(_folder, 0, 140, then: () => { if (!FolderOpen) _folder.Visibility = Visibility.Collapsed; });
        Motion.Fade(_stage, on ? 0 : 1, 200);
        _stage.IsHitTestVisible = !on;
        if (!on && _stale) { _stale = false; ShowAll(); }
        int at = on || Holding || Searching ? -1 : _all.FindIndex(t => t.App == null && t.Folder == _open);
        Go(at < 0 ? Page : at / PerPage); // you see where it is
    }

    // ---------- its name ----------

    internal bool Naming => _title?.IsKeyboardFocused == true;

    /// <summary>The name is selected, so that you can just write.</summary>
    void Name_() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        if (!FolderOpen || _title == null) return;
        Keyboard.Focus(_title);
        _title.SelectAll();
    });

    void StopNaming(bool keep = true)
    {
        if (!keep && _title != null && _open != null) _title.Text = _open.Name;
        Focus_(); // which is when the name counts
    }

    internal void Named(StartFolder f, TextBox box)
    {
        string name = box.Text.Trim();
        if (name.Length == 0) name = f.Name;
        box.Text = name;
        if (name != f.Name)
        {
            f.Name = name;
            Save();
            _all.FirstOrDefault(t => t.Folder == f)?.Rename(name);
        }
        Dispatcher.BeginInvoke(Later);
    }

    void Menu(StartFolder f)
    {
        var menu = new ContextMenu { PlacementTarget = this, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        AddTo(menu, "Open", () => ShowFolder(true, f));
        AddTo(menu, "Rename", () => { ShowFolder(true, f); Name_(); });
        AddTo(menu, "Take apart", () =>
        {
            int at = _settings.StartOrder.IndexOf(f.Key);
            if (at >= 0)
            {
                _settings.StartOrder.RemoveAll(f.Apps.Contains);
                at = _settings.StartOrder.IndexOf(f.Key);
                _settings.StartOrder.RemoveAt(at);
                _settings.StartOrder.InsertRange(at, f.Apps);
            }
            _settings.Folders.Remove(f);
            Save();
            ShowAll();
        });
        ShowMenu(menu);
    }
}
