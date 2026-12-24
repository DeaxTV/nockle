using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>Four little bars that dance while music plays.</summary>
public sealed class EqBars : FrameworkElement
{
    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromMilliseconds(130) };
    int _frame;
    bool _playing;
    Brush _fill = Brushes.White;
    public Brush Fill { get => _fill; set { _fill = value; InvalidateVisual(); } }
    public bool Playing { get => _playing; set { _playing = value; Update(); InvalidateVisual(); } }

    public EqBars()
    {
        _t.Tick += (_, _) => { _frame++; InvalidateVisual(); };
        IsVisibleChanged += (_, _) => Update();
    }
    void Update() { _t.Interval = TimeSpan.FromMilliseconds(130 * Motion.Slow); _t.IsEnabled = _playing && IsVisible; }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth / 5.5, h = ActualHeight;
        for (int i = 0; i < 4; i++)
        {
            double level = _playing ? 0.35 + 0.65 * Math.Abs(Math.Sin(_frame * (0.55 + i * 0.13) + i * 1.7)) : 0.25;
            dc.DrawRoundedRectangle(_fill, null, new Rect(i * w * 1.5, h * (1 - level) / 2, w, h * level), w / 2, w / 2);
        }
    }
}

/// <summary>How much is used: blue, orange from 75%, red from 90%.</summary>
public sealed class UsedBar : FrameworkElement
{
    static readonly Brush Track = new SolidColorBrush(Color.FromArgb(0x24, 255, 255, 255));
    Limit? _limit;
    public Limit? Limit { get => _limit; set { if (_limit == value) return; _limit = value; InvalidateVisual(); } }

    public static Color Colour(double used) => used >= 0.8999 ? Color.FromRgb(0xF2, 0x5F, 0x5C) : used >= 0.7499 ? Color.FromRgb(0xF5, 0x9E, 0x42) : Color.FromRgb(0x5A, 0x9F, 0xF5);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRoundedRectangle(Track, null, new Rect(0, 0, w, h), h / 2, h / 2);
        if (_limit is { Used: > 0.005 } l) dc.DrawRoundedRectangle(new SolidColorBrush(Colour(l.Used)), null, new Rect(0, 0, Math.Max(h, w * l.Used), h), h / 2, h / 2);
    }
}

/// <summary>One account's limits at a glance: the 5 hours outside, the week inside.</summary>
public sealed class UsedDial : FrameworkElement
{
    const double Line = 7, Space = 3;
    /// <summary>0 to 1 while the rings fill up as the page opens.</summary>
    public static readonly DependencyProperty SweepProperty = DependencyProperty.Register(nameof(Sweep), typeof(double), typeof(UsedDial), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Sweep { get => (double)GetValue(SweepProperty); set => SetValue(SweepProperty, value); }
    Limits _limits = Limits.Unknown;
    public Limits Limits { get => _limits; set { if (_limits == value) return; _limits = value; InvalidateVisual(); } }

    protected override void OnRender(DrawingContext dc)
    {
        double r = (Math.Min(ActualWidth, ActualHeight) - Line) / 2;
        // A plan with a single limit has a single ring, not an empty one around it.
        if (_limits.Hours == null != (_limits.Week == null)) { Draw(dc, r, _limits.Tightest); return; }
        Draw(dc, r, _limits.Hours);
        Draw(dc, r - Line - Space, _limits.Week);
    }

    void Draw(DrawingContext dc, double r, Limit? l)
    {
        if (r <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        var colour = l == null ? Colors.White : UsedBar.Colour(l.Used);
        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(l == null ? (byte)0x14 : (byte)0x26, colour.R, colour.G, colour.B)), Line), c, r, r);
        double v = Math.Clamp((l?.Used ?? 0) * Sweep, 0, 0.9999), a = v * 2 * Math.PI;
        if (v < 0.005) return;
        var g = new StreamGeometry();
        using (var x = g.Open())
        {
            x.BeginFigure(new Point(c.X, c.Y - r), false, false);
            x.ArcTo(new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a)), new Size(r, r), 0, a > Math.PI, SweepDirection.Clockwise, true, false);
        }
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(colour), Line) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
    }
}

/// <summary>The last 7 days as small columns, today at the right.</summary>
public sealed class WeekBars : FrameworkElement
{
    public static readonly DependencyProperty SweepProperty = DependencyProperty.Register(nameof(Sweep), typeof(double), typeof(WeekBars), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>0 to 1 while they grow as the page opens.</summary>
    public double Sweep { get => (double)GetValue(SweepProperty); set => SetValue(SweepProperty, value); }
    double[] _days = new double[7];
    public double[] Days { get => _days; set { if (value.Length != 7) value = new double[7]; if (_days.SequenceEqual(value)) return; _days = value; InvalidateVisual(); } }
    /// <summary>With the first letter of each day below.</summary>
    public bool Letters { get; init; }

    public WeekBars() => IsVisibleChanged += (_, _) => { if (IsVisible) Motion.To(this, SweepProperty, 1, 900, 0.8, 60, 0); };

    protected override void OnRender(DrawingContext dc)
    {
        double below = Letters ? 19 : 0, high = ActualHeight - below, step = ActualWidth / 7, wide = Math.Min(step * 0.62, 16), most = _days.Max();
        var colour = UsedBar.Colour(0);
        for (int i = 0; i < 7; i++)
        {
            double x = step * (i + 0.5) - wide / 2, share = most > 0 ? _days[i] / most : 0, h = share > 0 ? Math.Max(wide, high * share * Sweep) : wide * 0.5;
            // A day without any is a small mark, so that the week can still be counted.
            var fill = new SolidColorBrush(share <= 0 ? Color.FromArgb(0x24, 255, 255, 255) : Color.FromArgb(i == 6 ? (byte)0xFF : (byte)0x96, colour.R, colour.G, colour.B));
            double round = Math.Min(wide, h) / 2;
            dc.DrawRoundedRectangle(fill, null, new Rect(x, high - Math.Min(h, high), wide, Math.Min(h, high)), round, round);
            if (!Letters) continue;
            string day = DateTime.Today.AddDays(i - 6).ToString("ddd", System.Globalization.CultureInfo.InvariantCulture)[..1];
            var t = new FormattedText(day, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new("Segoe UI Variable Text, Segoe UI"), 11, new SolidColorBrush(Color.FromArgb(i == 6 ? (byte)0xFF : (byte)0x8C, 255, 255, 255)), VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(t, new(x + wide / 2 - t.Width / 2, high + 5));
        }
    }
}

/// <summary>A progress ring.</summary>
public sealed class Ring : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(Ring), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Value { get => (double)GetValue(ValueProperty); set { if (Math.Abs(Value - value) >= 0.0005) SetValue(ValueProperty, value); } }
    public double Thickness { get; set; } = 3;
    public Brush Fill { get; set; } = Brushes.White;
    static readonly Brush Track = new SolidColorBrush(Color.FromArgb(0x28, 255, 255, 255));

    protected override void OnRender(DrawingContext dc)
    {
        double r = (Math.Min(ActualWidth, ActualHeight) - Thickness) / 2;
        if (r <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(null, new Pen(Track, Thickness), c, r, r);
        double v = Math.Clamp(Value, 0, 0.9999);
        if (v <= 0.001) return;
        double a = v * 2 * Math.PI;
        var g = new StreamGeometry();
        using (var x = g.Open())
        {
            x.BeginFigure(new Point(c.X, c.Y - r), false, false);
            x.ArcTo(new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a)), new Size(r, r), 0, a > Math.PI, SweepDirection.Clockwise, true, false);
        }
        dc.DrawGeometry(null, new Pen(Fill, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
    }
}

/// <summary>Numbers that change one by one: the old digit falls out, the new one comes in from above.</summary>
public sealed class RollText : StackPanel
{
    string _text = "";
    public RollText() => Orientation = Orientation.Horizontal;
    public string Text
    {
        get => _text;
        set
        {
            if (value == _text) return;
            // Only a number of the same length rolls; anything else is a new text.
            bool rolls = value.Length == _text.Length && IsVisible && char.IsAsciiDigit(value[0]) && char.IsAsciiDigit(_text[0]);
            if (!rolls) Children.Clear();
            for (int i = 0; i < value.Length; i++)
            {
                if (!rolls) { Children.Add(new Grid { Children = { new TextBlock { Text = value[i..(i + 1)] } } }); continue; }
                if (value[i] == _text[i]) continue;
                var cell = (Grid)Children[i];
                while (cell.Children.Count > 1) cell.Children.RemoveAt(0);
                var old = (TextBlock)cell.Children[0];
                var next = new TextBlock { Text = value[i..(i + 1)], Opacity = 0, RenderTransform = new TranslateTransform() };
                cell.Children.Add(next);
                if (old.RenderTransform is not TranslateTransform { IsFrozen: false }) old.RenderTransform = new TranslateTransform();
                Motion.To((TranslateTransform)old.RenderTransform, TranslateTransform.YProperty, 11, 260);
                Motion.Fade(old, 0, 150, then: () => { if (cell.Children.Count > 1) cell.Children.Remove(old); });
                Motion.To((TranslateTransform)next.RenderTransform, TranslateTransform.YProperty, 0, 340, 0.72, 0, -11);
                Motion.Fade(next, 1, 180);
            }
            _text = value;
        }
    }
}

public sealed class Countdown
{
    DateTime _end;
    TimeSpan _total;
    public bool Running { get; private set; }
    public TimeSpan Left => Running && _end > DateTime.UtcNow ? _end - DateTime.UtcNow : TimeSpan.Zero;
    public double Fraction => Running ? Left / _total : 0;
    /// <summary>Rounded up, so a 5 minute timer starts at 5:00 and ends exactly at 0:00.</summary>
    public string Text { get { int s = (int)Math.Ceiling(Left.TotalSeconds); return s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}"; } }

    public void Start(TimeSpan t) { _total = t; _end = DateTime.UtcNow + t; Running = true; }
    public void Stop() => Running = false;
    /// <summary>True exactly once, when the time is up.</summary>
    public bool JustFinished() { if (!Running || Left > TimeSpan.Zero) return false; Running = false; return true; }
}

public sealed class Settings
{
    /// <summary>Parts that are switched off: the AI apps, music, the shelf, the notes. A part that is off does nothing at all.</summary>
    public HashSet<string> Off { get; set; } = [];
    public bool Has(string part) => !Off.Contains(part);
    public void Turn(string part, bool on) { if (on) Off.Remove(part); else Off.Add(part); }
    /// <summary>How you set up each AI app, the programs you added, and extra accounts you took out of Nockle.</summary>
    public Dictionary<string, AiSetup> Ais { get; set; } = [];
    public List<OwnAi> OwnAis { get; set; } = [];
    /// <summary>Said through Changed when anything about the AI apps was.</summary>
    public const string AisChanged = "Ais";
    public HashSet<string> HiddenAccounts { get; set; } = [];
    /// <summary>The AI apps in your own order. Empty until you move one.</summary>
    public List<string> AiOrder { get; set; } = [];
    public bool Screenshots { get; set; } = true;
    /// <summary>Remember the last things you copied, until Nockle closes.</summary>
    public bool Copies { get; set; } = true;
    /// <summary>What is on the Home page, left to right.</summary>
    public List<string> Home { get; set; } = ["music", "crew", "weather"];
    public Place? Place { get; set; }
    public bool Dock { get; set; } = true;
    /// <summary>Slide the dock away while a window needs the space. Otherwise room is kept for it.</summary>
    public bool DockHides { get; set; } = true;
    /// <summary>The Windows key opens our Start, while the dock is on.</summary>
    public bool WinKey { get; set; } = true;
    /// <summary>Alt+Tab shows our own screen, while the dock is on.</summary>
    public bool AltTab { get; set; } = true;
    /// <summary>Show on each icon in the dock how much is new.</summary>
    public bool Badges { get; set; } = true;
    /// <summary>Show the time, network, sound and battery in a bar along the top instead of at the end of the dock.</summary>
    public bool TopBar { get; set; }
    /// <summary>The same as DockHides for the top bar, which comes back when the mouse is pushed against the top of the screen.</summary>
    public bool BarHides { get; set; } = true;
    /// <summary>Show the volume, the brightness and notifications in the notch instead of in Windows' own pop-ups.</summary>
    public bool NotchAlerts { get; set; } = true;
    /// <summary>Ask GitHub once a day whether there is a newer Nockle.</summary>
    public bool Updates { get; set; } = true;
    public DateTime LookedForUpdate { get; set; }
    /// <summary>The newest version there is, and the one you were told about.</summary>
    public string? Newest { get; set; }
    public string? ToldAbout { get; set; }
    /// <summary>Everything is made of glass instead of black.</summary>
    public bool Glass { get; set; }
    /// <summary>The notch floats a little below the top of the screen instead of hanging from it.</summary>
    public bool Floating { get; set; }
    /// <summary>Which screen the notch and the dock are on. Null for Windows' main one.</summary>
    public string? Screen { get; set; }
    /// <summary>Notifications up to this one were cleared from the calendar panel.</summary>
    public long ToastsCleared { get; set; }
    /// <summary>Apps kept in the dock, left to right. Null until the first start, which copies the taskbar's.</summary>
    public List<string>? DockApps { get; set; }
    /// <summary>Folders kept in the dock. Null until you change them, which means Downloads.</summary>
    public List<string>? DockFolders { get; set; }
    /// <summary>How often apps were opened from the dock and from Start, the older the less it counts.</summary>
    public Dictionary<string, double> Opened { get; set; } = [];
    /// <summary>Apps you moved into the "Other" folder of Start (true) or out of it (false).</summary>
    public Dictionary<string, bool> Other { get; set; } = [];
    /// <summary>How the taskbar was set before the dock hid it. Null when there is nothing to put back.</summary>
    public int? TaskbarBefore { get; set; }
    /// <summary>Your own names for accounts.</summary>
    public Dictionary<string, string> Names { get; set; } = [];

    /// <summary>The questions of the first start were answered. Anyone with settings from before has no need for them.</summary>
    public bool Welcomed { get; set; } = true;

    /// <summary>For somebody new, until they have chosen: only the notch, and nothing that watches other apps.</summary>
    public static Settings First() => new() { Welcomed = false, Off = [AiApps.Part], Dock = false, NotchAlerts = false, Copies = false, WinKey = false, AltTab = false };
    public static bool Missing => !File.Exists(FilePath);

    static string FilePath => Paths.File("settings.json");
    public static Settings Load()
    {
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception ex) { Log.Write("Settings: " + ex.Message); }
        return new();
    }
    public void Save() => File.WriteAllText(FilePath, JsonSerializer.Serialize(this));

    /// <summary>Says which one was changed, so that whoever it is for can act on it at once.</summary>
    public event Action<string>? Changed;
    public void Change(string name, Action how)
    {
        how();
        try { Save(); } catch (IOException ex) { Log.Write("Settings: " + ex.Message); }
        Changed?.Invoke(name);
    }
}

/// <summary>Notices new files in the Windows Screenshots folder (Win+PrtSc and Snipping Tool save there).</summary>
public sealed class ScreenshotWatcher : IDisposable
{
    readonly FileSystemWatcher? _w;

    public ScreenshotWatcher(Action<string> taken)
    {
        var id = new Guid("b7bede81-df94-4682-a7d8-57a52620b86f"); // FOLDERID_Screenshots
        if (SHGetKnownFolderPath(ref id, 0, 0, out string dir) != 0 || !Directory.Exists(dir)) return;
        _w = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.FileName };
        _w.Created += async (_, e) =>
        {
            if (!Shelf.IsImage(e.FullPath)) return;
            await Task.Delay(500); // let Windows finish writing it
            if (File.Exists(e.FullPath)) taken(e.FullPath);
        };
        _w.EnableRaisingEvents = true;
    }
    public void Dispose() => _w?.Dispose();
    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid id, uint f, nint token, [MarshalAs(UnmanagedType.LPWStr)] out string path);
}

static class Power
{
    [StructLayout(LayoutKind.Sequential)] struct STATUS { public byte Ac, Flag, Percent, Saver; public int Left, Full; }
    [StructLayout(LayoutKind.Sequential)] struct LASTINPUT { public uint Size, Time; }
    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out STATUS s);
    [DllImport("kernel32.dll")] static extern uint GetTickCount();
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUT l);

    /// <summary>How long the battery will last, once Windows has worked it out.</summary>
    public static TimeSpan? Left() => GetSystemPowerStatus(out var s) && s.Left > 0 ? TimeSpan.FromSeconds(s.Left) : null;

    /// <summary>Null on a PC without a battery.</summary>
    public static (int Percent, bool Plugged)? Battery() =>
        GetSystemPowerStatus(out var s) && (s.Flag & 128) == 0 && s.Percent <= 100 ? (s.Percent, s.Ac == 1) : null;

    /// <summary>
    /// Compared against GetTickCount on purpose. Environment.TickCount leaves out time the PC spent asleep,
    /// the last-input time doesn't, and mixing the two once made the app think everyone had left for 45 days.
    /// </summary>
    public static TimeSpan Away()
    {
        var l = new LASTINPUT { Size = 8 };
        return GetLastInputInfo(ref l) ? TimeSpan.FromMilliseconds(unchecked(GetTickCount() - l.Time)) : TimeSpan.Zero;
    }
}
