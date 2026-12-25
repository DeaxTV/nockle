#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

// The page where you pick the parts. The setup has it too, so this file uses nothing else of Nockle,
// and only what the .NET Framework of Windows knows.
namespace NockleApp
{
    /// <summary>Which parts of Nockle somebody wants.</summary>
    public sealed class Parts
    {
        public bool Notch { get; set; } = true;
        public bool Dock { get; set; } = true;
        public bool Start { get; set; } = true;
        public bool AltTab { get; set; }
        public bool Any => Notch || Dock || Start || AltTab;

        /// <summary>The setup leaves what was picked in this file, next to the settings, for the first start.</summary>
        public const string FileName = "parts.txt";
        public override string ToString() => string.Join(" ", new[] { Notch ? "notch" : "", Dock ? "dock" : "", Start ? "start" : "", AltTab ? "alttab" : "" }.Where(x => x != ""));
        /// <summary>Null when there is nothing in it that makes sense.</summary>
        public static Parts? Read(string text)
        {
            var all = text.Split(' ', '\r', '\n');
            var p = new Parts { Notch = all.Contains("notch"), Dock = all.Contains("dock"), Start = all.Contains("start"), AltTab = all.Contains("alttab") };
            return p.Any ? p : null;
        }
    }

    /// <summary>A switch for each part, and beside them a small screen that shows what you get.</summary>
    public sealed class PartsPage : StackPanel
    {
        internal PartsPicture Picture { get; }
        internal PartRow[] Rows { get; }
        readonly Parts _parts;

        public PartsPage(Parts parts, Action changed)
        {
            _parts = parts;
            Orientation = Orientation.Horizontal;
            Picture = new PartsPicture(parts) { Width = 432, Height = 270 };
            Rows = new[]
            {
                Row("Notch", "Music, AI apps, files and notes", 0, () => parts.Notch, on => parts.Notch = on, changed),
                Row("Dock", "Takes the place of the taskbar", 0, () => parts.Dock, on => parts.Dock = on, changed),
                Row("Start", "All apps and search on the Windows key", 1, () => parts.Start, on => parts.Start = on, changed),
                Row("Alt+Tab", "Your windows as large pictures", 2, () => parts.AltTab, on => parts.AltTab = on, changed),
            };
            var list = new StackPanel { Width = 386, Margin = new Thickness(26, 0, 0, 0) };
            foreach (var r in Rows) list.Children.Add(r);
            for (int i = 1; i < Rows.Length; i++) Rows[i].Margin = new Thickness(0, 6, 0, 0);
            list.MouseLeave += (_, _) => Picture.Open(0);
            Children.Add(Picture);
            Children.Add(list);
        }

        /// <param name="opens">What the small screen opens while you point at the row: 1 Start, 2 Alt+Tab, 0 nothing.</param>
        PartRow Row(string name, string line, int opens, Func<bool> read, Action<bool> turn, Action changed)
        {
            var row = new PartRow(name, line, read());
            row.Pointed += () => Picture.Open(opens);
            row.Turned += on =>
            {
                turn(on);
                Picture.Show(_parts);
                Picture.Open(on ? opens : 0); // what was switched off goes away
                changed();
            };
            return row;
        }

        /// <summary>Moves a value there in so many milliseconds, a little too far first if it may bounce. Nockle puts its own springs here.</summary>
        public static Action<IAnimatable, DependencyProperty, double, int, bool> Glide = (on, p, to, ms, bounces) =>
        {
            if (!SystemParameters.ClientAreaAnimation) { on.BeginAnimation(p, null); ((DependencyObject)on).SetValue(p, to); return; }
            IEasingFunction how = bounces ? new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut } : new CubicEase { EasingMode = EasingMode.EaseOut };
            on.BeginAnimation(p, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = how });
        };
        internal static Brush White(byte a) { var b = new SolidColorBrush(Color.FromArgb(a, 255, 255, 255)); b.Freeze(); return b; }
    }

    /// <summary>One part: its name, what it does, and a switch. The whole row can be clicked.</summary>
    public sealed class PartRow : CheckBox
    {
        readonly Border _frame, _pill;
        readonly TranslateTransform _knob = new TranslateTransform();
        public event Action Pointed = () => { };
        public event Action<bool> Turned = _ => { };

        public PartRow(string name, string line, bool on)
        {
            AutomationProperties.SetName(this, name + ". " + line);
            Cursor = Cursors.Hand;
            FocusVisualStyle = null;
            Template = new ControlTemplate(typeof(CheckBox)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
            var blue = new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF));
            _pill = new Border { Background = blue, CornerRadius = new CornerRadius(14), Opacity = on ? 1 : 0 };
            _knob.X = on ? 18 : 0;
            var toggle = new Grid
            {
                Width = 46, Height = 28, VerticalAlignment = VerticalAlignment.Center,
                Children = { new Border { Background = PartsPage.White(0x38), CornerRadius = new CornerRadius(14) }, _pill, new Ellipse { Width = 22, Height = 22, Margin = new Thickness(3), Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, RenderTransform = _knob } },
            };
            DockPanel.SetDock(toggle, System.Windows.Controls.Dock.Right);
            var words = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children = { new TextBlock { Text = name, FontSize = 15.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White }, new TextBlock { Text = line, FontSize = 13, Foreground = PartsPage.White(0xA8), Margin = new Thickness(0, 1, 0, 1) } },
            };
            Content = _frame = new Border { Height = 63, CornerRadius = new CornerRadius(16), Padding = new Thickness(18, 0, 16, 0), Child = new DockPanel { Children = { toggle, words } } };
            IsChecked = on;
            Checked += (_, _) => Turn(true);
            Unchecked += (_, _) => Turn(false);
            MouseEnter += (_, _) => { Paint(); Pointed(); };
            MouseLeave += (_, _) => Paint();
            IsKeyboardFocusedChanged += (_, _) => { Paint(); if (IsKeyboardFocused) Pointed(); };
            Paint();
        }

        void Turn(bool on)
        {
            PartsPage.Glide(_knob, TranslateTransform.XProperty, on ? 18 : 0, 260, false);
            PartsPage.Glide(_pill, OpacityProperty, on ? 1 : 0, 200, false);
            Turned(on);
        }
        void Paint() { _frame.Background = PartsPage.White((byte)(IsMouseOver || IsKeyboardFocused ? 0x26 : 0x12)); }
    }

    /// <summary>The small screen. The notch and the dock slide in and out, Start and Alt+Tab open over it.</summary>
    public sealed class PartsPicture : FrameworkElement
    {
        static DependencyProperty Moving(string name) => DependencyProperty.Register(name, typeof(double), typeof(PartsPicture), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        static readonly DependencyProperty NotchProperty = Moving("NotchIn"), DockProperty = Moving("DockIn"), BarProperty = Moving("BarIn"), StartProperty = Moving("StartIn"), TabsProperty = Moving("TabsIn");
        double At(DependencyProperty p) => (double)GetValue(p);

        static Brush B(uint argb) { var b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)); b.Freeze(); return b; }
        static Brush Sweep(uint from, uint to, double angle) { Color C(uint c) => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c); var b = new LinearGradientBrush(C(from), C(to), angle); b.Freeze(); return b; }
        static Pen Line(byte a) { var p = new Pen(PartsPage.White(a), 1); p.Freeze(); return p; }
        static readonly Brush Sky = Sweep(0x242C5C, 0x7A4586, 60), Front = Sweep(0x4E7BE8, 0x2B3F9E, 60);
        internal static readonly Brush Wave = Sweep(0xF27A4E, 0xC93C78, 20);
        static readonly Brush Shade = B(0x30000000), Pane = B(0xFFEDEEF2), PaneTop = B(0xFFD2D5DD), Words = B(0xFFB9BDC8), Dim = B(0x66101020), Taskbar = B(0xF01C1C20), Faint = PartsPage.White(0x30), Label = PartsPage.White(0xB0), Ring = PartsPage.White(0x50);
        static readonly Pen Edge = Line(0x48), Thin = Line(0x40), Frame = Line(0x30);
        static readonly Brush[] Apps = new uint[] { 0xFF5AA5FF, 0xFFFFB340, 0xFF5FD98A, 0xFFFF6F91, 0xFFB48CFF, 0xFF4FD0D8, 0xFFF2F2F5, 0xFFFF8A5C }.Select(B).ToArray();
        const double K = 1.35; // everything on it is drawn this much larger than it was planned

        public PartsPicture(Parts p)
        {
            SetValue(NotchProperty, p.Notch ? 1.0 : 0);
            SetValue(DockProperty, p.Dock ? 1.0 : 0);
            SetValue(BarProperty, p.Dock ? 0.0 : 1);
        }

        public void Show(Parts p)
        {
            Move(NotchProperty, p.Notch, 340, false);
            // One leaves before the other comes.
            Move(DockProperty, p.Dock, p.Dock ? 460 : 260, p.Dock);
            Move(BarProperty, !p.Dock, 300, false);
        }
        /// <summary>1 opens Start on it, 2 Alt+Tab, 0 closes both.</summary>
        public void Open(int what)
        {
            Move(StartProperty, what == 1, 240, false);
            Move(TabsProperty, what == 2, 240, false);
        }
        internal int Opened { get; private set; }
        void Move(DependencyProperty p, bool there, int ms, bool bounces)
        {
            if (p == StartProperty) Opened = there ? 1 : 0; else if (p == TabsProperty && there) Opened = 2;
            PartsPage.Glide(this, p, there ? 1 : 0, ms, bounces);
        }

        internal static void Scene(DrawingContext dc, double w, double h)
        {
            dc.DrawRectangle(Sky, null, new Rect(-w, -h, 3 * w, 3 * h));
            dc.DrawEllipse(Wave, null, new Point(w * 0.2, h * 1.06), w * 0.52, h * 0.88);
            dc.DrawEllipse(Sky, null, new Point(w * 0.13, h * 1.12), w * 0.42, h * 0.72);
            dc.DrawEllipse(Front, null, new Point(w * 0.95, h * 1.02), w * 0.52, h * 0.74);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight, start = At(StartProperty), tabs = At(TabsProperty), over = Math.Max(start, tabs);
            var all = new Rect(0, 0, w, h);
            dc.PushClip(new RectangleGeometry(all, 13, 13));
            Scene(dc, w, h);
            if (over < 1)
            {
                dc.PushOpacity(1 - over);
                Window(dc, w * 0.27, h * 0.24, w * 0.46, h * 0.46, K);
                dc.Pop();
            }
            if (over > 0)
            {
                dc.PushOpacity(over);
                dc.DrawRectangle(Dim, null, all);
                dc.Pop();
            }
            if (start > 0) { dc.PushOpacity(start); Start(dc, w / 2); dc.Pop(); }
            if (tabs > 0) { dc.PushOpacity(tabs); Tabs(dc, w / 2, h * 0.3); dc.Pop(); }

            double bar = h - 20 * K * At(BarProperty);
            dc.DrawRectangle(Taskbar, null, new Rect(0, bar, w, 20 * K));
            for (int i = 0; i < 6; i++) Box(dc, Apps[i], null, w / 2 + (i * 17 - 48) * K, bar + 4.5 * K, 11 * K, 3 * K);
            double dock = h + 34 * K - 73 * K * At(DockProperty), wide = 176 * K;
            dc.DrawRoundedRectangle(Brushes.Black, Edge, new Rect(w / 2 - wide / 2, dock, wide, 32 * K), 11 * K, 11 * K);
            for (int i = 0; i < 6; i++) Box(dc, Apps[i], null, w / 2 - wide / 2 + (9.5 + i * 27.4) * K, dock + 6 * K, 20 * K, 6 * K);
            Notch(dc, w / 2, -1 - 28 * K * (1 - At(NotchProperty)));
            dc.Pop();
            dc.DrawRoundedRectangle(null, Frame, new Rect(0.5, 0.5, w - 1, h - 1), 13, 13);
        }

        static void Box(DrawingContext dc, Brush b, Pen? p, double x, double y, double size, double r) => dc.DrawRoundedRectangle(b, p, new Rect(x, y, size, size), r, r);

        static void Window(DrawingContext dc, double x, double y, double w, double h, double k)
        {
            var r = new Rect(x, y, w, h);
            dc.DrawRoundedRectangle(Shade, null, new Rect(x - 1, y + 3 * k, w + 2, h), 7 * k, 7 * k);
            dc.DrawRoundedRectangle(Pane, null, r, 6 * k, 6 * k);
            dc.PushClip(new RectangleGeometry(r, 6 * k, 6 * k));
            dc.DrawRectangle(PaneTop, null, new Rect(x, y, w, 12 * k));
            dc.Pop();
            double[] wide = { 0.8, 1, 0.55, 0.9, 0.7 };
            for (int i = 0; i < wide.Length && (22 + i * 13) * k < h - 8 * k; i++) dc.DrawRoundedRectangle(Words, null, new Rect(x + 12 * k, y + (22 + i * 13) * k, (w - 24 * k) * wide[i], 4 * k), 2 * k, 2 * k);
        }

        static void Start(DrawingContext dc, double cx)
        {
            dc.DrawRoundedRectangle(Faint, Thin, new Rect(cx - 42 * K, 34 * K, 84 * K, 13 * K), 5 * K, 5 * K);
            for (int i = 0; i < 18; i++)
            {
                double x = cx + ((i % 6 - 2.5) * 45 - 11) * K, y = (61 + i / 6 * 37) * K;
                Box(dc, Apps[(i * 5 + i / 6) % 8], null, x, y, 22 * K, 6.5 * K);
                dc.DrawRoundedRectangle(Label, null, new Rect(x + 2 * K, y + 26 * K, 18 * K, 2.4 * K), 1.2 * K, 1.2 * K);
            }
        }

        static void Tabs(DrawingContext dc, double cx, double y)
        {
            for (int i = 0; i < 3; i++)
            {
                double x = cx + ((i - 1) * 98 - 43) * K;
                if (i == 1) dc.DrawRoundedRectangle(Ring, null, new Rect(x - 6 * K, y - 6 * K, 98 * K, 74 * K), 9 * K, 9 * K);
                Window(dc, x, y, 86 * K, 62 * K, K * 0.8);
            }
        }

        static void Notch(DrawingContext dc, double cx, double y)
        {
            double w = 96 * K, h = 24 * K, r = 10 * K, f = r * 0.62, left = cx - w / 2, right = cx + w / 2;
            var form = new StreamGeometry();
            using (var c = form.Open())
            {
                void Arc(double x, double to, double size, SweepDirection way) => c.ArcTo(new Point(x, to), new Size(size, size), 0, false, way, true, true);
                c.BeginFigure(new Point(left - f, y), true, true);
                Arc(left, y + f, f, SweepDirection.Clockwise);
                c.LineTo(new Point(left, y + h - r), true, true);
                Arc(left + r, y + h, r, SweepDirection.Counterclockwise);
                c.LineTo(new Point(right - r, y + h), true, true);
                Arc(right, y + h - r, r, SweepDirection.Counterclockwise);
                c.LineTo(new Point(right, y + f), true, true);
                Arc(right + f, y, f, SweepDirection.Clockwise);
            }
            form.Freeze();
            dc.DrawGeometry(Brushes.Black, Edge, form);
            double mid = y + 1 + 11.5 * K;
            Box(dc, Wave, null, cx - 40 * K, mid - 6 * K, 12 * K, 3.5 * K);
            double[] high = { 5, 9, 12, 8 };
            for (int i = 0; i < 4; i++) dc.DrawRoundedRectangle(Brushes.White, null, new Rect(cx + (24 + i * 4.6) * K, mid - high[i] * K / 2, 2.6 * K, high[i] * K), 1.3 * K, 1.3 * K);
        }
    }
}
