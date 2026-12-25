using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>Start, uninstalling and Alt+Tab, and the keys that open them. They are here with the dock and without it.</summary>
public sealed class StartHost
{
    readonly Settings _settings;
    readonly Dispatcher _here = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer _beat = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly Switcher _switcher;
    KeyListener? _keys;
    OpenWindows? _open;
    StartScreen? _start;
    bool _warm;
    StartButton? _button;

    /// <summary>While there is one. It stays above Start.</summary>
    public DockWindow? Dock { get; set; }
    public bool IsUp => _start != null;
    public bool Switching => _switcher.IsUp;

    public StartHost(Settings settings)
    {
        _settings = settings;
        _switcher = new(() => _open?.Read() ?? [], () => BarWindow.WithNotch) { Changed = () => Dock?.Look() };
        _beat.Tick += (_, _) => _keys?.Beat();
        AppList.Launched = id => _here.BeginInvoke(() => { AppUse.Count(_settings.Opened, id); Save(); });
        _settings.Changed += what => { if (what is nameof(Settings.WinKey) or nameof(Settings.AltTab)) Listen(); if (what == nameof(Settings.StartButton)) Button(); };
        Display.Changed += () => _here.BeginInvoke(() => Leave());
        Listen();
        Button();
    }

    /// <summary>The one on Windows' taskbar, or none. Asked again when the dock comes or goes.</summary>
    public void Button()
    {
        bool on = _settings.StartButton && !_settings.Dock;
        if (on == (_button != null)) return;
        _button?.Dispose();
        _button = !on ? null : new(Toggle, () => _settings.Change(nameof(Settings.StartButton), () => _settings.StartButton = false));
        if (on) Warm();
    }

    /// <summary>For a pinned button that started Nockle just now or found it running.</summary>
    public void Open() { if (_start == null) Toggle(); }

    async void Listen()
    {
        _keys?.Dispose();
        _keys = !_settings.WinKey && !_settings.AltTab ? null : new(
            _settings.WinKey ? () => _here.BeginInvoke(DispatcherPriority.Send, Toggle) : null,
            _settings.AltTab ? k => _here.BeginInvoke(DispatcherPriority.Send, () => _switcher.Key(k)) : null);
        _beat.IsEnabled = _keys != null;
        if (!_settings.AltTab) _switcher.Key(SwitchKey.Stop);
        if (_settings.WinKey) Warm();
        if (_settings.AltTab && _open == null) _open = new(await AppList.Shared);
    }

    /// <summary>Gets ready what Start shows, a while after the start, so that it opens with all of it.</summary>
    public async void Warm()
    {
        if (_warm) return;
        _warm = true;
        var apps = await AppList.Shared;
        await Task.Delay(700);
        var use = AppUse.FromWindows(DateTime.Now);
        // What is on the first page comes first.
        var icons = Task.WhenAll(apps.All.Where(a => !AppSearch.IsExtra(a)).OrderByDescending(a => _settings.Opened.GetValueOrDefault(a.Id) + use.GetValueOrDefault(a.Id)).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).Select(a => AppIcons.For(a.Id)));
        var back = await Task.Run(Backdrop.Now);
        _ = OwnFiles.Renew();
        await icons;
        // The first time it is put together takes far longer than any later one. So that happens here, where nobody waits for it.
        StartView? once = null;
        await _here.InvokeAsync(() => once = new(_settings, apps, use, back, Display.W, Display.H), DispatcherPriority.ApplicationIdle);
        await _here.InvokeAsync(() => { once!.Measure(new(Display.W, Display.H)); once.Arrange(new(0, 0, Display.W, Display.H)); }, DispatcherPriority.ApplicationIdle);
        once = null;
        Card.Tidy();
    }

    public async void Toggle()
    {
        if (_start != null) { _start.Leave(); return; }
        Dock?.LeavePanels();
        SettingsScreen.Shut(true);
        var apps = await AppList.Shared;
        if (_start != null) return;
        IntPtr dock = Dock?.Handle ?? 0;
        var s = _start = new(_settings, apps, dock, () => Dock?.Again(), Uninstall);
        s.Gone = () => { if (_start == s) _start = null; Dock?.Look(); };
        IntPtr[] above = [.. new[] { dock }.Where(h => h != 0), .. BarWindow.WithNotch];
        foreach (var h in above) Native.KeepOnTop(h);
        s.Behind = () => Native.Lowest(above);
        s.MenuOpen = () => Dock?.MenuUp == true;
        s.Show();
    }

    /// <param name="opened">Something else should be in front now, not the app from before.</param>
    public void Leave(bool opened = false) => _start?.Leave(opened);

    async void Uninstall(AppInfo a)
    {
        var apps = await AppList.Shared;
        UninstallScreen.Open(a, apps, async () =>
        {
            await apps.Renew(true);
            if (apps.ById(a.Id) is { Gone: false }) return; // Windows still lists it
            _settings.Opened.Remove(a.Id);
            _settings.Other.Remove(a.Id);
            StartFolder.Forget(_settings.Folders, a.Id);
            _settings.StartOrder.Remove(a.Id);
            _settings.DockApps?.Remove(a.Id);
            Save();
            Dock?.Again();
        }, () => Dock?.BinForLanding());
    }

    void Save() { try { _settings.Save(); } catch (IOException ex) { Log.Write("Start: " + ex.Message); } }

    /// <summary>Gives the keys back to Windows.</summary>
    public void Stop()
    {
        _beat.Stop();
        _button?.Dispose();
        _button = null;
        _keys?.Dispose();
        _keys = null;
        _switcher.Key(SwitchKey.Stop);
        _start?.Close();
    }
}
