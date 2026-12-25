using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NockleApp;

/// <summary>The wallpaper, blurred and darkened, to put things on. Made small and stretched later: nobody can tell with a blur.</summary>
public static class Backdrop
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfoW(uint what, int size, StringBuilder text, uint how);
    static (string File, DateTime At, ImageSource Picture)? _last;

    /// <summary>Quick when the wallpaper is still the same. Can be called from any thread.</summary>
    public static ImageSource? Now()
    {
        try
        {
            var path = new StringBuilder(520);
            if (!SystemParametersInfoW(0x73, path.Capacity, path, 0) || !File.Exists(path.ToString())) return null; // GETDESKWALLPAPER; a plain colour has no file
            string file = path.ToString();
            var at = File.GetLastWriteTimeUtc(file);
            if (_last is { } l && l.File == file && l.At == at) return l.Picture;
            var picture = From(file);
            _last = (file, at, picture);
            return picture;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException or COMException) { Log.Write("Wallpaper: " + ex.Message); return null; }
    }

    /// <summary>The wallpaper as it is, about this many pixels wide. Null for a plain colour.</summary>
    internal static BitmapSource? Plain(int wide)
    {
        try
        {
            var path = new StringBuilder(520);
            if (!SystemParametersInfoW(0x73, path.Capacity, path, 0) || !File.Exists(path.ToString())) return null;
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            b.DecodePixelWidth = wide;
            b.UriSource = new(path.ToString());
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException or COMException) { Log.Write("Wallpaper: " + ex.Message); return null; }
    }

    public static BitmapSource From(string file)
    {
        var b = new BitmapImage();
        b.BeginInit();
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        b.DecodePixelWidth = 400;
        b.UriSource = new(file);
        b.EndInit();
        return Soften(b, 9, 0.6);
    }

    /// <summary>A part of the wallpaper as it fills a screen of this size, in pixels.</summary>
    internal static void Part(byte[] into, System.Windows.Int32Rect part, int screenW, int screenH)
    {
        var path = new StringBuilder(520);
        if (!SystemParametersInfoW(0x73, path.Capacity, path, 0) || !File.Exists(path.ToString())) return;
        var b = new BitmapImage();
        b.BeginInit();
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.UriSource = new(path.ToString());
        b.EndInit();
        double k = Math.Max((double)screenW / b.PixelWidth, (double)screenH / b.PixelHeight);
        var all = new FormatConvertedBitmap(new TransformedBitmap(b, new ScaleTransform(k, k)), PixelFormats.Bgr32, null, 0);
        int x = part.X + (all.PixelWidth - screenW) / 2, y = part.Y + (all.PixelHeight - screenH) / 2;
        if (x < 0 || y < 0 || x + part.Width > all.PixelWidth || y + part.Height > all.PixelHeight) return;
        all.CopyPixels(new(x, y, part.Width, part.Height), into, part.Width * 4, 0);
    }

    /// <summary>Three box blurs in a row look like the real, much slower one.</summary>
    public static BitmapSource Soften(BitmapSource picture, int radius, double light)
    {
        var src = new FormatConvertedBitmap(picture, PixelFormats.Bgr32, null, 0);
        int w = src.PixelWidth, h = src.PixelHeight;
        var a = new byte[w * h * 4];
        src.CopyPixels(a, w * 4, 0);
        Blur(a, new byte[a.Length], w, h, radius);
        for (int i = 0; i < a.Length; i++) a[i] = (byte)(a[i] * light);
        var done = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, a, w * 4);
        done.Freeze();
        return done;
    }

    /// <summary>Blurs <paramref name="a"/>, four bytes for each pixel, with the help of a second one that is at least as long.</summary>
    internal static void Blur(byte[] a, byte[] b, int w, int h, int radius)
    {
        for (int pass = 0; pass < 3; pass++) { Run(a, b, w, h, 4, w * 4); Run(b, a, h, w, w * 4, 4); }

        // Along each line: add the pixel coming in, drop the one going out. The edges repeat.
        void Run(byte[] from, byte[] to, int along, int lines, int step, int next)
        {
            int size = 2 * radius + 1;
            for (int y = 0; y < lines; y++)
                for (int c = 0; c < 3; c++)
                {
                    int at = y * next + c, sum = 0;
                    byte Get(int x) => from[at + Math.Clamp(x, 0, along - 1) * step];
                    for (int x = -radius; x <= radius; x++) sum += Get(x);
                    for (int x = 0; x < along; x++) { to[at + x * step] = (byte)(sum / size); sum += Get(x + radius + 1) - Get(x - radius); }
                }
        }
    }
}
