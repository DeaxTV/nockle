using System.IO;
using System.Text.Json;

namespace NockleApp;

/// <summary>
/// Read-only view of the small status file Claude Code keeps for every running session. Changes no settings.
/// Each account lives in its own folder: ~/.claude, and any ~/.claude-something you signed in to.
/// </summary>
public sealed class ClaudeWatcher(params string[] folders) : Watcher
{
    /// <summary>Set to tell which account the Claude app started a session with.</summary>
    public ClaudeApp? App { get; init; }

    protected override Snapshot Look() => new(ReadSessions(), App?.Active() ?? "");

    public List<Session> ReadSessions(bool checkAlive = true)
    {
        var list = new List<Session>();
        for (int i = 0; i < folders.Length; i++) Read(folders[i], i, checkAlive, list);
        return Sorted(list);
    }

    void Read(string folder, int account, bool checkAlive, List<Session> list)
    {
        string dir = Path.Combine(folder, "sessions");
        if (!Directory.Exists(dir)) return;
        foreach (string f in Directory.EnumerateFiles(dir, "*.json"))
        {
            try
            {
                using var fs = Open(f);
                using var doc = JsonDocument.Parse(fs);
                var o = doc.RootElement;
                if (T3Watcher.Works && Str(o, "entrypoint") == "t3-code") continue; // shown as T3 Code's
                int pid = o.GetProperty("pid").GetInt32();
                if (checkAlive && (!Native.IsAlive(pid) || LimitsReader.IsOurs(pid))) continue;
                var mood = Str(o, "status") switch
                {
                    "busy" => Mood.Working,
                    "waiting" => Mood.Waiting,
                    _ => Mood.Idle,
                };
                string name = Str(o, "name") is { Length: > 0 } n ? n : Path.GetFileName(Str(o, "cwd").TrimEnd('\\', '/'));
                long since = o.TryGetProperty("statusUpdatedAt", out var s) && s.TryGetInt64(out long ms) ? ms : 0;
                list.Add(new(Str(o, "sessionId"), name, mood, DateTimeOffset.FromUnixTimeMilliseconds(since), account, App?.Workspace(Str(o, "hostSessionId")) ?? "",
                    Str(o, "entrypoint").StartsWith("sdk", StringComparison.Ordinal), o.TryGetProperty("promptedAt", out var p) && p.TryGetInt64(out long asked) ? asked : 0));
            }
            catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException or UnauthorizedAccessException)
            {
                // Caught mid-write, or it just closed. The next pass, a second later, gets it.
            }
        }
    }

    static FileStream Open(string p) => new(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    static string Str(JsonElement o, string k) => o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
}
