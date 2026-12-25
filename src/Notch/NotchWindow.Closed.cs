using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>
/// The closed notch. Music and the timer have the left, the AIs at work the right. With neither, the AI sits left and the weather right.
/// An AI that needs you gets it all to itself.
/// </summary>
public partial class NotchWindow
{
    const int MostMinis = 3;
    const double Between = 34;
    static readonly Color Call = Color.FromRgb(0xFF, 0xD1, 0x4D), Joy = Color.FromRgb(0x5B, 0xD6, 0x8A);

    Forecast? _forecast;
    DateTime _forecastAt;
    /// <summary>The call for you that was already announced, so that the same one isn't announced twice.</summary>
    string _called = "";

    /// <summary>Shows only what is going on right now and makes the notch exactly as wide as that needs.</summary>
    void ShowClosed()
    {
        var needs = _crew.FirstOrDefault(a => a.Mood == Mood.Waiting);
        var star = needs ?? _crew.FirstOrDefault(a => a.Mood == Mood.Done);
        bool flash = DateTime.Now < _flashUntil, loud = flash || star != null;
        bool music = _song is { Playing: true } && !loud, timer = _timer.Running && !loud, left = music || timer;
        bool sky = !loud && !left && _forecast != null && DateTime.Now - _forecastAt < TimeSpan.FromHours(3) && _settings.Place != null && OnBoard().Any(w => w.Id == "weather");

        int[] who = flash ? [] : star != null ? [Array.IndexOf(_crew, star)] : [.. Enumerable.Range(0, _crew.Length).Where(i => _crew[i].Mood == Mood.Working).Take(MostMinis)];
        // Nobody at work and nothing playing: one sleeper, a grey one if no AI is open at all.
        if (!loud && !left && who.Length == 0 && _crew.Length > 0) who = [Math.Max(0, Array.FindIndex(_crew, a => a.Mood != Mood.Off))];

        string call = needs == null ? "" : needs.Name + needs.Now.Sessions.First(x => x.Mood == Mood.Waiting).Id;
        if (_open) { _called = call; return; } // you are looking at it already
        string text = flash ? _flash : needs != null ? $"{needs.Name} needs you" : star != null ? $"{star.Name} finished" : "";
        bool announce = !flash && call.Length > 0 && call != _called && _live == Live.None && IsLoaded && !Motion.Off;
        if (_live == Live.None && !flash) _called = call;
        bool moving = IsLoaded && !Motion.Off && _live == Live.None, cheer = moving && !announce && needs == null && star != null && !flash && text != ClosedText.Text;
        bool starts = moving && music && MiniEq.Visibility != Visibility.Visible;

        if (text != ClosedText.Text) ClosedText.TextEffects = null;
        ClosedText.Text = text;
        Show(MiniArt, music && _song!.Art != null);
        Show(MiniEq, music);
        Show(MiniTimer, timer);
        MiniTimer.Margin = new(music ? 14 : 0, 0, 0, 0);
        if (sky) { MiniSky.Sky = _forecast!.Sky; MiniDegrees.Text = Local.Degrees(_forecast.Now); }

        for (int i = 0; i < _crew.Length; i++)
        {
            var mini = _views[i].Mini;
            bool on = who.Contains(i), fresh = on && mini.Visibility != Visibility.Visible;
            mini.Margin = new(who.Length > 0 && i == who[0] ? 0 : 6, 0, 0, 0);
            Show(mini, on);
            if (fresh && IsLoaded && !announce && !cheer) Motion.Pop(mini, 0.5);
        }

        const HorizontalAlignment Left = HorizontalAlignment.Left, Right = HorizontalAlignment.Right, Center = HorizontalAlignment.Center;
        bool crew = who.Length > 0;
        Side(Activity, left, crew ? Left : Center);
        Side(MiniCrew, crew, left ? Right : sky || loud ? Left : Center);
        Side(MiniWeather, sky, crew ? Right : Center);
        Side(ClosedText, loud, crew ? Right : Center);

        if (SizeForLive()) return;
        double w = 0;
        int parts = 0;
        foreach (FrameworkElement e in ClosedBar.Children)
        {
            if (e.Visibility != Visibility.Visible) continue;
            e.Measure(new Size(600, ClosedH));
            w += e.DesiredSize.Width;
            parts++;
        }
        w = Math.Ceiling(Math.Max(96, w + Between * Math.Max(0, parts - 1) + 44) / 6) * 6; // so a ticking clock doesn't make it twitch
        if (announce) { Announce(_views[who[0]].Mini, w); return; }
        Resize(w + (_peek ? 14 : 0), ClosedH + (_peek ? 5 : 0), ClosedCorner + (_peek ? 2 : 0), _peek ? 380 : 520, _peek ? 0.6 : 0.8);
        if (cheer) Cheer(_views[who[0]].Mini, w);
        else if (starts) StartMusic();
    }

    /// <summary>The mouse is on the closed notch: what is in it leans in, just before it opens.</summary>
    void Perk(bool on)
    {
        foreach (var e in new FrameworkElement[] { MiniArt, MiniRing, MiniSky }.Concat(_views.Select(v => v.Mini))) if (e.IsVisible || !on) Motion.Grow(e, on ? 1.18 : 1, 360, 0.42);
    }

    /// <summary>Shows or hides one group of the closed notch at its place; it slides there when that is a new one.</summary>
    void Side(FrameworkElement e, bool on, HorizontalAlignment at)
    {
        bool was = e.Visibility == Visibility.Visible, moved = e.HorizontalAlignment != at;
        Show(e, on);
        e.HorizontalAlignment = at;
        if (!on || !IsLoaded || was && !moved) return;
        if (was) Motion.Enter(e, at == HorizontalAlignment.Left ? 30 : -30, 0); else Motion.Enter(e, 0, 10);
    }

    /// <summary>
    /// An AI needs you: its character drops in from the top edge, the notch dips under it as it lands, and that sends
    /// a yellow light along the edge, which lifts the letters as it passes.
    /// </summary>
    void Announce(Critter who, double wide)
    {
        const int land = 300, sweep = 620;
        (_targetW, _targetH) = (wide, ClosedH);
        ClosedBar.UpdateLayout();
        Motion.Steps(Isle, WidthProperty, (wide, land + 160, new Spring { Damping = 0.7 }));
        Motion.Steps(Isle, HeightProperty, Shrink, (ClosedH, land, null), (ClosedH + 9, 90, new QuadraticEase { EasingMode = EasingMode.EaseOut }), (ClosedH, 620, new Spring { Damping = 0.42 }));
        Motion.To(Isle, Island.CornerProperty, ClosedCorner, 200);

        Motion.Fade(MiniCrew, 1, 1);
        var (group, _) = Motion.Parts(MiniCrew);
        group.BeginAnimation(TranslateTransform.XProperty, null);
        group.BeginAnimation(TranslateTransform.YProperty, null);
        Motion.Drop(who, 40, land - 60, 0.38, 60);
        Sweep(wide, land + 20, sweep, Call, 1, 18);
    }

    /// <summary>An AI is done: its character hops, and where it lands a softer green light starts along the edge.</summary>
    void Cheer(Critter who, double wide)
    {
        const int up = 150, land = 90 + 2 * up;
        Motion.Hop(who, 7, up);
        Dip(4, land);
        Sweep(wide, land + 20, 640, Joy, 0.75, 7);
    }

    /// <summary>The cover drops in, and the bars jump up from where it lands.</summary>
    void StartMusic()
    {
        const int fall = 210;
        bool cover = MiniArt.Visibility == Visibility.Visible;
        if (cover) Motion.Drop(MiniArt, 32, fall, 0.2);
        var (_, bars) = Motion.Parts(MiniEq);
        MiniEq.RenderTransformOrigin = new(0.5, 1);
        int wait = cover ? fall + 20 : 60;
        Motion.Steps(bars, ScaleTransform.ScaleYProperty, (0, 0, null), (0, wait, null), (1, 560, new Spring { Damping = 0.42 }));
        if (cover) Dip(3, fall);
    }

    /// <summary>The closed notch gives a little under something that lands in it.</summary>
    void Dip(double by, int delay)
    {
        if (_open || _live != Live.None || Isle.ActualHeight > ClosedH + 8) return; // it is still on its way from somewhere else
        double rest = _targetH;
        Motion.Steps(Isle, HeightProperty, Shrink, (rest, delay, null), (rest + by, 80, new QuadraticEase { EasingMode = EasingMode.EaseOut }), (rest, 480, new Spring { Damping = 0.45 }));
    }

    /// <summary>A light runs along the edge from the character on, and each letter comes up as it passes.</summary>
    void Sweep(double wide, int wait, int sweep, Color colour, double power, double rise)
    {
        double from = 38 / wide;
        (Isle.LightColour, Isle.LightPower) = (colour, power);
        Motion.Steps(Isle, Island.LightProperty, (-1, 0, null), (-1, wait, null), (from, 0, null), (1.4, sweep, new SineEase { EasingMode = EasingMode.EaseInOut }), (-1, 0, null));

        var (textMove, _) = Motion.Parts(ClosedText);
        ClosedText.BeginAnimation(OpacityProperty, null);
        ClosedText.Opacity = 1;
        textMove.BeginAnimation(TranslateTransform.YProperty, null);
        var effects = new TextEffectCollection();
        int n = ClosedText.Text.Length;
        double textWide = ClosedText.DesiredSize.Width, start = wide - 22 - textWide;
        for (int i = 0; i < n; i++)
        {
            // The light needs this long to get to the letter.
            double at = Math.Clamp(((start + textWide * i / n) / wide - from) / (1.4 - from), 0, 1);
            int turn = wait + (int)(sweep * Math.Acos(1 - 2 * at) / Math.PI);
            var up = new TranslateTransform(0, rise);
            var ink = new SolidColorBrush(Color.FromArgb(0, colour.R, colour.G, colour.B));
            effects.Add(new TextEffect { PositionStart = i, PositionCount = 1, Transform = up, Foreground = ink });
            Motion.Steps(up, TranslateTransform.YProperty, (rise, 0, null), (rise, turn, null), (0, 460, new Spring { Damping = 0.5 }));
            var tint = new ColorAnimationUsingKeyFrames();
            foreach (var (c, ms) in new[] { (ink.Color, 0), (ink.Color, turn), (colour, turn + 90), (colour, turn + 260), (Skin.Notch.Colour("Text"), turn + 620) })
                tint.KeyFrames.Add(new LinearColorKeyFrame(c, TimeSpan.FromMilliseconds(ms * Motion.Time)));
            if (i == n - 1) tint.Completed += (_, _) => { if (ClosedText.TextEffects == effects) ClosedText.TextEffects = null; };
            ink.BeginAnimation(SolidColorBrush.ColorProperty, tint);
        }
        ClosedText.TextEffects = effects;
    }

    bool _onStage = false;
}
