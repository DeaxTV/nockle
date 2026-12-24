using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace NockleApp;

/// <summary>Something Windows keeps for an app: a notification, or the number that the app itself wants on its icon.</summary>
/// <param name="Own">That number. Null for a notification.</param>
public readonly record struct News(string App, long At, int? Own);

/// <summary>The numbers on the icons in the dock.</summary>
public sealed class Badges
{
    readonly Dictionary<string, long> _seen = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>What came before the dock was there may long have been read.</summary>
    readonly long _start;
    List<News> _notes = [];
    bool _reading;

    public Badges(DateTime? start = null) => _start = (start ?? DateTime.Now).ToFileTime();

    /// <summary>This app is in front, so what it has told so far isn't new any more.</summary>
    public void Seen(string app, DateTime now) => _seen[app] = now.ToFileTime();

    /// <summary>Asks Windows again, in the background.</summary>
    /// <returns>Whether anything is different.</returns>
    public async Task<bool> Renew()
    {
        if (_reading) return false;
        _reading = true;
        var now = await Task.Run(ToastLog.Notes);
        _reading = false;
        return now != null && Take(now);
    }

    internal bool Take(List<News> notes)
    {
        if (notes.SequenceEqual(_notes)) return false;
        _notes = notes;
        return true;
    }

    /// <param name="titles">Of its windows. Some apps, mostly chats, put their number there: "(3) Discord".</param>
    /// <param name="cleared">Notifications up to this one were cleared in the calendar panel.</param>
    public int For(string app, string name, IEnumerable<string> titles, long cleared)
    {
        // An app that counts for itself knows best, also when it says that there is nothing.
        News? own = null;
        int news = 0;
        long since = Math.Max(Math.Max(_start, cleared), _seen.GetValueOrDefault(app));
        foreach (var n in _notes)
        {
            if (!n.App.Equals(app, StringComparison.OrdinalIgnoreCase)) continue;
            if (n.Own == null) { if (n.At > since) news++; }
            else if (own is not { } o || n.At > o.At) own = n;
        }
        if (own?.Own is { } said) return said;
        int inTitle = titles.Select(t => InTitle(t, name)).DefaultIfEmpty().Max();
        return inTitle > 0 ? inTitle : news;
    }

    /// <summary>Only right before the app's own name: a file or a page can be called "(3) something" as well.</summary>
    internal static int InTitle(string title, string name) =>
        name.Length > 0 && Regex.Match(title, @"^\((\d{1,4})\+?\)\s+(.*)$") is { Success: true } m && m.Groups[2].Value.StartsWith(name, StringComparison.OrdinalIgnoreCase) ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;

    /// <summary>Null when it is a sign instead of a number.</summary>
    internal static int? Number(string xml)
    {
        try
        {
            string? v = (string?)XDocument.Parse(xml).Root?.Attribute("value");
            return v == "none" ? 0 : int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : null;
        }
        catch (XmlException) { return null; }
    }

    public static string Text(int n) => n > 99 ? "99+" : n.ToString(CultureInfo.InvariantCulture);
}
