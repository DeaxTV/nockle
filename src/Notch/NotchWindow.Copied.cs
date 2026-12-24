using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NockleApp;

/// <summary>What you copied last, ready to copy again or to drag out. And the picture of a new screenshot.</summary>
public partial class NotchWindow
{
    readonly CopyList _copies = new();
    CopyWatcher? _copyWatcher;

    void WatchCopies()
    {
        _copyWatcher?.Dispose();
        _copyWatcher = _settings.Copies ? new(c => Dispatcher.BeginInvoke(() => Keep(c))) : null;
        if (!_settings.Copies) _copies.Clear();
        if (!_settings.Copies && _tab == CopiedAt) TabHome.IsChecked = true;
        Show(TabCopied, _settings.Copies);
        Dispatcher.BeginInvoke(() => MovePill(false), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    internal async void Keep(Copied c)
    {
        // A screenshot is copied and saved at the same time. The shelf has it already.
        if (c.Png != null && _settings.Screenshots)
            for (int i = 0; i < 10; i++) { if (DateTime.Now - _shotAt < TimeSpan.FromSeconds(4)) return; await Task.Delay(150); }
        if (!_settings.Copies) return;
        _copies.Add(c);
        if (_open && _tab == CopiedAt) ShowCopied();
    }

    void ShowCopied()
    {
        CopyCards.Children.Clear();
        foreach (var c in _copies.All) CopyCards.Children.Add(CopyCard(c));
        Show(CopiedEmpty, _copies.All.Count == 0);
        Show(ClearButton, _tab == CopiedAt && _copies.All.Count > 0);
    }

    Border CopyCard(Copied c)
    {
        var x = new Button { Content = "✕", FontSize = 10, Style = (Style)FindResource("Flat"), Width = 20, Height = 20, Padding = new(0), Margin = new(6), Background = Hex(0x3A, 0x3A, 0x42), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Hidden, ToolTip = "Forget this" };
        x.Click += (_, _) => { _copies.Remove(c); ShowCopied(); };
        UIElement face = c.Text != null
            ? new TextBlock { Text = Snippet(c.Text), FontSize = 12.5, LineHeight = 17, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Height = 56, Margin = new(13, 11, 13, 0), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Top }
            : new Border { CornerRadius = new(15), Background = new ImageBrush(c.Small) { Stretch = Stretch.UniformToFill } };
        var card = NoteTile(new Grid { Children = { face, x } }, (Brush)FindResource("CardHover"));
        card.MouseEnter += (_, _) => x.Visibility = Visibility.Visible;
        card.MouseLeave += (_, _) => x.Visibility = Visibility.Hidden;
        LetDrag(card, () => Try("Couldn't copy it", () => { Clipboard.SetDataObject(c.ToData(false), true); Motion.Pop(card, 0.9); Say("Copied. Paste it with Ctrl+V"); }), null, () => DragData(card, c.ToData(true)));
        var shelf = new MenuItem { Header = "Put on the shelf" };
        shelf.Click += (_, _) => Try("Couldn't keep that", () => { _shelf.Add(c.ToData(false)); ShowShelf(); Say("On the shelf"); });
        card.ContextMenu = new() { Items = { shelf } };
        card.ContextMenu.Opened += (_, _) => _menuOpen = true;
        card.ContextMenu.Closed += (_, _) => _menuOpen = false;
        return card;
    }

    /// <summary>The first lines, without the gaps in front of them.</summary>
    internal static string Snippet(string text) => string.Join("\n", text[..Math.Min(text.Length, 600)].Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(3));

    void ForgetCopies(object sender, RoutedEventArgs e) { _copies.Clear(); ShowCopied(); }

    // ---------- screenshots ----------

    DateTime _shotAt;
    ShelfItem? _shot;

    async void ShotTaken(string path)
    {
        _shotAt = DateTime.Now;
        _shelf.AddLink(path);
        if (_open || !CanTell()) { if (_open) ShowShelf(); return; }
        var picture = await Task.Run(() => Shelf.Thumbnail(path, 420));
        if (_open || picture == null) return;
        SetShot(new(path, true), picture);
        _shotUntil = DateTime.Now.AddSeconds(5);
        if (_live == Live.Shot) { Motion.Enter(ShotBox, 0, 10); ShowClosed(); }
        _liveTick.Start();
        LiveTick();
    }

    void SetShot(ShelfItem item, ImageSource picture)
    {
        _shot = item;
        double k = Math.Min(ShotMostW / picture.Width, ShotMostH / picture.Height);
        (ShotPicture.Width, ShotPicture.Height) = (Math.Max(60, picture.Width * k), Math.Max(30, picture.Height * k));
        ShotPicture.Background = new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
    }

    /// <summary>Windows tells about a screenshot too. Once is enough, but only if it really arrived here.</summary>
    async Task<bool> IsShot(Toast t)
    {
        if (!_settings.Screenshots || !t.App.StartsWith("Microsoft.ScreenSketch", StringComparison.OrdinalIgnoreCase)) return false;
        for (int i = 0; i < 10; i++) { if (DateTime.Now - _shotAt < TimeSpan.FromSeconds(6)) return true; await Task.Delay(150); }
        return false;
    }
}
