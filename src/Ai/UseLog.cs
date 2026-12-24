using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace NockleApp;

/// <summary>
/// For AI apps that tell nothing about their use: how long each was in front, by day, for the last week.
/// Only minutes are kept, in the Data folder, and only for those apps.
/// </summary>
public sealed class UseLog
{
    readonly string _file = Paths.File("ai-time.json");
    readonly Dictionary<string, Dictionary<string, double>> _all;
    DateTime _saved = DateTime.UtcNow;
    long _last;
    IntPtr _window;
    string _program = "";
    bool _changed;

    public UseLog()
    {
        try { _all = File.Exists(_file) ? JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(File.ReadAllText(_file)) ?? [] : []; }
        catch (Exception ex) when (ex is IOException or JsonException) { Log.Write("Time in AI apps: " + ex.Message); _all = []; }
    }

    static string Day(DateTime d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Called about twice a second. Time with nobody at the PC doesn't count.</summary>
    public void Look(IEnumerable<Agent> agents)
    {
        long now = Environment.TickCount64;
        double passed = Math.Min(2, (now - _last) / 1000.0);
        _last = now;
        var front = Native.GetForegroundWindow();
        if (front != _window) (_window, _program) = (front, Native.ProgramOf(front));
        if (_program.Length > 0 && agents.FirstOrDefault(a => a.Basic && a.Processes.Contains(_program, StringComparer.OrdinalIgnoreCase)) is { } a && Power.Away() < TimeSpan.FromMinutes(2)) Add(a.Kind!.Id, DateTime.Now, passed);
        if (_changed && DateTime.UtcNow - _saved > TimeSpan.FromMinutes(1)) Save();
    }

    internal void Add(string id, DateTime at, double seconds)
    {
        if (!_all.TryGetValue(id, out var days)) _all[id] = days = [];
        days[Day(at)] = days.GetValueOrDefault(Day(at)) + seconds;
        _changed = true;
    }

    /// <summary>Seconds for each of the last 7 days, today last.</summary>
    public double[] Week(string id, DateTime now) => [.. Enumerable.Range(0, 7).Select(i => _all.GetValueOrDefault(id)?.GetValueOrDefault(Day(now.AddDays(i - 6))) ?? 0)];

    public void Save()
    {
        if (!_changed) return;
        (_changed, _saved) = (false, DateTime.UtcNow);
        string first = Day(DateTime.Now.AddDays(-6));
        foreach (var days in _all.Values) foreach (string old in days.Keys.Where(d => string.CompareOrdinal(d, first) < 0).ToList()) days.Remove(old);
        try { File.WriteAllText(_file, JsonSerializer.Serialize(_all)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write("Time in AI apps: " + ex.Message); }
    }
}
