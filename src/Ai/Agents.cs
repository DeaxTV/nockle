namespace NockleApp;

public enum Mood { Off, Idle, Working, Waiting, Done }
public enum Look { Crab, Floater, Cloud, Robot, Ghost, Cat }

/// <param name="Account">Which of the agent's accounts it runs under, or -1 for one that isn't signed in here.</param>
/// <param name="Workspace">The workspace the app says it belongs to, if known.</param>
/// <param name="Helper">Started by a program, or stopped by you, so nobody waits for its end.</param>
/// <param name="Asked">When you last wrote to it, if known.</param>
public record Session(string Id, string Name, Mood Mood, DateTimeOffset Since, int Account = 0, string Workspace = "", bool Helper = false, long Asked = 0);
/// <param name="Active">The workspace its app is switched to, if known.</param>
public record Snapshot(IReadOnlyList<Session> Sessions, string Active = "")
{
    public static readonly Snapshot Empty = new([]);
}

/// <summary>Something that can say what an AI is doing right now. To add another AI, write one of these.</summary>
public abstract class Watcher : IDisposable
{
    readonly CancellationTokenSource _stop = new();
    protected virtual TimeSpan Every => TimeSpan.FromSeconds(1);

    /// <summary>Called over and over on a background thread. Must only ever read.</summary>
    protected abstract Snapshot Look();

    public void Start(Action<Snapshot> changed) => Task.Run(async () =>
    {
        string lastError = "";
        while (!_stop.IsCancellationRequested)
        {
            try { changed(Look()); lastError = ""; }
            catch (Exception ex)
            {
                if (ex.Message != lastError) Log.Write($"{GetType().Name}: {ex}");
                lastError = ex.Message;
            }
            try { await Task.Delay(Every, _stop.Token); } catch (OperationCanceledException) { }
        }
    });

    protected static List<Session> Sorted(IEnumerable<Session> s) =>
        [.. s.OrderBy(x => x.Mood switch { Mood.Waiting => 0, Mood.Working => 1, _ => 2 }).ThenByDescending(x => x.Since)];

    public void Dispose() => _stop.Cancel();
}

/// <summary>One login of one AI, or one group of models, with its own limits.</summary>
public sealed class Account(string id, Func<Limits> askLimits, Func<(string Plan, string Workspace)>? askWho = null)
{
    public string Id => id;
    /// <summary>The plan, until you type a name of your own.</summary>
    public string Name { get; set; } = "";
    public string Plan { get; set; } = "";
    public Func<Limits> AskLimits => askLimits;
    public string Workspace { get; set; } = "";
    public Func<(string Plan, string Workspace)>? AskWho => askWho;
    public Limits Limits { get; set; } = Limits.Unknown;
    public DateTime LimitsAt { get; set; }
}

/// <summary>One member of the crew: what it's called, how it looks and what it's up to.</summary>
public sealed class Agent(string name, Look look, string[] processes, Watcher watcher, params Account[] accounts)
{
    public Account[] Accounts => accounts;
    /// <summary>False when the accounts are really model groups, which sessions can't be matched to.</summary>
    public bool Logins { get; init; } = true;
    public AiKind? Kind { get; init; }
    /// <summary>The colour of its character, or null for one that has its own.</summary>
    public System.Windows.Media.Color? Tint { get; init; }
    /// <summary>It has no limits, so the time you use it is counted instead.</summary>
    public bool Basic => accounts.Length == 0;
    /// <summary>It only tells whether it is open.</summary>
    public bool OnlyOpen => Basic && Kind?.Chats != true;
    /// <summary>Its name in the Start menu's app list, for opening it.</summary>
    public string AppId { get; init; } = "";
    /// <summary>The account its app is switched to, or -1.</summary>
    public int Active { get; private set; } = -1;
    public string Name => name;
    public Look Look => look;
    public string[] Processes => processes;
    public Watcher Watcher => watcher;
    public Snapshot Now { get; private set; } = Snapshot.Empty;
    public string DoneName { get; private set; } = "";
    DateTime _doneUntil;
    /// <summary>What the screen shows of it at the moment.</summary>
    public string Shown { get; set; } = "";
    Dictionary<string, Mood> _last = [];
    /// <summary>
    /// Stopped working, and when. Between two steps, or while it answers something on the side, an AI can look finished for a
    /// moment. Only one that stays quiet for a while is, and until then it still counts as working.
    /// </summary>
    readonly Dictionary<string, DateTime> _stopped = [];
    internal static TimeSpan Quiet { get; set; } = TimeSpan.FromSeconds(4);
    (string Id, DateTime At, long Asked) _told;

    public int Count(Mood m) => Now.Sessions.Count(x => x.Mood == m);
    public Mood Mood => Count(Mood.Waiting) > 0 ? Mood.Waiting : DateTime.Now < _doneUntil ? Mood.Done
        : Count(Mood.Working) > 0 ? Mood.Working : Now.Sessions.Count > 0 ? Mood.Idle : Mood.Off;

    /// <summary>The app's own answer wins over the folder a session runs from.</summary>
    Session Place(Session x)
    {
        if (!Logins) return x with { Account = -1 };
        // Until every account has said who it is, "none of them" can't be told from "not known yet".
        if (x.Workspace.Length == 0 || accounts.Any(a => a.Workspace.Length == 0)) return x;
        return x with { Account = Array.FindIndex(accounts, a => a.Workspace.Equals(x.Workspace, StringComparison.OrdinalIgnoreCase)) };
    }

    public void Update(Snapshot s, DateTime? at = null)
    {
        var now = at ?? DateTime.Now;
        s = s with { Sessions = [.. s.Sessions.Select(Place)] };
        int active = s.Active.Length == 0 ? -1 : Array.FindIndex(accounts, a => a.Workspace.Equals(s.Active, StringComparison.OrdinalIgnoreCase));
        if (active != Active && active >= 0) accounts[active].LimitsAt = default; // just switched: fetch fresh numbers
        Active = active;
        foreach (var x in s.Sessions)
        {
            if (x.Mood != Mood.Idle)
            {
                _stopped.Remove(x.Id);
                if (x.Id == _told.Id && x.Asked != 0 && x.Asked == _told.Asked && _last.GetValueOrDefault(x.Id) == Mood.Idle)
                    Log.Write($"{name}: at work again {(now - _told.At).TotalSeconds:0} s after it was called finished, and nobody had written to it");
                continue;
            }
            if (_last.GetValueOrDefault(x.Id) == Mood.Working && !x.Helper) _stopped[x.Id] = now;
            if (!_stopped.TryGetValue(x.Id, out var since) || now - since < Quiet) continue;
            _stopped.Remove(x.Id);
            _doneUntil = now.AddSeconds(6);
            DoneName = x.Name;
            _told = (x.Id, now, x.Asked);
        }
        _last = s.Sessions.GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().Mood);
        foreach (string gone in _stopped.Keys.Where(id => !_last.ContainsKey(id)).ToList()) _stopped.Remove(gone);
        Now = s with { Sessions = [.. s.Sessions.Select(x => _stopped.ContainsKey(x.Id) ? x with { Mood = Mood.Working } : x)] };
    }

    public string Headline
    {
        get
        {
            int busy = Count(Mood.Working), waiting = Count(Mood.Waiting);
            return Mood switch
            {
                Mood.Waiting => waiting == 1 ? $"{name} needs you" : $"{waiting} sessions need you",
                Mood.Done => "Just finished one",
                Mood.Working => busy == 1 ? "Working on 1 session" : $"Working on {busy} sessions",
                Mood.Idle => "Napping until you need it",
                _ => $"{name} isn't running",
            };
        }
    }

    public string Word => Mood switch
    {
        Mood.Waiting => "Needs you", Mood.Done => "Finished", Mood.Working => "Working", Mood.Idle => OnlyOpen ? "Open" : "Idle", _ => "Not running",
    };
}
