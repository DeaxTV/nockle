using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Media;
using Microsoft.Win32;

namespace NockleApp;

/// <summary>Finds apps by what you type.</summary>
public static class AppSearch
{
    static readonly char[] Between = [' ', '-', '.', '_', '(', ')', '+', '&', ':', '/'];

    /// <summary>Small letters without dots and accents, so "calisma" finds "Çalışma" and a Turkish i is just an i.</summary>
    public static string Fold(string s)
    {
        var b = new StringBuilder(s.Length);
        foreach (char c in s.Trim().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(c == 'ı' ? 'i' : char.ToLowerInvariant(c));
        return b.ToString();
    }

    /// <summary>How well a name fits. 0 when it doesn't at all.</summary>
    public static double Fit(AppInfo app, string typed) => Fit(app.Name, app.Target, typed);
    public static double Fit(string name, string program, string typed)
    {
        string n = Fold(name), q = Fold(typed);
        if (q.Length == 0) return 0;
        if (n == q) return 100;
        if (n.StartsWith(q)) return 80;
        string[] words = n.Split(Between, StringSplitOptions.RemoveEmptyEntries), parts = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => w.StartsWith(q))) return 65;
        if (parts.Length > 1 && parts.All(p => words.Any(w => w.StartsWith(p)))) return 60;
        if (q.Length > 1 && string.Concat(words.Select(w => w[0])).StartsWith(q)) return 50;
        if (q.Length > 1 && Fold(Path.GetFileNameWithoutExtension(program)).StartsWith(q)) return 40;
        return q.Length > 1 && n.Contains(q) ? 30 : 0;
    }

    /// <summary>Best first. Among equals the one you use most, and never an uninstaller before a real app.</summary>
    public static List<AppInfo> Find(IEnumerable<AppInfo> apps, string typed, Func<string, double> used) =>
        [.. apps.Where(a => !a.Gone).Select(a => (App: a, Fit: Fit(a, typed))).Where(x => x.Fit > 0)
            .OrderByDescending(x => x.Fit + Math.Min(14, 5 * Math.Log2(1 + used(x.App.Id))) - (IsExtra(x.App) ? 60 : 0)).ThenBy(x => x.App.Name.Length).ThenBy(x => x.App.Name).Select(x => x.App)];

    /// <summary>Uninstallers, manuals and web links that programs leave in the Start menu. They can be found, but aren't listed.</summary>
    public static bool IsExtra(AppInfo a)
    {
        string n = Fold(a.Name);
        return n.Contains("uninstall") || n.Contains("kaldir") || n.Contains("readme") || a.Id.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            || Path.GetExtension(a.Target).ToLowerInvariant() is ".txt" or ".chm" or ".html" or ".htm" or ".url" or ".pdf" or ".rtf";
    }

    static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
    static readonly string[] SystemFolders = ["{1AC14E77-", "{D65231B0-", "{F38BF404-"], Everyday = [AppList.Explorer, "Microsoft.Windows.ControlPanel"],
        Helpers = ["about ", "configure ", "check for updates", "install ", "documentation", "manual", "docs", "samples", "sample ", "tools for ", "software development kit", "cert kit", "command prompt", "get help", "telemet"];

    /// <summary>Came with Windows itself.</summary>
    public static bool IsWindows(AppInfo a) => SystemFolders.Any(f => a.Id.StartsWith(f, StringComparison.OrdinalIgnoreCase))
        || a.Id.StartsWith("Microsoft.Windows.") || a.Target.StartsWith(Windows, StringComparison.OrdinalIgnoreCase);

    /// <summary>Windows' own tools, developer kits and helpers that came with something else. They share a folder.</summary>
    public static bool IsHelper(AppInfo a)
    {
        if (Everyday.Contains(a.Id)) return false;
        string n = Fold(a.Name) + " ";
        return IsWindows(a) || a.Target.Contains("Windows Kits", StringComparison.OrdinalIgnoreCase) || Helpers.Any(n.Contains);
    }

    /// <summary>For the full screen: the few you use most and don't have in the dock, then the rest by name, and what goes in the folder.</summary>
    /// <param name="moved">What the user moved into the folder (true) or out of it (false).</param>
    public static (List<AppInfo> Shown, List<AppInfo> Other) Sort(IEnumerable<AppInfo> apps, ICollection<string> inDock, IReadOnlyDictionary<string, bool> moved, Func<string, double> used, int most)
    {
        var all = apps.Where(a => !a.Gone && !IsExtra(a)).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var other = all.Where(a => moved.TryGetValue(a.Id, out bool there) ? there : IsHelper(a) && used(a.Id) < 1).ToList();
        var rest = all.Except(other).ToList();
        var first = rest.Where(a => used(a.Id) > 0 && !inDock.Contains(a.Id)).OrderByDescending(a => used(a.Id)).Take(most).ToList();
        return ([.. first, .. rest.Except(first)], other);
    }
}

/// <summary>How much each app is used: Windows' own count, plus what was opened from here.</summary>
public static class AppUse
{
    /// <summary>One more time. All the others fade a little, so old habits don't stay on top forever.</summary>
    public static void Count(Dictionary<string, double> opened, string id)
    {
        foreach (string k in opened.Keys.ToList()) if ((opened[k] *= 0.985) < 0.05) opened.Remove(k);
        opened[id] = opened.GetValueOrDefault(id) + 1;
    }

    /// <summary>Windows keeps this for its own Start menu, with the names slightly scrambled. Without it only our own count is left.</summary>
    public static Dictionary<string, double> FromWindows(DateTime now)
    {
        var used = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist\{CEBFF5CD-ACE2-4F4F-9178-9926F41749EA}\Count");
            foreach (string name in k?.GetValueNames() ?? [])
                if (k!.GetValue(name) is byte[] { Length: >= 72 } b && Score(b, now) is > 0 and var score) used[Unscramble(name)] = score;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Log.Write("App use: " + ex.Message); }
        return used;
    }

    /// <summary>Times opened, worth half for every three weeks since the last time.</summary>
    internal static double Score(byte[] entry, DateTime now)
    {
        int times = BitConverter.ToInt32(entry, 4);
        long last = BitConverter.ToInt64(entry, 60);
        if (times <= 0 || last <= 0 || last > DateTime.MaxValue.ToFileTimeUtc()) return 0;
        return times * Math.Pow(0.5, Math.Max(0, (now - DateTime.FromFileTime(last)).TotalDays) / 21);
    }

    internal static string Unscramble(string s) => string.Concat(s.Select(c => c switch
    {
        >= 'a' and <= 'z' => (char)((c - 'a' + 13) % 26 + 'a'),
        >= 'A' and <= 'Z' => (char)((c - 'A' + 13) % 26 + 'A'),
        _ => c,
    }));
}

/// <summary>Icons for a lot of apps: loaded once, one after the other, away from the screen's thread.</summary>
public static class AppIcons
{
    static readonly ConcurrentDictionary<string, Task<ImageSource?>> _all = new(StringComparer.OrdinalIgnoreCase);
    static readonly BlockingCollection<(string Id, TaskCompletionSource<ImageSource?> Done)> _asked = [];
    static int _busy;
    /// <summary>All icons of a PC take one thread several seconds. So a few share the work, and are gone when there is none.</summary>
    const int Most = 4;

    static void Help()
    {
        if (Interlocked.Increment(ref _busy) > Most) { Interlocked.Decrement(ref _busy); return; }
        var t = new Thread(() =>
        {
            while (_asked.TryTake(out var next, 3000))
                try { next.Done.SetResult(Icons.ForApp(next.Id)); }
                catch (Exception ex) { Log.Write($"Icon of {next.Id}: {ex.Message}"); next.Done.TrySetResult(null); }
            Interlocked.Decrement(ref _busy);
            if (_asked.Count > 0) Help(); // it came in just now
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    public static Task<ImageSource?> For(string id) => For(id, id);
    /// <summary>For pictures with invented apps.</summary>
    internal static void Pretend(string id, ImageSource icon) => _all[id] = Task.FromResult<ImageSource?>(icon);

    /// <summary>One for all files of a kind. Only programs and icons have their own.</summary>
    public static async Task<ImageSource?> ForFile(string path, bool folder)
    {
        string kind = Path.GetExtension(path).ToLowerInvariant();
        string key = folder ? "kind:folder" : kind is ".exe" or ".ico" ? path : "kind:" + kind;
        var icon = await For(key, AppList.ExePrefix + path).ConfigureAwait(false);
        if (icon == null) _all.TryRemove(key, out _); // one bad file must not leave all others of its kind without
        return icon;
    }

    static Task<ImageSource?> For(string key, string id) => _all.GetOrAdd(key, _ =>
    {
        var done = new TaskCompletionSource<ImageSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _asked.Add((id, done));
        Help();
        return done.Task;
    });
}
