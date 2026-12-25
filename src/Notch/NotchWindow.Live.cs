using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>What the closed notch shows for a moment when it happens: the volume, the brightness, a notification.</summary>
public partial class NotchWindow
{
    enum Live { None, Level, Toast, Shot }
    const double LevelW = 290, ToastW = 400, WindowToastH = 250, ShotMostW = 210, ShotMostH = 130, ShotEdge = 14, BodyShort = 36, BodyLong = 124, BodyBeside = 72;

    readonly DispatcherTimer _liveTick = new() { Interval = TimeSpan.FromMilliseconds(30) };
    PopUps? _popUps;
    Live _live;
    DateTime _levelUntil, _toastUntil, _shotUntil;
    bool _isVolume;
    (string Glyph, double Value, string Text) _level;
    Toast? _toast;
    double _toastH;
    /// <summary>The mouse is on the notification or the screenshot.</summary>
    bool _over;
    bool? _pretendOver = null;

    void BuildLive()
    {
        LetDrag(ShotPicture, () => { _shotUntil = default; LiveTick(); Try("Couldn't open it", () => Launch(_shot!.Path)); }, null, () => { DragOut(ShotPicture, _shot!); _shotUntil = default; LiveTick(); });
        _liveTick.Tick += (_, _) => LiveTick();
        ToastButtons.MouseLeftButtonUp += (_, e) => e.Handled = true; // just next to a button
        ToastBox.MouseLeftButtonUp += (_, _) =>
        {
            if (DateTime.Now < _calmUntil) return;
            string app = _toast?.App ?? "";
            _toastUntil = default;
            LiveTick();
            OpenSender(app);
        };
    }
    void OpenSender(string app)
    {
        if (app == Updates.Sender) { Try("Couldn't open that", () => Launch(Updates.Page)); return; }
        Try("Couldn't open that", () => { if (_apps?.ById(app) != null) AppList.Launch(app); });
    }
    AppList? _apps;

    async void WatchPopUps()
    {
        _popUps?.Dispose();
        bool alerts = _settings is { NotchAlerts: true, Notch: true };
        _popUps = alerts || _settings.Quiet ? new(CanTell, ShowToast, ShowLevel, IsShot) { Shows = alerts, Quiet = _settings.Quiet } : null;
        _apps ??= await AppList.Shared;
    }

    bool CanTell() => IsVisible && !_open && !Cinema.On;

    void ShowLevel(bool volume)
    {
        _isVolume = volume;
        _levelUntil = DateTime.Now.AddSeconds(1.6);
        ReadLevel();
        _liveTick.Start();
        LiveTick();
        Nudge();
    }

    void Nudge()
    {
        // It can't go further: it bumps against that end.
        double push = _level.Value >= 0.999 ? 6 : _level.Value <= 0.001 && _level.Text != "Muted" ? -6 : 0;
        if (push != 0) Motion.Steps(Motion.Parts(LevelBox).Item1, System.Windows.Media.TranslateTransform.XProperty, (push, 70, null), (0, 420, new Spring { Damping = 0.4 }));
    }

    /// <summary>The app's icon lands first, then the words come out from behind it.</summary>
    void ToastArrives(int delay)
    {
        Motion.Drop(ToastIcon, 30, 200, 0.18, delay);
        Motion.Enter(ToastWords, -14, 0, delay + 210);
    }

    void ShowToast(Toast t, ToastAnswer? answer = null)
    {
        SetToast(t, t.App == Updates.Sender ? "Update" : Toast.NameOf(t.App, _apps), answer);
        FitToast(false);
        _toastUntil = DateTime.Now.AddSeconds(answer == null ? 5 : 12); // one with buttons goes together with Windows' own
        _calmUntil = DateTime.Now.AddMilliseconds(500); // the mouse may have been about to click there
        if (_live == Live.Toast) { ToastArrives(0); ShowClosed(); }
        _liveTick.Start();
        LiveTick();
    }

    /// <summary>Once for each new version, while you are there and nothing else is going on.</summary>
    internal bool TellAboutUpdate()
    {
        if (Updates.Waiting(_settings) is not { } v || _settings.ToldAbout == v.ToString() || _live != Live.None || _settings.Quiet || !CanTell()) return false;
        _settings.ToldAbout = v.ToString();
        try { _settings.Save(); } catch (System.IO.IOException ex) { Log.Write("Settings: " + ex.Message); }
        ShowToast(new(0, Updates.Sender, $"Nockle {v} is here", "Click to see what's new and get it.", DateTime.Now));
        _toastUntil = DateTime.Now.AddSeconds(12);
        return true;
    }

    void SetToast(Toast t, string from, ToastAnswer? answer = null)
    {
        _toast = t;
        SetAnswer(answer);
        ToastIcon.Child = CalendarPage.PictureOf(t.App, 32);
        ToastFrom.Text = from;
        ToastTitle.Text = t.Title;
        ToastBody.Text = t.Body;
        Show(ToastBody, t.Body.Length > 0);
        ToastWords.VerticalAlignment = t.Body.Length > 0 || answer != null ? VerticalAlignment.Top : VerticalAlignment.Center;
    }

    void LiveTick()
    {
        if (_live == Live.Level && !_onStage) ReadLevel(); // holding the key down keeps changing it
        bool over = _live is Live.Toast or Live.Shot && (_pretendOver ?? (Whole.IsMouseOver || _list is { IsOpen: true }));
        if (_answer is { } a && !a.There()) AnswerOver();
        if (over != _over) { _over = over; Hovered(); }
        if (_live == Live.Toast && _over) _toastUntil = Max(_toastUntil, DateTime.Now.AddSeconds(1.5)); // still being read
        if (_live == Live.Shot && (_over || _draggingOut)) _shotUntil = Max(_shotUntil, DateTime.Now.AddSeconds(1.5));
        var now = DateTime.Now < _levelUntil ? Live.Level : DateTime.Now < _toastUntil ? Live.Toast : DateTime.Now < _shotUntil ? Live.Shot : Live.None;
        if (now == Live.None) _liveTick.Stop();
        if (now == _live) return;
        _live = now;
        if (_over) { _over = false; Settle(); }
        if (now is Live.Toast or Live.Shot) Height = WindowToastH + Skin.Gap;
        ShowLive();
        ShowClosed();
        static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
    }

    /// <summary>The mouse came over it: it opens up until all of the text fits, and the icon hops. It goes back when the mouse leaves.</summary>
    void Hovered()
    {
        Settle();
        if (_live == Live.Toast) { FitToast(true); if (_over) Motion.Hop(ToastIcon, 6, 120); }
        ShowClosed();
    }

    /// <summary>What is inside stays in the middle of the notch, which is a little larger under the mouse.</summary>
    void Settle()
    {
        Motion.To(Motion.Parts(ToastBox).Item1, System.Windows.Media.TranslateTransform.YProperty, _over ? Swell / 2 : 0, 420, 0.6);
        Motion.To(Motion.Parts(ShotBox).Item1, System.Windows.Media.TranslateTransform.YProperty, _over ? Swell / 2 : 0, 420, 0.6);
    }
    const double Swell = 8;
    static double BoxCorner => Math.Max(8, Skin.Of(24));

    /// <summary>Two lines of the text, or all of it while the mouse is there.</summary>
    void FitToast(bool glide)
    {
        double was = Math.Min(ToastBody.MaxHeight, Math.Max(BodyShort, ToastBody.ActualHeight)), to = !_over ? BodyShort : _answer == null ? BodyLong : BodyBeside;
        ToastBody.BeginAnimation(MaxHeightProperty, null);
        ToastBody.MaxHeight = to;
        ToastBox.UpdateLayout();
        ToastBox.Measure(new Size(ToastW, 400));
        _toastH = Math.Ceiling(ToastBox.DesiredSize.Height);
        if (glide) Motion.To(ToastBody, MaxHeightProperty, to, _over ? 300 : 220, 1, 0, was);
    }

    void ReadLevel()
    {
        var now = _isVolume ? Volume.Read() is { } v ? (BarView.GlyphFor(v), v.Muted ? 0 : v.Level, v.Muted ? "Muted" : $"{v.Level:0%}") : _level
            : Brightness.Read() is { } b ? ("\uE706", b / 100.0, b + "%") : _level;
        if (now == _level) return;
        if (_live == Live.Level) _levelUntil = DateTime.Now.AddSeconds(1.6);
        SetLevel(now);
    }

    void SetLevel((string Glyph, double Value, string Text) now)
    {
        _level = now;
        LevelIcon.Text = now.Glyph;
        LevelText.Text = now.Text;
        Motion.To(LevelBar, WidthProperty, LevelTrack.Width * now.Value, 260, 0.7);
        Motion.Steps(Motion.Parts(LevelTrack).Item2, System.Windows.Media.ScaleTransform.ScaleYProperty, (1.4, 80, null), (1, 380, new Spring { Damping = 0.45 }));
    }

    void ShowLive()
    {
        ClosedBar.IsHitTestVisible = _live == Live.None;
        ToastBox.IsHitTestVisible = _live == Live.Toast;
        ShotBox.IsHitTestVisible = _live == Live.Shot;
        Motion.Fade(ClosedBar, _live == Live.None ? 1 : 0, 140, _live == Live.None ? 80 : 0);
        if (_live == Live.Level) Motion.Enter(LevelBox, 0, 8, 90); else Motion.Fade(LevelBox, 0, 100);
        if (_live == Live.Toast) { Motion.Fade(ToastBox, 1, 80); ToastArrives(80); } else Motion.Fade(ToastBox, 0, 100);
        if (_live == Live.Shot) { Motion.Enter(ShotBox, 0, -18, 60); Motion.Pop(ShotPicture, 0.88); } else Motion.Fade(ShotBox, 0, 100);
    }

    /// <summary>The user opened the notch, which matters more.</summary>
    void EndLive()
    {
        _liveTick.Stop();
        _levelUntil = _toastUntil = _shotUntil = default;
        SetAnswer(null);
        if (_live == Live.None) return;
        _live = Live.None;
        if (_over) { _over = false; Settle(); }
        ShowLive();
    }

    /// <summary>True when it decided the notch's size.</summary>
    bool SizeForLive()
    {
        double more = _over ? Swell : 0;
        if (_live == Live.Level) Resize(LevelW, ClosedH, ClosedCorner, 460, 0.72);
        if (_live == Live.Toast)
        {
            Resize(ToastW + more, _toastH + more, BoxCorner, 560, _over ? 0.62 : 0.72);
        }
        if (_live == Live.Shot) Resize(ShotPicture.Width + 2 * (ShotEdge + Island.Flare) + more, ShotPicture.Height + 2 * ShotEdge + more, BoxCorner, 560, 0.72);
        return _live != Live.None;
    }
}
