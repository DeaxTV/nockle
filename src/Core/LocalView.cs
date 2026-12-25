using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>The page for how times, dates and temperatures are written. Everything on it is live, and changes at once.</summary>
public sealed class LocalView : Grid
{
    readonly Settings _s;
    /// <summary>Another time than now, for pictures.</summary>
    internal static DateTime? At { get; set; }
    static DateTime Now => At ?? DateTime.Now;
    readonly DispatcherTimer _beat = new() { Interval = TimeSpan.FromMilliseconds(200) };
    readonly List<Action> _live = [];
    internal List<Choice> Choices { get; } = [];
    internal List<SettingRow> Rows { get; } = [];
    readonly List<Action> _read = [];
    readonly Action<string> _open;

    public LocalView(Settings s, Action<string> open)
    {
        (_s, _open) = (s, open);
        Width = 940;
        var top = new Grid { Height = 206 };
        for (int i = 0; i < 3; i++) top.ColumnDefinitions.Add(new());
        var month = MonthNow(27);
        SetColumn(month, 1);
        var sky = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Orientation = Orientation.Horizontal, Children =
            { new SkyArt { Sky = NockleApp.Sky.PartSun, Width = 75, Height = 56, Margin = new(0, 0, 15, 0) }, Living(() => Local.Degrees(18), 44, true) } };
        SetColumn(sky, 2);
        var (time, date) = (Living(() => Local.Time(Now, true), 46, true), Living(() => Local.ClockDate(Now), 16.5, false, 0xB0));
        time.HorizontalAlignment = date.HorizontalAlignment = HorizontalAlignment.Center;
        top.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { time, date } });
        top.Children.Add(month);
        top.Children.Add(sky);
        var head = new Border { CornerRadius = new(22), Background = StartTile.Tint(0x1A), BorderBrush = StartTile.Tint(0x2C), BorderThickness = new(1), Margin = new(0, 0, 0, 24), Child = top };
        var left = new StackPanel { Width = 456, Children = { Box("Clock", Hours), Box("Weather", Sky) } };
        var right = new StackPanel { Width = 456, Margin = new(28, 0, 0, 0), Children = { Box("Date", Dates), Box("The week starts on", Month) } };
        Children.Add(new StackPanel { Children = { head, new StackPanel { Orientation = Orientation.Horizontal, Children = { left, right } } } });
        _beat.Tick += (_, _) => Live();
        Loaded += (_, _) => _beat.Start();
        Unloaded += (_, _) => _beat.Stop();
        Read(false);
    }

    void Live() { foreach (var a in _live) a(); }
    void Set(Action how) { _s.Change(Settings.LocalChanged, how); Read(true); }
    internal void Read(bool glide)
    {
        foreach (var r in Rows) r.Read(glide);
        foreach (var a in _read) a();
        Live();
    }

    // ---------- the pieces ----------

    static TextBlock Say(string t, double size, bool strong = false, byte tint = 0xFF) => new() { Text = t, FontSize = size, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, Foreground = tint == 0xFF ? Brushes.White : StartTile.Tint(tint), VerticalAlignment = VerticalAlignment.Center };
    TextBlock Living(Func<string> what, double size, bool strong = false, byte tint = 0xFF)
    {
        var t = Say("", size, strong, tint);
        System.Windows.Documents.Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
        _live.Add(() => { string now = what(); if (t.Text != now) t.Text = now; t.Visibility = now.Length > 0 ? Visibility.Visible : Visibility.Collapsed; });
        return t;
    }

    /// <summary>A few to choose from, side by side.</summary>
    UniformRow Pills(string group, string name, Func<string> now, Action<string> set, params (string Id, Func<string> Says)[] all)
    {
        var row = new UniformRow(6) { Margin = new(0, 3, 0, 3) };
        foreach (var (id, says) in all)
        {
            var words = Say("", 13.5);
            (words.HorizontalAlignment, words.TextTrimming) = (HorizontalAlignment.Center, TextTrimming.CharacterEllipsis);
            _live.Add(() => { string t = says(); if (words.Text != t) words.Text = t; });
            var box = new Border { Height = 38, CornerRadius = new(13), BorderThickness = new(1.5), Padding = new(6, 0, 6, 1), Child = words };
            var c = new Choice(group, id, $"{name}: {says()}", box, () => Set(() => set(id)), (on, over) =>
            {
                box.Background = StartTile.Tint((byte)(on ? 0x2B : over ? 0x1C : 0x10));
                box.BorderBrush = on ? Brushes.White : Brushes.Transparent;
            });
            Choices.Add(c);
            _read.Add(() => { if (c.IsChecked == true != (now() == id)) c.Show(now() == id); });
            row.Children.Add(c);
        }
        return row;
    }
    UniformRow Pills(string group, string name, Func<string> now, Action<string> set, params (string Id, string Says)[] all) => Pills(group, name, now, set, [.. all.Select(a => (a.Id, (Func<string>)(() => a.Says)))]);

    SettingRow Switch(string name, Func<bool> read, Action<bool> set, Func<bool>? usable = null)
    {
        var r = new SettingRow(name, "", read, on => Set(() => set(on)), usable);
        Rows.Add(r);
        return r;
    }

    const string Same = "Like Windows";
    UIElement[] Hours => [Pad(Pills("hours", "Clock", () => _s.Hours, v => _s.Hours = v, ("", Same), ("12", "12 hours"), ("24", "24 hours"))),
        Switch("AM and PM", () => _s.AmPm, on => _s.AmPm = on, () => Local.Twelve), Switch("Seconds", () => _s.Seconds, on => _s.Seconds = on)];
    UIElement[] Dates
    {
        get
        {
            string Like(string order) => Local.Date(Now, new() { DateOrder = order, Weekday = false }, CultureInfo.CurrentCulture);
            (string, Func<string>) One(string id) => (id, () => Like(id));
            string now() => _s.DateOrder; void set(string v) => _s.DateOrder = v;
            return [Pad(new StackPanel { Children = { Pills("date", "Date", now, set, ("", () => Same), One("dmy"), One("mdy")), Pills("date", "Date", now, set, One("dots"), One("iso")) } }),
                Switch("Day of the week", () => _s.Weekday, on => _s.Weekday = on), Switch("Date next to the clock", () => _s.ShowDate, on => _s.ShowDate = on)];
        }
    }
    UIElement[] Month => [Pad(Pills("week", "The week starts on", () => _s.WeekStart, v => _s.WeekStart = v, ("", Same), ("mon", "Mon"), ("sun", "Sun"), ("sat", "Sat"))), Switch("Week numbers", () => _s.WeekNumbers, on => _s.WeekNumbers = on)];
    UIElement[] Sky => [Pad(Pills("degrees", "Temperature", () => _s.Degrees, v => _s.Degrees = v, ("", Same), ("c", "Celsius"), ("f", "Fahrenheit"))), CityLink()];

    static UIElement Pad(FrameworkElement e) { e.Margin = new(8, 6, 8, 4); return e; }
    internal TextBlock City { get; } = new() { FontSize = 14, Foreground = StartTile.Tint(0xA8), VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 10, 1) };
    Button CityLink()
    {
        _read.Add(() => City.Text = _s.Place?.Name ?? "None yet");
        return SettingsView.Link("City", "", City, () => _open(Extension.City));
    }
    static StackPanel List(UIElement[] all) { var l = new StackPanel(); foreach (var e in all) l.Children.Add(e); return l; }
    static StackPanel Box(string name, UIElement[] all) { var b = SettingsView.Box(name, List(all)); b.Margin = new(0, 0, 0, 16); return b; }

    /// <summary>This month, small.</summary>
    Grid MonthNow(double cell)
    {
        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _read.Add(() =>
        {
            g.Children.Clear(); g.ColumnDefinitions.Clear(); g.RowDefinitions.Clear();
            var c = CultureInfo.CurrentCulture;
            int weeks = _s.WeekNumbers ? 1 : 0;
            for (int i = 0; i < 7 + weeks; i++) g.ColumnDefinitions.Add(new() { Width = new(cell) });
            for (int i = 0; i < 7; i++) g.RowDefinitions.Add(new() { Height = new(cell * 0.86) });
            void Put(string t, int row, int column, double opacity, bool today = false)
            {
                var w = new TextBlock { Text = t, FontSize = cell * 0.4, Opacity = opacity, Foreground = Brushes.White, FontWeight = today ? FontWeights.SemiBold : FontWeights.Normal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                UIElement e = today ? new Border { Width = cell * 0.84, Height = cell * 0.84, CornerRadius = new(cell * 0.42), Background = Skin.Dark["Accent"], Child = w } : w;
                SetRow(e, row); SetColumn(e, column + weeks); g.Children.Add(e);
            }
            var first = new DateTime(Now.Year, Now.Month, 1);
            int start = (int)Local.FirstDay, before = ((int)first.DayOfWeek - start + 7) % 7;
            for (int i = 0; i < 7; i++) Put(c.DateTimeFormat.ShortestDayNames[(start + i) % 7], 0, i, 0.5);
            for (int i = 0; i < 6 * weeks; i++) Put(Local.Week(first.AddDays(i * 7 - before)).ToString(c), 1 + i, -1, 0.4);
            for (int i = 0; i < 42; i++) { var d = first.AddDays(i - before); Put(d.Day.ToString(c), 1 + i / 7, i % 7, d.Month == first.Month ? 1 : 0.28, d == Now.Date); }
        });
        return g;
    }
}
