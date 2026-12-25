using System.IO;
using System.Windows;

namespace NockleApp;

public partial class App : Application
{
    const string QuitSignal = "NockleApp.Quit", WelcomeSignal = "NockleApp.Welcome", SettingsSignal = "NockleApp.Settings", StartSignal = "NockleApp.Start";
    Mutex? _single;
    EventWaitHandle? _quit, _welcome, _show, _start;
    static DockWindow? _dock;
    static StartHost? _host;

    /// <summary>Turns the dock on or off. Closing it also puts the taskbar back.</summary>
    public static void ShowDock(Settings settings, bool on)
    {
        settings.Dock = on;
        settings.Save();
        if (!on) CloseDock();
        else if (_dock == null) (_host!.Dock = _dock = new(settings, _host)).Show();
        _host?.Button();
    }

    /// <summary>Quits properly and starts again.</summary>
    public static void Restart()
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, ["--again", Environment.ProcessId.ToString()]) { UseShellExecute = false })?.Dispose();
        Current.Windows.OfType<NotchWindow>().First().Quit();
    }

    /// <summary>Closes it without forgetting that it was on.</summary>
    static void CloseDock() { _dock?.Close(); _dock = null; if (_host != null) _host.Dock = null; }

    /// <summary>Everything besides the notch, when Nockle quits.</summary>
    public static void Leave() { CloseDock(); _host?.Stop(); }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args is ["--quit"])
        {
            // Asks the running notch to leave properly, which puts the taskbar back. Killing it would not.
            if (EventWaitHandle.TryOpenExisting(QuitSignal, out var running)) running.Set();
            Shutdown();
            return;
        }

        // Shows the first start again, only to look at.
        bool tryOut = e.Args is ["--welcome"];
        if (tryOut && EventWaitHandle.TryOpenExisting(WelcomeSignal, out var up)) { up.Set(); Shutdown(); return; }

        bool start = e.Args is [StartButton.Argument];
        _single = new Mutex(true, "NockleApp.SingleInstance", out bool first);
        if (!first)
        {
            // It runs already. Without the notch and the dock, this is how you get to the settings.
            if (EventWaitHandle.TryOpenExisting(start ? StartSignal : SettingsSignal, out var there))
            {
                StartView.AllowFront(); // we were clicked, and it is the other one that opens something
                there.Set();
            }
            Shutdown();
            return;
        }

        // One broken feature must not take the whole notch down.
        DispatcherUnhandledException += (_, a) => { Log.Write("UI error: " + a.Exception); a.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Write("Fatal: " + a.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Write("Background error: " + a.Exception); a.SetObserved(); };

        Log.NoteWindowsVersion();
        Menus.Watch();
        try { Backup.Adopt(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write("Settings to bring back: " + ex.Message); }
        if (Settings.Missing) Settings.First(Choices.Given()).Save();
        var notch = new NotchWindow();
        Local.Use(notch.Prefs);
        Daylight.Watch(notch.Prefs);
        Display.Watch(notch.Prefs.Screen);
        notch.Show();
        _host = new(notch.Prefs);
        _quit = new(false, EventResetMode.AutoReset, QuitSignal);
        ThreadPool.RegisterWaitForSingleObject(_quit, (_, _) => Dispatcher.BeginInvoke(notch.Quit), null, -1, true);
        _welcome = new(false, EventResetMode.AutoReset, WelcomeSignal);
        ThreadPool.RegisterWaitForSingleObject(_welcome, (_, _) => Dispatcher.BeginInvoke(() => WelcomeScreen.Open(notch.Prefs, notch.Prefs.Welcomed)), null, -1, false);
        _show = new(false, EventResetMode.AutoReset, SettingsSignal);
        ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => Dispatcher.BeginInvoke(() => { if (!WelcomeScreen.IsUp) SettingsScreen.Open(notch.Prefs); }), null, -1, false);
        _start = new(false, EventResetMode.AutoReset, StartSignal);
        ThreadPool.RegisterWaitForSingleObject(_start, (_, _) => Dispatcher.BeginInvoke(() => { if (!WelcomeScreen.IsUp) _host.Open(); }), null, -1, false);
        try
        {
            if (notch.Prefs.Dock) ShowDock(notch.Prefs, true);
            else new Taskbar(notch.Prefs).PutBack(); // left hidden by a crash
        }
        catch (Exception ex) { Log.Write("Dock: " + ex); }
        if (tryOut || !notch.Prefs.Welcomed) WelcomeScreen.Open(notch.Prefs, notch.Prefs.Welcomed);
        else if (start) _host.Open();
    }
}

/// <summary>Everything the user owns. Next to the app in Nockle\Data, or in the user's own folder when the setup put Nockle on this PC, which replaces everything around the app.</summary>
public static class Paths
{
    public static readonly string Data = Environment.GetEnvironmentVariable("NOCKLE_HOME")
        ?? (System.IO.File.Exists(Path.Combine(AppContext.BaseDirectory, "Remove.exe")) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nockle")
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Data")));
    public static string Shelf => Ensure("Shelf");
    public static string Notes => Ensure("Notes");
    public static string File(string name) { Directory.CreateDirectory(Data); return Path.Combine(Data, name); }
    /// <summary>For file names. The same in every language: some count the years differently.</summary>
    public static string Stamp(DateTime at) => at.ToString("yyyy-MM-dd HHmmss", System.Globalization.CultureInfo.InvariantCulture);
    static string Ensure(string n) => Directory.CreateDirectory(Path.Combine(Data, n)).FullName;
}

public static class Log
{
    static readonly object Gate = new();

    public static void Write(string line)
    {
        try
        {
            lock (Gate)
            {
                string f = Paths.File("nockle.log");
                if (File.Exists(f) && new FileInfo(f).Length > 1_000_000) File.Move(f, f + ".old", true);
                File.AppendAllText(f, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}{Environment.NewLine}"));
            }
        }
        catch { /* logging must never break the app */ }
    }

    /// <summary>Records Windows updates, so a new problem can be matched to the update that caused it.</summary>
    public static void NoteWindowsVersion()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            string now = $"{k?.GetValue("DisplayVersion")} build {k?.GetValue("CurrentBuild")}.{k?.GetValue("UBR")}";
            string f = Paths.File("windows-version.txt");
            string? before = File.Exists(f) ? File.ReadAllText(f) : null;
            if (before == now) { Write("Started on Windows " + now); return; }
            Write(before is null ? $"First start on Windows {now}" : $"WINDOWS UPDATED: {before} -> {now}");
            File.WriteAllText(f, now);
        }
        catch (Exception ex) { Write("Version check: " + ex.Message); }
    }
}
