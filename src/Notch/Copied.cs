using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>A text or a picture you copied. Only ever kept in memory.</summary>
public sealed class Copied
{
    public string? Text { get; private init; }
    /// <summary>The whole picture, packed.</summary>
    public byte[]? Png { get; private init; }
    /// <summary>For the card.</summary>
    public ImageSource? Small { get; private init; }
    /// <summary>The same for two things that are the same.</summary>
    public string Key { get; private init; } = "";
    public DateTime At { get; init; } = DateTime.Now;

    const int LongestText = 500_000, LargestPicture = 40 << 20;

    public static Copied? Of(string text) => string.IsNullOrWhiteSpace(text) || text.Length > LongestText ? null : new() { Text = text, Key = "t" + text };

    public static Copied? Of(byte[] png)
    {
        if (png.Length is 0 or > LargestPicture) return null;
        var small = new BitmapImage();
        small.BeginInit();
        small.CacheOption = BitmapCacheOption.OnLoad;
        small.DecodePixelWidth = 320;
        small.StreamSource = new MemoryStream(png);
        small.EndInit();
        small.Freeze();
        return new() { Png = png, Small = small, Key = "p" + Convert.ToHexString(SHA256.HashData(png)) };
    }

    /// <summary>Password managers, and browsers on their password pages, mark what nobody should keep.</summary>
    public static bool IsPrivate(IDataObject d)
    {
        if (d.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing", false) || d.GetDataPresent("Clipboard Viewer Ignore", false)) return true;
        const string may = "CanIncludeInClipboardHistory";
        return d.GetDataPresent(may, false) && !(d.GetData(may, false) is MemoryStream s && s.ToArray().Any(b => b != 0));
    }

    /// <summary>Null for files, and for whatever else isn't text or a picture.</summary>
    public static Copied? Read(IDataObject d)
    {
        if (IsPrivate(d) || d.GetDataPresent(DataFormats.FileDrop)) return null;
        if (d.GetDataPresent(DataFormats.UnicodeText) && d.GetData(DataFormats.UnicodeText) is string text && Of(text) is { } said) return said;
        if (d.GetDataPresent("PNG", false) && d.GetData("PNG", false) is MemoryStream { Length: > 0 } packed) return Of(packed.ToArray());
        if (d.GetDataPresent(DataFormats.Bitmap) && d.GetData(DataFormats.Bitmap) is BitmapSource b)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0))); // its see-through part is often filled with nonsense
            using var ms = new MemoryStream();
            enc.Save(ms);
            return Of(ms.ToArray());
        }
        return null;
    }

    /// <param name="asFile">A picture dragged into a chat or a folder has to be a file.</param>
    public DataObject ToData(bool asFile)
    {
        var d = new DataObject();
        if (Text != null) { d.SetText(Text); return d; }
        d.SetData("PNG", new MemoryStream(Png!), false);
        d.SetImage(BitmapFrame.Create(new MemoryStream(Png!), BitmapCreateOptions.None, BitmapCacheOption.OnLoad));
        if (!asFile) return d;
        string file = Path.Combine(Directory.CreateDirectory(Temp).FullName, $"Copied {Paths.Stamp(At)}.png");
        if (!File.Exists(file)) File.WriteAllBytes(file, Png!);
        d.SetData(DataFormats.FileDrop, new[] { file });
        return d;
    }

    static string Temp => Path.Combine(Path.GetTempPath(), "Nockle copied pictures");
    /// <summary>Whoever got one dragged into it has long read it.</summary>
    public static void Tidy() { try { if (Directory.Exists(Temp)) Directory.Delete(Temp, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
}

/// <summary>The last things you copied, newest first.</summary>
public sealed class CopyList
{
    public const int Most = 30;
    const long MostBytes = 120L << 20;
    readonly List<Copied> _all = [];
    public IReadOnlyList<Copied> All => _all;

    /// <summary>Copying the same again only moves it to the front.</summary>
    public void Add(Copied c)
    {
        _all.RemoveAll(x => x.Key == c.Key);
        _all.Insert(0, c);
        while (_all.Count > Most || _all.Count > 1 && _all.Sum(x => (long)(x.Png?.Length ?? x.Text!.Length * 2)) > MostBytes) _all.RemoveAt(_all.Count - 1);
    }
    public void Remove(Copied c) => _all.Remove(c);
    public void Clear() => _all.Clear();
}

/// <summary>Hears from Windows when something is copied. On a thread of its own, because the app it comes from may take its time to hand it over.</summary>
public sealed class CopyWatcher : IDisposable
{
    [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr h);
    [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr h);
    Dispatcher? _own;
    volatile bool _gone;

    public CopyWatcher(Action<Copied> copied)
    {
        var t = new Thread(() =>
        {
            _own = Dispatcher.CurrentDispatcher;
            if (_gone) return;
            using var window = new HwndSource(new HwndSourceParameters("Nockle copies") { ParentWindow = -3, WindowStyle = 0 }); // only for messages
            var soon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            int tries = 0;
            soon.Tick += (_, _) =>
            {
                soon.Stop();
                try { if (Clipboard.GetDataObject() is { } d && Copied.Read(d) is { } c && !_gone) copied(c); }
                catch (COMException) when (++tries < 5) { soon.Start(); } // another app is still busy with it
                catch (Exception ex) { Log.Write("Copied: " + ex.Message); }
            };
            window.AddHook((IntPtr _, int m, IntPtr _, IntPtr _, ref bool _) => { if (m == 0x31D) { tries = 0; soon.Stop(); soon.Start(); } return 0; });
            AddClipboardFormatListener(window.Handle);
            Dispatcher.Run();
            RemoveClipboardFormatListener(window.Handle);
        }) { IsBackground = true, Name = "Copies" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }
    public void Dispose() { _gone = true; _own?.BeginInvokeShutdown(DispatcherPriority.Send); }
}
