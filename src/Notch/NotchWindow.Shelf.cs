using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NockleApp;

public partial class NotchWindow
{
    readonly Shelf _shelf = new();

    void OnDragOver(object sender, DragEventArgs e)
    {
        bool take = !_draggingOut && _settings.Shows("shelf") && Shelf.CanTake(e.Data);
        e.Effects = !take ? DragDropEffects.None : (e.AllowedEffects & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : e.AllowedEffects & DragDropEffects.Link;
        e.Handled = true;
        if (take) { Open(TabShelf); ShelfGlow(true); }
    }

    async void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        ShelfGlow(false);
        if (_draggingOut || !_settings.Shows("shelf")) return;
        try
        {
            var saving = _shelf.Add(e.Data);
            Say("Saving...");
            await saving;
            if (_tab == 2) ShowShelf();
            if (ShelfItems.Children.Count > 0) Motion.Pop((FrameworkElement)ShelfItems.Children[0]);
            Say("On the shelf");
        }
        catch (Exception ex) { Fail("Couldn't keep that item", ex); }
    }

    internal void ShowShelf()
    {
        var items = _shelf.Items();
        ShelfItems.Children.Clear();
        foreach (var i in items) ShelfItems.Children.Add(Tile(i));
        Show(ShelfEmpty, items.Count == 0);
        ShelfGlow(false);
        string label = items.Count == 0 ? "Shelf" : $"Shelf  {items.Count}";
        if (Equals(TabShelf.Content, label)) return;
        TabShelf.Content = label;
        Dispatcher.BeginInvoke(() => MovePill(_open), System.Windows.Threading.DispatcherPriority.Loaded); // the tab changed width
    }

    /// <summary>A dashed edge when there's room to fill, an accent one while something hovers over it.</summary>
    void ShelfGlow(bool on)
    {
        ShelfEdge.Stroke = on ? Skin.Notch["Accent"] : ShelfItems.Children.Count == 0 ? Skin.Notch["Dash"] : Brushes.Transparent;
        ShelfEdge.Fill = (Brush)FindResource(on ? "CardHover" : "Card");
    }

    Border Tile(ShelfItem item)
    {
        var picture = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, MaxWidth = 108, MaxHeight = 50 };
        var x = new Button { Content = "✕", FontSize = 10, Style = (Style)FindResource("Flat"), Width = 20, Height = 20, Padding = new Thickness(0), Background = Skin.Notch["Small"], HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Hidden, ToolTip = item.IsLink ? "Take off the shelf (the original stays)" : "Move this copy to the Recycle Bin" };
        var grid = new Grid { Children = { new StackPanel { Children = {
            new Border { Height = 50, Child = picture },
            new TextBlock { Text = item.Name, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Margin = new Thickness(2, 4, 2, 0) } } }, x } };
        var tile = Rounded(new() { Background = Brushes.Transparent, Padding = new Thickness(7), Child = grid, Cursor = Cursors.Hand, ToolTip = item.Name + "\nDrag down and out to copy. " + (Shelf.IsImage(item.Path) ? "Click" : "Double-click") + " to open. Right-click for more." }, 13);

        Motion.SetPress(tile, true);
        Task.Run(() => Shelf.Thumbnail(item.Path)).ContinueWith(t => { if (t.IsCompletedSuccessfully) Dispatcher.BeginInvoke(() => picture.Source = t.Result); });

        tile.MouseEnter += (_, _) => { tile.Background = Skin.Notch["Lift"]; x.Visibility = Visibility.Visible; };
        tile.MouseLeave += (_, _) => { tile.Background = Brushes.Transparent; x.Visibility = Visibility.Hidden; };
        x.Click += (_, _) => Try("Couldn't remove it", () => { _shelf.Remove(item); ShowShelf(); });

        LetDragOut(tile, item);

        var copy = new MenuItem { Header = "Copy" };
        copy.Click += (_, _) => Try("Couldn't copy it", () => { Clipboard.SetDataObject(ToData(item, withPixels: true), true); Say("Copied"); });
        var show = new MenuItem { Header = "Show in File Explorer" };
        show.Click += (_, _) => Process.Start("explorer.exe", $"/select,\"{item.Path}\"");
        tile.ContextMenu = new ContextMenu { Items = { copy, show } };
        tile.ContextMenu.Opened += (_, _) => _menuOpen = true;
        tile.ContextMenu.Closed += (_, _) => _menuOpen = false;
        return tile;
    }

    /// <summary>A picture opens with one click, the way it looks like it would. Everything else takes a double-click, so that nothing starts by accident.</summary>
    void LetDragOut(FrameworkElement tile, ShelfItem item)
    {
        void Show() => Try("Couldn't open it", () => Opens(item.Path));
        bool picture = Shelf.IsImage(item.Path);
        LetDrag(tile, picture ? Show : null, picture ? () => { } : Show, () => DragOut(tile, item)); // the second click of a double-click opens nothing more
    }
    internal Action<string> Opens { get; set; } = Launch;

    /// <summary>Tells a click from a double-click and from pulling it away.</summary>
    void LetDrag(FrameworkElement tile, Action? click, Action? twice, Action pull)
    {
        Point? down = null;
        tile.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2 && twice != null) { down = null; twice(); }
            else down = e.GetPosition(this);
        };
        tile.MouseLeftButtonUp += (_, _) => { if (down != null) click?.Invoke(); down = null; };
        tile.MouseMove += (_, e) =>
        {
            if (down is not { } d || e.LeftButton != MouseButtonState.Pressed) return;
            var v = e.GetPosition(this) - d;
            if (Math.Abs(v.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(v.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            down = null;
            pull();
        };
    }

    void DragOut(UIElement from, ShelfItem item)
    {
        if (!File.Exists(item.Path) && !Directory.Exists(item.Path)) { ShowShelf(); Say("That file is gone"); return; }
        (Shelf.InHand, Shelf.Binned, Shelf.OverBin) = (item, false, false);
        try { DragData(from, ToData(item, withPixels: false)); }
        finally { Shelf.InHand = null; }
        if (Shelf.Binned) Try("Couldn't move it to the Recycle Bin", () => ThrowAway(item));
    }

    /// <summary>Like its ×: a copy goes to the Recycle Bin, a link only leaves the shelf.</summary>
    internal void ThrowAway(ShelfItem item)
    {
        _shelf.Remove(item);
        ShowShelf();
        ShowShelfQuick();
        Say(item.IsLink ? "Off the shelf. The original stays" : "Moved to the Recycle Bin");
    }

    void DragData(UIElement from, DataObject data)
    {
        _draggingOut = true;
        // Over our bin nothing is copied, so the small plus at the mouse would be wrong there.
        GiveFeedbackEventHandler plain = (_, e) => { if (!Shelf.OverBin) return; e.UseDefaultCursors = false; Mouse.SetCursor(Cursors.Arrow); e.Handled = true; };
        from.GiveFeedback += plain;
        try { DragDrop.DoDragDrop(from, data, DragDropEffects.Copy); } // copy only: the notch keeps it
        finally { _draggingOut = false; from.GiveFeedback -= plain; }
    }

    internal static DataObject ToData(ShelfItem item, bool withPixels)
    {
        var d = new DataObject();
        d.SetData(DataFormats.FileDrop, new[] { item.Path });
        if (withPixels && Shelf.IsImage(item.Path))
            try { d.SetImage(BitmapFrame.Create(new Uri(item.Path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)); }
            catch { /* the file itself still copies */ }
        return d;
    }
}
