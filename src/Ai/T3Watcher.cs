using System.IO;

namespace NockleApp;

/// <summary>
/// Reads what T3 Code notes about its chats: the title, whether one is at work and whether it waits for you. Its database also
/// holds the messages: those tables are never touched. It changes how it stores things often, so when that can't be read any
/// more, it only says that the app is open.
/// </summary>
public sealed class T3Watcher(string folder) : Watcher
{
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    static long _readAt = -1;
    string _problem = "";

    protected override TimeSpan Every => TimeSpan.FromSeconds(1.5);
    public static string DefaultFolder(string userHome) => Path.Combine(userHome, ".t3", "userdata");

    /// <summary>
    /// T3 Code lets Claude and Codex do the work, and those note the same chats too. While they can be read here, the other two
    /// leave them out, so that nothing is shown or announced twice.
    /// </summary>
    internal static bool Works { get => _readAt >= 0 && Environment.TickCount64 - _readAt < Patience.TotalMilliseconds; set => _readAt = value ? Environment.TickCount64 : -1; }

    protected override Snapshot Look()
    {
        if (Running.Since("T3 Code (Beta)", "T3 Code") is not { } since) { Works = false; return Snapshot.Empty; }
        try
        {
            var all = Read(folder, since);
            Works = true;
            if (all.Count == 0) all.Add(new("none", "No open chat", Mood.Idle, default));
            return new(Sorted(all));
        }
        catch (IOException) when (Works) { throw; } // busy for a moment: what is on screen stays
        catch (IOException ex)
        {
            if (ex.Message != _problem) Log.Write("T3 Code can't be read, so only whether it is open is shown: " + ex.Message);
            _problem = ex.Message;
            return new([new("app", "Open", Mood.Idle, default)]);
        }
    }

    public static List<Session> Read(string folder, DateTime startedUtc)
    {
        string since = startedUtc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture);
        const string T = "orchestration_v2_projection_";
        using var s = new Sqlite(Path.Combine(folder, "statev2.sqlite"));
        // The run at work, or else the last one. Helpers and side chats belong to another chat and aren't in its list either.
        return [.. s.Query($"""
            select t.thread_id, t.title, t.updated_at, coalesce(r.status, ''), coalesce(r.requested_at, ''), coalesce(r.completed_at, ''),
                coalesce((select min(q.created_at) from {T}runtime_requests q where q.thread_id = t.thread_id and q.status = 'pending' and q.kind <> 'auth_refresh' and q.created_at >= '{since}'), '')
            from {T}threads t left join {T}runs r on r.run_id = (select x.run_id from {T}runs x where x.thread_id = t.thread_id
                order by x.status in ('preparing', 'starting', 'running', 'waiting') desc, x.ordinal desc limit 1)
            where t.archived_at is null and t.deleted_at is null and t.updated_at >= '{since}'
                and t.payload_json not like '%"relationshipToParent":"subagent"%' and t.payload_json not like '%"sideChat":true%' and t.payload_json not like '%"workflowStep":true%'
            order by t.updated_at desc limit 8
            """).Select(r =>
        {
            var mood = r[6].Length > 0 ? Mood.Waiting : r[3] is "preparing" or "starting" or "running" or "waiting" ? Mood.Working : Mood.Idle;
            string at = mood switch { Mood.Waiting => r[6], Mood.Working => r[4], _ => r[5].Length > 0 ? r[5] : r[2] };
            // One you stopped yourself is not announced as finished.
            return new Session(r[0], r[1].Trim().Length > 0 ? r[1].Trim() : "New chat", mood, At(at), Helper: r[3] is "interrupted" or "cancelled" or "rolled_back", Asked: At(r[4]).ToUnixTimeMilliseconds());
        })];
    }

    static DateTimeOffset At(string iso) => DateTimeOffset.TryParse(iso, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at : DateTimeOffset.UnixEpoch;
}
