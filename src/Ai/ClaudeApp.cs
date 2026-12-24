using System.IO;
using System.Text.Json;

namespace NockleApp;

/// <summary>
/// What the Claude app itself notes down about accounts. Two things, neither with any login data in it:
/// the folder each session is filed in, claude-code-sessions/(login)/(workspace)/(session).json, whose contents
/// are never read, and plan-usage-history.json, where a line with the current workspace is added on every switch.
/// Neither is documented. If they ever move, both answers become "" and only this extra matching stops.
/// </summary>
public sealed class ClaudeApp(params string[] roots)
{
    readonly Dictionary<string, string> _known = [];
    readonly Dictionary<string, DateTime> _missing = [];

    public static ClaudeApp Installed() => new([.. Find()]);

    static IEnumerable<string> Find()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        IEnumerable<string> places =
        [
            Path.Combine(roaming, "Claude"),
            .. Inside(Path.Combine(local, "Claude-Data"), "claude*"),
            .. Inside(Path.Combine(local, "Packages"), "Claude_*").Select(p => Path.Combine(p, "LocalCache", "Roaming", "Claude")),
        ];
        return places.Select(p => Path.Combine(p, "claude-code-sessions")).Where(Directory.Exists);
    }

    static string[] Inside(string dir, string pattern) => Directory.Exists(dir) ? Directory.GetDirectories(dir, pattern) : [];

    DateTime _read;
    string _active = "";

    /// <summary>The workspace the app is switched to right now, or "" if that can't be told.</summary>
    public string Active()
    {
        var files = roots.Select(r => new FileInfo(Path.Combine(Path.GetDirectoryName(r)!, "plan-usage-history.json"))).Where(f => f.Exists).ToList();
        if (files.Count == 0) return "";
        var changed = files.Max(f => f.LastWriteTimeUtc);
        if (changed == _read) return _active;
        long newest = 0;
        string active = "";
        try
        {
            foreach (var f in files)
            {
                using var s = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var doc = JsonDocument.Parse(s);
                foreach (var x in doc.RootElement.GetProperty("samples").EnumerateArray())
                    if (x.GetProperty("t").GetInt64() is var t && t > newest) (newest, active) = (t, x.GetProperty("org").GetString() ?? "");
            }
            (_read, _active) = (changed, active);
        }
        catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            // Caught mid-write: the next look, a second later, gets it.
        }
        return _active;
    }

    /// <summary>The workspace a session was started in, or "" when the app doesn't know it.</summary>
    public string Workspace(string session)
    {
        if (_known.TryGetValue(session, out var org)) return org;
        // Only a plain name can be a session, never something that points elsewhere.
        if (session.Length is 0 or > 80 || !session.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return "";
        if (_missing.TryGetValue(session, out var tried) && DateTime.UtcNow - tried < TimeSpan.FromSeconds(20)) return "";
        foreach (string root in roots)
            foreach (string login in Inside(root, "*"))
                foreach (string workspace in Inside(login, "*"))
                    if (File.Exists(Path.Combine(workspace, session + ".json"))) return _known[session] = Path.GetFileName(workspace);
        _missing[session] = DateTime.UtcNow;
        return "";
    }
}
