using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NockleApp;

/// <summary>One plan limit: how much is left (0 to 1) and when it refills.</summary>
public record Limit(double Left, DateTime? Refills = null)
{
    public double Used => 1 - Left;

    /// <summary>"40m", "1h 5m" or "4d": short enough to sit next to a bar.</summary>
    public string RefillsIn(DateTime now)
    {
        if (Refills is not { } at) return "";
        var t = at - now;
        return t <= TimeSpan.Zero ? "now" : t.TotalHours < 1 ? $"{t.Minutes + 1}m" : t.TotalDays < 1 ? $"{(int)t.TotalHours}h {t.Minutes}m" : $"{(int)t.TotalDays}d";
    }
}
public record Limits(Limit? Hours, Limit? Week, string Problem = "")
{
    public const string SignedOut = "Sign in to see usage";
    public static readonly Limits Unknown = new(null, null);
    /// <summary>What the two are called: not every plan counts by 5 hours and by week.</summary>
    public string HoursName { get; init; } = "5 h";
    public string WeekName { get; init; } = "Week";
    /// <summary>The plan's name, if the answer had it.</summary>
    public string Plan { get; init; } = "";
    /// <summary>Dollars in the last 7 days, for one that is paid by use instead of having limits.</summary>
    public double? Spent { get; init; }
    /// <summary>The same day by day, today last.</summary>
    public double[] Days { get; init; } = [];
    /// <summary>The one that will stop you first.</summary>
    public Limit? Tightest => Hours == null ? Week : Week == null || Hours.Left <= Week.Left ? Hours : Week;
}

/// <summary>
/// Asks each tool's own usage command, the way you would in a terminal. Those commands spend no tokens.
/// This app never sees a login: if a tool is signed out, it just says so.
/// </summary>
public static partial class LimitsReader
{
    static readonly HashSet<int> Ours = [];
    /// <summary>True for a process this app started to ask about usage, which shouldn't count as "running".</summary>
    public static bool IsOurs(int pid) { lock (Ours) return Ours.Contains(pid); }

    static readonly Dictionary<string, DateTime> Asked = [];
    /// <summary>When a tool was started to ask about usage, while it still runs. It may start more of itself, which don't count either.</summary>
    public static DateTime? AskedSince(string process) { lock (Ours) return Asked.TryGetValue(process.ToLowerInvariant(), out var at) ? at : null; }

    static bool _claudeCosts;

    static string ClaudeExe => AiApps.FindCommand("claude") ?? "";

    /// <param name="folder">The account's own folder, or null for the normal one.</param>
    public static Limits Claude(string? folder = null)
    {
        if (_claudeCosts) return new(null, null, "Usage not available");
        return !File.Exists(ClaudeExe) ? new(null, null, "Needs the claude command") :
            ParseClaude(Run(ClaudeExe, "CLAUDE_CONFIG_DIR", folder, "-p", "/usage", "--output-format", "json", "--no-session-persistence", "--safe-mode", "--strict-mcp-config", "--max-budget-usd", "0.01"));
    }

    /// <summary>"Pro", "Team" or "Max" for naming an account, and its workspace id for matching sessions. The email in the same answer is not read.</summary>
    public static (string Plan, string Workspace) ClaudeWho(string? folder) => File.Exists(ClaudeExe) ? ParseWho(Run(ClaudeExe, "CLAUDE_CONFIG_DIR", folder, "auth", "status")) : ("", "");

    public static (string Plan, string Workspace) ParseWho(string json)
    {
        using var doc = JsonDocument.Parse(json);
        string Get(string key) => doc.RootElement.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()! : "";
        string plan = Get("subscriptionType"), stored = Get("storedLoginOrganizationUuid");
        return (plan.Length == 0 ? "" : char.ToUpperInvariant(plan[0]) + plan[1..], stored.Length > 0 ? stored : Get("orgId"));
    }

    static (DateTime At, Limits Gemini, Limits Others) _antigravity;

    /// <summary>Gemini has its own limits; Claude and GPT share the other ones. One question answers for both.</summary>
    public static Limits Antigravity(bool gemini)
    {
        if (AiApps.FindCommand("agy") is not { } exe) return new(null, null, "Needs the agy command");
        if (DateTime.Now - _antigravity.At > TimeSpan.FromMinutes(1))
        {
            var (g, o) = ParseAntigravity(Run(exe, "", null, "usage", "--json"));
            _antigravity = (DateTime.Now, g, o);
        }
        return gemini ? _antigravity.Gemini : _antigravity.Others;
    }

    /// <summary>Reads lines such as "Current session: 34% used · 2h 10m of 5h · resets Dec 23, 2am (Europe/Lisbon)".</summary>
    public static Limits ParseClaude(string json)
    {
        using var doc = JsonDocument.Parse(json);
        // The command is free. If a future version ever treats it as a question for the model, stop asking.
        if (doc.RootElement.TryGetProperty("total_cost_usd", out var cost) && cost.GetDouble() > 0)
        {
            _claudeCosts = true;
            Log.Write("Claude's usage command cost something, so it won't be asked again until a restart");
            return new(null, null, "Usage not available");
        }
        string text = doc.RootElement.TryGetProperty("result", out var r) ? r.GetString() ?? "" : "";
        Limit? hours = null, week = null;
        foreach (Match m in UsedLine().Matches(text))
        {
            var l = new Limit(1 - Math.Clamp(int.Parse(m.Groups[2].Value) / 100.0, 0, 1), RefillTime(m.Groups[3].Value, DateTime.Now));
            if (m.Groups[1].Value.StartsWith("Current session")) hours ??= l;
            else if (m.Groups[1].Value.StartsWith("Current week (all")) week ??= l;
        }
        if (hours != null || week != null) return new(hours, week);
        bool signedOut = text.Contains("auth login") || text.Contains("/login") || text.Contains("authenticate");
        return new(null, null, signedOut ? Limits.SignedOut : "Usage not available");
    }

    [GeneratedRegex(@"^(Current [^:\r\n]+): (\d+)% used(?:[^\r\n]*?resets ([^\r\n]+))?", RegexOptions.Multiline)]
    private static partial Regex UsedLine();

    public static (Limits Gemini, Limits Others) ParseAntigravity(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("command", out var c) || !c.TryGetProperty("data", out var d) || !d.TryGetProperty("groups", out var groups))
            return (new(null, null, Limits.SignedOut), new(null, null, Limits.SignedOut));
        var all = groups.EnumerateArray().Select(g =>
        {
            Limit? hours = null, week = null;
            foreach (var b in g.GetProperty("buckets").EnumerateArray())
            {
                if (!b.TryGetProperty("remaining_fraction", out var left)) continue;
                var l = new Limit(Math.Clamp(left.GetDouble(), 0, 1), b.TryGetProperty("reset_time", out var r) && DateTimeOffset.TryParse(r.GetString(), CultureInfo.InvariantCulture, out var at) ? at.LocalDateTime : null);
                if (b.GetProperty("window").GetString() == "5h") hours = l; else week = l;
            }
            return (Gemini: g.GetProperty("name").GetString()!.StartsWith("Gemini"), Limits: new Limits(hours, week));
        }).ToList();
        Limits Pick(bool gemini) => all.Where(x => x.Gemini == gemini).Select(x => x.Limits).OrderBy(l => l.Tightest?.Left ?? 1).FirstOrDefault() ?? new(null, null, "Usage not available");
        return (Pick(true), Pick(false));
    }

    /// <summary>Claude writes "3pm" or "Dec 27, 9:30am", in this PC's time zone and without a year.</summary>
    public static DateTime? RefillTime(string text, DateTime now)
    {
        text = Regex.Replace(text, @"\s*\(.*\)", "").Replace(" at ", ", ").Trim();
        if (DateTime.TryParseExact(text, ["htt", "h:mmtt"], CultureInfo.InvariantCulture, DateTimeStyles.NoCurrentDateDefault, out var time))
            return now.Date + time.TimeOfDay is var today && today < now ? today.AddDays(1) : today;
        foreach (int year in new[] { now.Year, now.Year + 1 })
            if (DateTime.TryParseExact($"{year} {text}", ["yyyy MMM d, htt", "yyyy MMM d, h:mmtt"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) && at > now.AddDays(-2)) return at;
        return null;
    }

    // ---------- Codex ----------

    /// <summary>Asks Codex the way its own apps do, over its "app-server". It answers for the ChatGPT account it is signed in to.</summary>
    public static Limits Codex(string? folder = null)
    {
        if (AiApps.FindCommand("codex") is not { } exe) return new(null, null, "Needs the codex command");
        var info = Hidden(exe, "CODEX_HOME", folder, "app-server");
        using var p = new Process { StartInfo = info };
        Start(p, exe);
        try
        {
            p.ErrorDataReceived += (_, _) => { };
            p.BeginErrorReadLine();
            p.StandardInput.WriteLine("""{"id":1,"method":"initialize","params":{"clientInfo":{"name":"nockle","title":"Nockle","version":"1.0"}}}""");
            var until = DateTime.UtcNow.AddSeconds(30);
            while (true)
            {
                var line = p.StandardOutput.ReadLineAsync();
                if (!line.Wait(until - DateTime.UtcNow is { Ticks: > 0 } left ? left : TimeSpan.Zero)) throw new TimeoutException("codex took too long");
                if (line.Result == null) throw new IOException("codex stopped without an answer");
                using var doc = JsonDocument.Parse(line.Result);
                if (!doc.RootElement.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number) continue; // news we didn't ask for
                if (id.GetInt32() == 2) return ParseCodex(line.Result);
                p.StandardInput.WriteLine("""{"method":"initialized"}""");
                p.StandardInput.WriteLine("""{"id":2,"method":"account/rateLimits/read"}""");
            }
        }
        finally
        {
            try { p.StandardInput.Close(); if (!p.WaitForExit(1500)) p.Kill(true); } catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
            Ended(p, exe);
        }
    }

    public static Limits ParseCodex(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var all = doc.RootElement;
        if (all.TryGetProperty("error", out var error))
            return new(null, null, error.TryGetProperty("message", out var m) && m.GetString() is { } said && (said.Contains("auth", StringComparison.OrdinalIgnoreCase) || said.Contains("log in", StringComparison.OrdinalIgnoreCase)) ? Limits.SignedOut : "Usage not available");
        if (!all.TryGetProperty("result", out var r) || !r.TryGetProperty("rateLimits", out var l) || l.ValueKind != JsonValueKind.Object) return new(null, null, "Usage not available");
        var found = new List<(long Minutes, Limit Limit)>();
        foreach (string name in new[] { "primary", "secondary" })
            if (l.TryGetProperty(name, out var w) && w.ValueKind == JsonValueKind.Object)
                found.Add((w.TryGetProperty("windowDurationMins", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetInt64() : 0,
                    new(1 - Math.Clamp(w.GetProperty("usedPercent").GetDouble() / 100, 0, 1), w.TryGetProperty("resetsAt", out var at) && at.ValueKind == JsonValueKind.Number ? DateTimeOffset.FromUnixTimeSeconds(at.GetInt64()).LocalDateTime : null)));
        found.Sort((a, b) => a.Minutes.CompareTo(b.Minutes));
        string plan = l.TryGetProperty("planType", out var p) && p.GetString() is { Length: > 0 } t && t != "unknown" ? char.ToUpperInvariant(t[0]) + t[1..].Replace('_', ' ') : "";
        if (found.Count == 0) return new(null, null, "Usage not available") { Plan = plan };
        // The free plan has a single limit, by the month.
        var (first, last) = (found[0], found[^1]);
        bool two = found.Count > 1, isShort = first.Minutes is > 0 and <= 1440;
        return new(two || isShort ? first.Limit : null, two || !isShort ? last.Limit : null) { Plan = plan, HoursName = Span(first.Minutes, "5 h"), WeekName = Span(last.Minutes, "Week") };

        static string Span(long minutes, string unknown) => minutes switch { 0 => unknown, 10080 => "Week", >= 40000 and <= 45000 => "Month", >= 1440 => $"{minutes / 1440} d", >= 60 => $"{minutes / 60} h", _ => $"{minutes} m" };
    }

    // ---------- running them ----------

    static ProcessStartInfo Hidden(string exe, string variable, string? folder, params string[] args)
    {
        var info = new ProcessStartInfo(exe) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.UTF8, WorkingDirectory = Path.GetTempPath() };
        if (folder != null) info.Environment[variable] = folder;
        foreach (string a in args) info.ArgumentList.Add(a);
        return info;
    }
    static void Start(Process p, string exe) { lock (Ours) { Asked[Path.GetFileNameWithoutExtension(exe).ToLowerInvariant()] = DateTime.UtcNow.AddSeconds(-1); p.Start(); Ours.Add(p.Id); } }
    static void Ended(Process p, string exe) { lock (Ours) { Ours.Remove(p.Id); Asked.Remove(Path.GetFileNameWithoutExtension(exe).ToLowerInvariant()); } }

    static string Run(string exe, string variable, string? folder, params string[] args)
    {
        using var p = new Process { StartInfo = Hidden(exe, variable, folder, args) };
        Start(p, exe);
        try
        {
            p.StandardInput.Close();
            p.ErrorDataReceived += (_, _) => { };
            p.BeginErrorReadLine();
            var output = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(45_000)) { p.Kill(true); throw new TimeoutException(Path.GetFileName(exe) + " took too long"); }
            return output.GetAwaiter().GetResult();
        }
        finally { Ended(p, exe); }
    }
}
