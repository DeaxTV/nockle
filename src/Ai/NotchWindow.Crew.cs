using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NockleApp;

public partial class NotchWindow
{
    /// <summary>Everything on screen that belongs to one AI.</summary>
    sealed record AgentView(Critter Mini, Critter Home, TextBlock HomeWord, UsedBar[] HomeBars, Critter Big, Critter Small, TextBlock Word, Border Chip, WeekView? Use, WeekView? Time, DialView[] Dials, FrameworkElement Tiles, TileView[] Tile);
    /// <summary>For one without limits: its last 7 days.</summary>
    sealed record WeekView(FrameworkElement All, WeekBars Bars, TextBlock Total);
    sealed record DialView(FrameworkElement All, FrameworkElement Rings, WeekView Week, UsedDial Dial, TextBlock Number, TextBlock Lock, TextBlock Caption, TextBlock Name, Ellipse Busy, Border Pill);
    sealed record TileView(TextBox Name, TextBlock InUse, Meter Hours, Meter Week, WeekView Days, TextBlock Problem);
    sealed record Meter(FrameworkElement Row, TextBlock Name, UsedBar Bar, TextBlock Left, TextBlock Refills);

    /// <summary>Where the AI tools keep their folders.</summary>
    internal static string UserHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    Agent[] _crew = [];

    /// <summary>Makes the crew anew: an app was switched on or off, came or went, or has one more account.</summary>
    void RebuildCrew()
    {
        var known = _crew.SelectMany(a => a.Accounts).ToDictionary(x => x.Id);
        foreach (var a in _crew) a.Watcher.Dispose();
        foreach (var p in new Panel[] { MiniCrew, DetailWho, DetailAccounts, HomeCrew, CrewStage }) p.Children.Clear();
        HomeCrew.RowDefinitions.Clear();
        CrewStage.ColumnDefinitions.Clear();
        _views.Clear();
        _picked = 0;
        if (_detail) CloseDetail(this, new());
        _crew = AiApps.Crew(_settings, UserHome);
        foreach (var x in _crew.SelectMany(a => a.Accounts))
            if (known.GetValueOrDefault(x.Id) is { } old) (x.Limits, x.LimitsAt, x.Plan, x.Workspace) = (old.Limits, old.LimitsAt, old.Plan, old.Workspace);
        if (AiApps.SignedIn is { } signed)
        {
            AiApps.SignedIn = null;
            if (_crew.SelectMany(a => a.Accounts).FirstOrDefault(x => signed.EndsWith("\\" + x.Id)) is { } fresh) (fresh.LimitsAt, fresh.Plan, fresh.Workspace) = (default, "", "");
        }
        BuildCrew();
        if (IsLoaded) StartCrew();
    }

    void StartCrew()
    {
        if (_onStage) return; // nothing real is shown or asked for while it is filmed
        foreach (var a in _crew) a.Watcher.Start(s => Dispatcher.BeginInvoke(() => { if (_crew.Contains(a)) ShowSnapshot(a, s); }));
        RefreshLimits();
    }

    /// <summary>Which apps are installed takes a second to find out, and can change while Nockle runs.</summary>
    async void FindAis()
    {
        if (!_settings.Shows(AiApps.Part)) return; // off means that nobody looks
        try
        {
            var apps = await AppList.Shared;
            AiApps.Apps = apps;
            var now = await Task.Run(() => AiApps.All(_settings).Where(k => AiApps.IsOn(_settings, k)).Select(k => k.Id).ToList());
            if (_settings.Shows(AiApps.Part) && !now.SequenceEqual(_crew.Select(a => a.Kind!.Id))) RebuildCrew();
        }
        catch (Exception ex) { Log.Write("AI apps: " + ex.Message); }
    }

    readonly List<AgentView> _views = [];
    int _picked;
    bool _detail, _askingLimits;

    void BuildCrew()
    {
        NameAccounts();
        double[] wide = [.. _crew.Select(a => 131.0 + 97 * Math.Max(1, a.Accounts.Length))];
        double needs = wide.Sum() + 10 * Math.Max(0, _crew.Length - 1);
        CrewStage.Width = Math.Max(BoardW, needs); // more than fits is a scroll away, so that nobody gets squeezed
        bool few = _crew.Length < 3;
        for (int i = 0; i < _crew.Length; i++)
        {
            int n = i;
            var a = _crew[i];
            var mini = new Critter { Look = a.Look, Tint = a.Tint, Pace = 2, Width = 32, Height = 24, Margin = new Thickness(i == 0 ? 0 : 4, 0, 0, 0) };
            var small = new Critter { Look = a.Look, Tint = a.Tint, Width = 104, Height = 78 };
            MiniCrew.Children.Add(mini);
            DetailWho.Children.Add(small);

            // Home: the character, its name and one bar.
            var home = new Critter { Look = a.Look, Tint = a.Tint, Width = few ? 56 : 48, Height = few ? 42 : 36 };
            var homeWord = new TextBlock { FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
            var homeText = new StackPanel { Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = a.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, homeWord } };
            var homeBars = a.Accounts.Select((_, k) => new UsedBar { Height = 5, Margin = new Thickness(0, k == 0 ? 7 : 4, 0, 0) }).ToArray();
            if (!few) homeBars = [.. homeBars.Take(1)]; // the fullest account
            foreach (var b in homeBars) homeText.Children.Add(b);
            var homeRow = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Children = { home, homeText } };
            if (i < HomeRoom)
            {
                if (i > 0) HomeCrew.RowDefinitions.Add(new RowDefinition { Height = new GridLength(few ? 10 : 7) });
                HomeCrew.RowDefinitions.Add(new RowDefinition());
            }
            HomeCrew.Children.Add(Clickable(homeRow, new Thickness(10, 0, 12, 0), 0, 0, () => { _picked = n; TabCrew.IsChecked = true; }, home));

            // Crew page: the character and its mood, then one dial for each account. Nothing else until it's clicked.
            var big = new Critter { Look = a.Look, Tint = a.Tint, Width = 96, Height = 72 };
            var word = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold };
            var chip = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 3, 10, 4), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0), Child = word };
            var who = new StackPanel { Width = 104, VerticalAlignment = VerticalAlignment.Center, Children = { big, new TextBlock { Text = a.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) }, chip } };
            var dials = a.Accounts.Select(_ => MakeDial(a.Logins)).ToArray();
            var dialRow = new UniformGrid { Rows = 1, Margin = new Thickness(6, 0, 0, 0) };
            foreach (var d in dials) dialRow.Children.Add(d.All);
            var use = a.Basic ? MakeWeek() : null;
            if (use != null) dialRow.Children.Add(use.All);
            CrewStage.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(wide[i], GridUnitType.Star) });
            if (i < _crew.Length - 1) CrewStage.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            CrewStage.Children.Add(Clickable(new DockPanel { Children = { who, dialRow }, HorizontalAlignment = HorizontalAlignment.Stretch }, new Thickness(13, 0, 9, 0), 0, i * 2, () => { if (a.OnlyOpen) OpenApp(a); else OpenDetail(n); }, big));

            // Detail: one tile for each account, with exact numbers.
            var tiles = a.Accounts.Select(MakeTile).ToArray();
            // Equal tiles that share the full height, so the space above and below them always matches.
            var column = new UniformGrid { Columns = 1, Margin = new Thickness(0, -3, 0, -3) };
            for (int k = 0; k < tiles.Length; k++) column.Children.Add(TileCard(tiles[k], a.Accounts.Length > 1));
            WeekView? time = null;
            if (a.Basic && !a.OnlyOpen)
            {
                var t = MakeTile(new("", () => Limits.Unknown));
                foreach (var x in new[] { t.Hours.Row, t.Week.Row, t.Problem }) Show(x, false);
                column.Children.Add(TileCard(t, false));
                time = t.Days;
            }
            DetailAccounts.Children.Add(new Glider { Upright = true, Child = column });

            _views.Add(new(mini, home, homeWord, homeBars, big, small, word, chip, use, time, dials, (FrameworkElement)DetailAccounts.Children[i], tiles));
        }
        Show(CrewEmpty, _crew.Length == 0);
        ShowCrew();
    }

    Border Clickable(UIElement inside, Thickness padding, int row, int column, Action click, Critter who)
    {
        var card = Rounded(new() { Padding = padding, Cursor = Cursors.Hand, Background = (Brush)FindResource("Card"), Child = inside }, 18);
        card.MouseEnter += (_, _) => { card.Background = (Brush)FindResource("CardHover"); Motion.Hop(who, 5, 120); };
        card.MouseLeave += (_, _) => card.Background = (Brush)FindResource("Card");
        card.MouseLeftButtonUp += (_, _) => click();
        Motion.SetPress(card, true);
        Grid.SetRow(card, row);
        Grid.SetColumn(card, column);
        return card;
    }

    /// <summary>As big as a dial, so that all cards line up.</summary>
    WeekView MakeWeek()
    {
        var bars = new WeekBars { Width = 84, Height = 46 };
        var total = new TextBlock { FontSize = 17, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 7, 0, 0) };
        var all = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Children = { bars, total, new TextBlock { Text = "7 days", FontSize = 11, Foreground = (Brush)FindResource("Dim"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, -1, 0, 0) } } };
        return new(all, bars, total);
    }

    readonly UseLog _use = new();
    internal UseLog Used => _use;

    static string Span(double seconds) => seconds < 60 ? "0m" : seconds < 3600 ? $"{(int)(seconds / 60)}m" : $"{(int)(seconds / 3600)}h {(int)(seconds / 60) % 60}m";

    DialView MakeDial(bool login)
    {
        var dim = (Brush)FindResource("Dim");
        var dial = new UsedDial { Width = 84, Height = 84 };
        var number = new TextBlock { FontSize = 17, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
        var locked = new TextBlock { Text = "\uE72E", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 16, Foreground = dim, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 3) };
        var caption = new TextBlock { FontSize = 11, Foreground = dim, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -2, 0, 0) };
        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { number, locked, caption } };
        var busy = new Ellipse { Width = 6, Height = 6, Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold };
        var below = new StackPanel { Orientation = Orientation.Horizontal, Children = { busy, name } };
        // Filled in for the account the app is switched to.
        var pill = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(login ? 9 : 0, 2, login ? 9 : 0, 3), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, Child = below };
        var rings = new Grid { Children = { dial, middle } };
        var week = MakeWeek();
        var all = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Children = { rings, week.All, pill } };
        // The rings fill up each time the page comes into view.
        dial.IsVisibleChanged += (_, _) => { if (dial.IsVisible) Motion.To(dial, UsedDial.SweepProperty, 1, 900, 0.85, 60, 0); };
        return new(all, rings, week, dial, number, locked, caption, name, busy, pill);
    }

    TileView MakeTile(Account account)
    {
        var name = new TextBox { MaxLength = 14, FontWeight = FontWeights.SemiBold, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = (Brush)FindResource("Text"), CaretBrush = Skin.Notch["Text"], SelectionBrush = Skin.Notch["Text"], Padding = new Thickness(0), Margin = new Thickness(-2, 0, 0, 0), AllowDrop = false, FocusVisualStyle = null, ToolTip = "Click to rename" };
        name.PreviewMouseDown += FocusBox;
        name.LostKeyboardFocus += (_, _) => Rename(account, name.Text);
        name.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Rename(account, name.Text); Keyboard.ClearFocus(); } };
        var problem = new TextBlock { FontSize = 12, Foreground = (Brush)FindResource("Dim"), TextWrapping = TextWrapping.Wrap };
        var inUse = new TextBlock { Text = "in use", FontSize = 11, Foreground = new SolidColorBrush(UsedBar.Colour(0)), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(inUse, Dock.Right);
        var bars = new WeekBars { Height = 92, Letters = true, Margin = new(-4, 14, -4, 0) };
        var total = new TextBlock { FontSize = 24, FontWeight = FontWeights.SemiBold };
        var days = new StackPanel { Children = { total, new TextBlock { Text = "in the last 7 days", FontSize = 12, Foreground = (Brush)FindResource("Dim") }, bars } };
        return new(name, inUse, MakeMeter("5 h"), MakeMeter("Week"), new(days, bars, total), problem);
    }

    static Border TileCard(TileView t, bool named)
    {
        var inside = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (named) inside.Children.Add(new DockPanel { Children = { t.InUse, t.Name } });
        t.Problem.Margin = new Thickness(0, named ? 8 : 0, 0, 0);
        foreach (var x in new[] { t.Hours.Row, t.Week.Row, t.Days.All, t.Problem }) inside.Children.Add(x);
        if (!named) t.Hours.Row.Margin = new Thickness(0);
        return Rounded(new() { Background = Skin.Notch["Raised"], Padding = new Thickness(13, 7, 11, 8), Margin = new Thickness(0, 3, 0, 3), Child = inside }, 14);
    }

    /// <summary>An empty name goes back to the plan's.</summary>
    internal void Rename(Account account, string to)
    {
        to = to.Trim();
        if (to == account.Name) return;
        if (to.Length == 0) _settings.Names.Remove(account.Id); else _settings.Names[account.Id] = to;
        Try("Couldn't save that name", _settings.Save);
        NameAccounts();
        ShowCrew();
    }

    /// <summary>Your own name, else the plan ("Pro", "Team"), numbered if two would look the same.</summary>
    internal void NameAccounts()
    {
        foreach (var a in _crew.Where(a => a.Accounts.Length > 1))
            for (int i = 0; i < a.Accounts.Length; i++)
            {
                var x = a.Accounts[i];
                string name = _settings.Names.GetValueOrDefault(x.Id) ?? (x.Plan.Length > 0 ? x.Plan : "Account");
                x.Name = a.Accounts.Take(i).Any(o => o.Name == name) ? $"{name} {i + 1}" : name;
            }
    }

    static Meter MakeMeter(string name)
    {
        TextBlock Text(double width, double opacity, TextAlignment align, Dock side)
        {
            var t = new TextBlock { FontSize = 12, Opacity = opacity, Width = width, TextAlignment = align, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(t, side);
            return t;
        }
        var label = Text(40, 0.6, TextAlignment.Left, Dock.Left);
        label.Text = name;
        var refills = Text(53, 0.6, TextAlignment.Right, Dock.Right);
        var left = Text(36, 1, TextAlignment.Right, Dock.Right);
        left.FontWeight = FontWeights.SemiBold;
        var bar = new UsedBar { Height = 6, VerticalAlignment = VerticalAlignment.Center };
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0), Background = Brushes.Transparent, Children = { label, refills, left, bar } };
        return new(row, label, bar, left, refills);
    }

    internal void ShowSnapshot(Agent a, Snapshot s)
    {
        a.Update(s);
        // It looks every second. While the notch is closed, only a change is worth drawing.
        string now = $"{a.Mood}|{a.Active}|{string.Join("|", a.Now.Sessions.Select(x => $"{x.Id} {x.Name} {x.Mood} {x.Account}"))}";
        if (!_open && now == a.Shown) return;
        a.Shown = now;
        ShowCrew();
    }

    const int HomeRoom = 3;
    /// <summary>Home has room for three: those that are up come first, otherwise your own order stays.</summary>
    void PlaceHome()
    {
        var first = Enumerable.Range(0, _crew.Length).OrderBy(i => _crew[i].Mood == Mood.Off).ThenBy(i => i).Take(HomeRoom).Order().ToList();
        for (int i = 0; i < _crew.Length; i++)
        {
            int at = first.IndexOf(i);
            Show(HomeCrew.Children[i], at >= 0);
            if (at >= 0) Grid.SetRow(HomeCrew.Children[i], at * 2);
        }
    }

    void ShowCrew()
    {
        PlaceHome();
        for (int i = 0; i < _crew.Length; i++)
        {
            var (a, v) = (_crew[i], _views[i]);
            v.Mini.Mood = v.Home.Mood = v.Big.Mood = v.Small.Mood = a.Mood;
            Show(v.Small, i == _picked);
            int busy = a.Count(Mood.Working);
            bool quiet = a.Mood is Mood.Idle or Mood.Off;
            v.Word.Text = v.HomeWord.Text = a.Mood == Mood.Working && busy > 1 ? $"{busy} working" : a.Word;
            v.Word.Foreground = v.HomeWord.Foreground = quiet ? (Brush)FindResource("Dim") : Dot(a.Mood);
            var tint = ((SolidColorBrush)v.Word.Foreground).Color;
            v.Chip.Background = new SolidColorBrush(Color.FromArgb(0x26, tint.R, tint.G, tint.B));
            if (v.Use is { } use)
            {
                use.Bars.Days = _use.Week(a.Kind!.Id, DateTime.Now);
                use.Total.Text = Span(use.Bars.Days.Sum());
                if (v.Time is { } time) (time.Bars.Days, time.Total.Text) = (use.Bars.Days, use.Total.Text);
                use.All.ToolTip = $"How long {a.Name} was in front. It doesn't tell its limits, so Nockle counts this itself, on this PC only.";
            }

            for (int k = 0; k < a.Accounts.Length; k++)
            {
                var x = a.Accounts[k];
                var (l, d, t) = (x.Limits, v.Dials[k], v.Tile[k]);
                var tightest = l.Tightest;
                bool many = a.Accounts.Length > 1;

                if (k < v.HomeBars.Length)
                {
                    // With a single bar for several accounts it is the one in use, or else the fullest.
                    var (shown, of) = v.HomeBars.Length == a.Accounts.Length ? (tightest, x) : a.Active >= 0 ? (a.Accounts[a.Active].Limits.Tightest, a.Accounts[a.Active])
                        : a.Accounts.Select(o => (o.Limits.Tightest, o)).OrderBy(o => o.Tightest?.Left ?? 2).First();
                    v.HomeBars[k].Limit = shown;
                    Show(v.HomeBars[k], shown != null);
                    v.HomeBars[k].ToolTip = shown == null ? null : $"{of.Name} {Percent(shown)} used".Trim();
                }

                d.Dial.Limits = l;
                Show(d.Number, l.Problem != Limits.SignedOut);
                Show(d.Lock, l.Problem == Limits.SignedOut);
                Show(d.Rings, l.Spent == null); // it has no limit to show a ring for
                Show(d.Week.All, l.Spent != null);
                Show(t.Days.All, l.Spent != null);
                d.Week.Bars.Days = t.Days.Bars.Days = l.Days;
                d.Week.Total.Text = t.Days.Total.Text = Money(l.Spent ?? 0);
                d.Number.Text = tightest != null ? Percent(tightest) : l.Problem.Length > 0 ? "?" : "";
                d.Caption.Text = tightest == null ? (l.Problem == Limits.SignedOut ? "sign in" : "") : l.Hours?.Left == l.Week?.Left ? "used" : tightest == l.Hours ? l.HoursName : l.WeekName.ToLowerInvariant();
                d.All.ToolTip = l.Problem.Length > 0 ? l.Problem : l.Spent != null ? "What the sessions of the last 7 days cost" : tightest == null ? null : string.Join("\n", new[] { l.Hours == null ? "" : $"{l.HoursName}: {Describe(l.Hours)}", l.Week == null ? "" : $"{l.WeekName}: {Describe(l.Week)}" }.Where(t => t.Length > 0));
                // With one limit only it says which plan that is, so that nobody looks for the other one.
                bool single = !many && l.Plan.Length > 0 && l.Hours == null && l.Week != null;
                d.Name.Text = single ? l.Plan + " plan" : x.Name;
                var busiest = a.Now.Sessions.Where(s => s.Account == k && s.Mood is Mood.Working or Mood.Waiting).Select(s => s.Mood).DefaultIfEmpty(Mood.Off).Max();
                Show(d.Name, many || single);
                Show(d.Busy, many && busiest != Mood.Off);
                d.Busy.Fill = Dot(busiest);

                // Which account the app is on: a filled name here, "in use" in the detail, the other bar dimmed on Home.
                bool active = k == a.Active, dimmed = a.Active >= 0 && !active;
                if (active && d.Pill.Background == null && d.Pill.IsVisible) Motion.Pop(d.Pill, 0.8);
                d.Pill.Background = active ? Skin.Notch["Chosen"] : null;
                d.Name.Foreground = (Brush)FindResource(dimmed || single ? "Dim" : "Text");
                if (v.HomeBars.Length == a.Accounts.Length) v.HomeBars[k].Opacity = dimmed ? 0.45 : 1;
                Show(t.InUse, active);

                if (!t.Name.IsKeyboardFocused) t.Name.Text = x.Name;
                Fill(t.Hours, l.Hours, l.HoursName);
                Fill(t.Week, l.Week, l.WeekName);
                t.Problem.Text = l.Problem;
                Show(t.Problem, t.Problem.Text.Length > 0);
            }
            Show(v.Tiles, i == _picked);
        }
        ShowClosed();
        if (_detail && (_open || !IsLoaded)) ShowSessions();

        static void Fill(Meter m, Limit? l, string name)
        {
            m.Name.Text = name;
            Show(m.Row, l != null);
            if (l == null) return;
            m.Bar.Limit = l;
            m.Left.Text = Percent(l);
            m.Refills.Text = l.RefillsIn(DateTime.Now);
            m.Row.ToolTip = Describe(l);
        }
    }

    static string Describe(Limit? l) => l == null ? "unknown" : $"{Percent(l)} used" + (l.Refills is { } at ? $", refills {Local.Soon(at)}" : "");

    static string Money(double dollars) => dollars.ToString(dollars < 100 ? "$0.00" : "$0", System.Globalization.CultureInfo.InvariantCulture);
    static string Percent(Limit l) => $"{Math.Round(l.Used * 100)}%";

    /// <summary>Asked for rarely: every 10 minutes, or when the notch is opened after 3.</summary>
    async void RefreshLimits(bool now = false)
    {
        if (_askingLimits || _onStage || Power.Away() > TimeSpan.FromMinutes(15)) return;
        var maxAge = TimeSpan.FromMinutes(_open ? 3 : 10);
        var due = _crew.SelectMany(a => a.Accounts, (a, x) => (Agent: a, Account: x)).Where(d => now || Due(d.Account)).ToList();
        if (due.Count == 0) return;
        _askingLimits = true;
        foreach (var (a, x) in due)
        {
            x.LimitsAt = DateTime.Now;
            try
            {
                if (a.Accounts.Length > 1 && x.Workspace.Length == 0 && x.AskWho != null) { (x.Plan, x.Workspace) = await Task.Run(x.AskWho); NameAccounts(); }
                var got = await Task.Run(x.AskLimits);
                // One failed look shouldn't wipe a good answer; being signed out should.
                if (got.Plan.Length > 0 && x.Plan != got.Plan) { x.Plan = got.Plan; NameAccounts(); }
                if (got.Problem != "Usage not available" || x.Limits.Tightest == null) x.Limits = got;
            }
            catch (Exception ex)
            {
                Log.Write($"{a.Name} usage: {ex.Message}");
                if (x.Limits.Tightest == null) x.Limits = new(null, null, "Usage not available");
            }
            ShowCrew();
        }
        _askingLimits = false;

        bool Due(Account x)
        {
            var age = DateTime.Now - x.LimitsAt;
            bool refilled = x.Limits.Hours?.Refills < DateTime.Now || x.Limits.Week?.Refills < DateTime.Now;
            return age > maxAge || refilled && age > TimeSpan.FromMinutes(2);
        }
    }

    void OpenDetail(int i)
    {
        _picked = i;
        _detail = true;
        ShowCrew();
        Show(CrewStage, false);
        Show(CrewDetail, true);
        Motion.Enter(CrewDetail, i == 0 ? -30 : 30, 0);
    }

    void ChooseAis(object sender, RoutedEventArgs e) { Close_(); SettingsScreen.Open(_settings, AiApps.Part); }

    void CloseDetail(object sender, RoutedEventArgs e)
    {
        _detail = false;
        Show(CrewDetail, false);
        Show(CrewStage, true);
        Motion.Enter(CrewStage, 0, 14);
    }

    void OpenPicked(object sender, RoutedEventArgs e) => OpenApp(_crew[_picked]);

    void ShowSessions()
    {
        var a = _crew[_picked];
        DetailOpen.Content = "Open " + a.Name;
        SessionList.Children.Clear();
        foreach (var x in a.Now.Sessions) SessionList.Children.Add(SessionRow(x, !a.Logins || a.Accounts.Length < 2 ? "" : x.Account < 0 ? "Other" : a.Accounts[x.Account].Name));
        if (a.Now.Sessions.Count == 0) SessionList.Children.Add(new TextBlock { Text = "Nothing open right now", Foreground = (Brush)FindResource("Dim"), Margin = new Thickness(10, 8, 0, 0) });
    }

    UIElement SessionRow(Session x, string account)
    {
        bool awake = x.Mood != Mood.Idle;
        var dim = (Brush)FindResource("Dim");
        var row = new DockPanel();
        var dot = new Ellipse { Width = 7, Height = 7, Fill = Dot(x.Mood), Margin = new Thickness(0, 1, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        var state = new TextBlock { Text = Ago(x.Since), FontSize = 12, Foreground = awake ? Dot(x.Mood) : dim, MinWidth = 24, TextAlignment = TextAlignment.Right, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var whose = new TextBlock { Text = account, FontSize = 12, Foreground = dim, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(dot, Dock.Left);
        DockPanel.SetDock(state, Dock.Right);
        DockPanel.SetDock(whose, Dock.Right);
        foreach (var part in new UIElement[] { dot, state, whose }) row.Children.Add(part);
        row.Children.Add(new TextBlock { Text = x.Name, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (Brush)FindResource(awake ? "Text" : "Dim") });
        return Rounded(new() { Child = row, Padding = new Thickness(11, 7, 11, 7), Margin = new Thickness(0, 0, 0, 4), Background = awake ? Skin.Notch["Raised"] : Brushes.Transparent, ToolTip = x.Mood == Mood.Waiting ? x.Name + " needs you" : x.Name }, 10);
    }

    static string Ago(DateTimeOffset since)
    {
        if (since.ToUnixTimeMilliseconds() <= 0) return "";
        var t = DateTimeOffset.Now - since;
        return t.TotalSeconds < 60 ? $"{Math.Max(0, (int)t.TotalSeconds)}s" : t.TotalMinutes < 60 ? $"{(int)t.TotalMinutes}m" : t.TotalHours < 24 ? $"{(int)t.TotalHours}h" : $"{(int)t.TotalDays}d";
    }

    static Brush Dot(Mood m) => Skin.Notch[m switch { Mood.Working => "Working", Mood.Waiting => "Waiting", Mood.Done => "Done", _ => "Off" }];

    void OpenApp(Agent a)
    {
        foreach (var p in a.Processes.SelectMany(Process.GetProcessesByName))
            using (p)
            {
                if (p.MainWindowHandle == IntPtr.Zero) continue;
                if (Native.IsIconic(p.MainWindowHandle)) Native.ShowWindow(p.MainWindowHandle, 9);
                Native.SetForegroundWindow(p.MainWindowHandle);
                return;
            }
        // Not running, or tucked away in the tray: starting it does the right thing for both.
        Try($"Couldn't open {a.Name}", () => Say(AiApps.Launch(a.Kind!) ? $"Opening {a.Name}..." : $"Couldn't find {a.Name}"));
    }

    internal Agent[] Crew => _crew;
    internal void Detail(int i) => OpenDetail(i);
    internal int MiniFrame => _views.Count == 0 ? 0 : _views[0].Mini.Frame;
}
