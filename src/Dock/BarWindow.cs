using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>
/// When the bar shows. It gives way to windows that need its space, and comes back when the mouse is pushed against the top
/// edge for a moment. Clicking there right away means something else, like a browser's tab, so then it stays away.
/// </summary>
public sealed class Reveal
{
    static readonly TimeSpan Push = TimeSpan.FromMilliseconds(220), Linger = TimeSpan.FromMilliseconds(350);
    DateTime? _since;
    bool _clicked;
    DateTime _until;
    public bool Shown { get; private set; } = true;

    /// <param name="needed">A window needs the space.</param>
    /// <param name="edge">The mouse is against the top edge.</param>
    /// <param name="over">The mouse is where the bar is, or would be.</param>
    public bool Step(DateTime now, bool needed, bool edge, bool over, bool pressed)
    {
        if (edge) { _since ??= now; _clicked |= pressed; }
        else (_since, _clicked) = (null, false);
        bool asked = _since is { } since && !_clicked && now - since >= Push;
        if (!needed || asked || (over && Shown)) _until = now + Linger;
        return Shown = now < _until;
    }
}

/// <summary>The app in front, its windows with the front one first, and the windows of all the others. Without an id it is the desktop.</summary>
public sealed record BarApp(string Name, string? Id, List<Win> Windows, List<Win> Others);

/// <summary>The bar along the top of the screen, and what opens from it. It makes way for fullscreen games and videos.</summary>
public sealed class BarWindow : Window
{
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    readonly Settings _settings;
    readonly string _style;
    readonly BarView _view;
    readonly TranslateTransform _move = new();
    readonly Reveal _reveal = new();
    readonly DispatcherTimer _beat = new() { Interval = TimeSpan.FromMilliseconds(500) }, _edge = new() { Interval = TimeSpan.FromMilliseconds(40) };
    readonly CancellationTokenSource _stop = new();
    IntPtr _hwnd;
    Room? _room;
    readonly PanelHost _panels;
    bool _menuOpen, _shown = true, _away;

    /// <summary>A window reaches into the bar's space.</summary>
    public bool Needed { get; set; }
    /// <summary>What was in front last, looked up when its menu opens.</summary>
    public Func<BarApp> Front { get; set; } = () => new("Desktop", null, [], []);
    /// <summary>Opens Start, where you can type at once.</summary>
    public Action Find { get; set; } = () => { };

    public BarWindow(Settings settings)
    {
        _settings = settings;
        _style = BarStyle.Mend(settings.BarStyle);
        _view = new(_style);
        _panels = new(settings, () => _hwnd, false) { Make = Make, Changed = () => _view.Light(_panels!.OpenId) };
        Card.Small(this, _style == BarStyle.Clear ? Skin.Dark : Skin.Notch);
        Title = "Top bar";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = ShowActivated = false;
        UseLayoutRounding = true;
        FontFamily = new("Segoe UI Variable Text, Segoe UI");
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Content = _view;
        Height = _view.Height;
        _view.RenderTransform = _move;
        _move.Changed += (_, _) => _view.Slides();
        _view.ContextMenu = Menu();

        _view.Clicked = Click;
        _view.Entered = Enter;
        _view.Scrolled = async by => { if (await Task.Run(() => Volume.Nudge(by)) is { } s && _panels.Last is { } last) Show(last with { Sound = s }); };
        _view.PreviewMouseLeftButtonDown += (_, _) => _panels.Pressed();
        _view.MouseLeftButtonDown += (_, _) => _panels.Leave(); // on the bar, but on nothing in particular
        _beat.Tick += (_, _) => Beat();
        _edge.Tick += (_, _) => Edge();
        Skin.Changed += Rewear;
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Native.MakeOverlay(_hwnd);
            _room = new(_hwnd, Room.Top);
        };
        Display.Keep(this, () => Place());
        Loaded += (_, _) =>
        {
            Beat();
            _beat.Start();
            Local.Second += ShowTime;
            _edge.Start();
            _ = Status.Watch(Show, _stop.Token);
        };
        LocationChanged += (_, _) => _view.Slides();
        Cinema.Changed += MakeWay;
        Closed += (_, _) => { Cinema.Changed -= MakeWay; Skin.Changed -= Rewear; Local.Second -= ShowTime; _beat.Stop(); _edge.Stop(); _stop.Cancel(); _panels.Leave(); _room?.Give(); Notch?.Join(false); };
    }

    static int Px(double dip) => (int)Math.Round(dip * Display.Scale);
    static NotchWindow? Notch => Application.Current.Windows.OfType<NotchWindow>().Where(n => n.IsLoaded).MaxBy(n => n.IsVisible);
    /// <summary>What stays in front of a screen of ours: this bar, and the notch in front of it.</summary>
    internal static IntPtr[] WithNotch => [.. new Window?[] { Application.Current.Windows.OfType<BarWindow>().FirstOrDefault(b => b.IsVisible), Notch is { IsVisible: true } n ? n : null }.OfType<Window>().Select(w => new WindowInteropHelper(w).Handle)];
    public void ShowApp(string name) => _view.ShowApp(name);
    void Show(Status s) { _view.Show(s); _panels.Show(s); }

    // ---------- what opens ----------

    long _swapped;
    internal string? OpenId => _panels.OpenId;
    internal BarView View => _view;
    void Click(string id, double x)
    {
        if (id == "find") { _panels.Leave(); Find(); return; }
        // The mouse came over it, that opened it, and the click is only the end of the same movement.
        if (_panels.OpenId == id && Environment.TickCount64 - _swapped < 500) return;
        if (id == "apps" && !Display.Is11) { int at = Px(Left + x), y = Px(Display.Top + BarView.Reach); Task.Run(() => Panels.Guarded("Background apps", () => Tray.ShowTheirs(at, y))); return; }
        _panels.Open(id, Left + x);
    }

    /// <summary>Once one of them is open, the others follow the mouse. Windows' list of background apps only opens for a click.</summary>
    void Enter(string id, double x)
    {
        if (_panels.OpenId is not { } open || open == id || id is "find" or "apps" || open == "apps" || id == "control" && open is "network" or "sound") return;
        _swapped = Environment.TickCount64;
        _panels.Open(id, Left + x);
    }

    async Task<BarPage?> Make(string id, double x)
    {
        switch (id)
        {
            case "face": return new FacePage(() => SettingsScreen.Open(_settings), () => SettingsScreen.Open(_settings, SettingsView.LooksPart));
            case "app": return new AppPage(Front(), h => { if (Native.IsIconic(h)) Native.ShowWindowAsync(h, 9); Native.SetForegroundWindow(h); });
            case "capture": return new CapturePage(Front().Windows.FirstOrDefault()?.Handle ?? 0);
            case "battery": return new BatteryPage(null); // the brightness is with the switches
            case "places": return new PlacesPage(await PlacesPage.Ready());
            case "control": return new ControlPage(_settings, await ControlPage.Ready()) { Open = more => _panels.Open(more, x) };
            default: return null;
        }
    }

    // ---------- where it is, and when ----------

    void Rewear(Fresh what)
    {
        if ((what & (Fresh.Form | Fresh.Made)) == 0) return;
        _view.Refit();
        Height = _view.Height;
        Place();
        Join();
    }

    /// <summary>In one piece, the notch grows out of the bar instead of the edge of the screen.</summary>
    internal void Join() { if (Notch is { } n) n.Join(_shown && (!_away || n.Away) && _style == BarStyle.One); }

    /// <param name="again">Explorer restarted and has forgotten the space that was kept.</param>
    public void Place(bool again = false)
    {
        var to = (Display.Left, Display.Top, Display.W);
        if ((Left, Top, Width) != to) _panels.Leave(); // not for new colours only: a switch on a panel can be what brings those
        (Left, Top, Width) = to;
        if (again) _room?.Forget();
        if (_settings.BarHides) _room?.Give(); else _room?.Take(Px(BarView.Reach));
    }

    ContextMenu Menu()
    {
        var windows = new MenuItem { Header = "Windows' quick settings" };
        windows.Click += (_, _) => Panels.QuickSettings(Px(Width - 200), Px(BarView.Reach + 6));
        var center = new MenuItem { Header = "Windows' notifications" };
        center.Click += (_, _) => Panels.Notifications();
        var settings = new MenuItem { Header = "Settings" };
        settings.Click += (_, _) => SettingsScreen.Open(_settings);
        var menu = new ContextMenu { Items = { windows, center, settings } };
        menu.Opened += (_, _) => _menuOpen = true;
        menu.Closed += (_, _) => _menuOpen = false;
        return menu;
    }

    void Edge()
    {
        if (!IsVisible || _away || !Native.GetCursorPos(out var p)) return;
        var a = Display.Area;
        bool here = p.X >= a.L && p.X < a.R && p.Y >= a.T;
        bool edge = here && p.Y == a.T && Notch?.Covers(p.X) != true, pressed = ((GetAsyncKeyState(1) | GetAsyncKeyState(2)) & 0x8000) != 0;
        bool needed = Needed && _settings.BarHides && !_panels.IsOpen && !_menuOpen;
        bool show = _reveal.Step(DateTime.Now, needed, edge, here && p.Y < a.T + Px(BarView.Reach), pressed);
        if (show == _shown) return;
        _shown = show;
        Motion.To(_move, TranslateTransform.YProperty, show ? 0 : -_view.Height - 2, show ? 420 : 300, show ? 0.85 : 1);
        Join();
    }

    /// <summary>How far up the bar and the notch go for a full screen app. The same for both, as they can be one piece.</summary>
    internal static double Far => Math.Max(BarView.Reach + BarGround.Below, Notch?.Deep ?? 0) + 4;

    /// <summary>Slides away while an app fills the screen, and back in afterwards.</summary>
    void MakeWay()
    {
        if (_away == Cinema.On) return;
        _away = Cinema.On;
        if (_away)
        {
            _panels.Leave();
            Motion.To(_move, TranslateTransform.YProperty, -Far, Cinema.Out, then: () => { if (_away) Hide(); });
        }
        else
        {
            if (!IsVisible)
            {
                _move.BeginAnimation(TranslateTransform.YProperty, null);
                _move.Y = -Far;
                Show();
            }
            Edge(); // a window may need the space by now
            if (_shown) Motion.To(_move, TranslateTransform.YProperty, 0, Cinema.Back);
        }
        Join();
    }

    internal void ShowTime() => _view.ShowTime(Local.Calm(DateTime.Now, _shown && !_away && IsVisible));

    internal void Beat()
    {
        ShowTime();
        Cinema.Look(_hwnd);
        MakeWay();
        // Always right behind the notch, never over it.
        if (Notch is { IsVisible: true } notch) Native.PutBehind(_hwnd, new WindowInteropHelper(notch).Handle);
        else if (IsVisible) Native.KeepOnTop(_hwnd);
        Join();
    }
}
