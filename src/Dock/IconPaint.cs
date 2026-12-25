using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NockleApp;

/// <summary>Paints an icon for the dock in another way: dark, clear like glass, or in one colour.</summary>
public static class IconPaint
{
    public static readonly (string Id, string Name)[] All = [("normal", "Normal"), ("dark", "Dark"), ("clear", "Clear"), ("tinted", "Tinted")];

    public static ImageSource Of(ImageSource icon, string how, Color accent)
    {
        if (how == "normal") return icon;
        if (icon is not BitmapSource b)
        {
            var drawn = new DrawingVisual();
            using (var dc = drawn.RenderOpen()) dc.DrawImage(icon, new(0, 0, 144, 144));
            var made = new RenderTargetBitmap(144, 144, 96, 96, PixelFormats.Pbgra32);
            made.Render(drawn);
            b = made;
        }
        var from = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
        int w = from.PixelWidth, h = from.PixelHeight;
        var px = new byte[w * h * 4];
        from.CopyPixels(px, w * 4, 0);
        double ab = accent.B / 255.0, ag = accent.G / 255.0, ar = accent.R / 255.0, al = Light(ab, ag, ar);
        for (int i = 0; i < px.Length; i += 4)
        {
            if (px[i + 3] == 0) continue;
            double blue = px[i] / 255.0, green = px[i + 1] / 255.0, red = px[i + 2] / 255.0, light = Light(blue, green, red);
            if (how == "dark")
            {
                double Dark(double v) => ((light + (v - light) * 1.25) * 0.5 - 0.5) * 1.15 + 0.5;
                (blue, green, red) = (Dark(blue), Dark(green), Dark(red));
            }
            else if (how == "clear")
            {
                blue = green = red = (light * 1.15 - 0.5) * 0.9 + 0.5;
                px[i + 3] = (byte)(px[i + 3] * 0.72);
            }
            else
            {
                // The colour, as light as the icon was there. What would be more than full goes into the others.
                light = Math.Clamp(((light - 0.5) * 1.05 + 0.5) * 0.92 + 0.04, 0, 1);
                double d = light - al;
                (blue, green, red) = (ab + d, ag + d, ar + d);
                double low = Math.Min(blue, Math.Min(green, red)), high = Math.Max(blue, Math.Max(green, red));
                double k = low < 0 ? light / (light - low) : high > 1 ? (1 - light) / (high - light) : 1;
                (blue, green, red) = (light + (blue - light) * k, light + (green - light) * k, light + (red - light) * k);
            }
            (px[i], px[i + 1], px[i + 2]) = (B(blue), B(green), B(red));
        }
        var done = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        done.Freeze();
        return done;
        static double Light(double b, double g, double r) => 0.11 * b + 0.59 * g + 0.3 * r;
        static byte B(double v) => (byte)Math.Clamp(v * 255 + 0.5, 0, 255);
    }
}
