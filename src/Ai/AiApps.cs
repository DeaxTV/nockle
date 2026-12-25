using System.Diagnostics;
using System.IO;
using System.Windows.Media;

namespace NockleApp;

/// <summary>How you set up one AI app. Anything left out is as it comes.</summary>
public sealed class AiSetup
{
    public bool? On { get; set; }
    public Look? Look { get; set; }
    public int? Colour { get; set; }
}

/// <summary>A program you added yourself.</summary>
public sealed record OwnAi(string Id, string Name, string Program);

/// <summary>How an app signs in to another account: each account has a folder of its own, which one setting points the app at.</summary>
/// <param name="Folder">The normal account's folder in your user folder. Further ones are called the same with -2, -3 and so on.</param>
/// <param name="Mark">A file that is only there once the app has used the folder. Never opened.</param>
/// <param name="Variable">The setting that says which folder to use.</param>
public sealed record AiLogin(string Folder, string Mark, string Variable, params string[] SignIn);

/// <summary>One AI app we know: what it's called, how to find it and what it can tell us.</summary>
public sealed record AiKind(string Id, string Name, Look Look, int Colour, string Tells, params string[] Processes)
{
    /// <summary>Its command, without .exe.</summary>
    public string Command { get; init; } = "";
    /// <summary>Its name in the Start menu's app list, and its id there if that is always the same.</summary>
    public string AppName { get; init; } = "";
    public string AppId { get; init; } = "";
    public AiLogin? Login { get; init; }
    /// <summary>Shown without being asked for, once it is installed.</summary>
    public bool Usual { get; init; }
    public OwnAi? Own { get; init; }
    /// <summary>It tells what its chats are doing, but has no limits of its own.</summary>
    public bool Chats { get; init; }
}

public static class AiApps
{
    public const string Part = "ai";
    const string Full = "Shows what it's doing and its limits", Open = "Shows whether it's open and how long you used it";

    /// <summary>To add another AI: a line here, and a Watcher if it can say more than whether it is open.</summary>
    public static readonly AiKind[] Known =
    [
        new("claude", "Claude", Look.Crab, 0xD97757, Full, "claude") { Command = "claude", AppName = "Claude", AppId = "Claude_pzs8sxrjxfjjc!Claude", Usual = true, Login = new(".claude", ".claude.json", "CLAUDE_CONFIG_DIR", "auth", "login") },
        // The ChatGPT app and Codex are one program, with the same account and the same limits.
        new("codex", "ChatGPT", Look.Cloud, 0x3FBF9B, Full, "ChatGPT", "codex") { Command = "codex", AppName = "ChatGPT", AppId = "OpenAI.Codex_2p2nqsd0c76g0!App", Usual = true, Login = new(".codex", "auth.json", "CODEX_HOME", "login") },
        new("antigravity", "Antigravity", Look.Floater, 0x4B92F7, Full, "Antigravity") { Command = "agy", AppName = "Antigravity", AppId = "electron.app.Antigravity", Usual = true },
        new("opencode", "OpenCode", Look.Robot, 0xC9CCD6, "Shows what it's doing and what it cost", "opencode-desktop", "opencode-cli", "opencode") { Command = "opencode", AppName = "OpenCode", AppId = "ai.opencode.desktop", Usual = true },
        new("t3code", "T3 Code", Look.Cat, 0xE58AB8, "Shows what it's doing and how long you used it", "T3 Code (Beta)", "T3 Code") { AppName = "T3 Code (Beta)", AppId = "com.t3tools.t3code", Usual = true, Chats = true },
        new("gemini", "Gemini", Look.Ghost, 0x6C9CFF, Open, "Gemini") { AppName = "Gemini", AppId = "com.google.gemini.windows", Usual = true },
        new("cursor", "Cursor", Look.Cat, 0xD8D8DE, Open, "Cursor") { AppName = "Cursor" },
        new("copilot", "Copilot", Look.Robot, 0x4FB8E8, Open, "copilot") { Command = "copilot", AppName = "Copilot" },
        new("windsurf", "Windsurf", Look.Cloud, 0x35C9B0, Open, "Windsurf") { AppName = "Windsurf" },
        new("perplexity", "Perplexity", Look.Ghost, 0x2BA8B8, Open, "Perplexity") { AppName = "Perplexity" },
        new("ollama", "Ollama", Look.Cat, 0xF2F2F5, Open, "ollama") { Command = "ollama", AppName = "Ollama" },
        new("lmstudio", "LM Studio", Look.Robot, 0x9B7BFF, Open, "LM Studio") { AppName = "LM Studio" },
    ];

    public static IEnumerable<AiKind> All(Settings s) => Known.Concat(s.OwnAis.Select(o => new AiKind(o.Id, o.Name, Look.Ghost, 0xFFB65C, Open, Path.GetFileNameWithoutExtension(o.Program)) { Own = o }))
        .OrderBy(k => s.AiOrder.IndexOf(k.Id) is >= 0 and var at ? at : int.MaxValue);

    /// <summary>The Start menu's app list, once it has been read. It takes a second, so nothing waits for it.</summary>
    internal static AppList? Apps { get; set; }
    /// <summary>The account folder somebody just signed in to: its limits should be asked for again.</summary>
    internal static string? SignedIn { get; set; }
    /// <summary>Answers instead of looking, when set.</summary>
    internal static Func<AiKind, bool>? Pretend = null;

    /// <summary>Really there: folders an uninstalled app left behind don't count.</summary>
    public static bool Installed(AiKind k) => Pretend != null ? Pretend(k)
        : k.Own != null ? File.Exists(k.Own.Program)
        : k.Command.Length > 0 && FindCommand(k.Command) != null || k.AppId.Length > 0 && Native.AppInstalled(k.AppId) || InStart(k) != null;

    static AppInfo? InStart(AiKind k) => k.AppName.Length == 0 ? null : Apps?.All.FirstOrDefault(a => !a.Gone && a.Name.Equals(k.AppName, StringComparison.OrdinalIgnoreCase));

    public static bool IsOn(Settings s, AiKind k) => Installed(k) && (s.Ais.GetValueOrDefault(k.Id)?.On ?? (k.Usual || k.Own != null));
    public static Look LookOf(Settings s, AiKind k) => s.Ais.GetValueOrDefault(k.Id)?.Look ?? k.Look;
    /// <summary>Null when it has its own colours, which the arch has more than one of.</summary>
    public static Color? ColourOf(Settings s, AiKind k)
    {
        int? own = s.Ais.GetValueOrDefault(k.Id)?.Colour;
        return own == null && LookOf(s, k) == Look.Floater && k.Look == Look.Floater ? null : Rgb(own ?? k.Colour);
    }
    public static Color Rgb(int c) => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);

    static string UserFolder => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Where a command is: on the PATH, or where these tools put themselves when that wasn't set.</summary>
    public static string? FindCommand(string name)
    {
        string home = UserFolder, local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        // The ChatGPT app keeps its newest one here. An older command shouldn't open what a newer one wrote.
        if (name == "codex" && new DirectoryInfo(Path.Combine(local, "OpenAI", "Codex", "bin")) is { Exists: true } own
            && own.EnumerateDirectories().Select(d => new FileInfo(Path.Combine(d.FullName, "codex.exe"))).Where(f => f.Exists).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault() is { } newest) return newest.FullName;
        string[] usual = [Path.Combine(home, ".local", "bin"), Path.Combine(local, name, "bin"), Path.Combine(roaming, "npm"), Path.Combine(home, "." + name, "bin"), Path.Combine(home, ".bun", "bin"), Path.Combine(local, "Microsoft", "WinGet", "Links")];
        foreach (string dir in usual.Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
        {
            if (dir.Contains("shim", StringComparison.OrdinalIgnoreCase)) continue; // VS Code has one that only offers to install Copilot
            foreach (string end in new[] { ".exe", ".cmd" })
                try { string f = Path.Combine(dir.Trim('"'), name + end); if (File.Exists(f)) return f; }
                catch (ArgumentException) { }
        }
        return null;
    }

    // ---------- accounts ----------

    /// <summary>The normal folder first, then the extra accounts by name. Those you took out of Nockle are skipped.</summary>
    public static string[] Folders(AiLogin login, string userHome, ICollection<string>? hidden = null) =>
        [Path.Combine(userHome, login.Folder), .. !Directory.Exists(userHome) ? [] : Directory.EnumerateDirectories(userHome, login.Folder + "-*")
            .Where(d => File.Exists(Path.Combine(d, login.Mark)) && hidden?.Contains(Path.GetFileName(d)) != true).Order().Take(2)];

    /// <summary>The first name that isn't taken, for one more account.</summary>
    public static string NextFolder(AiLogin login, string userHome)
    {
        for (int n = 2; ; n++)
        {
            string d = Path.Combine(userHome, $"{login.Folder}-{n}");
            if (!Directory.Exists(d) || !Directory.EnumerateFileSystemEntries(d).Any()) return d;
        }
    }

    /// <summary>
    /// Opens the app's own sign-in in a terminal window. You sign in there and in your browser; nothing of it passes through here.
    /// </summary>
    /// <param name="folder">The account's own folder, or null for the normal one.</param>
    public static ProcessStartInfo SignIn(AiKind k, string? folder)
    {
        string exe = FindCommand(k.Command) ?? throw new FileNotFoundException($"The {k.Command} command isn't installed");
        // The outer pair of quotes is cmd's own; it takes them off again.
        var info = new ProcessStartInfo("cmd.exe", $"/d /c \"\"{exe}\" {string.Join(' ', k.Login!.SignIn)} & echo. & pause\"") { UseShellExecute = false, WorkingDirectory = UserFolder };
        if (folder != null) { Directory.CreateDirectory(folder); info.Environment[k.Login.Variable] = folder; }
        return info;
    }

    /// <summary>Opens the app itself, or its command in a terminal window if that is all there is.</summary>
    public static bool Launch(AiKind k)
    {
        string? id = k.Own != null ? AppList.ExePrefix + k.Own.Program : k.AppId.Length > 0 && Native.AppInstalled(k.AppId) ? k.AppId : InStart(k)?.Id;
        if (id != null) { AppList.Launch(id); return true; }
        if (k.Command.Length == 0 || FindCommand(k.Command) is not { } exe) return false;
        Process.Start(new ProcessStartInfo("cmd.exe", $"/d /k \"\"{exe}\"\"") { UseShellExecute = false, WorkingDirectory = UserFolder })?.Dispose();
        return true;
    }

    // ---------- the crew ----------

    public static Agent[] Crew(Settings s, string userHome) => !s.Shows(Part) ? [] : [.. All(s).Where(k => IsOn(s, k)).Select(k => Make(s, k, userHome))];

    static Agent Make(Settings s, AiKind k, string userHome)
    {
        var folders = k.Login == null ? [] : Folders(k.Login, userHome, s.HiddenAccounts);
        Account[] Accounts(Func<string?, Limits> limits, Func<string?, (string, string)>? who) => [.. folders.Select((f, i) =>
        {
            string? own = i == 0 ? null : f; // the normal folder must be left for the app to find by itself
            return new Account(Path.GetFileName(f), () => limits(own), who == null ? null : () => who(own));
        })];
        Agent New(Watcher w, params Account[] accounts) => new(k.Name, LookOf(s, k), k.Processes, w, accounts) { Kind = k, Tint = ColourOf(s, k), AppId = k.AppId };
        return k.Id switch
        {
            "claude" => New(new ClaudeWatcher(folders) { App = ClaudeApp.Installed() }, Accounts(LimitsReader.Claude, LimitsReader.ClaudeWho)),
            "codex" => New(new CodexWatcher(folders), Accounts(LimitsReader.Codex, null)),
            "antigravity" => new(k.Name, LookOf(s, k), k.Processes, new AntigravityWatcher(AntigravityWatcher.DefaultHome),
                new Account("antigravity-gemini", () => LimitsReader.Antigravity(gemini: true)) { Plan = "Gemini" },
                new Account("antigravity-others", () => LimitsReader.Antigravity(gemini: false)) { Plan = "Claude and GPT" }) { Kind = k, Tint = ColourOf(s, k), AppId = k.AppId, Logins = false },
            "opencode" => New(new OpenCodeWatcher(OpenCodeWatcher.DefaultFolder(userHome)), new Account("opencode", () => OpenCodeWatcher.Cost(OpenCodeWatcher.DefaultFolder(userHome)))),
            "t3code" => New(new T3Watcher(T3Watcher.DefaultFolder(userHome))),
            _ => New(new OpenWatcher(k.Processes)),
        };
    }
}
