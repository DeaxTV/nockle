using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace NockleApp;

/// <summary>
/// Reads what Codex notes about its own sessions, for its app, its VS Code extension and the codex command. Only the name, the
/// folder and "started" or "finished" are used, never messages, and only while Codex is running.
/// It doesn't note when it waits for an OK, so that can't be shown.
/// </summary>
public sealed class CodexWatcher(params string[] folders) : Watcher
{
    protected override TimeSpan Every => TimeSpan.FromSeconds(1.5);

    protected override Snapshot Look()
    {
        if (Running.Since("codex", "ChatGPT") is not { } since) return Snapshot.Empty;
        var all = new List<Session>();
        for (int i = 0; i < folders.Length; i++) all.AddRange(Read(folders[i], since, i));
        if (all.Count == 0) all.Add(new("none", "No open session", Mood.Idle, default));
        return new(Sorted(all));
    }

    /// <summary>The number in the file's name goes up when Codex changes how it stores things.</summary>
    static string? Newest(string folder) => !Directory.Exists(folder) ? null : new DirectoryInfo(folder).EnumerateFiles("state_*.sqlite").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;

    public static List<Session> Read(string folder, DateTime startedUtc, int account = 0)
    {
        var list = new List<Session>();
        if (Newest(folder) is not { } db) return list;
        long since = new DateTimeOffset(startedUtc, TimeSpan.Zero).ToUnixTimeMilliseconds();
        List<string[]> rows;
        using (var s = new Sqlite(db))
        {
            // Older ones don't note who started a session.
            string mine = T3Watcher.Works && s.Query("pragma table_info(threads)").Any(c => c[1] == "originator") ? "and coalesce(originator, '') <> 'T3 Code' " : "";
            rows = s.Query($"select id, rollout_path, coalesce(name, ''), cwd, updated_at_ms from threads where archived = 0 and source not like '%subagent%' and updated_at_ms >= {since} {mine}order by updated_at_ms desc limit 12");
        }
        foreach (var r in rows)
        {
            var changed = DateTimeOffset.FromUnixTimeMilliseconds(long.TryParse(r[4], out long ms) ? ms : 0);
            string log = r[1].StartsWith(@"\\?\") ? r[1][4..] : r[1];
            bool busy = false;
            if (File.Exists(log))
            {
                var written = new DateTimeOffset(File.GetLastWriteTimeUtc(log));
                if (written > changed) changed = written;
                busy = DateTimeOffset.UtcNow - written < TimeSpan.FromMinutes(30) && IsBusy(log); // a crash leaves "started" behind for good
            }
            string name = r[2].Trim().Length > 0 ? r[2].Trim() : Path.GetFileName(r[3].TrimEnd('\\', '/'));
            list.Add(new(r[0], name.Length > 0 ? name : "New session", busy ? Mood.Working : Mood.Idle, changed, account));
        }
        return list;
    }

    static readonly string[] Starts = ["\"type\":\"task_started\"", "\"type\":\"turn_started\""], Ends = ["\"type\":\"task_complete\"", "\"type\":\"turn_complete\"", "\"type\":\"turn_aborted\""];

    /// <summary>Whether the last thing noted about a turn is its start. Looks backwards, as a log can be many megabytes.</summary>
    static bool IsBusy(string log)
    {
        try
        {
            using var f = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            const int Part = 256 * 1024, Overlap = 64;
            long end = f.Length;
            var bytes = new byte[Part + Overlap];
            for (int n = 0; n < 16 && end > 0; n++)
            {
                long from = Math.Max(0, end - Part);
                f.Position = from;
                int got = f.ReadAtLeast(bytes.AsSpan(0, (int)Math.Min(bytes.Length, f.Length - from)), 1, false);
                string text = Encoding.Latin1.GetString(bytes, 0, got);
                int start = Starts.Max(s => text.LastIndexOf(s, StringComparison.Ordinal)), stop = Ends.Max(s => text.LastIndexOf(s, StringComparison.Ordinal));
                if (start >= 0 || stop >= 0) return start > stop;
                end = from;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return false;
    }
}

/// <summary>
/// Reads when each OpenCode session got busy and when it was done again. Only that, its title and what it cost are read. Its
/// database also holds keys and messages: those tables are never touched.
/// </summary>
public sealed class OpenCodeWatcher(string folder) : Watcher
{
    protected override TimeSpan Every => TimeSpan.FromSeconds(1.5);
    public static string DefaultFolder(string userHome) => Path.Combine(userHome, ".local", "share", "opencode");

    protected override Snapshot Look()
    {
        if (Running.Since("opencode-desktop", "opencode-cli", "opencode") is not { } since) return Snapshot.Empty;
        var all = Read(folder, since);
        if (all.Count == 0) all.Add(new("none", "No open session", Mood.Idle, default));
        return new(Sorted(all));
    }

    public static List<Session> Read(string folder, DateTime startedUtc)
    {
        string db = Path.Combine(folder, "opencode.db");
        if (!File.Exists(db)) return [];
        long since = new DateTimeOffset(startedUtc, TimeSpan.Zero).ToUnixTimeMilliseconds();
        using var s = new Sqlite(db);
        return [.. s.Query($"select id, title, directory, coalesce(time_busy, 0), coalesce(time_idle, 0), time_updated from session_v2 where parent_id is null and time_archived is null and max(time_updated, coalesce(time_busy, 0)) >= {since} order by time_updated desc limit 12").Select(r =>
        {
            long busy = long.Parse(r[3]), idle = long.Parse(r[4]);
            bool working = busy > idle && busy >= since; // from before it was started: a crash
            string name = r[1].Trim().Length > 0 ? r[1].Trim() : Path.GetFileName(r[2].TrimEnd('\\', '/'));
            return new Session(r[0], name, working ? Mood.Working : Mood.Idle, DateTimeOffset.FromUnixTimeMilliseconds(working ? busy : Math.Max(idle, long.Parse(r[5]))));
        })];
    }

    /// <summary>It has no limits of its own: you pay by use, or use free models. So it says what that came to.</summary>
    public static Limits Cost(string folder)
    {
        string db = Path.Combine(folder, "opencode.db");
        if (!File.Exists(db)) return new(null, null, "Nothing used yet");
        var first = DateTime.Today.AddDays(-6);
        using var s = new Sqlite(db);
        var rows = s.Query($"select time_updated, coalesce(cost, 0) from session_v2 where time_updated >= {new DateTimeOffset(first).ToUnixTimeMilliseconds()}")
            .Select(r => (Day: (int)(DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(r[0])).LocalDateTime.Date - first).TotalDays, Cost: double.Parse(r[1], System.Globalization.CultureInfo.InvariantCulture))).ToList();
        double sum = rows.Sum(r => r.Cost);
        // With free models only, the days still show how much there was to do.
        return new(null, null) { Spent = sum, Days = [.. Enumerable.Range(0, 7).Select(d => rows.Where(r => r.Day == d).Sum(r => sum > 0 ? r.Cost : 1))] };
    }
}

/// <summary>For an app that doesn't say more: whether it is open.</summary>
public sealed class OpenWatcher(params string[] processes) : Watcher
{
    protected override TimeSpan Every => TimeSpan.FromSeconds(3);
    protected override Snapshot Look() => Running.Since(processes) != null ? new([new("app", "Open", Mood.Idle, default)]) : Snapshot.Empty;
}

/// <summary>Which programs are running, not counting those this app started to ask about usage.</summary>
public static class Running
{
    static readonly Lock Gate = new();
    static ILookup<string, int> _list = Array.Empty<int>().ToLookup(_ => "");
    static long _listAt = long.MinValue / 2;

    /// <summary>Everything that runs, by name. Listing it is the costly part, so all the AI apps share one list for a moment.</summary>
    static ILookup<string, int> List()
    {
        lock (Gate)
        {
            if (Environment.TickCount64 - _listAt < 3000) return _list;
            var all = Process.GetProcesses();
            _list = all.ToLookup(p => p.ProcessName, p => p.Id, StringComparer.OrdinalIgnoreCase);
            foreach (var p in all) p.Dispose();
            _listAt = Environment.TickCount64;
            return _list;
        }
    }

    /// <summary>When the oldest one started, in UTC, or null if there is none.</summary>
    public static DateTime? Since(params string[] processes)
    {
        DateTime? first = null;
        var list = List();
        foreach (string process in processes)
        foreach (int id in list[process])
            try
            {
                using var p = Process.GetProcessById(id);
                var t = p.StartTime.ToUniversalTime();
                if (LimitsReader.IsOurs(id) || LimitsReader.AskedSince(process) is { } asked && t >= asked) continue;
                if (first is null || t < first) first = t;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { } // it just ended
        return first;
    }
}
