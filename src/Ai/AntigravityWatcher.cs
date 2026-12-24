using System.IO;
using System.Globalization;

namespace NockleApp;

/// <summary>
/// Reads the status Antigravity keeps for each conversation, for both the app and the agy command line.
/// Only status, title and folder are read, never messages, and only while Antigravity is running.
/// </summary>
public sealed class AntigravityWatcher(string geminiHome) : Watcher
{
    static readonly (string Folder, string Process)[] Kinds = [("antigravity", "Antigravity"), ("antigravity-cli", "agy")];
    const int StepRunning = 2, StepGenerating = 8, StepWaiting = 9;

    protected override TimeSpan Every => TimeSpan.FromSeconds(1.5);
    public static string DefaultHome => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini");

    protected override Snapshot Look()
    {
        var all = new List<Session>();
        bool running = false;
        foreach (var (folder, process) in Kinds)
        {
            if (Running.Since(process) is not { } since) continue;
            running = true;
            all.AddRange(Read(Path.Combine(geminiHome, folder), since));
        }
        // Running with nothing opened yet still counts as awake, so it naps instead of being greyed out.
        if (running && all.Count == 0) all.Add(new("none", "No open conversation", Mood.Idle, default));
        return new(Sorted(all));
    }

    static IEnumerable<(string Id, string Path, DateTime Changed)> ConversationFiles(string dir)
    {
        var d = new DirectoryInfo(System.IO.Path.Combine(dir, "conversations"));
        if (!d.Exists) yield break;
        foreach (var f in d.EnumerateFiles("*.db"))
        {
            // New data lands in the -wal file first.
            var wal = new FileInfo(f.FullName + "-wal");
            var changed = wal.Exists && wal.Length > 0 && wal.LastWriteTimeUtc > f.LastWriteTimeUtc ? wal.LastWriteTimeUtc : f.LastWriteTimeUtc;
            yield return (System.IO.Path.GetFileNameWithoutExtension(f.Name), f.FullName, changed);
        }
    }

    /// <summary>
    /// Conversations touched since Antigravity started. Older ones are skipped even if they are marked as
    /// running: a crash leaves that mark behind for good.
    /// </summary>
    public static List<Session> Read(string dir, DateTime startedUtc)
    {
        var recent = ConversationFiles(dir).Where(f => f.Changed >= startedUtc).OrderByDescending(f => f.Changed).Take(12).ToList();
        var list = new List<Session>();
        string db = System.IO.Path.Combine(dir, "conversation_summaries.db");
        if (recent.Count == 0 || !File.Exists(db)) return list;

        Dictionary<string, string[]> info;
        using (var s = new Sqlite(db))
            info = s.Query("select conversation_id, title, workspace_uris, status, not_fully_idle, nesting_depth, last_user_input_time from conversation_summaries")
                .ToDictionary(r => r[0]);

        foreach (var (id, path, changed) in recent)
        {
            string[] row = info.GetValueOrDefault(id) ?? [id, "", "", "", "0", "0", ""];
            if (row[5] != "0") continue; // a helper that belongs to another conversation
            var steps = LastSteps(path);
            bool fresh = DateTime.UtcNow - changed < TimeSpan.FromMinutes(30);
            bool marked = row[3] is "CASCADE_RUN_STATUS_RUNNING" or "CASCADE_RUN_STATUS_BUSY" or "CASCADE_RUN_STATUS_CANCELING" || row[4] == "1";
            bool stepActive = steps.Count > 0 && steps[0] is StepRunning or StepGenerating;
            var mood = steps.Contains(StepWaiting) ? Mood.Waiting : fresh && (marked || stepActive) ? Mood.Working : Mood.Idle;
            var since = mood == Mood.Working && DateTimeOffset.TryParse(row[6], CultureInfo.InvariantCulture, out var asked) && asked.Year > 2000
                ? asked : new DateTimeOffset(changed);
            list.Add(new(id, Name(row[1], row[2]), mood, since));
        }
        return list;
    }

    static List<int> LastSteps(string conversation)
    {
        try
        {
            using var s = new Sqlite(conversation);
            return [.. s.Query("select status from steps order by idx desc limit 5").Select(r => int.Parse(r[0]))];
        }
        catch (IOException) { return []; } // locked for a moment: the summary still has a status
    }

    static string Name(string title, string workspaces)
    {
        if (title.Trim().Length > 0) return title.Trim();
        // looks like ["file:///c%3A/Users/me/project"]
        string first = workspaces.Split('"').ElementAtOrDefault(1) ?? "";
        string folder = Uri.UnescapeDataString(first).TrimEnd('/').Split('/').Last();
        return folder.Length > 0 ? folder : "New conversation";
    }
}
