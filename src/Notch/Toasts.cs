using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

namespace NockleApp;

/// <param name="Id">When it arrived. Windows' own numbers are used again once one is removed, so they can't tell what is new.</param>
/// <param name="App">Windows' id for the app that sent it.</param>
/// <param name="Asks">It has buttons or needs an answer, like a call or an alarm.</param>
public record Toast(long Id, string App, string Title, string Body, DateTime At, bool Asks)
{
    /// <summary>Null when it says nothing.</summary>
    public static Toast? Parse(long id, string app, string xml, long arrived)
    {
        try
        {
            var root = XDocument.Parse(xml).Root!;
            var said = root.Descendants("text").Where(t => t.Parent?.Name.LocalName != "group" && (string?)t.Attribute("placement") != "attribution").Select(t => string.Join(' ', t.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))).Where(t => t.Length > 0).ToList();
            if (said.Count == 0) return null;
            // Those in its right-click menu, like "turn off for this site", don't count.
            bool asks = root.Elements("actions").Elements().Any(a => (string?)a.Attribute("placement") != "contextMenu") || (string?)root.Attribute("scenario") is not (null or "default" or "");
            return new(id, app, said[0], string.Join("  ", said.Skip(1)), arrived > 0 ? DateTime.FromFileTime(arrived) : DateTime.Now, asks);
        }
        catch (XmlException) { return null; }
    }

    /// <summary>A name people know, also for senders that aren't in the Start menu.</summary>
    public static string NameOf(string app, AppList? apps)
    {
        if (apps?.ById(app)?.Name is { } known) return known;
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var k = root.OpenSubKey(@"Software\Classes\AppUserModelId\" + app);
            if (k?.GetValue("DisplayName") is string { Length: > 0 } name && !name.StartsWith('@') && !name.StartsWith("ms-resource")) return name;
        }
        return "Windows";
    }

    public static string Ago(TimeSpan t) => t.TotalMinutes < 1 ? "now" : t.TotalHours < 1 ? $"{(int)t.TotalMinutes} min" : t.TotalDays < 1 ? $"{(int)t.TotalHours} h" : t.TotalDays < 2 ? "1 day" : $"{(int)t.TotalDays} days";
}

/// <summary>The notifications Windows is keeping, only ever read. Removing one is up to Windows or the app.</summary>
public static class ToastLog
{
    static readonly string Store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications\wpndatabase.db");

    /// <summary>Newest first. Null when they can't be read, for example after an update changed how they are kept.</summary>
    public static List<Toast>? Read(long after = 0, int most = 30)
    {
        try
        {
            using var db = new Sqlite(Store);
            return [.. db.Query($"""select n.ArrivalTime, h.PrimaryId, n.Payload from Notification n join NotificationHandler h on h.RecordId = n.HandlerId where n.Type = 'toast' and n.ArrivalTime > {after} order by n.ArrivalTime desc limit {most}""")
                .Select(r => long.TryParse(r[0], out long t) ? Toast.Parse(t, r[1], r[2], t) : null).OfType<Toast>()];
        }
        catch (Exception ex) { if (_error != ex.Message) Log.Write("Notifications: " + (_error = ex.Message)); return null; }
    }
    static string _error = "";

    /// <summary>Who has sent something and when, without what it says, and the numbers that apps set themselves.</summary>
    public static List<News>? Notes()
    {
        try
        {
            using var db = new Sqlite(Store);
            var all = new List<News>();
            foreach (var r in db.Query("select h.PrimaryId, n.ArrivalTime, n.Type, case n.Type when 'badge' then n.Payload else '' end from Notification n join NotificationHandler h on h.RecordId = n.HandlerId where n.Type in ('toast', 'badge') order by n.ArrivalTime, n.Id"))
            {
                long at = long.TryParse(r[1], out long t) ? t : 0;
                if (r[2] == "toast") all.Add(new(r[0], at, null));
                else if (Badges.Number(r[3]) is { } n) all.Add(new(r[0], at, n));
            }
            return all;
        }
        catch (Exception ex) { if (_error != ex.Message) Log.Write("Notifications: " + (_error = ex.Message)); return null; }
    }
}

/// <summary>
/// Windows' own pop-ups for the volume, the brightness and notifications. While the notch can show the same thing, they are
/// moved out of sight. Whatever isn't understood, needs an answer, or comes while the notch is away stays where Windows puts it.
/// </summary>
public sealed class PopUps : IDisposable
{
    delegate void Proc(IntPtr hook, uint what, IntPtr h, int part, int child, uint thread, uint time);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, Proc f, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int what, out int value, int size);
    /// <summary>Kept ready by Windows but not on the screen.</summary>
    static bool Waiting(IntPtr h) => DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0;

    static int Away => Display.OutOfSight;
    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly Func<bool> _can;
    readonly Action<Toast> _tell;
    readonly Action<bool> _level;
    readonly Func<Toast, Task<bool>> _known;
    readonly Proc _seen;
    readonly List<IntPtr> _hooks = [];
    (uint Explorer, uint Host) _watched;
    Sound? _sound;
    int? _light;
    long _last;
    bool _deciding, _checking;
    (int X, int Y) _wanted;
    DateTime _leaveUntil;

    /// <param name="can">Whether the notch is free to show something.</param>
    /// <param name="level">True for the volume, false for the brightness.</param>
    /// <param name="known">Whether the notch shows what it is about already.</param>
    public PopUps(Func<bool> can, Action<Toast> tell, Action<bool> level, Func<Toast, Task<bool>> known)
    {
        (_can, _tell, _level, _known, _seen) = (can, tell, level, known, Seen);
        (_sound, _light) = (Volume.Read(), Brightness.Read());
        Task.Run(() => _last = ToastLog.Read(most: 1)?.FirstOrDefault()?.Id ?? 0);
        Check();
    }

    /// <summary>The two programs that own the pop-ups can restart, so this is asked now and then.</summary>
    public async void Check()
    {
        if (_checking) return;
        _checking = true;
        var now = await Task.Run(() =>
        {
            GetWindowThreadProcessId(Taskbar.Handle, out uint explorer);
            var hosts = Process.GetProcessesByName("ShellExperienceHost");
            uint host = hosts.Length > 0 ? (uint)hosts[0].Id : 0;
            foreach (var p in hosts) p.Dispose();
            return (explorer, host);
        });
        _checking = false;
        if (now == _watched || _disposed) return;
        Unhook();
        _watched = now;
        foreach (uint pid in new[] { now.explorer, now.host })
            if (pid != 0)
                foreach (uint what in new uint[] { 0x8002, 0x800B, 0x8018 }) // shown, moved, uncovered
                    _hooks.Add(SetWinEventHook(what, what, 0, _seen, pid, 0, 0));
    }

    void Seen(IntPtr hook, uint what, IntPtr h, int part, int child, uint thread, uint time)
    {
        if (part != 0 || child != 0 || !Panels.IsWindowVisible(h) || !Native.GetWindowRect(h, out var r) || Display.IsAway(r.T)) return;
        string cls = Native.ClassOf(h);
        if (cls == "XamlExplorerHostIslandWindow" && IsLevel(r, Native.ScreenW, Native.ScreenH)) Level(h, r);
        else if (cls == "Windows.UI.Core.CoreWindow" && IsToast(r, Native.ScreenW, Native.ScreenH) && !Waiting(h)) Pop(h, r);
    }

    /// <summary>Small, centred and low. The same kind of window also shows Alt+Tab, which is none of these.</summary>
    internal static bool IsLevel(Native.RECT r, int w, int h) => r.R - r.L < w / 4 && r.B - r.T < h / 8 && r.B > r.T && Math.Abs((r.L + r.R) - w) < 12 && r.T > h * 3 / 4;
    /// <summary>In the lower right corner. The calendar next to it is as tall as the screen.</summary>
    internal static bool IsToast(Native.RECT r, int w, int h) => Math.Abs(r.R - w) < 4 && r.L > w / 2 && r.B - r.T < h * 6 / 10 && r.B > h * 3 / 4;

    void Level(IntPtr h, Native.RECT r)
    {
        var (sound, light) = (Volume.Read(), Brightness.Read());
        bool key = new[] { 0xAD, 0xAE, 0xAF }.Any(k => GetAsyncKeyState(k) != 0);
        bool volume = sound != null && (key || sound != _sound), other = !volume && light != null && light != _light;
        (_sound, _light) = (sound, light);
        if (!(volume || other) || !_can()) return;
        Native.MoveTo(h, r.L, Away);
        _level(volume);
    }

    /// <summary>Only what came just now counts. An older one, that came while the notch was away, has been and gone.</summary>
    internal static bool ForNotch(List<Toast> news) => news.Count > 0 && !news.Any(t => t.Asks && news[0].Id - t.Id < 3 * TimeSpan.TicksPerSecond);

    async void Pop(IntPtr h, Native.RECT r)
    {
        _wanted = (r.L, r.T);
        if (DateTime.Now < _leaveUntil || !_can()) return;
        Native.MoveTo(h, r.L, Away);
        if (_deciding) return;
        _deciding = true;
        long last = _last;
        var news = await Task.Run(List<Toast> () =>
        {
            for (int i = 0; i < 12; i++) { if (ToastLog.Read(last, 5) is not { } l) break; if (l.Count > 0) return l; Thread.Sleep(20); }
            return [];
        });
        bool known = news.Count > 0 && await _known(news[0]);
        _deciding = false;
        if (news.Count > 0) _last = news[0].Id;
        else if (DateTime.Now < _shownUntil) return; // the same one, only moved
        if (known) { _shownUntil = DateTime.Now.AddSeconds(8); return; }
        if (ForNotch(news) && _can()) { _shownUntil = DateTime.Now.AddSeconds(8); _tell(news[0]); return; }
        _leaveUntil = DateTime.Now.AddSeconds(8);
        Native.MoveTo(h, _wanted.X, _wanted.Y);
    }
    DateTime _shownUntil;

    void Unhook() { foreach (var h in _hooks) UnhookWinEvent(h); _hooks.Clear(); }
    bool _disposed;
    public void Dispose() { _disposed = true; Unhook(); }
}
