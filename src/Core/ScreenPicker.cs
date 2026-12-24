using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NockleApp;

/// <summary>The screens as they stand on the desk. A click puts Nockle on that one.</summary>
public sealed class ScreenPicker : Canvas
{
    internal const double Tall = 104;
    readonly double _wide;
    readonly Action<Screen> _pick;
    internal List<ScreenTile> Tiles { get; } = [];

    public ScreenPicker(double wide, Action<Screen> pick) { (_wide, _pick, Width, Height) = (wide, pick, wide, Tall); }

    public void Show(List<Screen> all, Screen? on)
    {
        // The same screens: only the choice moved, and the keyboard stays where it is.
        if (Tiles.Select(t => t.Of).SequenceEqual(all)) { foreach (var t in Tiles) t.IsChecked = t.Of == on; return; }
        Children.Clear();
        Tiles.Clear();
        foreach (var (s, r) in Lay(all, _wide, Tall))
        {
            var t = new ScreenTile(s) { Width = r.Width, Height = r.Height, IsChecked = s == on };
            t.Click += (_, _) => _pick(s);
            SetLeft(t, r.X);
            SetTop(t, r.Y);
            Tiles.Add(t);
            Children.Add(t);
        }
    }

    /// <summary>All of them as large as fits, in the middle, with a little space between.</summary>
    internal static List<(Screen Of, Rect At)> Lay(List<Screen> all, double wide, double tall)
    {
        if (all.Count == 0) return [];
        double l = all.Min(s => s.Area.L), t = all.Min(s => s.Area.T), w = all.Max(s => s.Area.R) - l, h = all.Max(s => s.Area.B) - t;
        double k = Math.Min(wide / w, tall / h), x = (wide - w * k) / 2, y = (tall - h * k) / 2;
        return [.. all.Select(s => (s, new Rect(x + (s.Area.L - l) * k + 2, y + (s.Area.T - t) * k + 2, Math.Max(4, (s.Area.R - s.Area.L) * k - 4), Math.Max(4, (s.Area.B - s.Area.T) * k - 4))))];
    }
}

/// <summary>One screen, with a small notch and dock on it if that is where they are.</summary>
public sealed class ScreenTile : RadioButton
{
    static readonly Pen Line = Pen(StartTile.Tint(0x40), 1), Chosen = Pen(Brushes.White, 2);
    static Pen Pen(Brush b, double thick) { var p = new Pen(b, thick); p.Freeze(); return p; }
    public Screen Of { get; }

    public ScreenTile(Screen of)
    {
        Of = of;
        (OverridesDefaultStyle, Template, FocusVisualStyle, Cursor) = (true, null, null, System.Windows.Input.Cursors.Hand);
        System.Windows.Automation.AutomationProperties.SetName(this, $"{(of.Main ? "Main screen" : "Screen")}, {of.Area.R - of.Area.L} x {of.Area.B - of.Area.T}");
        Motion.SetPress(this, true);
        Checked += (_, _) => InvalidateVisual();
        Unchecked += (_, _) => InvalidateVisual();
        IsKeyboardFocusedChanged += (_, _) => InvalidateVisual();
        MouseEnter += (_, _) => InvalidateVisual();
        MouseLeave += (_, _) => InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, mid = w / 2;
        bool on = IsChecked == true;
        dc.DrawRoundedRectangle(StartTile.Tint((byte)(on ? 0x34 : IsMouseOver || IsKeyboardFocused ? 0x28 : 0x16)), on ? Chosen : Line, new(0, 0, w, h), 9, 9);
        if (on)
        {
            double notch = Math.Min(w * 0.3, 40), dock = Math.Min(w * 0.6, 74);
            dc.PushClip(new RectangleGeometry(new(1, 1, w - 2, h - 2), 8, 8));
            dc.DrawRoundedRectangle(Brushes.Black, null, new(mid - notch / 2, -6, notch, 14), 4, 4);
            dc.Pop();
            dc.DrawRoundedRectangle(Brushes.Black, null, new(mid - dock / 2, h - 14, dock, 9), 4, 4);
        }
        if (!Of.Main || w < 40) return;
        var t = new FormattedText("Main", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new("Segoe UI Variable Text, Segoe UI"), 12, StartTile.Tint((byte)(on ? 0xFF : 0xA8)), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(t, new(mid - t.Width / 2, (h - t.Height) / 2 - (on ? 2 : 0)));
    }
}
