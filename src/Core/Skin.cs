using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace NockleApp;

/// <summary>What a surface is made of. Milk is glass that is white instead of smoked.</summary>
public enum Made { Black, Glass, Milk, White }

/// <summary>What just became different about the look.</summary>
[Flags] public enum Fresh { Made = 1, Form = 2, Size = 4, Icons = 8, Glass = 16 }

/// <summary>
/// The colours of one kind of surface: the notch, or the dock with its panels. Each brush stays the same one for good and
/// only its colour changes, so whatever was painted with it follows a new look by itself, at once.
/// </summary>
public sealed class Suit
{
    sealed class Tone : INotifyPropertyChanged
    {
        Color _now;
        public Color Now { get => _now; set { if (_now == value) return; _now = value; PropertyChanged?.Invoke(this, new(nameof(Now))); } }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    static readonly (string Name, uint Black, uint Glass, uint Milk, uint White)[] Colours =
    [
        // the surface itself and the thin line around it; glass brings its own
        ("Face", 0xFF000000, 0x00000000, 0x00000000, 0xFFF6F6F9), ("Rim", 0x38FFFFFF, 0x00000000, 0x00000000, 0x24000000), ("Line", 0x38FFFFFF, 0x38FFFFFF, 0x48FFFFFF, 0x24000000),
        ("Text", 0xFFF5F5F7, 0xFFF5F5F7, 0xFFFFFFFF, 0xFF1A1B20), ("Dim", 0xFF9A9AA4, 0xC8FFFFFF, 0xD8FFFFFF, 0xFF62646F),
        // on glass, whatever lies on it is a touch of white instead of a grey, so that it stays one piece
        ("Card", 0xFF141416, 0x00FFFFFF, 0x00FFFFFF, 0xFFE9EAEF), ("CardHover", 0xFF202024, 0x2CFFFFFF, 0x34FFFFFF, 0xFFDDDEE5), ("Tile", 0xFF141416, 0x1CFFFFFF, 0x24FFFFFF, 0xFFE9EAEF),
        ("Raised", 0xFF202024, 0x20FFFFFF, 0x2CFFFFFF, 0xFFFFFFFF), ("Knob", 0xFF2A2A30, 0x30FFFFFF, 0x3CFFFFFF, 0xFFFFFFFF), ("Over", 0xFF2E2E34, 0x40FFFFFF, 0x4CFFFFFF, 0xFFD2D3DB),
        ("Lift", 0xFF2B2B30, 0x34FFFFFF, 0x3CFFFFFF, 0xFFDADBE2), ("Chosen", 0xFF34343B, 0x40FFFFFF, 0x4CFFFFFF, 0xFFFFFFFF), ("Hover", 0x24FFFFFF, 0x2CFFFFFF, 0x38FFFFFF, 0x14000000),
        ("Track", 0x2AFFFFFF, 0x38FFFFFF, 0x44FFFFFF, 0x1E000000), ("Dash", 0xFF3A3A42, 0x58FFFFFF, 0x68FFFFFF, 0xFFBFC1CB), ("Scroll", 0x48FFFFFF, 0x60FFFFFF, 0x70FFFFFF, 0x40000000),
        // small round buttons that lie on pictures
        ("Small", 0xFF3A3A42, 0xE03A3A42, 0xE03A3A42, 0xF2FFFFFF),
        // the one thing to press
        ("Strong", 0xFFFFFFFF, 0xFFFFFFFF, 0xFFFFFFFF, 0xFF1A1B20), ("StrongOver", 0xFFE4E4EA, 0xFFE4E4EA, 0xFFE4E4EA, 0xFF3A3B44), ("OnStrong", 0xFF000000, 0xFF000000, 0xFF000000, 0xFFFFFFFF),
        // menus, names and tips, which float by themselves
        ("Menu", 0xFF1C1C20, 0xFF24262D, 0xFF33363E, 0xFFFBFBFD), ("MenuOver", 0xFF2E2E34, 0xFF3A3D46, 0xFF4A4E58, 0xFFE6E7ED), ("Blank", 0xFF3A3A42, 0xFF3A3A42, 0xFF5A5E68, 0xFFC4C6D0),
        ("Dot", 0xFF8A8A94, 0xB8FFFFFF, 0xC8FFFFFF, 0xFF9A9CA6), ("Outline", 0xB0FFFFFF, 0xB0FFFFFF, 0xC8FFFFFF, 0xA0000000),
        // glass on a PC whose graphics card can't make it
        ("Plain", 0xF018191E, 0xF018191E, 0xF05A6070, 0xF018191E),
        // the shade behind the clear top bar: just dark enough for white words on any wallpaper, and gone where it ends
        ("BarTop", 0x8C000000, 0x8C000000, 0x8C000000, 0x8C000000), ("BarLow", 0x5C000000, 0x5C000000, 0x5C000000, 0x5C000000), ("BarEnd", 0x01000000, 0x01000000, 0x01000000, 0x01000000),
        // the AIs, and the weather
        ("Working", 0xFFE08A67, 0xFFF09A76, 0xFFF09A76, 0xFFBF5A33), ("Waiting", 0xFFFFD14D, 0xFFFFD14D, 0xFFFFD14D, 0xFF9A6A00), ("Done", 0xFF5BD68A, 0xFF66E096, 0xFF66E096, 0xFF17843F), ("Off", 0xFF5A5A64, 0x80FFFFFF, 0x90FFFFFF, 0xFFA9ABB5),
        ("Cloud", 0xFFE4E8F0, 0xFFE4E8F0, 0xFFE4E8F0, 0xFFAEB8C9), ("CloudLow", 0xFFB4BCCC, 0xFFB4BCCC, 0xFFB4BCCC, 0xFF8C98AD), ("Moon", 0xFFE6E8F5, 0xFFE6E8F5, 0xFFE6E8F5, 0xFF8088B4),
    ];

    readonly Dictionary<string, Tone> _tones = [];
    readonly Dictionary<string, SolidColorBrush> _brushes = [];
    /// <summary>The same brushes, for the resources of a window.</summary>
    public ResourceDictionary Book { get; } = [];
    public Made Made { get; private set; }
    /// <summary>There is a pane of glass behind it, which is what you see of it.</summary>
    public bool Clear => Made is Made.Glass or Made.Milk;
    /// <summary>Bright, with dark words on it.</summary>
    public bool Pale => Made == Made.White;

    public Suit()
    {
        foreach (string name in Colours.Select(c => c.Name).Append("Accent"))
        {
            var tone = _tones[name] = new();
            var b = new SolidColorBrush();
            // Being bound also keeps WPF from freezing it, which it does with everything in the resources of an app or a style.
            BindingOperations.SetBinding(b, SolidColorBrush.ColorProperty, new Binding(nameof(Tone.Now)) { Source = tone });
            Book[name] = _brushes[name] = b;
        }
        Wear(Made.Black);
        Accent(Skin.Rgb(Outfit.Accents[0]));
    }

    internal void Wear(Made made)
    {
        Made = made;
        foreach (var c in Colours) _tones[c.Name].Now = Argb(made switch { Made.Glass => c.Glass, Made.Milk => c.Milk, Made.White => c.White, _ => c.Black });
    }
    internal void Accent(Color c) => _tones["Accent"].Now = c;

    public Brush this[string name] => _brushes[name];
    public Color Colour(string name) => _tones[name].Now;
    static Color Argb(uint c) => Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c);
}

/// <summary>One of the looks to start from.</summary>
public sealed record Outfit(string Id, string Name, Made Notch, Made Dock, double Round)
{
    public static readonly Outfit[] All =
    [
        new("nockle", "Nockle", Made.Black, Made.Black, 22), new("glass", "Glass", Made.Glass, Made.Glass, 26),
        new("mac", "Mac style", Made.Black, Made.Milk, 28), new("light", "Light", Made.White, Made.White, 22),
    ];
    /// <summary>The colours to choose from. The first one is what you get without choosing.</summary>
    public static readonly string[] Accents = ["#0a84ff", "#8b5cf6", "#ec4899", "#ff453a", "#ff9f0a", "#30d158", "#9ca3af"];
    public static Outfit Of(string id) => All.FirstOrDefault(l => l.Id == id) ?? All[0];
}

/// <summary>How everything of ours looks right now.</summary>
public static class Skin
{
    public const double Rounded = 22, Usual = 50, Frosted = 25, Growing = 70;

    public static Suit Notch { get; } = new();
    /// <summary>The dock, the bar along the top, their panels, and all menus and tips.</summary>
    public static Suit Dock { get; } = new();
    /// <summary>For what covers the whole screen. That lies on the darkened wallpaper, whatever the look.</summary>
    public static Suit Dark { get; } = new();
    /// <summary>The corners, by how round they are when nothing was changed: R8 to R20.</summary>
    static readonly ResourceDictionary Corners = [];
    static readonly int[] CornerSizes = [8, 9, 10, 11, 12, 13, 14, 15, 18, 20];

    public static bool Glass => Notch.Made == Made.Glass;
    public static bool Floating { get; private set; }
    /// <summary>How far below the top of the screen the notch is.</summary>
    public static double Gap => Floating ? 8 : 0;
    /// <summary>The corners of the dock, and the size of its icons.</summary>
    public static double Round { get; private set; } = Rounded;
    public static double Size { get; private set; } = Usual;
    /// <summary>"normal", "dark", "clear" or "tinted".</summary>
    public static string Icons { get; private set; } = "normal";
    /// <summary>How little you see through the glass, from 0 to 1, and what colour it has.</summary>
    public static double Frost { get; private set; } = Frosted / 100;
    public static Color? Tint { get; private set; }
    /// <summary>1 is how the glass comes, 2 twice as much of it.</summary>
    public static double Bent { get; private set; } = 1;
    public static double Shine { get; private set; } = 1;
    public static double Shadow { get; private set; } = 1;
    /// <summary>How much larger an icon gets under the mouse, as a share of its size.</summary>
    public static double Grow { get; private set; } = Growing / 100;
    public static event Action<Fresh>? Changed;

    static Skin() => Bend();

    /// <summary>A corner that is this round when nothing was changed.</summary>
    public static double Of(double corner) => corner * Round / Rounded;
    /// <summary>Those of the open notch.</summary>
    internal static double OpenCorner(double round) => Math.Max(10, 30 * round / Rounded);
    static void Bend() { foreach (int c in CornerSizes) Corners["R" + c] = new CornerRadius(Math.Round(Of(c), 1)); }

    public static void Apply(Settings s)
    {
        var look = Outfit.Of(s.Look);
        Fresh what = 0;
        if (Notch.Made != look.Notch || Dock.Made != look.Dock) { Notch.Wear(look.Notch); Dock.Wear(look.Dock); what |= Fresh.Made; }
        if (Floating != s.Floating) { Floating = s.Floating; what |= Fresh.Form; }
        double round = Math.Clamp(s.Round, 6, 34), size = Math.Round(Math.Clamp(s.IconSize, 36, 64)), frost = Math.Clamp(s.Frost, 0, 100) / 100;
        if (Round != round) { Round = round; Bend(); what |= Fresh.Form; }
        double grow = Math.Clamp(s.Grow, 0, 100) / 100, bent = Math.Clamp(s.Bend, 0, 100) / 50, shine = Math.Clamp(s.Shine, 0, 100) / 50, shadow = Math.Clamp(s.Shadow, 0, 100) / 50;
        if (Size != size || Grow != grow) { (Size, Grow) = (size, grow); what |= Fresh.Size; }
        if (Bent != bent || Shine != shine || Shadow != shadow) { (Bent, Shine, Shadow) = (bent, shine, shadow); what |= Fresh.Glass; }
        Motion.Mood = s.Moves;
        Color? tint = s.Tint.Length > 0 ? Rgb(s.Tint) : null;
        if (Frost != frost || Tint != tint) { (Frost, Tint) = (frost, tint); what |= Fresh.Glass; }
        var accent = Rgb(s.Accent);
        if (accent != Dark.Colour("Accent"))
        {
            foreach (var suit in new[] { Notch, Dock, Dark }) suit.Accent(accent);
            if (s.IconStyle == "tinted") what |= Fresh.Icons;
        }
        if (Icons != s.IconStyle) { Icons = s.IconStyle; what |= Fresh.Icons; }
        if (what != 0) Changed?.Invoke(what);
    }

    /// <summary>One of the dock's brushes.</summary>
    public static Brush Brush(string name) => Dock[name];

    internal static Color Rgb(string hex)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch (FormatException) { return (Color)ColorConverter.ConvertFromString(Outfit.Accents[0]); } // somebody wrote it by hand
    }

    /// <summary>What the resources of the app start from: the dock's colours, and the corners.</summary>
    internal static void Fill(ResourceDictionary all) { all.MergedDictionaries.Add(Dock.Book); all.MergedDictionaries.Add(Corners); }
}

/// <summary>Light while Windows is light, for whoever wants that, and the look of their choice while it is dark.</summary>
public static class Daylight
{
    /// <summary>What Windows itself wears: its taskbar, its Start and its panels.</summary>
    internal static Func<bool> Bright { get; set; } = () => Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 1) is not 0;

    public static void Watch(Settings s)
    {
        var here = Application.Current.Dispatcher;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, e) => { if (e.Category == Microsoft.Win32.UserPreferenceCategory.General) here.BeginInvoke(() => Match(s)); };
        Match(s);
    }
    /// <summary>Only what it is made of changes. The shape, the colours and the icons stay as you have them.</summary>
    public static void Match(Settings s)
    {
        if (!s.FollowWindows) return;
        string look = Bright() ? "light" : s.AtDark;
        if (s.Look != look) s.Change(nameof(Settings.Look), () => s.Look = look);
    }
    /// <summary>You chose a look yourself. That is the one for the dark then, unless it isn't what Windows asks for: then it stops following.</summary>
    internal static void Chosen(Settings s)
    {
        if (!s.FollowWindows) return;
        bool light = s.Look == "light";
        if (light != Bright()) s.FollowWindows = false;
        else if (!light) s.AtDark = s.Look;
    }
    internal static void Turn(Settings s, bool on)
    {
        s.FollowWindows = on;
        if (on && s.Look != "light") s.AtDark = s.Look;
        else if (on && s.AtDark == "light") s.AtDark = "nockle";
    }
}

/// <summary>For App.xaml.</summary>
public sealed class SkinBook : ResourceDictionary { public SkinBook() => Skin.Fill(this); }
