using System.Windows;
using System.Windows.Media;

namespace NockleApp;

/// <summary>What everything of ours is made of, black or glass, and whether the notch hangs from the top of the screen or floats below it.</summary>
public static class Skin
{
    public static bool Glass { get; private set; }
    public static bool Floating { get; private set; }
    /// <summary>How far below the top of the screen the notch is.</summary>
    public static double Gap => Floating ? 8 : 0;
    public static event Action? Changed;

    /// <summary>On glass, whatever lies on it is a touch of white instead of a grey, so that it stays one piece.</summary>
    static readonly (string Name, uint Black, uint Glass)[] Colours =
    [
        ("Dim", 0xFF9A9AA4, 0xC8FFFFFF), ("Card", 0xFF141416, 0x00FFFFFF), ("CardHover", 0xFF202024, 0x2CFFFFFF),
        ("Tile", 0xFF141416, 0x1CFFFFFF), ("Raised", 0xFF202024, 0x20FFFFFF), ("Knob", 0xFF2A2A30, 0x30FFFFFF), ("Over", 0xFF2E2E34, 0x40FFFFFF),
    ];

    public static void Apply(Settings s)
    {
        if (Glass == s.Glass && Floating == s.Floating) return;
        (Glass, Floating) = (s.Glass, s.Floating);
        foreach (var (name, black, glass) in Colours)
        {
            uint c = Glass ? glass : black;
            var b = new SolidColorBrush(Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c));
            b.Freeze();
            Application.Current.Resources[name] = b;
        }
        Changed?.Invoke();
    }
    public static Brush Brush(string name) => (Brush)Application.Current.Resources[name];

    static readonly Brush Line = Frozen(0x38, 255, 255, 255);
    /// <summary>The surface and the thin outline of something with a pane of glass behind it, which brings its own edge.</summary>
    public static Brush Face(Brush black) => Glass ? Brushes.Transparent : black;
    public static Brush Rim => Glass ? Brushes.Transparent : Line;
    static Brush Frozen(byte a, byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }
}
