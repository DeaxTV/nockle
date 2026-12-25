using System.Diagnostics;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NockleApp;

/// <summary>The window itself: opening and closing, tabs, the closed bar and the menu. Each tab has its own file.</summary>
public partial class NotchWindow : Window
{
    static double ClosedCorner => Math.Clamp(Skin.Of(13), 6, 17);
    static double OpenCorner => Skin.OpenCorner(Skin.Round);
    const double OpenW = 720, OpenH = 266;
    /// <summary>As tall as the top bar, and a little more where it grows out of that.</summary>
    double ClosedH => BarView.Tall + (_joined ? 10 : 0);
    bool _joined;
    const double WindowClosedH = 70, WindowOpenH = 320;

    readonly Settings _settings;
    readonly DispatcherTimer _hoverIn = new() { Interval = TimeSpan.FromMilliseconds(150) };
    readonly DispatcherTimer _hoverOut = new() { Interval = TimeSpan.FromMilliseconds(100) };
    readonly DispatcherTimer _saveNote = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly DispatcherTimer _beat = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly DispatcherTimer _statusOff = new() { Interval = TimeSpan.FromSeconds(2.5) };

    IntPtr _hwnd, _previousApp;
    bool _open, _peek, _menuOpen, _draggingOut, _loadingNote;
    int _outsideTicks, _tab;
    double _targetW, _targetH;
    string _flash = "";
    DateTime _flashUntil;

    FrameworkElement[] AllPages => [HomePage, CrewPage, ShelfPage, CopiedPage, NotesPage];
    RadioButton[] AllTabs => [TabHome, TabCrew, TabShelf, TabCopied, TabNotes];
    const int CopiedAt = 3;

    public NotchWindow()
    {
        _settings = Settings.Load();
        Skin.Apply(_settings);
        Card.Small(this, Skin.Notch);
        Resources.MergedDictionaries.Add(Skin.Notch.Book);
        InitializeComponent();
        MediaFull.Resources.MergedDictionaries.Add(Skin.Dark.Book);
        MiniEq.Fill = Skin.Notch["Text"];
        Pane.Of = Skin.Notch;
        Isle.Drawn = PutGlass;
        Wear();
        BuildMenu();
        RebuildCrew();
        BuildHome();
        BuildLive();
        BuildHovers();
        ShowMedia(null);
        ShowHome();
        ShowTimer();
        ShowClock();

        _hoverIn.Tick += (_, _) => { _hoverIn.Stop(); if (CursorInside()) Open(); };
        _hoverOut.Tick += (_, _) => { if (Left > Display.Offstage) CloseWhenLeft(); };
        _saveNote.Tick += (_, _) => SaveNote();
        _beat.Tick += (_, _) => Beat();
        _statusOff.Tick += (_, _) => { _statusOff.Stop(); Motion.Fade(Status, 0, 200); Motion.Fade(Clock, 1, 300, 120); };

        Whole.MouseEnter += (_, _) => { if (_open || _live is Live.Toast or Live.Shot) return; _peek = true; ShowClosed(); Perk(true); _hoverIn.Start(); };
        Whole.MouseLeave += (_, _) => { _hoverIn.Stop(); _peek = false; Perk(false); if (!_open) ShowClosed(); };
        ClosedBar.MouseLeftButtonUp += (_, _) => { _hoverIn.Stop(); Open(); };
        Sill.MouseLeftButtonUp += (_, _) => { if (_live != Live.None) return; _hoverIn.Stop(); Open(); };
        DragEnter += OnDragOver;
        DragOver += OnDragOver;
        DragLeave += (_, _) => ShelfGlow(false);
        Drop += OnDrop;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Close_(); e.Handled = true; } };

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Native.MakeOverlay(_hwnd);
            Place();
            if (!_settings.Notch) (_away, _slide.Y) = (true, -WindowOpenH); // never seen
        };
        Loaded += (_, _) =>
        {
            _beat.Start();
            StartCrew();
            FindAis();
            WatchMusic();
            WatchScreenshots();
            WatchPopUps();
            WatchCopies();
            RefreshWeather();
            ShowParts();
            if (_away) Hide();
        };
        Closed += (_, _) => { _use.Save(); foreach (var t in new[] { _beat, _hoverIn, _hoverOut, _saveNote, _statusOff, _liveTick }) t.Stop(); };
        Display.Keep(this, Place);
        SystemEvents.SessionEnding += (_, _) => Dispatcher.Invoke(SaveNote);
        LocationChanged += (_, _) => Pane.Moved();
        ((FrameworkElement)Content).RenderTransform = _slide;
        _slide.Changed += (_, _) => Pane.Moved();
        Cinema.Changed += MakeWay;
        Skin.Changed += Rewear;
        void Tock() { if (_open) ShowClock(); }
        Local.Second += Tock;
        Closed += (_, _) => { Cinema.Changed -= MakeWay; Skin.Changed -= Rewear; Local.Second -= Tock; };
    }

    // ---------- the look ----------

    void Wear()
    {
        Sill.Height = Skin.Gap;
        MediaGlow.Visibility = Skin.Notch.Clear ? Visibility.Hidden : Visibility.Visible; // would be a pane on the pane
        Isle.InvalidateVisual();
        Isle.InvalidateArrange();
    }

    /// <summary>Colours and corners follow by themselves. This is for the form, and for what is worked out from the colours.</summary>
    void Rewear(Fresh what)
    {
        if ((what & (Fresh.Made | Fresh.Form)) == 0) return;
        Wear();
        if ((what & Fresh.Made) != 0)
        {
            GlowSong();
            ShowCrew();
            if (_detail) ShowSessions();
            if (NoteCard.IsVisible) ShowLatestNote();
            if (_note != null) NoteSheet.Background = Tint(_note);
            else if (_tab == 4) foreach (var (card, n) in NoteCards.Children.OfType<Border>().Skip(1).Zip(_noteList)) card.Background = Tint(n);
        }
        Round(CoverFrame.RenderSize);
        Height = _open ? WindowOpenH + Skin.Gap : Height;
        if (!_open) ShowClosed();
        Shrink();
        double corner = _open ? OpenCorner : _live is Live.Toast or Live.Shot ? BoxCorner : ClosedCorner;
        Motion.To(Isle, Island.CornerProperty, corner, 200);
        PutGlass();
    }

    void Round(Size cover) => CoverFrame.Clip = new RectangleGeometry(new Rect(cover), Skin.Of(18), Skin.Of(18));

    void PutGlass()
    {
        if (Pane.ActualWidth < 1) return;
        var at = Isle.Body;
        at.Offset((Pane.ActualWidth - Isle.RenderSize.Width) / 2, Skin.Gap);
        // As wide as it is going to be, at once.
        double wide = Math.Max(at.Width, _targetW) + 80;
        Pane.Put(at, Isle.Round, !Skin.Floating, new(at.Left + (at.Width - wide) / 2, 0, wide, Pane.ActualHeight), Isle.Brow > 0 ? Isle.Brow : 0);
    }

    /// <summary>The top bar is one piece with the notch now, or no longer. Its edge moves the same way as the bar slides.</summary>
    internal void Join(bool on)
    {
        if (_joined == on) return;
        _joined = on;
        if (IsVisible) Motion.To(Isle, Island.BrowProperty, on ? BarView.Tall : 0, on ? 420 : 300, on ? 0.85 : 1);
        else { Isle.BeginAnimation(Island.BrowProperty, null); Isle.Brow = on ? BarView.Tall : 0; }
        if (!_open) ShowClosed();
    }

    // ---------- placing, opening, closing ----------

    void Place() { if (Left > Display.Offstage) (Left, Top) = (Display.Left + (Display.W - Width) / 2, Display.Top); }

    /// <summary>Twice a second: everything that depends on the clock or on the rest of Windows.</summary>
    internal void Beat()
    {
        Cinema.Look(_hwnd);
        MakeWay();
        if (++_beats > 120 && _beats % 20 == 0) { Updates.Look(_settings); if (_settings.Notch && Power.Away() < TimeSpan.FromSeconds(20)) TellAboutUpdate(); } // not right at the start
        if (_beats % 6 == 0) _popUps?.Check();
        if (!_settings.Notch) return; // nothing of it is there
        if (IsVisible && !_open) Native.KeepOnTop(_hwnd);

        // Nobody is watching, or the battery is paying for it: move less.
        var battery = Power.Battery();
        Critter.Rest = !_onStage && Power.Away() > TimeSpan.FromMinutes(15); // long enough to sit back and watch them work
        Critter.Slow = battery is { Plugged: false };

        if (_timer.JustFinished())
        {
            SystemSounds.Exclamation.Play();
            Flash("Time's up", 12);
        }
        if (_timer.Running || TimerStop.IsVisible) ShowTimer();
        if (_open) ShowClock();
        else ShowClosed();
        RefreshLimits();
        if (!_onStage) _use.Look(_crew);
        RefreshWeather();
        if (_beats % 240 == 0 && Power.Away() < TimeSpan.FromMinutes(5)) FindAis(); // every two minutes: one may have come or gone
    }
    int _beats;

    bool _away;
    readonly TranslateTransform _slide = new();
    internal bool Away => _away;
    /// <summary>How far down it reaches.</summary>
    internal double Deep => Isle.ActualHeight + Skin.Gap;

    /// <summary>Slides away while an app fills the screen, unless you are using it, or when it is switched off, and back in afterwards.</summary>
    void MakeWay()
    {
        bool away = (Cinema.On || !_settings.Notch) && !_open && !_onStage;
        if (away == _away) return;
        _away = away;
        if (away) { Motion.To(_slide, TranslateTransform.YProperty, -BarWindow.Far, Cinema.Out, then: () => { if (_away) Hide(); }); return; }
        if (!IsVisible)
        {
            _slide.BeginAnimation(TranslateTransform.YProperty, null);
            _slide.Y = -BarWindow.Far;
            Show();
        }
        Motion.To(_slide, TranslateTransform.YProperty, 0, Cinema.Back);
    }

    bool CursorInside()
    {
        if (!IsVisible || !Native.GetCursorPos(out var p)) return false;
        var at = Isle.PointFromScreen(new Point(p.X, p.Y));
        return at.X >= -4 && at.Y >= -4 - Skin.Gap && at.X <= Isle.ActualWidth + 4 && at.Y <= Isle.ActualHeight + 8;
    }

    void Open(RadioButton? tab = null)
    {
        if (tab is { IsChecked: false }) tab.IsChecked = true;
        if (_open) return;
        _open = true;
        _outsideTicks = 0;
        MakeWay();
        EndLive();
        Height = WindowOpenH + Skin.Gap; // the window is only tall while it has to be, which keeps drawing cheap
        OpenPanel.Visibility = Visibility.Visible;
        ShowClock();
        RefreshPage();
        // It drops open and gives a little at the bottom. What is in it falls along, one part after the other.
        Resize(OpenW, OpenH, OpenCorner, 640, 0.68);
        Lift(OpenPanel, 0, 0);
        Lift(ClosedBar, 10, 160);
        Motion.Fade(OpenPanel, 1, 160, 50);
        Motion.Fade(ClosedBar, 0, 110);
        Motion.Enter(TabBar, 0, -14, 50);
        int delay = 90;
        foreach (var part in Parts(AllPages[_tab])) { Motion.Enter(part, 0, -26, delay); delay += 55; }
        if (_tab == 0 && !_editing) GreetHome(200);
        Dispatcher.BeginInvoke(() => MovePill(false), DispatcherPriority.Loaded);
        _hoverOut.Start();
    }

    IEnumerable<FrameworkElement> Parts(FrameworkElement page) => page == HomePage && !_editing ? OnBoard().Select(w => w.Face) : page == CrewPage && !_detail ? CrewStage.Children.OfType<FrameworkElement>() : [page];

    void Close_()
    {
        if (!_open) return;
        _open = false;
        _peek = false;
        _hoverOut.Stop();
        SaveNote();
        if (Native.GetForegroundWindow() == _hwnd && _previousApp != IntPtr.Zero) Native.SetForegroundWindow(_previousApp);
        Native.MakeOverlay(_hwnd);
        Lift(OpenPanel, -34, 170); // pulled back up
        Lift(ClosedBar, 0, 0);
        Motion.Fade(OpenPanel, 0, 130, then: () => { if (!_open) OpenPanel.Visibility = Visibility.Hidden; });
        Motion.Enter(ClosedBar, 0, -12, 150);
        Perk(false);
        ShowClosed();
    }

    static void Lift(FrameworkElement e, double to, int ms)
    {
        var (move, _) = Motion.Parts(e);
        if (ms == 0) { move.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null); move.Y = to; }
        else Motion.To(move, System.Windows.Media.TranslateTransform.YProperty, to, ms);
    }

    void CloseWhenLeft()
    {
        bool typing = Keyboard.FocusedElement is TextBox && Native.GetForegroundWindow() == _hwnd;
        if (_menuOpen || typing || Glider.Held || CursorInside()) { _outsideTicks = 0; return; }
        if (++_outsideTicks >= 4) Close_();
    }

    void Resize(double w, double h, double corner, int ms, double damping)
    {
        if (Math.Abs(_targetW - w) < 1 && Math.Abs(_targetH - h) < 1) return;
        (_targetW, _targetH) = (w, h);
        Motion.To(Isle, WidthProperty, w, ms, damping);
        Motion.To(Isle, Island.CornerProperty, corner, ms);
        Motion.To(Isle, HeightProperty, h, ms, damping, then: Shrink);
    }

    /// <summary>The window is only tall while it has to be.</summary>
    void Shrink() { if (!_open && IsLoaded) Height = (_live is Live.Toast or Live.Shot ? WindowToastH : WindowClosedH) + Skin.Gap; }

    // ---------- tabs ----------

    void TabChanged(object sender, RoutedEventArgs e)
    {
        if (NotesPage is null) return; // still loading the window
        SaveNote();
        if (_editing) ToggleEdit(this, e);
        int from = _tab;
        _tab = Array.IndexOf(AllTabs, (RadioButton)sender);
        for (int i = 0; i < AllPages.Length; i++) AllPages[i].Visibility = i == _tab ? Visibility.Visible : Visibility.Collapsed;
        Show(EditButton, _tab == 0 && !_editing && _widgets.Any(Available));
        Show(ClearButton, false);
        RefreshPage();
        if (_open) Motion.Enter(AllPages[_tab], _tab > from ? 36 : -36, 0);
        if (_open && _tab == 0) GreetHome(60);
        Dispatcher.BeginInvoke(() => MovePill(_open), DispatcherPriority.Loaded);
    }

    void MovePill(bool animate)
    {
        var t = AllTabs[_tab];
        if (t.ActualWidth < 1) return;
        double x = t.TranslatePoint(new Point(), TabBar).X;
        var move = (TranslateTransform)Pill.RenderTransform;
        Motion.To(move, TranslateTransform.XProperty, x, animate ? 480 : 1, 0.76);
        Motion.To(Pill, WidthProperty, t.ActualWidth, animate ? 480 : 1, 0.82);
    }

    void RefreshPage()
    {
        try
        {
            if (_tab == 2) ShowShelf();
            else if (_tab == CopiedAt) ShowCopied();
            else if (_tab == 4) LoadNotes();
            else if (_tab == 0) ShowHome();
            else ShowCrew();
        }
        catch (Exception ex) { Fail("This tab couldn't load", ex); }
    }

    /// <summary>A short message at the top right, where the clock normally is.</summary>
    void Say(string text)
    {
        Status.Text = text;
        Motion.Fade(Clock, 0, 120);
        Motion.Fade(Status, 1, 180, 60);
        _statusOff.Stop();
        _statusOff.Start();
    }
    void Fail(string what, Exception ex) { Say(what); Log.Write($"{what}: {ex}"); }
    void Try(string failed, Action a) { try { a(); } catch (Exception ex) { Fail(failed, ex); } }

    /// <summary>Only while there is no dock, which has both already.</summary>
    void ShowClock()
    {
        Show(ClockText, !_settings.Dock);
        Show(BatteryIcon, false);
        Show(BatteryText, false);
        if (_settings.Dock) return;
        var b = Power.Battery();
        BatteryIcon.Visibility = BatteryText.Visibility = b is null ? Visibility.Collapsed : Visibility.Visible;
        if (b is { } p) ShowBattery(p.Percent, p.Plugged);
        SayClock(DateTime.Now, _settings, System.Globalization.CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// Date and time beside the tabs. Where there is no room for all of it, the number at the battery goes first (its icon says it
    /// too, and a low one stays), then the day of the week, then the date.
    /// The longest time of the day decides, so that nothing comes and goes in between.
    /// </summary>
    void SayClock(DateTime at, Settings s, System.Globalization.CultureInfo c)
    {
        string Say(string date, DateTime time) => $"{date}   {Local.Time(time, s, c, true)}".Trim();
        string whole = Local.Date(at, s, c), bare = Local.Date(at, new() { DateOrder = s.DateOrder, Weekday = false }, c);
        bool low = _percent <= 20;
        bool Has(string d, bool number)
        {
            Show(BatteryText, number && BatteryIcon.Visibility == Visibility.Visible);
            return Fits(Say(d, at.Date.Add(new(22, 58, 58))));
        }
        string date = (s.ShowDate ? new[] { whole, bare } : []).FirstOrDefault(d => Has(d, true) || !low && Has(d, false), "");
        if (date == "") Has("", true);
        ClockText.Text = Say(date, at);
    }

    bool Fits(string clock)
    {
        ClockText.Text = clock;
        Clock.InvalidateMeasure();
        var any = new Size(double.PositiveInfinity, double.PositiveInfinity);
        TabBar.Measure(any);
        Clock.Measure(any);
        // 34 is what the row keeps free at its right.
        return TabBar.DesiredSize.Width + Clock.DesiredSize.Width + 8 + 34 <= OpenPanel.Width;
    }

    int _percent = 100;
    void ShowBattery(int percent, bool plugged)
    {
        _percent = percent;
        BatteryIcon.ToolTip = percent + "%";
        var p = (Percent: percent, Plugged: plugged);
        int step = p.Percent / 10;
        // Segoe Fluent Icons: ten filling steps, then the full one, in a plain and a charging set.
        BatteryIcon.Text = ((char)(p.Plugged ? step == 10 ? 0xEA93 : 0xE85A + step : step == 10 ? 0xE83F : 0xE850 + step)).ToString();
        BatteryIcon.Foreground = p is { Percent: <= 20, Plugged: false } ? Hex(0xFF, 0x6B, 0x5E) : (Brush)FindResource("Dim");
        BatteryText.Text = p.Percent + "%";
    }

    // ---------- the closed bar ----------

    void Flash(string text, int seconds)
    {
        _flash = text;
        _flashUntil = DateTime.Now.AddSeconds(seconds);
        if (!_open) ShowClosed();
    }

    static void Show(UIElement e, bool on) => e.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

    // ---------- right-click menu ----------

    void OpenSettings(object s, RoutedEventArgs e) { Close_(); SettingsScreen.Open(_settings); }

    void BuildMenu()
    {
        var settings = new MenuItem { Header = "Settings" };
        settings.Click += OpenSettings;
        var quit = new MenuItem { Header = "Quit Nockle" };
        quit.Click += (_, _) => Quit();
        var menu = new ContextMenu { Items = { settings, quit } };
        menu.Opened += (_, _) => _menuOpen = true;
        menu.Closed += (_, _) => _menuOpen = false;
        Whole.ContextMenu = menu;
        _settings.Changed += what =>
        {
            Skin.Apply(_settings);
            if (what == nameof(Settings.Screenshots)) WatchScreenshots();
            else if (what is nameof(Settings.NotchAlerts) or nameof(Settings.Quiet)) WatchPopUps();
            else if (what == nameof(Settings.Copies)) WatchCopies();
            else if (what == Settings.AisChanged) RebuildCrew();
            else if (what == nameof(Settings.Place)) PlaceChanged();
            else if (what == Settings.LocalChanged) { Local.Tick(); ShowClock(); ShowDegrees(); }
            else if (what is nameof(Settings.Off) or nameof(Settings.Notch))
            {
                if (!_settings.Shows("timer") && _timer.Running) StopTimer(this, new());
                RebuildCrew();
                FindAis();
                WatchMusic();
                WatchScreenshots();
                ShowParts();
                if (what == nameof(Settings.Off)) return;
                WatchPopUps();
                WatchCopies();
                MakeWay();
            }
        };
    }

    /// <summary>Music, unless it is switched off.</summary>
    void WatchMusic()
    {
        _media?.Dispose();
        _media = null;
        if (!_settings.Shows("music")) { ShowMedia(null); return; }
        var m = _media = new();
        m.Start(song => Dispatcher.BeginInvoke(() => { if (_media == m) ShowMedia(song); }));
    }

    /// <summary>Only the tabs of parts that are on.</summary>
    void ShowParts()
    {
        Show(TabCrew, _settings.Shows(AiApps.Part));
        Show(TabShelf, _settings.Shows("shelf"));
        Show(TabNotes, _settings.Shows("notes"));
        if (AllTabs[_tab].Visibility != Visibility.Visible) TabHome.IsChecked = true;
        ShowHome();
        Dispatcher.BeginInvoke(() => MovePill(false), DispatcherPriority.Loaded);
    }

    /// <summary>Whether this spot along the top edge, in pixels, is the notch's.</summary>
    internal bool Covers(int x) => IsVisible && Isle.PointFromScreen(new Point(x, 0)).X is var at && at > -6 && at < Isle.ActualWidth + 6;

    internal Settings Prefs => _settings;

    internal void Quit()
    {
        SaveNote();
        App.Leave();
        _popUps?.Dispose();
        foreach (var a in _crew) a.Watcher.Dispose();
        _media?.Dispose();
        _screenshots?.Dispose();
        _copyWatcher?.Dispose();
        Copied.Tidy();
        Application.Current.Shutdown();
    }

    static void Launch(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    static Brush Hex(byte r, byte g, byte b) => new SolidColorBrush(Color.FromRgb(r, g, b));

}
