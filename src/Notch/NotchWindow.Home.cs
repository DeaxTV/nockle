using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace NockleApp;

/// <summary>Home: music, the crew at a glance, and a timer. Plus new screenshots, which arrive from here.</summary>
public partial class NotchWindow
{
    Media? _media;
    readonly Countdown _timer = new();
    ScreenshotWatcher? _screenshots;
    NowPlaying? _song;

    // ---------- what is on Home, and changing it ----------

    /// <summary>Units: how much of the four-part row it takes.</summary>
    sealed record Widget(string Id, string Name, string Icon, int Units, FrameworkElement Face, uint Light, uint Deep);
    const double Gap = 10, BoardW = 660, BoardH = 188;
    const int Room = 4;
    Widget[] _widgets = [];
    bool _editing;

    void BuildHome() => _widgets =
    [
        new("music", "Music", "\uEC4F", 2, MediaCard, 0xFF6B81, 0xE0245E),
        new("crew", "AI crew", "\uE99A", 1, HomeCrew, 0xF2A07B, 0xCF6A45),
        new("weather", "Weather", "\uE706", 1, WeatherCard, 0x64B5FF, 0x2374E8),
        new("note", "Latest note", "\uE70B", 1, NoteCard, 0xFFD15C, 0xF0A019),
        new("shelf", "Shelf", "\uE7B8", 1, ShelfCard, 0xA493FF, 0x6A4FE8),
        new("timer", "Timer", "\uE916", 1, TimerCard, 0x6FDC8C, 0x27A851),
    ];

    /// <summary>What is in a card moves a little when the mouse comes over it.</summary>
    void BuildHovers()
    {
        void Leans(FrameworkElement card, FrameworkElement what, double to)
        {
            card.MouseEnter += (_, _) => Motion.Grow(what, to, 420, 0.5);
            card.MouseLeave += (_, _) => Motion.Grow(what, 1, 420, 0.7);
        }
        Leans(MediaCard, Cover, 1.05);
        CoverFrame.SizeChanged += (_, e) => Round(e.NewSize);
        SongTrack.SizeChanged += (_, _) => SetBar();
        Leans(TimerCard, (FrameworkElement)BigRing.Parent, 1.04);
        WeatherCard.MouseEnter += (_, _) => { Motion.Hop(SkyNow, 5, 120); Motion.Grow(Degrees, 1.08, 420, 0.5); };
        WeatherCard.MouseLeave += (_, _) => Motion.Grow(Degrees, 1, 420, 0.7);
        ShelfCard.MouseEnter += (_, _) => { if (ShelfQuickEmpty.IsVisible) Motion.Hop(ShelfQuickEmpty, 5, 120); else Fan(true); };
        ShelfCard.MouseLeave += (_, _) => Fan(false);
        // Resting on a time shows how much of an hour that is.
        foreach (Button b in TimerPick.Children)
        {
            int minutes = int.Parse((string)b.Tag);
            b.MouseEnter += (_, _) => { if (_timer.Running) return; (TimerText.Text, _trying) = ($"{minutes}:00", true); SweepRing(minutes / 60.0, 460, 0.8); };
            b.MouseLeave += (_, _) => { if (!_trying) return; _trying = false; if (_timer.Running) return; ShowTimer(); SweepRing(0, 320, 1); };
        }
    }

    /// <summary>The things on the shelf card move apart a little, each its own way, like a pile of pictures being touched.</summary>
    void Fan(bool on)
    {
        for (int i = 0; i < ShelfQuick.Children.Count; i++)
        {
            var picture = (FrameworkElement)((Border)ShelfQuick.Children[i]).Child;
            if (picture.RenderTransform is not RotateTransform { IsFrozen: false } turn) { picture.RenderTransformOrigin = new(0.5, 0.5); picture.RenderTransform = turn = new(); }
            Motion.To(turn, RotateTransform.AngleProperty, on ? (i % 2 == 0 ? -5 : 5) + (i > 1 ? 1.5 : 0) : 0, 460, on ? 0.42 : 0.7, on ? i * 35 : 0);
        }
    }

    /// <summary>After the cards have come in, what is in them follows: once, each time Home opens.</summary>
    void GreetHome(int delay)
    {
        foreach (var w in OnBoard())
        {
            if (w.Id == "shelf")
                for (int i = 0; i < ShelfQuick.Children.Count; i++) { var tile = (FrameworkElement)ShelfQuick.Children[i]; Motion.To(tile, OpacityProperty, 1, 200, 1, delay + i * 55, 0); PopLate(tile, delay + i * 55); }
            else if (w.Id == "timer" && _timer.Running) SweepRing(_timer.Fraction, 900, 0.9, 0, delay);
            else if (w.Id == "note" && NoteCard.Child is Grid { Children: [StackPanel lines, ..] })
                for (int i = 0; i < lines.Children.Count; i++) Motion.Enter((FrameworkElement)lines.Children[i], 14, 0, delay + i * 80);
            else if (w.Id == "weather" && WeatherFull.IsVisible) PopLate(SkyNow, delay);
            delay += 45;
        }
        static void PopLate(FrameworkElement e, int delay)
        {
            var (_, scale) = Motion.Parts(e);
            foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) Motion.To(scale, p, 1, 560, 0.5, delay, 0.7);
        }
    }

    /// <summary>A card goes with its part.</summary>
    bool Available(Widget w) => _settings.Shows(w.Id switch { "crew" => AiApps.Part, "note" => "notes", _ => w.Id });
    List<Widget> OnBoard()
    {
        List<Widget> on = [.. _settings.Home.Select(id => _widgets.FirstOrDefault(w => w.Id == id)).OfType<Widget>().Distinct().Where(Available)];
        // Something else that is switched on, before there is nothing at all.
        return on.Count > 0 ? on : [.. _widgets.Where(Available).TakeLast(1)];
    }

    /// <summary>Whatever is chosen always fills the whole row.</summary>
    static IEnumerable<(Widget Item, double X, double W)> Spread(List<Widget> list)
    {
        double unit = (BoardW - Gap * (list.Count - 1)) / Math.Max(1, list.Sum(w => w.Units)), x = 0;
        foreach (var w in list) { yield return (w, x, unit * w.Units); x += unit * w.Units + Gap; }
    }

    void ShowHome()
    {
        ShowCrew();
        Show(HomeEmpty, !_widgets.Any(Available));
        Show(EditButton, _tab == 0 && !_editing && _widgets.Any(Available));
        foreach (var w in _widgets) Show(w.Face, false);
        foreach (var (w, x, width) in Spread(OnBoard()))
        {
            Show(w.Face, true);
            Canvas.SetLeft(w.Face, x);
            w.Face.Width = width;
            w.Face.Height = BoardH;
        }
        if (NoteCard.IsVisible || !IsLoaded) ShowLatestNote();
        if (ShelfCard.Visibility == Visibility.Visible) ShowShelfQuick();
    }

    void ToggleEdit(object sender, RoutedEventArgs e)
    {
        _editing = !_editing;
        Show(Board, !_editing);
        Show(EditPanel, _editing);
        Show(EditButton, !_editing && _tab == 0 && _widgets.Any(Available));
        Show(DoneButton, _editing);
        Show(GearButton, !_editing);
        if (_editing)
        {
            Motion.Pop(DoneButton, 0.7);
            foreach (var old in _editCards.Values) EditBoard.Children.Remove(old);
            _editCards.Clear();
            ShowEditor(null);
            // The cards shrink out of the way and the ones to choose from come up from below.
            int late = 0;
            foreach (var w in OnBoard()) { Motion.Enter(_editCards[w.Id], 0, 22, late); late += 35; }
            foreach (FrameworkElement chip in EditTray.Children) { Motion.Enter(chip, 0, 26, late); late += 35; }
        }
        else
        {
            Try("Couldn't save that", _settings.Save);
            ShowHome();
            int delay = 0;
            foreach (var w in OnBoard()) { Motion.Enter(w.Face, 0, 16, delay); delay += 40; }
            if (_open && _tab == 0) GreetHome(140);
        }
    }

    readonly Dictionary<string, Border> _editCards = [];

    void ShowEditor(string? added)
    {
        var on = OnBoard();
        foreach (var gone in _editCards.Keys.Except(on.Select(w => w.Id)).ToList()) 
        {
            var card = _editCards[gone];
            _editCards.Remove(gone);
            card.IsHitTestVisible = false;
            Motion.Grow(card, 0.7, 200, 1);
            Motion.Fade(card, 0, 160, then: () => EditBoard.Children.Remove(card));
        }
        foreach (var (w, x, width) in Spread(on))
        {
            bool isNew = !_editCards.TryGetValue(w.Id, out var card);
            if (isNew) { card = _editCards[w.Id] = EditCard(w); EditBoard.Children.Add(card); Canvas.SetLeft(card, x); card.Width = width; }
            if (card!.IsMouseCaptured) continue; // the one in the user's hand stays there
            Motion.To(card, Canvas.LeftProperty, x, 460, 0.75);
            Motion.To(card, WidthProperty, width, 460, 0.8);
            if (w.Id == added) Motion.Enter(card, 0, 70); // up from the row it was in
        }
        int left = Room - on.Sum(w => w.Units);
        var before = EditTray.Children.OfType<Button>().Select(b => (string)b.Tag).ToHashSet();
        EditTray.Children.Clear();
        foreach (var w in _widgets.Except(on).Where(Available))
        {
            bool fits = w.Units <= left;
            var chip = new Button
            {
                Style = (Style)FindResource("Flat"), Tag = w.Id, Height = 48, Padding = new(8, 0, 14, 0), Margin = new(EditTray.Children.Count == 0 ? 0 : 8, 0, 0, 0), ToolTip = fits ? "Put it on Home" : "Take something off first",
                Content = new StackPanel { Orientation = Orientation.Horizontal, Opacity = fits ? 1 : 0.4, Children = { EditIcon(w, 32), new TextBlock { Text = w.Name, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new(10, 0, 0, 1) } } },
            };
            chip.Click += (_, _) => { if (!fits) { Say("Take something off first"); return; } _settings.Home.Add(w.Id); ShowEditor(w.Id); };
            EditTray.Children.Add(chip);
            if (_editing && EditPanel.IsVisible && before.Count > 0 && !before.Contains(w.Id)) Motion.Enter(chip, 0, -40); // down from the board
        }
        Show(EditHint, EditTray.Children.Count == 0);
    }

    /// <summary>Its sign on a coloured tile, like an app.</summary>
    Border EditIcon(Widget w, double size)
    {
        static Color C(uint v) => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return new()
        {
            Width = size, Height = size, CornerRadius = new(size * 0.27), Background = new LinearGradientBrush(C(w.Light), C(w.Deep), 90), HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock { Text = w.Icon, FontFamily = (FontFamily)FindResource("Icons"), FontSize = Math.Round(size * 0.5), Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
    }

    Border EditCard(Widget w)
    {
        var remove = new Button { Style = (Style)FindResource("Round"), Content = new Border { Width = 10, Height = 2, CornerRadius = new(1), Background = Skin.Notch["Text"] }, Background = Skin.Notch["Small"], Width = 24, Height = 24, Margin = new(9), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, ToolTip = "Take it off Home" };
        remove.Click += (_, _) => { if (_settings.Home.Count < 2) { Say("Home needs at least one"); return; } _settings.Home.Remove(w.Id); ShowEditor(null); };
        var card = Rounded(new()
        {
            Height = 122, Background = (Brush)FindResource("CardHover"), Cursor = Cursors.SizeAll,
            Child = new Grid { Children = { new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = {
                EditIcon(w, 44),
                new TextBlock { Text = w.Name, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Center } } }, remove } },
        }, 18);
        double grab = 0;
        card.MouseLeftButtonDown += (_, e) => { grab = e.GetPosition(card).X; Panel.SetZIndex(card, 1); card.CaptureMouse(); Motion.Grow(card, 1.05, 260, 0.6); };
        card.MouseMove += (_, e) =>
        {
            if (!card.IsMouseCaptured) return;
            double x = Math.Clamp(e.GetPosition(EditBoard).X - grab, 0, BoardW - card.ActualWidth);
            card.BeginAnimation(Canvas.LeftProperty, null);
            Canvas.SetLeft(card, x);
            double middle = x + card.ActualWidth / 2;
            int from = _settings.Home.IndexOf(w.Id);
            if (from < 0) return; // only standing in for what is switched off
            int to = Spread([.. OnBoard().Where(o => o != w)]).Count(o => o.X + o.W / 2 < middle);
            if (to == from) return;
            _settings.Home.RemoveAt(from);
            _settings.Home.Insert(to, w.Id);
            ShowEditor(null);
        };
        card.MouseLeftButtonUp += (_, _) => { if (!card.IsMouseCaptured) return; card.ReleaseMouseCapture(); Panel.SetZIndex(card, 0); Motion.Grow(card, 1, 460, 0.5); ShowEditor(null); };
        return card;
    }

    // ---------- weather ----------

    DateTime _weatherAt;
    bool _askingWeather;

    async void RefreshWeather()
    {
        if (_settings.Place is not { } place || !_settings.Shows("weather") || !_settings.Home.Contains("weather") || _askingWeather || DateTime.Now - _weatherAt < TimeSpan.FromMinutes(30)) return;
        _askingWeather = true;
        try { ShowWeather(await Weather.Get(place)); _weatherAt = DateTime.Now; }
        catch (Exception ex)
        {
            Log.Write("Weather: " + ex.Message);
            _weatherAt = DateTime.Now.AddMinutes(-28); // offline, most likely: try again in two minutes
            if (Degrees.Text.Length == 0) Degrees.Text = "...";
        }
        _askingWeather = false;
    }

    internal void ShowWeather(Forecast? f)
    {
        bool set = _settings.Place != null;
        Show(WeatherAsk, !set);
        Show(WeatherFull, set);
        (_forecast, _forecastAt) = (set ? f : null, DateTime.Now);
        if (!_open) ShowClosed();
        if (!set || f == null) return;
        SkyNow.Sky = f.Sky;
        CityName.Text = _settings.Place!.Name;
        ShowDegrees();
    }

    void ShowDegrees()
    {
        if (_forecast is not { } f) return;
        Degrees.Text = Local.Degrees(f.Now);
        WeatherCard.ToolTip = $"{f.Words}. High {Local.Degrees(f.High)}, low {Local.Degrees(f.Low)}. Weather data by Open-Meteo.com";
        if (!_open) ShowClosed();
    }

    async void CityKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || City.Text.Trim().Length == 0) return;
        e.Handled = true;
        try
        {
            var place = await Weather.Find(City.Text);
            if (place == null) { Say("Couldn't find that city"); return; }
            SetPlace(place);
            _settings.Save();
            Keyboard.ClearFocus();
            RefreshWeather();
        }
        catch (Exception ex) { Fail("Couldn't reach the weather service", ex); }
    }

    internal void SetPlace(Place p)
    {
        _settings.Place = p;
        _weatherAt = default;
        Degrees.Text = "...";
        CityName.Text = p.Name;
        ShowWeather(null);
        if (_open) Motion.Pop(WeatherFull, 0.85);
    }

    /// <summary>The city was chosen in the settings.</summary>
    void PlaceChanged() { if (_settings.Place is { } p) { SetPlace(p); RefreshWeather(); } }

    void CityTyped(object sender, TextChangedEventArgs e) => Show(CityHint, City.Text.Length == 0);
    void ChangeCity(object sender, MouseButtonEventArgs e) { _settings.Place = null; ShowWeather(null); City.SelectAll(); FocusBox(City, e); }

    // ---------- latest note and shelf cards ----------

    void ShowLatestNote()
    {
        var n = _notes.Load().FirstOrDefault(x => x.Text.Trim().Length > 0);
        NoteCard.Background = n == null ? (Brush)FindResource("Card") : Tint(n);
        NoteCard.Tag = n;
        NoteCard.Child = n == null
            ? new TextBlock { Text = "\uE710", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 24, Foreground = (Brush)FindResource("Dim"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            : WithPen(NoteFace(n, 7));

        // The pen shows up while the mouse is there.
        Grid WithPen(UIElement face)
        {
            var pen = new Border { Width = 30, Height = 30, CornerRadius = new(15), Background = Skin.Notch["Strong"], Margin = new(10), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Opacity = 0,
                Child = new TextBlock { Text = "\uE70F", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 13, Foreground = Skin.Notch["OnStrong"], HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            var all = new Grid { Background = Brushes.Transparent, Children = { face, pen } };
            all.MouseEnter += (_, _) => { Motion.Fade(pen, 1, 140); Motion.Pop(pen, 0.4); };
            all.MouseLeave += (_, _) => { Motion.Fade(pen, 0, 160); Motion.Grow(pen, 0.6, 200, 1); };
            return all;
        }
    }

    void OpenLatestNote(object sender, MouseButtonEventArgs e)
    {
        TabNotes.IsChecked = true;
        if (NoteCard.Tag is Note n && _noteList.FirstOrDefault(x => x.Path == n.Path) is { } same) OpenNote(same); else NewNote(sender, e);
    }

    void ShowShelfQuick()
    {
        var items = _shelf.Items().Take(4).ToList();
        (ShelfQuick.Columns, ShelfQuick.Rows) = (items.Count < 3 ? 1 : 2, Math.Min(2, Math.Max(1, items.Count))); // no empty places
        Show(ShelfQuickEmpty, items.Count == 0);
        ShelfQuick.Children.Clear();
        foreach (var item in items)
        {
            var picture = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(5) };
            var tile = Rounded(new() { Background = Skin.Notch["Raised"], Margin = new Thickness(3), Child = picture, Cursor = Cursors.Hand, ToolTip = item.Name + "\nDrag out to copy" }, 11);
            Task.Run(() => Shelf.Thumbnail(item.Path)).ContinueWith(t => { if (t.IsCompletedSuccessfully) Dispatcher.BeginInvoke(() => picture.Source = t.Result); });
            Motion.SetPress(tile, true);
            LetDragOut(tile, item);
            ShelfQuick.Children.Add(tile);
        }
    }

    // ---------- music ----------

    Color? _songTint;
    /// <summary>Without a cover the card gets a soft grey; the bars in the closed notch use a version of the cover's colour that can be seen well on it.</summary>
    void GlowSong()
    {
        var c = _songTint ?? Color.FromRgb(0x44, 0x44, 0x4E);
        bool pale = Skin.Notch.Pale; // white words need a dark ground, right to the corner
        MediaGlow.Background = new LinearGradientBrush(Color.FromArgb(pale ? (byte)0xFF : (byte)0xB0, c.R, c.G, c.B), pale ? Color.FromRgb((byte)(c.R / 2 + 20), (byte)(c.G / 2 + 20), (byte)(c.B / 2 + 24)) : Color.FromArgb(0x18, c.R, c.G, c.B), 60);
        double lift = (pale ? 150.0 : 215.0) / Math.Max(60, (int)Math.Max(c.R, Math.Max(c.G, c.B)));
        byte Up(byte v) => (byte)Math.Min(255, v * lift);
        MiniEq.Fill = _songTint == null ? Skin.Notch["Text"] : Hex(Up(c.R), Up(c.G), Up(c.B));
    }

    internal void ShowMedia(NowPlaying? m)
    {
        bool ended = m == null && _song != null;
        bool newSong = m != null && (_song?.Title != m.Title || _song?.Artist != m.Artist);
        _song = m;
        Show(MediaEmpty, m == null);
        Show(MediaFull, m != null);
        MiniEq.Playing = m is { Playing: true };
        if (m == null) { if (ended) Motion.Fade(MediaGlow, 0, 200); (_cover, Art.Background) = (null, null); if (!_open) ShowClosed(); return; }

        SongTitle.Text = m.Title;
        SongArtist.Text = m.Artist;
        Show(SongArtist, m.Artist.Length > 0);
        ShowPlaying(m.Playing);
        bool timed = m.Length > TimeSpan.Zero;
        Show(SongTimes, timed);
        SongAt.Text = timed ? Clock(m.Position) : "";
        SongLength.Text = timed ? Clock(m.Length) : "";
        if (timed) SetBar();

        // Players often send the cover a moment after the title. Until then the last one stays, instead of an empty card in between.
        if (newSong) _newSong = DateTime.Now;
        bool newArt = !ReferenceEquals(_cover, m.Art) && (m.Art != null || DateTime.Now - _newSong > Patience);
        if (newSong && m.Art == null && _cover == null || newArt)
        {
            _cover = m.Art;
            var picture = m.Art as BitmapSource;
            Show(ArtNote, picture == null);
            Show(CoverFrame, picture != null);
            Show(CoverEdge, picture != null);
            ArtBefore.Background = Art.Background; // the new cover comes up over the old one
            (Art.Background, ArtSoft.Background) = (Fill(picture), null);
            if (picture != null)
            {
                double small = 72.0 / Math.Max(picture.PixelWidth, picture.PixelHeight);
                var soft = Backdrop.Soften(small < 1 ? new TransformedBitmap(picture, new ScaleTransform(small, small)) : picture, 8, 1);
                ArtSoft.Background = Fill(soft);
                CoverShade.Opacity = 0.55 + 0.45 * Math.Clamp((LightBelow(soft) - 0.2) / 0.4, 0, 1); // white words need more help on a bright cover
            }
            MiniArt.Background = Fill(picture) ?? Skin.Notch["Knob"];
            _songTint = picture == null ? null : m.Tint;
            GlowSong();
            Motion.Fade(MediaGlow, 1, 500);
            if (_open)
            {
                Motion.To(ArtNow, OpacityProperty, 1, 600, from: 0, then: () => ArtBefore.Background = null);
            }
            else ArtBefore.Background = null;
        }
        if (_open && newSong) { Motion.Enter(SongTitle, 12, 0); Motion.Enter(SongArtist, 12, 0, 50); }
        if (!_open && newSong && MiniArt.IsVisible && IsLoaded) { MiniArt.RenderTransformOrigin = new(0.5, 0.5); Motion.Pop(MiniArt, 0.7); }
        if (!_open) ShowClosed();
        static ImageBrush? Fill(BitmapSource? b) { if (b == null) return null; var i = new ImageBrush(b) { Stretch = Stretch.UniformToFill }; i.Freeze(); return i; }
        static string Clock(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }

    ImageSource? _cover;
    DateTime _newSong;
    internal static TimeSpan Patience = TimeSpan.FromSeconds(2.5);
    bool? _showsPause;

    void SetBar()
    {
        if (_song is { } m && m.Length > TimeSpan.Zero && SongTrack.ActualWidth > 0) SongBar.Width = Math.Max(5, SongTrack.ActualWidth * Math.Clamp(m.Position / m.Length, 0, 1));
    }

    /// <summary>The button says what a click does. A paused song's cover is darker.</summary>
    void ShowPlaying(bool on)
    {
        if (_showsPause == on) return;
        _showsPause = on;
        PauseSign.Visibility = on ? Visibility.Visible : Visibility.Hidden;
        PlaySign.Visibility = on ? Visibility.Hidden : Visibility.Visible;
        Motion.Fade(CoverPaused, on ? 0 : 1, 300);
    }

    /// <summary>How bright the lower half of a picture is, from 0 to 1.</summary>
    static double LightBelow(BitmapSource b)
    {
        int w = b.PixelWidth, h = b.PixelHeight, from = h / 2;
        var px = new byte[w * (h - from) * 4];
        b.CopyPixels(new Int32Rect(0, from, w, h - from), px, w * 4, 0);
        double sum = 0;
        for (int i = 0; i < px.Length; i += 4) sum += 0.114 * px[i] + 0.587 * px[i + 1] + 0.299 * px[i + 2];
        return sum / (px.Length / 4) / 255;
    }

    async void Tell(Func<Media, Task<bool>> command)
    {
        try { if (_media == null || !await command(_media)) Say("Nothing is playing"); }
        catch (Exception ex) { Fail("The player didn't respond", ex); }
    }

    void PlayPause(object sender, RoutedEventArgs e)
    {
        if (_song != null) ShowPlaying(!_song.Playing); // answer the click at once
        Motion.Pop(PlayButton, 0.8);
        Tell(m => m.PlayPause());
    }
    void NextSong(object sender, RoutedEventArgs e) => Tell(m => m.Next());
    void PreviousSong(object sender, RoutedEventArgs e) => Tell(m => m.Previous());

    // ---------- timer ----------

    internal void StartTimer(TimeSpan t) { _timer.Start(t); ShowTimer(); }

    void StartTimer(object sender, RoutedEventArgs e)
    {
        _trying = false;
        SweepRing(1, 700, 0.8); // winds up all the way, then runs down
        StartTimer(TimeSpan.FromMinutes(int.Parse((string)((Button)sender).Tag)));
        Motion.Pop(TimerText, 0.8);
        Motion.Enter(TimerStop, 0, 10);
    }

    void ChooseExtensions(object sender, RoutedEventArgs e) { Close_(); SettingsScreen.Open(_settings, Extension.Page); }

    void StopTimer(object sender, RoutedEventArgs e)
    {
        _timer.Stop();
        SweepRing(0, 420, 1);
        ShowTimer();
        Motion.Pop(TimerText, 0.8);
        int delay = 0;
        foreach (FrameworkElement b in TimerPick.Children) { Motion.Enter(b, 0, 10, delay); delay += 45; }
    }

    bool _trying; // the mouse rests on one of the times
    int _sweeps;
    /// <summary>Moves the ring to a value. Until it is there the clock leaves it alone.</summary>
    void SweepRing(double to, int ms, double damping, double? from = null, int delay = 0)
    {
        int mine = ++_sweeps;
        Motion.To(BigRing, Ring.ValueProperty, to, ms, damping, delay, from, () =>
        {
            if (mine != _sweeps) return;
            _sweeps = 0;
            if (_trying) return; // it stays there as long as the mouse does
            BigRing.BeginAnimation(Ring.ValueProperty, null);
            BigRing.Value = _timer.Fraction;
        });
    }

    void ShowTimer()
    {
        bool on = _timer.Running;
        BigRing.Fill = MiniRing.Fill = (Brush)FindResource("Accent");
        MiniRing.Value = _timer.Fraction;
        if (_sweeps == 0 && !_trying) BigRing.Value = _timer.Fraction;
        if (on || !_trying) TimerText.Text = on ? _timer.Text : "Timer";
        TimerHint.Text = on ? "left" : "minutes";
        MiniTime.Text = _timer.Text;
        Show(TimerPick, !on);
        Show(TimerStop, on);
    }

    // ---------- screenshots ----------

    void WatchScreenshots()
    {
        _screenshots?.Dispose();
        _screenshots = !_settings.Screenshots || !_settings.Shows("shelf") ? null : new ScreenshotWatcher(path => Dispatcher.BeginInvoke(() => Try("Couldn't keep the screenshot", () => ShotTaken(path))));
    }
}
