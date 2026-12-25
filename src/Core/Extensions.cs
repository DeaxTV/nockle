using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NockleApp;

/// <summary>One of our own parts: what it is called, what it does in one line, and how it is switched. A part that is off does nothing at all.</summary>
/// <param name="Id">Also the name of its icon.</param>
/// <param name="What">The setting that says whether it is on.</param>
public sealed record Extension(string Id, string Name, string Line, string What, Func<Settings, bool> IsOn, Action<Settings, bool> Turn)
{
    /// <summary>The page with all of them, and the one for the city.</summary>
    public const string Page = "extensions", City = "weather";

    /// <summary>It can't be switched while this one is off.</summary>
    public string? Needs { get; init; }
    /// <summary>It has a page of its own with more to choose.</summary>
    public bool HasSetup { get; init; }
    /// <summary>Home is the only place where it can be seen.</summary>
    public bool OnlyOnHome { get; init; }

    static Extension Part(string id, string name, string line) => new(id, name, line, nameof(Settings.Off), s => s.Has(id), (s, on) => s.Turn(id, on));
    static Extension Card(string id, string name, string line) => new(id, name, line, nameof(Settings.Off), s => s.Has(id), (s, on) => { s.Turn(id, on); if (on) PutOnHome(s, id); }) { OnlyOnHome = true };

    public static readonly Extension[] All =
    [
        Part(AiApps.Part, "AI apps", "What they are doing, and how much is used") with { HasSetup = true },
        Part("music", "Music", "What is playing, with its cover"),
        new("alerts", "Volume and notifications", "In the notch instead of Windows' pop-ups", nameof(Settings.NotchAlerts), s => s.NotchAlerts, (s, on) => s.NotchAlerts = on),
        Part("shelf", "Shelf", "Holds files until you need them"),
        new("screenshots", "Screenshots", "Each new one, ready to drag", nameof(Settings.Screenshots), s => s.Screenshots && s.Has("shelf"), (s, on) => s.Screenshots = on) { Needs = "shelf" },
        new("copies", "Copied", "The last 30 things you copied", nameof(Settings.Copies), s => s.Copies, (s, on) => s.Copies = on),
        Part("notes", "Notes", "Saved while you type"),
        Card(City, "Weather", "For your city, on Home") with { HasSetup = true },
        Card("timer", "Timer", "Counts down in the notch"),
    ];

    /// <summary>For the line in the settings.</summary>
    public static string Count(Settings s) => All.Count(e => e.IsOn(s)) switch { 0 => "All off", int n when n == All.Length => "All on", int n => n + " on" };

    /// <summary>What it does, and where it is if you can't see it yet.</summary>
    public string LineFor(Settings s) => OnlyOnHome && IsOn(s) && !s.Home.Contains(Id) ? Line + ". Add it to Home with the pencil there." : Line;

    /// <summary>Music takes two of the four places. Nothing is pushed off for it: then the pencil on Home is the way.</summary>
    static void PutOnHome(Settings s, string id)
    {
        if (!s.Home.Contains(id) && s.Home.Sum(h => h == "music" ? 2 : 1) < 4) s.Home.Add(id);
    }
}

/// <summary>The page with all parts: the notch with the chosen one at the left, all their switches at the right.</summary>
public sealed class ExtensionsView : Grid
{
    const double Side = 400;
    readonly Settings _s;
    readonly Desk.Things _with;
    readonly Desk _desk;
    readonly Grid _holder = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
    readonly Border _sign = new() { Width = 44, Height = 44, Margin = new(4, 0, 16, 0) };
    readonly TextBlock _name = new() { FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White }, _line = new() { FontSize = 14, Foreground = StartTile.Tint(0xA8), Margin = new(0, 1, 0, 0) };
    readonly Button _setup;
    readonly Dictionary<string, (SettingRow Row, Border Plate)> _rows = [];
    Stage? _stage;
    Extension _picked = Extension.All[0];

    internal IEnumerable<SettingRow> Rows => _rows.Values.Select(r => r.Row);
    internal SettingRow RowOf(string id) => _rows[id].Row;
    internal string Picked => _picked.Id;
    internal string Line => _line.Text;
    internal bool CanSetUp => _setup.Visibility == Visibility.Visible;
    internal string Tabs => _stage == null ? "" : string.Join(" ", _stage.Tabs.Where(t => t.Value.Visibility == Visibility.Visible).Select(t => t.Key));
    internal double Seen => _holder.Opacity;
    /// <summary>Opens the page with more to choose about this one.</summary>
    public Action<string> SetUp { get; init; } = _ => { };

    public ExtensionsView(Settings s, Desk.Things with)
    {
        (_s, _with) = (s, with);
        ColumnDefinitions.Add(new() { Width = new(Desk.W) });
        ColumnDefinitions.Add(new() { Width = new(40) });
        ColumnDefinitions.Add(new() { Width = new(Side) });

        _desk = new(with, false) { Width = Desk.W, Height = Desk.H };
        var outline = new Border { CornerRadius = new(26), BorderBrush = StartTile.Tint(0x40), BorderThickness = new(1), IsHitTestVisible = false };
        _setup = SettingsView.Press("Set up", () => SetUp(_picked.Id));
        _setup.VerticalAlignment = VerticalAlignment.Center;
        _setup.Margin = new(16, 0, 0, 0);
        DockPanel.SetDock(_sign, Dock.Left);
        DockPanel.SetDock(_setup, Dock.Right);
        Children.Add(new StackPanel { Children =
        {
            new Grid { Width = Desk.W, Height = Desk.H, ClipToBounds = true, Children = { _desk, _holder, outline } },
            new DockPanel { Height = 52, Margin = new(0, 20, 0, 0), Children = { _sign, _setup, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _name, _line } } } },
        } });

        var list = new StackPanel();
        foreach (var e in Extension.All)
        {
            var row = new SettingRow(e.Name, e.Id, () => e.IsOn(s), on => Switch(e, on), e.Needs == null ? null : () => s.Has(e.Needs), pick: () => Pick(e));
            var plate = new Border { CornerRadius = new(16), Margin = new(0, 1.3, 0, 1.3), Child = row };
            _rows[e.Id] = (row, plate);
            list.Children.Add(plate);
        }
        var box = new Border { CornerRadius = new(22), Background = StartTile.Tint(0x1A), BorderBrush = StartTile.Tint(0x2C), BorderThickness = new(1), Padding = new(6, 5, 6, 5), VerticalAlignment = VerticalAlignment.Top, Child = list };
        SetColumn(box, 2);
        Children.Add(box);

        _desk.Wear(s);
        Fill(false);
        // Windows may turn light or dark while the page is open.
        Loaded += (_, _) => { Skin.Changed -= Rewear; Skin.Changed += Rewear; };
        Unloaded += (_, _) => Skin.Changed -= Rewear;
    }

    void Rewear(Fresh what) { _desk.Wear(_s, true); Fill(false); }

    void Pick(Extension e)
    {
        if (_picked == e) return;
        _picked = e;
        Fill(true);
    }

    void Switch(Extension e, bool on)
    {
        _s.Change(e.What, () => e.Turn(_s, on));
        Pick(e);
        Refresh();
        // It has come: what it brings drops into the notch.
        if (on && IsLoaded && _stage != null) Motion.Enter(_stage.Face, 0, -18);
    }

    /// <summary>The notch takes the form of the chosen one, and what is in it follows.</summary>
    void Fill(bool glide)
    {
        glide &= IsLoaded;
        foreach (var (id, r) in _rows) r.Plate.Background = StartTile.Tint((byte)(id == _picked.Id ? 0x24 : 0));
        _stage = Stage.Of(_picked.Id, _with);
        _desk.Alone(_stage.Wide, _stage.Tall, _stage.Corner, glide);
        _holder.Margin = new(0, _s.Floating ? Desk.Hang : 0, 0, 0);
        foreach (FrameworkElement old in _holder.Children.OfType<FrameworkElement>().ToList())
            if (glide) Motion.Fade(old, 0, 90, then: () => _holder.Children.Remove(old)); else _holder.Children.Remove(old);
        _holder.Children.Add(_stage.Face);
        if (glide) Motion.Enter(_stage.Face, 0, -18, 90);
        _sign.Child = Sign.Of(_picked.Id, 44);
        _name.Text = _picked.Name;
        Refresh(glide);
    }

    public void Refresh() => Refresh(true);
    void Refresh(bool glide)
    {
        foreach (var r in Rows) r.Read(glide);
        bool on = _picked.IsOn(_s);
        _line.Text = _picked.LineFor(_s);
        _setup.Visibility = on && _picked.HasSetup ? Visibility.Visible : Visibility.Collapsed;
        // Still to be seen while it is off, so that you know what you would get.
        Motion.Fade(_holder, on ? 1 : 0.3, glide && IsLoaded ? 220 : 1);
        // The notch in the picture has the tabs yours has.
        foreach (var (id, tab) in _stage!.Tabs) tab.Visibility = id == "home" || id == _picked.Id || Extension.All.First(e => e.Id == id).IsOn(_s) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Up and down go through the list. The keyboard's place is also what is shown.</summary>
    public bool Press(Key k)
    {
        if (k is not (Key.Up or Key.Down)) return false; // Tab and Space work by themselves
        var on = Rows.Where(r => r.IsEnabled).ToList();
        int at = on.FindIndex(r => r.IsKeyboardFocused);
        if (at < 0) at = on.IndexOf(RowOf(_picked.Id)) - (k == Key.Down ? 1 : -1);
        on[Math.Clamp(at + (k == Key.Down ? 1 : -1), 0, on.Count - 1)].Focus();
        return true;
    }
}

/// <summary>What the notch looks like with one of the parts in it, made of the same pieces as the real one, with invented contents.</summary>
sealed class Stage
{
    public required FrameworkElement Face { get; init; }
    public double Wide { get; private init; }
    public double Tall { get; private init; }
    public double Corner { get; private init; }
    /// <summary>By the part they belong to, and "home".</summary>
    public Dictionary<string, FrameworkElement> Tabs { get; } = [];

    // The size of the page in the open notch.
    const double W = 660, H = 188, Gap = 10;

    public static Stage Of(string id, Desk.Things with) => id switch
    {
        AiApps.Part => Page(id, Crew()),
        "music" => Page("home", Song(W)),
        "shelf" => Page(id, Files(with.Wall)),
        "copies" => Page(id, Copies(with.Wall)),
        "notes" => Page(id, Notes()),
        "weather" => Page("home", Home((Sky(), 1, true), (Song(320), 2, false), (Clock(), 1, false))),
        "timer" => Page("home", Home((Clock(), 1, true), (Song(320), 2, false), (Sky(), 1, false))),
        "alerts" => Small(380, 74, Toast()),
        _ => Small(228, 154, new Border { Margin = new(14), Child = Photo(with.Wall, 0.18, 0.3, 0.52), CornerRadius = new(12) }),
    };

    // ---------- the two kinds ----------

    static Grid Root(double w, double h, double scale)
    {
        var all = new Grid { Width = w, Height = h, LayoutTransform = new ScaleTransform(scale, scale) };
        all.Resources.MergedDictionaries.Add(Skin.Notch.Book);
        TextElement.SetForeground(all, Skin.Notch["Text"]);
        TextElement.SetFontSize(all, 13);
        TextElement.SetFontFamily(all, new("Segoe UI Variable Text, Segoe UI"));
        RenderOptions.SetBitmapScalingMode(all, BitmapScalingMode.HighQuality);
        return all;
    }

    /// <summary>What comes up for a moment while the notch is closed.</summary>
    static Stage Small(double w, double h, UIElement what)
    {
        const double k = 1.15;
        var all = Root(w, h, k);
        all.Children.Add(what);
        return new() { Face = all, Wide = w * k, Tall = h * k, Corner = Math.Max(8, Skin.Of(24)) * k };
    }

    /// <summary>One page of the open notch, under its tabs.</summary>
    static Stage Page(string tab, UIElement what)
    {
        const double k = 0.86;
        var all = Root(700, 266, k);
        var s = new Stage { Face = all, Wide = 700 * k, Tall = 266 * k, Corner = Skin.OpenCorner(Skin.Round) * k };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Height = 44, Margin = new(16, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        foreach (var (id, glyph, name) in new[] { ("home", "\uE80F", "Home"), (AiApps.Part, "\uE99A", "AI crew"), ("shelf", "\uE7B8", "Shelf"), ("copies", "\uE8C8", "Copied"), ("notes", "\uE70B", "Notes") })
        {
            var words = new TextBlock { Text = name, Margin = new(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var t = Round(new() { Padding = new(13, 6, 14, 6), VerticalAlignment = VerticalAlignment.Center, Background = id == tab ? Skin.Notch["CardHover"] : null, Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { Glyph(glyph, 14), words } } }, 15);
            TextElement.SetForeground(t, Skin.Notch[id == tab ? "Text" : "Dim"]);
            s.Tabs[id] = t;
            bar.Children.Add(t);
        }
        all.Children.Add(bar);
        all.Children.Add(new Border { Width = W, Height = H, Margin = new(20, 58, 20, 20), Child = what });
        return s;
    }

    // ---------- pieces ----------

    static Border Round(Border b, int corner) { b.SetResourceReference(Border.CornerRadiusProperty, "R" + corner); return b; }
    static Border Card(UIElement? inside, string ground = "Card", int corner = 18) => Round(new() { Background = Skin.Notch[ground], Child = inside }, corner);
    static TextBlock Text(string t, double size, bool bold = false, string colour = "Text") => new() { Text = t, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Foreground = Skin.Notch[colour] };
    static TextBlock Middle(TextBlock t, Thickness around = default) { (t.HorizontalAlignment, t.Margin) = (HorizontalAlignment.Center, around); return t; }
    static TextBlock Glyph(string g, double size) => new() { Text = g, FontFamily = (FontFamily)Application.Current.Resources["Icons"], FontSize = size, VerticalAlignment = VerticalAlignment.Center };
    static T At<T>(T e, double x, double y, double w, double h) where T : FrameworkElement { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); (e.Width, e.Height) = (w, h); return e; }

    /// <summary>Cards in two rows of four.</summary>
    static Canvas Wall(params FrameworkElement[] cards)
    {
        const double w = (W - 3 * Gap) / 4, h = (H - Gap) / 2;
        var all = new Canvas();
        for (int i = 0; i < cards.Length; i++) all.Children.Add(At(cards[i], i % 4 * (w + Gap), i / 4 * (h + Gap), w, h));
        return all;
    }

    /// <summary>The cards of Home. Only the one it is about is bright.</summary>
    static Canvas Home(params (FrameworkElement Card, int Units, bool Bright)[] cards)
    {
        double unit = (W - Gap * (cards.Length - 1)) / cards.Sum(c => c.Units), x = 0;
        var all = new Canvas();
        foreach (var (card, units, bright) in cards)
        {
            card.Opacity = bright ? 1 : 0.28;
            all.Children.Add(At(card, x, 0, unit * units, H));
            x += unit * units + Gap;
        }
        return all;
    }

    /// <summary>Some part of the wallpaper.</summary>
    static Border Photo(ImageSource? wall, double x, double y, double part) => Round(new()
    {
        Background = wall == null ? Desk.Cover : new ImageBrush(wall) { Viewbox = new(x, y, part, part), Stretch = Stretch.UniformToFill },
    }, 12);

    // ---------- the pages ----------

    static Grid Crew()
    {
        static FrameworkElement Dial(string name, double hours, double week)
        {
            var limits = new Limits(new(1 - hours), new(1 - week));
            var ring = new Grid { Width = 84, Height = 84, Children = { new UsedDial { Limits = limits }, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Middle(Text($"{Math.Round(limits.Tightest!.Used * 100)}%", 17, true)), Middle(Text(hours >= week ? "5 h" : "week", 11, colour: "Dim"), new(0, -2, 0, 0)) } } } };
            return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { ring, Middle(Text(name, 12, true), new(0, 10, 0, 0)) } };
        }
        static Border Member(string name, Look look, Color? tint, Mood mood, string word, string colour, params FrameworkElement[] dials)
        {
            // The same colour, faint, behind the word.
            var chip = new Grid { HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 6, 0, 0), Children = { new Border { CornerRadius = new(10), Background = Skin.Notch[colour], Opacity = 0.16 }, new TextBlock { Text = word, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Skin.Notch[colour], Margin = new(10, 3, 10, 4) } } };
            var who = new StackPanel { Width = 104, VerticalAlignment = VerticalAlignment.Center, Children = { new Critter { Look = look, Tint = tint, Mood = mood, Width = 96, Height = 72 }, Middle(Text(name, 16, true), new(0, 8, 0, 0)), chip } };
            var rings = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new(6, 0, 0, 0) };
            foreach (var d in dials) rings.Children.Add(d);
            var card = Card(new DockPanel { Children = { who, rings } });
            card.Padding = new(13, 0, 9, 0);
            return card;
        }
        var claude = Member("Claude", Look.Crab, AiApps.Rgb(0xD97757), Mood.Waiting, "Needs you", "Waiting", Dial("Home", 0.42, 0.25), Dial("Work", 0.81, 0.36));
        var chat = Member("ChatGPT", Look.Cloud, AiApps.Rgb(0x3FBF9B), Mood.Working, "Working", "Working", Dial("Plus", 0.18, 0.3));
        SetColumn(chat, 2);
        return new() { ColumnDefinitions = { new() { Width = new(325, GridUnitType.Star) }, new() { Width = new(Gap) }, new() { Width = new(228, GridUnitType.Star) } }, Children = { claude, chat } };
        static void SetColumn(UIElement e, int to) => Grid.SetColumn(e, to);
    }

    /// <summary>A song always has its own dark ground, so the words on it are white in every look.</summary>
    static Border Song(double wide)
    {
        static Path Sign(string shape, double left) => new() { Data = Geometry.Parse(shape), Fill = Brushes.White, Stroke = Brushes.White, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, Margin = new(left, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        static TextBlock White(string t, double size, double strength, bool bold = false) => new() { Text = t, FontSize = size, Foreground = Brushes.White, Opacity = strength, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { Sign("M 11,1 L 11,13 L 1,7 Z M 22,1 L 22,13 L 12,7 Z", 0), Sign("M 1,1 L 1,17 L 4,17 L 4,1 Z M 11,1 L 11,17 L 14,17 L 14,1 Z", 18), Sign("M 1,1 L 1,13 L 11,7 Z M 12,1 L 12,13 L 22,7 Z", 18) } };
        DockPanel.SetDock(buttons, Dock.Right);
        var (at, end) = (White("1:23", 11, 0.8), White("3:34", 11, 0.8));
        DockPanel.SetDock(end, Dock.Right);
        double track = wide - 32 - 66;
        var bar = new Border { Width = track, Height = 5, CornerRadius = new(2.5), Background = new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)), Child = new Border { Width = track * 0.39, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new(2.5), Background = Brushes.White } };
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new(16, 0, 16, 14), Children =
        {
            new DockPanel { Children = { buttons, new StackPanel { Children = { White("Midnight Drive", 18, 1, true), White("The Example Band", 13, 0.78) } } } },
            new DockPanel { Margin = new(0, 12, 0, 0), Children = { at, end, bar } },
        } };
        // Dark where the words are, so that they can be read on any cover.
        var shade = Round(new() { Background = new LinearGradientBrush([new(Color.FromArgb(0, 0, 0, 0), 0.28), new(Color.FromArgb(0xB0, 0, 0, 0), 0.6), new(Color.FromArgb(0xC0, 0, 0, 0), 1)], 90) }, 18);
        return Round(new() { Background = Desk.Cover, Child = new Grid { Children = { shade, words } } }, 18);
    }

    static Border Sky() => Card(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new SkyArt { Sky = NockleApp.Sky.PartSun, Width = 84, Height = 63 }, Middle(Text(Local.Degrees(18), 30, true), new(6, 6, 0, 0)), Middle(Text("Lisbon", 13, colour: "Dim")) } });

    static Border Clock()
    {
        var stop = Card(Middle(Text("Stop", 13), new(0, 6, 0, 7)), "Knob", 10);
        (stop.VerticalAlignment, stop.Margin) = (VerticalAlignment.Bottom, new(2, 0, 2, 0));
        return Card(new Grid { Margin = new(8, 14, 8, 12), Children =
        {
            new Grid { Width = 106, Height = 106, VerticalAlignment = VerticalAlignment.Top, Children = { new Ring { Thickness = 6, Value = 0.72, Fill = Skin.Notch["Accent"] }, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Middle(Text("10:48", 21, true)), Middle(Text("left", 11, colour: "Dim")) } } } },
            stop,
        } });
    }

    static Border Files(ImageSource? wall)
    {
        static FrameworkElement Item(string name, FrameworkElement picture)
        {
            picture.Width = 76; picture.Height = 48; picture.HorizontalAlignment = HorizontalAlignment.Center;
            return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { picture, Middle(Text(name, 11.5), new(0, 6, 0, 0)) } };
        }
        // A sheet of paper with a few lines on it.
        static FrameworkElement Sheet()
        {
            var lines = new StackPanel { Margin = new(7, 9, 7, 0) };
            foreach (double w in new[] { 14.0, 22, 22, 18, 22 }) lines.Children.Add(new Border { Width = w, Height = 2, Margin = new(0, 0, 0, 4), HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(Color.FromRgb(0xB4, 0xBA, 0xC6)) });
            return new Grid { Children = { new Border { Width = 38, Height = 48, CornerRadius = new(5), Background = Brushes.White, BorderBrush = Skin.Notch["Rim"], BorderThickness = new(1), Child = lines } } };
        }
        var all = new System.Windows.Controls.Primitives.UniformGrid { Columns = 5, Rows = 2, Margin = new(8), Children =
        {
            Item("Sunset.jpg", Photo(wall, 0.05, 0.05, 0.4)), Item("Plan.pdf", Sheet()), Item("Coast.jpg", Photo(wall, 0.5, 0.1, 0.4)), Item("Letter.docx", Sheet()), Item("Hills.jpg", Photo(wall, 0.3, 0.55, 0.4)),
            Item("Evening.png", Photo(wall, 0.6, 0.55, 0.35)), Item("Recipe.txt", Sheet()),
        } };
        return Card(all);
    }

    static Canvas Copies(ImageSource? wall)
    {
        static Border Words(string t) => Card(new TextBlock { Text = t, FontSize = 12.5, LineHeight = 17, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Margin = new(13, 11, 13, 0), TextWrapping = TextWrapping.Wrap }, "CardHover", 15);
        return Wall(Photo(wall, 0.1, 0.1, 0.5), Words("See you at eight, by the old mill"), Words("https://example.com"), Words("2 eggs, 200 g flour,\na little milk"), Words("Table for four"), Photo(wall, 0.45, 0.5, 0.45), Words("Thank you, that was a lovely evening"), Words("#0a84ff"));
    }

    static Canvas Notes()
    {
        static Border Note(int paper, string title, string body) => Round(new()
        {
            Background = NotchWindow.Paper(paper),
            Child = new StackPanel { Margin = new(14, 12, 12, 8), Children = { Text(title, 14, true), new TextBlock { Text = body, FontSize = 12, Opacity = 0.7, LineHeight = 17, MaxHeight = 34, Margin = new(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis } } },
        }, 15);
        var plus = Glyph("\uE710", 20);
        (plus.HorizontalAlignment, plus.Foreground) = (HorizontalAlignment.Center, Skin.Notch["Dim"]);
        return Wall(Card(plus, "CardHover", 15), Note(1, "Trip", "Leave at eight, coffee on the way"), Note(3, "Films to see", "The one with the boat, and the long one"), Note(2, "Garden", "Water the tomatoes"), Note(0, "Shopping", "Milk, bread, eggs"), Note(4, "Ideas", "A lamp that follows the sun"));
    }

    static Grid Toast()
    {
        var icon = new Border { Width = 32, Height = 32, CornerRadius = new(9), Margin = new(0, 2, 14, 0), VerticalAlignment = VerticalAlignment.Top, Background = new LinearGradientBrush(Color.FromRgb(0x5F, 0xE0, 0x7F), Color.FromRgb(0x12, 0xA5, 0x48), 90), Child = Glyph("\uE8BD", 16) };
        ((TextBlock)icon.Child).HorizontalAlignment = HorizontalAlignment.Center;
        ((TextBlock)icon.Child).Foreground = Brushes.White;
        var from = Text("Messages", 11.5, colour: "Dim");
        from.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(from, Dock.Right);
        DockPanel.SetDock(icon, Dock.Left);
        return new() { Children = { new DockPanel { Margin = new(20, 18, 20, 18), Children = { icon, new StackPanel { Children = { new DockPanel { Children = { from, Text("Sam", 13.5, true) } }, new TextBlock { Text = "Are we still on for lunch?", Foreground = Skin.Notch["Dim"], Margin = new(0, 3, 0, 0) } } } } } } };
    }
}

/// <summary>Which city the weather is for.</summary>
public sealed class CityView : StackPanel
{
    readonly Settings _s;
    readonly TextBox _city = new() { FontSize = 15, Background = Brushes.Transparent, BorderThickness = new(0), Foreground = Brushes.White, CaretBrush = Brushes.White, Padding = new(0), VerticalAlignment = VerticalAlignment.Center, FocusVisualStyle = null, MaxLength = 80 };
    readonly TextBlock _hint = new() { Text = "Your city", FontSize = 15, Foreground = StartTile.Tint(0x80), Margin = new(2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    readonly TextBlock _says = new() { FontSize = 14, Foreground = StartTile.Tint(0xA8), HorizontalAlignment = HorizontalAlignment.Center };
    bool _asking;
    internal string Says => _says.Text;
    /// <summary>Asks the weather service, except in tests.</summary>
    internal static Func<string, Task<Place?>> Ask { get; set; } = Weather.Find;

    public CityView(Settings s)
    {
        _s = s;
        Width = 456;
        System.Windows.Automation.AutomationProperties.SetName(_city, "Your city");
        var find = SettingsView.Press("Find", () => _ = Find());
        find.Margin = new(12, 0, 0, 0);
        DockPanel.SetDock(find, Dock.Right);
        var sign = new Border { Width = 32, Height = 32, Margin = new(0, 0, 14, 0), Child = Sign.Of(Extension.City) };
        DockPanel.SetDock(sign, Dock.Left);
        var box = SettingsView.Box("City", new DockPanel { Margin = new(12, 8, 8, 8), Children = { sign, find, new Grid { Children = { _hint, _city } } } });
        box.Margin = new(0, 0, 0, 16);
        Children.Add(box);
        Children.Add(_says);
        _city.TextChanged += (_, _) => _hint.Visibility = _city.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        _city.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _ = Find(); } };
        _city.Text = s.Place?.Name ?? "";
        _says.Text = s.Place == null ? "Type it once, that is all" : "This is the city on Home";
        Loaded += (_, _) => { _city.Focus(); _city.SelectAll(); };
    }

    internal async Task Find(string? city = null)
    {
        if (city != null) _city.Text = city;
        if (_asking || _city.Text.Trim().Length == 0) return;
        _asking = true;
        _says.Text = "Looking...";
        try
        {
            if (await Ask(_city.Text) is { } place)
            {
                _s.Change(nameof(Settings.Place), () => _s.Place = place);
                _city.Text = place.Name;
                _says.Text = "Found it. This is the city on Home";
            }
            else _says.Text = "Couldn't find that city";
        }
        catch (Exception ex) { Log.Write("City: " + ex.Message); _says.Text = "Couldn't reach the weather service"; }
        _asking = false;
    }
}
