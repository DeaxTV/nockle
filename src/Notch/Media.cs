using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Com = System.Runtime.InteropServices.ComTypes;

namespace NockleApp;

public record NowPlaying(string Title, string Artist, ImageSource? Art, Color Tint, bool Playing, TimeSpan Position, TimeSpan Length);

/// <summary>
/// Whatever Windows itself shows in its media flyout: Spotify, browsers, players. Calls the public
/// Windows.Media.Control API directly, so no extra package is needed. Published interfaces never change
/// shape, so the slot numbers below (taken from Windows' own metadata) stay valid across updates.
/// </summary>
public sealed class Media : IDisposable
{
    const int StatusPlaying = 4, StatusClosed = 0;
    readonly CancellationTokenSource _stop = new();
    readonly Lock _gate = new();
    nint _manager;
    string _artFor = "";
    int _artTries;
    (ImageSource? Image, Color Tint) _art;

    public void Start(Action<NowPlaying?> changed) => Task.Run(async () =>
    {
        string lastError = "";
        while (!_stop.IsCancellationRequested)
        {
            try { changed(Look()); lastError = ""; }
            catch (Exception ex)
            {
                if (ex.Message != lastError) Log.Write("Music: " + ex);
                lastError = ex.Message;
                changed(null);
            }
            try { await Task.Delay(1000, _stop.Token); } catch (OperationCanceledException) { }
        }
    });

    public Task<bool> PlayPause() => Send(20);
    public Task<bool> Next() => Send(16);
    public Task<bool> Previous() => Send(17);

    Task<bool> Send(int slot) => Task.Run(() =>
    {
        lock (_gate)
        {
            nint s = Session();
            if (s == 0) return false;
            nint op = 0;
            try { op = Ptr(s, slot); Finish(op); return true; }
            finally { Free(op); Free(s); }
        }
    });

    internal NowPlaying? Look()
    {
        lock (_gate)
        {
            nint s = Session(), op = 0, props = 0, info = 0, time = 0;
            if (s == 0) return null;
            try
            {
                info = Ptr(s, 9);
                int status = Int(info, 7);
                op = Ptr(s, 7);
                Finish(op);
                props = Ptr(op, 8);
                if (status == StatusClosed || props == 0) return null;
                string title = Str(props, 6), artist = Str(props, 9);
                if (title.Length == 0) return null;

                time = Ptr(s, 8);
                var length = TimeSpan.FromTicks(Long(time, 7) - Long(time, 6));
                var at = TimeSpan.FromTicks(Long(time, 10));
                long stamp = Long(time, 11);
                if (status == StatusPlaying && stamp > 0) at += DateTime.UtcNow - DateTime.FromFileTimeUtc(stamp);
                if (length > TimeSpan.Zero && at > length) at = length;

                string key = title + "\n" + artist;
                if (key != _artFor) { _artFor = key; _artTries = 0; _art = default; }
                // Players often send the cover a moment after the title.
                if (_art.Image is null && _artTries++ < 6) _art = Art(props);
                return new(title, artist, _art.Image, _art.Tint, status == StatusPlaying, at < TimeSpan.Zero ? TimeSpan.Zero : at, length);
            }
            finally { Free(time); Free(props); Free(op); Free(info); Free(s); }
        }
    }

    nint Session()
    {
        if (_manager == 0)
        {
            nint factory = Factory("Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager", new("2050c4ee-11a0-57de-aed7-c97c70338245")), op = 0;
            try
            {
                op = Ptr(factory, 6);
                Finish(op);
                _manager = Ptr(op, 8);
            }
            finally { Free(op); Free(factory); }
        }
        return Ptr(_manager, 6);
    }

    internal static nint Factory(string cls, Guid iid)
    {
        Check(WindowsCreateString(cls, cls.Length, out nint name));
        try { Check(RoGetActivationFactory(name, ref iid, out nint factory)); return factory; }
        finally { WindowsDeleteString(name); }
    }

    static unsafe (ImageSource?, Color) Art(nint props)
    {
        nint reference = 0, op = 0, stream = 0, com = 0;
        try
        {
            reference = Ptr(props, 15);
            if (reference == 0) return default;
            op = Ptr(reference, 6);
            Finish(op);
            stream = Ptr(op, 8);
            var iid = typeof(Com.IStream).GUID;
            if (stream == 0 || CreateStreamOverRandomAccessStream(stream, ref iid, out com) < 0) return default;
            var s = (Com.IStream)Marshal.GetObjectForIUnknown(com);
            using var ms = new MemoryStream();
            byte[] buf = new byte[1 << 16];
            for (int n = 1; n > 0 && ms.Length < 20 << 20;) { n = 0; s.Read(buf, buf.Length, (nint)(&n)); ms.Write(buf, 0, n); }
            Marshal.ReleaseComObject(s);
            if (ms.Length == 0) return default;
            ms.Position = 0;
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            // Large enough to fill the card on a sharp screen, but a huge cover isn't kept as it is.
            if (BitmapFrame.Create(ms, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).PixelHeight > 640) b.DecodePixelHeight = 640;
            ms.Position = 0;
            b.StreamSource = ms;
            b.EndInit();
            b.Freeze();
            return (b, TintOf(b));
        }
        catch (Exception ex) when (ex is COMException or NotSupportedException or IOException or FileFormatException) { return default; } // just no cover
        finally { Free(com); Free(stream); Free(op); Free(reference); }
    }

    /// <summary>The cover's main colour, favouring vivid pixels over grey ones.</summary>
    internal static Color TintOf(BitmapSource b)
    {
        var small = new FormatConvertedBitmap(new TransformedBitmap(b, new ScaleTransform(16.0 / b.PixelWidth, 16.0 / b.PixelHeight)), PixelFormats.Bgra32, null, 0);
        byte[] px = new byte[small.PixelWidth * small.PixelHeight * 4];
        small.CopyPixels(px, small.PixelWidth * 4, 0);
        double r = 0, g = 0, bl = 0, sum = 0;
        for (int i = 0; i < px.Length; i += 4)
        {
            double weight = 8 + Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])) - Math.Min(px[i], Math.Min(px[i + 1], px[i + 2]));
            bl += px[i] * weight; g += px[i + 1] * weight; r += px[i + 2] * weight; sum += weight;
        }
        return Color.FromRgb((byte)(r / sum), (byte)(g / sum), (byte)(bl / sum));
    }

    // ---------- calling WinRT by slot number (0-5 are the common IInspectable ones) ----------

    static unsafe void* Slot(nint o, int i) => (*(void***)o)[i];
    internal static unsafe nint Ptr(nint o, int i) { nint r = 0; Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(o, i))(o, &r)); return r; }
    internal static unsafe int Int(nint o, int i) { int r = 0; Check(((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(o, i))(o, &r)); return r; }
    internal static unsafe nint At(nint o, int i, int with) { nint r = 0; Check(((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)Slot(o, i))(o, with, &r)); return r; }
    static unsafe long Long(nint o, int i) { long r = 0; Check(((delegate* unmanaged[Stdcall]<nint, long*, int>)Slot(o, i))(o, &r)); return r; }
    internal static unsafe string Str(nint o, int i)
    {
        nint h = Ptr(o, i);
        try { return new string(WindowsGetStringRawBuffer(h, out uint n), 0, (int)n); }
        finally { WindowsDeleteString(h); }
    }

    /// <summary>Waits for an async operation. Players answer in milliseconds; a hung one is given up on.</summary>
    internal static void Finish(nint op)
    {
        var iid = new Guid("00000036-0000-0000-c000-000000000046"); // IAsyncInfo
        Check(Marshal.QueryInterface(op, in iid, out nint info));
        try
        {
            for (int waited = 0; ; waited += 10)
            {
                int status = Int(info, 7);
                if (status == 1) return;
                if (status != 0) throw new COMException("The player refused", Int(info, 8));
                if (waited > 2000) throw new COMException("The player didn't answer");
                Thread.Sleep(10);
            }
        }
        finally { Free(info); }
    }

    static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
    internal static void Free(nint p) { if (p != 0) Marshal.Release(p); }
    public void Dispose() => _stop.Cancel();

    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int n, out nint h);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(nint h);
    [DllImport("combase.dll")] static extern unsafe char* WindowsGetStringRawBuffer(nint h, out uint n);
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(nint cls, ref Guid iid, out nint factory);
    [DllImport("shcore.dll")] static extern int CreateStreamOverRandomAccessStream(nint s, ref Guid iid, out nint stream);
}
