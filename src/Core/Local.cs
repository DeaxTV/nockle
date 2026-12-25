using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NockleApp;

/// <summary>
/// The one place where a time, a date or a temperature becomes words, in the way that was chosen in the settings. Where nothing
/// was chosen, it is as in Windows.
/// </summary>
public static partial class Local
{
    /// <summary>The choices, by the id that is saved. The first one is always "like Windows".</summary>
    public static readonly string[] AllDegrees = ["", "c", "f"], AllHours = ["", "12", "24"], AllOrders = ["", "dmy", "mdy", "dots", "iso"], AllStarts = ["", "mon", "sun", "sat"];

    /// <summary>The settings in use. They are read again each time, so a change is there at once.</summary>
    public static Settings From { get; private set; } = new();
    static CultureInfo Region => CultureInfo.CurrentCulture;

    /// <summary>Just after each full second, and only when seconds are shown.</summary>
    public static event Action Second = () => { };
    static DispatcherTimer? _second;

    public static void Use(Settings s)
    {
        From = s;
        if (_second == null)
        {
            _second = new(DispatcherPriority.Normal);
            _second.Tick += (_, _) => { if (!From.Seconds) { _second.Stop(); return; } Second(); Aim(); };
            var here = Dispatcher.CurrentDispatcher;
            // Somebody changed the region or its formats while Nockle runs.
            SystemEvents.UserPreferenceChanged += (_, e) => { if (e.Category == UserPreferenceCategory.Locale) here.BeginInvoke(() => { CultureInfo.CurrentCulture.ClearCachedData(); _country = null; }); };
        }
        Tick();
    }
    /// <summary>Seconds were switched on or off.</summary>
    public static void Tick() { if (_second == null) return; _second.Stop(); if (From.Seconds) Aim(); }
    static void Aim() { _second!.Interval = TimeSpan.FromMilliseconds(1005 - DateTime.Now.Millisecond); _second.Start(); }

    // ---------- the time ----------

    /// <summary>Whether it is a 12-hour clock, in Windows or by choice.</summary>
    public static bool Twelve => From.Hours switch { "12" => true, "24" => false, _ => Region.DateTimeFormat.ShortTimePattern.Contains('h') };

    /// <param name="seconds">For a clock, which can show them. Everything else never does.</param>
    public static string Time(DateTime at, bool seconds = false) => Time(at, From, Region, seconds);

    internal static string Time(DateTime at, Settings s, CultureInfo c, bool seconds = false)
    {
        string own = c.DateTimeFormat.ShortTimePattern;
        string how = s.Hours == "" ? own : s.Hours == "12" ? own.Contains('h') ? own : "h:mm tt" : own.Contains('H') ? own : "HH:mm";
        if (seconds && s.Seconds) how = Minutes().Replace(how, m => m.Value + (m.Groups[1].Value is { Length: > 0 } between ? between : ":") + "ss");
        if (how.Contains('h'))
        {
            if (!s.AmPm) how = Halves().Replace(how, "").Trim();
            // Regions with 24 hours often have no words for the two halves of the day.
            else if (c.DateTimeFormat.AMDesignator.Length == 0 || c.DateTimeFormat.PMDesignator.Length == 0) how = Halves().Replace(how, at.Hour < 12 ? "'AM'" : "'PM'").Replace("'AM'", " 'AM'").Replace("'PM'", " 'PM'").Trim();
        }
        return at.ToString(how, c);
    }
    [GeneratedRegex(@"([:.])?mm")] private static partial Regex Minutes();
    [GeneratedRegex(@"\s*t+\s*")] private static partial Regex Halves();

    /// <summary>For a clock that nobody can see right now: it stands still within the minute, so nothing is drawn for it.</summary>
    public static DateTime Calm(DateTime now, bool seen) => seen || !From.Seconds ? now : now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMinute));

    // ---------- the date ----------

    /// <summary>Short, for a clock. Empty when it isn't wanted there.</summary>
    public static string ClockDate(DateTime at) => From.ShowDate ? Date(at) : "";
    public static string Date(DateTime at) => Date(at, From, Region);

    internal static string Date(DateTime at, Settings s, CultureInfo c)
    {
        string how = s.DateOrder switch
        {
            "dmy" => "d MMM", "mdy" => "MMM d", "dots" => "dd'.'MM'.'yyyy", "iso" => "yyyy'-'MM'-'dd",
            _ => c.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM"),
        };
        return (s.Weekday ? at.ToString("ddd ", c) : "") + at.ToString(how, s.DateOrder is "dots" or "iso" ? CultureInfo.InvariantCulture : c);
    }

    /// <summary>When something happens within the next days, between English words.</summary>
    public static string Soon(DateTime at) => at.ToString("ddd ", CultureInfo.InvariantCulture) + Time(at);

    // ---------- the calendar ----------

    public static DayOfWeek FirstDay => From.WeekStart switch { "mon" => DayOfWeek.Monday, "sun" => DayOfWeek.Sunday, "sat" => DayOfWeek.Saturday, _ => Region.DateTimeFormat.FirstDayOfWeek };

    /// <summary>The number of the week that begins on this day.</summary>
    public static int Week(DateTime first) => Week(first, Region);
    internal static int Week(DateTime first, CultureInfo c)
    {
        if (first.DayOfWeek == DayOfWeek.Monday) return ISOWeek.GetWeekOfYear(first);
        var rule = c.DateTimeFormat.CalendarWeekRule;
        // The week with the first of January in it is the first one, and that day can be any of its seven.
        return CultureInfo.InvariantCulture.Calendar.GetWeekOfYear(rule == CalendarWeekRule.FirstDay ? first.AddDays(6) : first, rule, first.DayOfWeek);
    }

    // ---------- the temperature ----------

    static readonly HashSet<string> Fahrenheiters = ["US", "PR", "GU", "VI", "AS", "MP", "UM", "BS", "BZ", "KY", "PW", "FM", "MH", "LR"];
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetUserDefaultGeoName(StringBuilder name, int size);
    static string? _country;
    /// <summary>The country chosen in Windows. Its formats don't tell: many people write dates the American way without living there.</summary>
    static string Country { get { if (_country != null) return _country; var s = new StringBuilder(16); return _country = GetUserDefaultGeoName(s, 16) > 0 ? s.ToString() : ""; } }

    public static bool Fahrenheit => IsFahrenheit(From, Country);
    internal static bool IsFahrenheit(Settings s, string country) => s.Degrees == "f" || s.Degrees == "" && Fahrenheiters.Contains(country);

    /// <param name="celsius">As it comes from the weather service, which isn't told what was chosen.</param>
    public static string Degrees(double celsius) => Degrees(celsius, Fahrenheit);
    internal static string Degrees(double celsius, bool fahrenheit) => (int)Math.Round(fahrenheit ? celsius * 9 / 5 + 32 : celsius) + "°";
}
