using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NockleApp;

/// <summary>Connects the dock on screen with the apps and windows of this PC, and shares the screen's edge with the taskbar.</summary>
public sealed class DockWindow : Window
{
    readonly Settings _settings;
    readonly Taskbar _taskbar;
    readonly DockView _view = new();
    readonly GlassPane _pane = new();
    readonly DispatcherTimer _beat = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(90) };
    readonly Dictionary<string, ImageSource?> _icons = [];
    readonly List<string> _extras = [];
    AppList? _apps;
    OpenWindows? _open;
    List<Win> _windows = [];
    /// <summary>In the order they were opened, so their previews don't swap places.</summary>
    readonly List<IntPtr> _opened = [];
    DesktopFocus? _focus;
    KeyListener? _keys;
    readonly Switcher _switcher;
    readonly Badges _badges = new();
    BarWindow? _bar;
    readonly PanelHost _panels;
    StartScreen? _start;
    long _menuShut;
    readonly Peek _peek = new();
    readonly DispatcherTimer _peekSoon = new();
    CancellationTokenSource? _watching;
    Room? _room;
    readonly HashSet<IntPtr> _calling = [];
    IntPtr _hwnd;
    string _shape = "";
    ContextMenu? _menu;
    /// <summary>Until it says that it has closed: the click that shuts it is still on its way to Start then.</summary>
    bool _menuOpen => _menu != null;
    bool _binEmpty = true, _checkingBin;
    int _ticks;
    DateTime _keepUntil = DateTime.Now.AddSeconds(6); // long enough to be noticed on the first start
    static readonly uint TaskbarCreated = Native.RegisterWindowMessageW("TaskbarCreated"), ShellHook = Native.RegisterWindowMessageW("SHELLHOOK");
    [DllImport("user32.dll")] static extern bool RegisterShellHookWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool DeregisterShellHookWindow(IntPtr h);

    public DockWindow(Settings settings)
    {
        _settings = settings;
        _taskbar = new(settings);
        _switcher = new(() => _open?.Read() ?? [], () => BarWindow.WithNotch) { Changed = Look };
        _panels = new(settings, () => _hwnd, true) { Changed = () => { Hush(); Refresh(); Look(); } };
        Card.Small(this, Skin.Dock);
        Title = "Dock";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = ShowActivated = false;
        UseLayoutRounding = true;
        Content = new Grid { Children = { _pane, _view } };
        _view.Drawn = pill => PutGlass(_pane, _view, pill, _fit);
        LocationChanged += (_, _) => _pane.Moved();
        Skin.Changed += Rewear;
        Cinema.Changed += Look;
        Closed += (_, _) => { Skin.Changed -= Rewear; Cinema.Changed -= Look; };
        (_view.Height, _view.VerticalAlignment) = (DockView.Tall, VerticalAlignment.Bottom);
        Width = 700;
        Height = DockView.Tall;

        _view.PreviewMouseLeftButtonDown += (_, _) => _panels.Pressed();
        _view.Clicked = Click;
        _view.Scrolled = async (i, way) => { if (i.Id == "sound" && await Task.Run(() => Volume.Nudge(way * 0.02)) is { } s && _panels.Last is { } last) ShowStatus(last with { Sound = s }); };
        _view.MenuFor = i => OpenMenu(i);
        _view.Moved = (i, to) => { Pins.Remove(i.Id); Pins.Insert(Math.Min(to, Pins.Count), i.Id); Refresh(); };
        _view.Unpinned = i => { if (i.Kind == DockKind.Folder) DockFolder.Switch(_settings, PathOf(i)); else Pins.Remove(i.Id); Refresh(); };
        _view.DragEnded = Save;
        _view.HoverChanged = () => { _soon.Stop(); _soon.Start(); };
        _view.Caught = async () => { if (_view.Items.Find(i => i.Kind == DockKind.Bin && !i.Leaving) is { } bin) _view.Catch(bin); await Task.Delay(900); CheckBin(); };
        _view.Recycled = files => { if (RecycleBin.Add(_hwnd, files) && _view.Items.Find(i => i.Kind == DockKind.Bin && !i.Leaving) is { } bin) _view.Catch(bin); CheckBin(); };
        _view.OverChanged = _ => PeekSoon();
        _peek.HoverChanged = PeekSoon;
        _peek.Picked = h => { ClosePeek(); Try("switch windows", () => BringUp(h)); _soon.Start(); };
        _peek.CloseAsked = h => { Native.PostMessageW(h, 0x10, 0, 0); _soon.Start(); };
        _peekSoon.Tick += (_, _) => { _peekSoon.Stop(); PeekNow(); };
        _sized.Tick += (_, _) => { _sized.Stop(); Place(); };
        _soon.Tick += (_, _) => { _soon.Stop(); Look(); };
        _beat.Tick += (_, _) => { _keys?.Beat(); Look(); };

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Native.MakeOverlay(_hwnd);
            HwndSource.FromHwnd(_hwnd)!.AddHook(OnMessage);
            _room = new(_hwnd, Room.Bottom);
            Program.StartGuard();
            _taskbar.Tuck();
            RegisterShellHookWindow(_hwnd);
            _focus = new();
            ListenToKeys();
            ShowTopBar(_settings.TopBar);
        };
        Loaded += async (_, _) =>
        {
            _apps = await AppList.Shared;
            _open = new(_apps);
            if (_settings.DockApps == null) { _settings.DockApps = _apps.TaskbarPins(); Save(); }
            Look();
            CheckBin();
            _beat.Start();
            await Task.Delay(4000);
            _ = Task.Run(Backdrop.Now);
            _ = OwnFiles.Renew();
            await Task.WhenAll(_apps.All.Where(a => !AppSearch.IsExtra(a)).Select(a => AppIcons.For(a.Id))); // so Start opens with all of them
            Card.Tidy();
        };
        _settings.Changed += SettingChanged;
        void Tock() { if (_view.Shown) Refresh(); }
        Local.Second += Tock;
        Closed += (_, _) => Local.Second -= Tock;
        AppList.Launched = id => Dispatcher.BeginInvoke(() => { AppUse.Count(_settings.Opened, id); Save(); });
        Display.Changed += ScreenChanged;
        Display.Keep(this, Place);
        SystemEvents.SessionEnding += SessionEnding;
        Closed += (_, _) =>
        {
            _settings.Changed -= SettingChanged;
            _beat.Stop();
            _sized.Stop();
            _focus?.Dispose();
            _keys?.Dispose();
            _switcher.Key(SwitchKey.Stop);
            Display.Changed -= ScreenChanged;
            SystemEvents.SessionEnding -= SessionEnding;
            DeregisterShellHookWindow(_hwnd);
            _watching?.Cancel();
            _panels.Leave();
            _start?.Close();
            _peekSoon.Stop();
            _peek.Close();
            _bar?.Close();
            _room?.Give();
            _taskbar.PutBack();
        };
    }

    /// <summary>Its colours follow by themselves.</summary>
    void Rewear(Fresh what)
    {
        if ((what & (Fresh.Made | Fresh.Form)) != 0) { _panels.Leave(); ClosePeek(); }
        if (!Skin.Dock.Clear) _pane.Put(Rect.Empty, 0);
        if ((what & Fresh.Icons) != 0) { _worn.Clear(); _shape = ""; Refresh(); }
        if ((what & Fresh.Size) != 0)
        {
            // While a slider is being pulled the window only grows, and the windows of the apps stay as they are until it has come to rest.
            _sized.Stop();
            _sized.Start();
            _view.Height = DockView.Tall;
            Place();
        }
        _view.InvalidateVisual();
    }
    readonly DispatcherTimer _sized = new() { Interval = TimeSpan.FromMilliseconds(700) };

    /// <summary>The icons as the look has them. Empty while they stay as they are.</summary>
    readonly Dictionary<ImageSource, ImageSource> _worn = [];
    ImageSource? Worn(ImageSource? icon)
    {
        if (icon == null || Skin.Icons == "normal") return icon;
        return _worn.TryGetValue(icon, out var w) ? w : _worn[icon] = IconPaint.Of(icon, Skin.Icons, Skin.Dock.Colour("Accent"));
    }

    internal static void PutGlass(GlassPane pane, DockView view, Rect pill, double fit)
    {
        if (!pill.IsEmpty && pane.ActualWidth > 0) pill = view.TransformToVisual(pane).TransformBounds(pill);
        double tall = DockView.PillH + DockView.Gap + 14;
        pane.Put(pill, DockView.Corner * 1.22 * fit, false, new(0, pane.ActualHeight - tall, pane.ActualWidth, tall));
    }

    List<string> Pins => _settings.DockApps ??= [];
    static string PathOf(DockItem folder) => folder.Id[DockFolder.Prefix.Length..];
    void Save() { try { _settings.Save(); } catch (IOException ex) { Log.Write("Dock settings: " + ex.Message); } }
    void ScreenChanged() => Dispatcher.BeginInvoke(() => { _start?.Leave(); _panels.Leave(); ClosePeek(); Look(); });
    void SessionEnding(object s, SessionEndingEventArgs e) => Dispatcher.Invoke(_taskbar.PutBack);

    // ---------- the time and the state of the PC ----------

    /// <summary>In a bar along the top, or at the end of the dock. Never both.</summary>
    void ShowTopBar(bool on)
    {
        _watching?.Cancel();
        _panels.Leave();
        _bar?.Close();
        _bar = null;
        if (on) (_bar = new(_settings) { Front = Front, Find = ToggleStart }).Show();
        else _ = Status.Watch(ShowStatus, (_watching = new()).Token);
        Refresh();
    }

    /// <summary>Something was switched on or off in the settings.</summary>
    void SettingChanged(string what)
    {
        if (what is nameof(Settings.WinKey) or nameof(Settings.AltTab)) ListenToKeys();
        else if (what == nameof(Settings.TopBar)) ShowTopBar(_settings.TopBar);
        else if (what == nameof(Settings.BarStyle)) { if (_bar != null) ShowTopBar(true); }
        else if (what == nameof(Settings.BarHides)) _bar?.Place();
        else if (what == Settings.LocalChanged) { Refresh(); _bar?.ShowTime(); }
        else if (what is nameof(Settings.DockHides) or nameof(Settings.Badges)) { Place(); Look(); }
    }

    void ShowStatus(Status s) { _panels.Show(s); Refresh(); }

    static IEnumerable<DockItem> StatusItems(Status? s, DateTime now, string? open)
    {
        DockItem Item(string id, string name, StatusFace face, double room) => new(id, DockKind.Status) { Name = name, Face = face, Room = room, Open = id == open };
        yield return Item("apps", "Background apps", new("\uE70E", Size: 12, Strength: 0.55), 28);
        if (s != null) yield return Item("network", BarView.NameFor(s.Net), new(BarView.GlyphFor(s.Net), s.Net is { Online: true, Wifi: true } ? "\uE701" : ""), 36);
        if (s?.Sound is { } v) yield return Item("sound", BarView.NameFor(v), new(BarView.GlyphFor(v)), 36);
        if (s?.Battery is { } b) yield return Item("battery", $"{b.Percent}%, {(b.Plugged ? "plugged in" : "on battery")}", new(Level: b.Percent / 100.0, Plugged: b.Plugged), 44);
        var clock = new StatusFace(Top: Local.Time(now, true), Bottom: Local.ClockDate(now));
        yield return Item("clock", "Calendar and notifications", clock, DockView.RoomFor(clock));
    }
    internal static List<DockItem> StatusFor(Status? s, DateTime now, string? open = null) => [new("line-status", DockKind.Line), .. StatusItems(s, now, open)];

    IntPtr OnMessage(IntPtr h, int m, IntPtr w, IntPtr l, ref bool handled)
    {
        // Explorer restarted, after a crash or an update, and brought a fresh taskbar with it.
        if (m == TaskbarCreated) { Log.Write("The taskbar restarted"); _ = Again(); }
        // An app wants attention. Without a taskbar button to blink, its icon hops instead.
        if (m == ShellHook && w == 0x8006 && l != Native.GetForegroundWindow() && _calling.Add(l)) Call(l);
        return IntPtr.Zero;
        async Task Again() { await Task.Delay(1500); if (IsVisible) { _taskbar.Tuck(); _room?.Forget(); Place(); _bar?.Place(true); } }
    }

    void Call(IntPtr window)
    {
        Look();
        if (_view.Items.Find(i => i.Windows.Any(w => w.Handle == window)) is not { } item) return;
        _keepUntil = DateTime.Now.AddSeconds(4);
        _view.Bounce(item, 4);
        Look();
    }

    /// <summary>Sized in steps, because resizing a window mid-animation shows.</summary>
    void Place()
    {
        double screen = Display.W, w = Math.Min(screen, Math.Ceiling((_view.RestWidth + 300) / 240) * 240);
        // Many open apps on a small screen: the whole dock gets smaller, with some room left for icons to grow under the mouse.
        double fit = Math.Round(Display.Fit(_view.RestWidth, screen - 130), 2);
        if (fit != _fit) { _fit = fit; _view.LayoutTransform = fit < 1 ? new System.Windows.Media.ScaleTransform(fit, fit) : System.Windows.Media.Transform.Identity; }
        if (Width != w) Width = w;
        double tall = _sized.IsEnabled ? Math.Max(Height, DockView.Tall) : DockView.Tall;
        if (Height != tall) Height = tall;
        Left = Display.Left + (screen - w) / 2;
        Top = Display.Bottom - Height;
        if (_sized.IsEnabled) return;
        if (_settings.DockHides) _room?.Give();
        else _room?.Take((int)(Scale * (DockView.PillH + 2 * DockView.Gap)));
    }
    static double Scale => Display.Scale;
    double _fit = 1;

    // ---------- four times a second ----------

    void Look()
    {
        if (_open == null) return;
        Cinema.Look(_hwnd);
        _windows = _open.Read();
        _opened.RemoveAll(h => !_windows.Any(w => w.Handle == h));
        _opened.AddRange(_windows.Select(w => w.Handle).Except(_opened).Reverse().ToList());
        Refresh();

        _taskbar.KeepAway();
        ShowFront();
        if (_bar != null) _bar.Needed = !SettingsScreen.IsUp && BarView.NeededBy(_windows, (int)(BarView.Reach * Scale), Display.Area);
        bool free = !Cinema.On && !UninstallScreen.InFront && !WelcomeScreen.InFront && !_switcher.IsUp;
        if (_view.Hovered || _view.Dragging || _menuOpen || _panels.IsOpen || _peek.IsOpen || _start != null || SettingsScreen.IsUp || !Blocked()) _keepUntil = Later(_keepUntil, DateTime.Now.AddMilliseconds(350));
        if (!free) { _panels.Leave(); ClosePeek(); }
        else if (_peek.IsOpen) ShowPeek(_view.Items.Find(i => i.Id == _peek.Id && !i.Leaving));
        _view.EdgeOn = free;
        _view.Gently = Cinema.On;
        _view.Shown = free && DateTime.Now < _keepUntil;

        if (free && ++_ticks % 4 == 0) { Native.KeepOnTop(_hwnd); _focus?.KeepOnTop(); }
        if (_ticks % 16 == 0) CheckBin();
        if (++_looks % 8 == 0 && _settings.Badges) _ = Count();
        static DateTime Later(DateTime a, DateTime b) => a > b ? a : b;
    }

    int _looks;
    async Task Count() { if (await _badges.Renew()) Refresh(); }

    /// <summary>Names the app in use on the top bar. Menus and panels don't count, so the name stays during those.</summary>
    void ShowFront()
    {
        IntPtr front = Native.GetForegroundWindow();
        _calling.Remove(front);
        if (_windows.Find(w => w.Handle == front) is { } now) _front = now.App;
        else if (Native.ClassOf(front) is "Progman" or "WorkerW" || _windows.All(w => w.Minimized)) _front = null;
        _bar?.ShowApp(Named(_front));
    }
    string? _front;
    string Named(string? app) => app == null ? "Desktop" : _apps?.ById(app)?.Name ?? Path.GetFileNameWithoutExtension(app);
    BarApp Front() => new(Named(_front), _front, [.. _windows.Where(w => w.App == _front)], [.. _windows.Where(w => w.App != _front)]);

    bool Blocked()
    {
        if (!_settings.DockHides) return false;
        double half = _view.RestWidth / 2 * _fit * Scale;
        var a = Display.Area;
        int l = (int)((a.L + a.R) / 2 - half), r = (int)((a.L + a.R) / 2 + half), t = (int)(a.B - (DockView.PillH + DockView.Gap) * Scale);
        return _windows.Any(w => !w.Minimized && w.Where.L < r && w.Where.R > l && w.Where.B > t + 2 && w.Where.T < a.B);
    }

    /// <summary>Pinned apps, then whatever else is running, then folders and the bin.</summary>
    void Refresh()
    {
        if (_apps == null) return;
        var byApp = _windows.GroupBy(w => w.App).ToDictionary(g => g.Key, g => g.ToList());
        _extras.RemoveAll(x => !byApp.ContainsKey(x) || Pins.Contains(x));
        _extras.AddRange(byApp.Keys.Where(k => !Pins.Contains(k) && !_extras.Contains(k)).Reverse());
        IntPtr front = Native.GetForegroundWindow();

        _calling.RemoveWhere(h => !_windows.Any(w => w.Handle == h));
        if (!_icons.TryGetValue("start", out var start)) _icons["start"] = start = Icons.Start();
        List<DockItem> line = [new("start", DockKind.Start) { Name = "Start", Icon = Worn(start) }];
        void Add(string id, bool pinned)
        {
            if (_apps.ById(id) is not { } app) return; // uninstalled for now: it comes back if the app does
            if (!_icons.TryGetValue(id, out var icon)) _icons[id] = icon = Icons.ForApp(id);
            var mine = byApp.GetValueOrDefault(id) ?? [];
            if (mine.Any(w => w.Handle == front)) _badges.Seen(id, DateTime.Now);
            int count = _settings.Badges ? _badges.For(id, app.Name, mine.Select(w => Native.TitleOf(w.Handle)), _settings.ToastsCleared) : 0;
            line.Add(new(id, DockKind.App) { Name = app.Name, Icon = Worn(icon), Pinned = pinned, Windows = mine, Count = count, Active = mine.Any(w => w.Handle == front), Calling = mine.Any(w => _calling.Contains(w.Handle)) });
        }
        foreach (string id in Pins.ToList()) Add(id, true);
        if (_extras.Count > 0 && line.Count > 0) line.Add(new("line-extras", DockKind.Line));
        foreach (string id in _extras) Add(id, false);
        if (line.Count > 0) line.Add(new("line-bin", DockKind.Line));
        foreach (string path in DockFolder.In(_settings))
        {
            string id = DockFolder.Prefix + path;
            if (!_icons.TryGetValue(id, out var icon)) _icons[id] = icon = Icons.Load(path);
            line.Add(new(id, DockKind.Folder) { Name = DockFolder.NameOf(path), Icon = Worn(icon), Pinned = true, Open = id == _panels.OpenId });
        }
        if (!_icons.TryGetValue("bin", out var bin)) _icons["bin"] = bin = Icons.RecycleBin();
        line.Add(new("bin", DockKind.Bin) { Name = "Recycle Bin", Icon = bin });
        if (!_settings.TopBar) line.AddRange(StatusFor(_panels.Last, Local.Calm(DateTime.Now, _view.Shown), _panels.OpenId));

        string shape = string.Join("|", line.Select(i => $"{i.Id}{i.Pinned}{i.Active}{i.Calling}{i.Count}{i.Face}{i.Open}{i.Name}{string.Join(",", i.Windows.Select(w => w.Handle))}"));
        if (shape == _shape) return;
        _shape = shape;
        _view.Sync(line);
        Place();
    }

    async void CheckBin()
    {
        if (_checkingBin) return;
        _checkingBin = true;
        bool empty = await Task.Run(RecycleBin.IsEmpty);
        _checkingBin = false;
        if (empty == _binEmpty && _icons.GetValueOrDefault("bin") != null) return;
        _binEmpty = empty;
        _icons["bin"] = Icons.RecycleBin();
        _shape = "";
        Refresh();
    }

    // ---------- our own Start ----------

    void ListenToKeys()
    {
        _keys?.Dispose();
        _keys = !_settings.WinKey && !_settings.AltTab ? null : new(
            _settings.WinKey ? () => Dispatcher.BeginInvoke(DispatcherPriority.Send, ToggleStart) : null,
            _settings.AltTab ? k => Dispatcher.BeginInvoke(DispatcherPriority.Send, () => _switcher.Key(k)) : null);
    }

    async void ToggleStart()
    {
        if (_start != null) { _start.Leave(); return; }
        _panels.Leave();
        SettingsScreen.Shut(true);
        var apps = await AppList.Shared;
        if (_start != null) return;
        var s = _start = new(_settings, apps, _hwnd, () => { Refresh(); Look(); }, Uninstall);
        s.Gone = () => { if (_start == s) _start = null; Look(); };
        IntPtr[] above = [_hwnd, .. BarWindow.WithNotch];
        foreach (var h in above) Native.KeepOnTop(h);
        s.Behind = () => Native.Lowest(above);
        s.MenuOpen = () => _menuOpen || Environment.TickCount64 - _menuShut < 300;
        s.Show();
    }

    void Uninstall(AppInfo a) => UninstallScreen.Open(a, _apps!, async () =>
    {
        await _apps!.Renew(true);
        if (_apps.ById(a.Id) is { Gone: false }) return; // Windows still lists it
        _settings.Opened.Remove(a.Id);
        _settings.Other.Remove(a.Id);
        Pins.Remove(a.Id);
        Save();
        Refresh();
    }, BinForLanding);

    /// <summary>The dock comes up to catch the bin of the uninstall screen. Says where its own bin is.</summary>
    Point? BinForLanding()
    {
        if (_view.Items.Find(i => i.Kind == DockKind.Bin && !i.Leaving) is not { } bin) return null;
        _keepUntil = DateTime.Now.AddMilliseconds(UninstallView.Landing + 1100);
        Look();
        Catch();
        return new(Left - Display.Left + _fit * _view.MiddleOf(bin), Top - Display.Top + Height - _fit * (DockView.Gap + DockView.PillH / 2));
        async void Catch() { await Task.Delay(UninstallView.Landing - 40); _view.Bounce(bin); }
    }

    // ---------- pictures of an app's windows ----------

    /// <summary>Rest on an icon and they open. Once open, they follow quickly to the next one, and wait a moment for the mouse to get to them.</summary>
    void PeekSoon()
    {
        _peekSoon.Stop();
        bool app = _view.Over is { Windows.Count: > 0 };
        if (_peek.Hovered || !app && !_peek.IsOpen) return;
        _peekSoon.Interval = TimeSpan.FromMilliseconds(!_peek.IsOpen ? 420 : app ? 110 : 300);
        _peekSoon.Start();
    }

    void PeekNow()
    {
        if (_peek.Hovered) return;
        if (_view.Over is { Windows.Count: > 0 } i && !_panels.IsOpen && !_menuOpen && !_view.Dragging) ShowPeek(i); else ClosePeek();
    }

    void ShowPeek(DockItem? i)
    {
        if (i is not { Windows.Count: > 0 } || _panels.IsOpen || _menuOpen || _view.Dragging) { ClosePeek(); return; }
        _peek.ShowFor(i.Id, [.. i.Windows.OrderBy(w => _opened.IndexOf(w.Handle)).Select(w => (w.Handle, Native.TitleOf(w.Handle)))], Left + _fit * _view.Middle(i));
        Hush();
    }

    void ClosePeek() { _peekSoon.Stop(); _peek.Leave(); Hush(); }

    /// <summary>No names above the icons while something else is there.</summary>
    void Hush() { _view.Quiet = _panels.IsOpen || _peek.IsOpen || _menuOpen; _view.Flat = _panels.IsOpen || _menuOpen; }

    // ---------- clicking ----------

    void Click(DockItem i)
    {
        ClosePeek();
        if (i.Kind == DockKind.Start) { ToggleStart(); return; } // also shuts the settings
        // Start must not give the focus back to the app from before: only who has it may pass it on to the one you clicked.
        bool overStart = _start != null || SettingsScreen.IsUp;
        SettingsScreen.Shut(i.Kind is not (DockKind.Status or DockKind.Folder));
        _start?.Leave(i.Kind is not (DockKind.Status or DockKind.Folder));
        if (overStart) StartView.AllowFront();
        double middle = Left + _fit * _view.MiddleOf(i);
        if (i.Id == "apps" && !Display.Is11) { int x = (int)(middle * Scale), y = (int)((Display.Bottom - DockView.PillH - 2 * DockView.Gap) * Scale); Task.Run(() => Panels.Guarded("Background apps", () => Tray.ShowTheirs(x, y))); return; }
        if (i.Kind is DockKind.Status or DockKind.Folder) { _panels.Open(i.Id, middle); return; }
        _panels.Leave();
        Try("open " + i.Name, () =>
        {
            if (i.Kind == DockKind.Bin) { Start("shell:RecycleBinFolder"); return; }
            if (i.Windows.Count == 0) { _view.Bounce(i); AppList.Launch(i.Id); return; }
            // Already in front: put it away, or go round its windows if it has several.
            IntPtr front = overStart ? 0 : Native.GetForegroundWindow();
            bool isFront = i.Windows.Any(w => w.Handle == front);
            if (isFront && i.Windows.Count == 1) Native.ShowWindowAsync(front, 6);
            else BringUp(isFront ? i.Windows[^1].Handle : i.Windows[0].Handle);
        });
        _soon.Start();
    }

    static void BringUp(IntPtr h)
    {
        if (Native.IsIconic(h)) Native.ShowWindowAsync(h, 9);
        Native.SetForegroundWindow(h);
    }
    static void Start(string what) => Process.Start(new ProcessStartInfo(what) { UseShellExecute = true })?.Dispose();
    static void Try(string what, Action a) { try { a(); } catch (Exception ex) { Log.Write($"Dock couldn't {what}: {ex.Message}"); } }

    void OpenMenu(DockItem i)
    {
        ClosePeek();
        _panels.Leave();
        if (_menu is { } old) old.IsOpen = false;
        // Above the dock and centred on the icon, so that it never lies over the dock.
        var menu = _menu = new ContextMenu
        {
            PlacementTarget = _view, Placement = PlacementMode.Custom,
            CustomPopupPlacementCallback = (popup, target, _) => [new(DockView.MenuAt(popup, target, _view.MiddleOf(i), _view.ActualWidth, _view.ActualHeight), PopupPrimaryAxis.None)],
        };
        void Add(string text, Action does, bool? ticked = null)
        {
            var m = new MenuItem { Header = text, IsCheckable = ticked != null, IsChecked = ticked == true };
            m.Click += (_, _) => Try(text.ToLowerInvariant(), does);
            menu.Items.Add(m);
        }
        if (i.Kind == DockKind.Start)
        {
            Add("Windows' own Start", Panels.Start);
            Add("Windows' tools", Panels.StartMenuTools);
        }
        else if (i.Kind == DockKind.Bin)
        {
            Add("Open", () => Start("shell:RecycleBinFolder"));
            if (!_binEmpty) Add("Empty Recycle Bin...", () => { RecycleBin.Empty(_hwnd); CheckBin(); });
        }
        else if (i.Kind == DockKind.Folder)
        {
            Add("Open", () => Start(PathOf(i)));
            Add("Keep in dock", () => { DockFolder.Switch(_settings, PathOf(i)); Save(); Refresh(); }, true);
        }
        else if (i.Kind == DockKind.Status)
        {
            Add("Windows' quick settings", Panels.QuickSettings);
            Add("Windows' notifications", Panels.Notifications);
        }
        else
        {
            foreach (var w in i.Windows.Count > 1 ? i.Windows : []) Add(Native.TitleOf(w.Handle), () => BringUp(w.Handle));
            Add(i.Windows.Count == 0 ? "Open" : "Open another", () => { if (i.Windows.Count == 0) _view.Bounce(i); AppList.Launch(i.Id); });
            Add("Keep in dock", () => { if (!Pins.Remove(i.Id)) Pins.Add(i.Id); Save(); Refresh(); }, i.Pinned);
            if (i.Windows.Count > 0) Add(i.Windows.Count == 1 ? "Close" : $"Close all {i.Windows.Count} windows", () => { foreach (var w in i.Windows) Native.PostMessageW(w.Handle, 0x10, 0, 0); });
        }
        Add("Settings", () => { _start?.Leave(true); SettingsScreen.Open(_settings); });
        menu.Closed += (_, _) =>
        {
            if (_menu != menu) return; // the next one is already open
            _menu = null;
            _menuShut = Environment.TickCount64;
            Hush();
            if (!_view.IsMouseOver) _view.Hover(false);
        };
        menu.IsOpen = true;
        if (!menu.IsOpen) _menu = null; // Windows wouldn't show it
        Hush();
    }
}
