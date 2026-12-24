using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace NockleApp;

/// <summary>
/// Asks GitHub once a day whether there is a newer Nockle, and says so once. Nothing about you or this PC is sent, and
/// nothing is downloaded or installed: that starts with your click, in your own browser.
/// </summary>
public static class Updates
{
    /// <summary>Where Nockle lives. Whoever shares a changed version puts their own address here.</summary>
    public const string Home = "https://github.com/DeaxTV/nockle";
    /// <summary>Always this page, whatever the answer says.</summary>
    public const string Page = Home + "/releases/latest";
    const string Question = "https://api.github.com/repos/DeaxTV/nockle/releases/latest";

    public static Version Mine { get; } = Short(Assembly.GetExecutingAssembly().GetName().Version!);
    /// <summary>Never asks at all.</summary>
    internal static bool Never = false;
    /// <summary>For the notification: its picture is that of Nockle itself.</summary>
    internal static string Sender => AppList.ExePrefix + Environment.ProcessPath;

    static bool _asking;
    static string _error = "";

    static Version Short(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <summary>The version in GitHub's answer, like "v1.2.3". Null for anything else, or for one that isn't meant for everybody.</summary>
    public static Version? Read(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String) return null;
        foreach (string not in new[] { "draft", "prerelease" }) if (r.TryGetProperty(not, out var x) && x.ValueKind == JsonValueKind.True) return null;
        return Version.TryParse(tag.GetString()!.TrimStart('v'), out var v) ? Short(v) : null;
    }

    /// <summary>A newer version, if one is known.</summary>
    public static Version? Waiting(Settings s) => s.Updates && Version.TryParse(s.Newest, out var v) && v > Mine ? v : null;

    /// <summary>Once a day, not before the first questions are answered. A clock that was set back doesn't stop it.</summary>
    public static bool Due(Settings s, DateTime now) => s.Updates && s.Welcomed && (now - s.LookedForUpdate >= TimeSpan.FromDays(1) || now < s.LookedForUpdate);

    public static async void Look(Settings s)
    {
        if (Never || _asking || !Due(s, DateTime.UtcNow)) return;
        _asking = true;
        var next = DateTime.UtcNow;
        string? newest = s.Newest;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 1 << 20 };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Nockle"); // GitHub answers nobody without a name
            using var answer = await http.GetAsync(Question);
            if (answer.StatusCode != HttpStatusCode.NotFound) // there is none yet
            {
                answer.EnsureSuccessStatusCode();
                newest = Read(await answer.Content.ReadAsStringAsync())?.ToString() ?? newest;
            }
            _error = "";
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            if (_error != ex.Message) Log.Write("Looking for a new version: " + (_error = ex.Message));
            next = next.AddHours(-23); // offline, most likely: again in an hour
        }
        (s.LookedForUpdate, s.Newest) = (next, newest);
        try { s.Save(); } catch (IOException ex) { Log.Write("Settings: " + ex.Message); }
        _asking = false;
    }
}
