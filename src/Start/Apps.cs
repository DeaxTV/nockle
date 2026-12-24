using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NockleApp;

/// <param name="Id">Windows' own id for it, or "exe:" and a path for programs that aren't in the Start menu.</param>
public record AppInfo(string Id, string Name, string Target)
{
    /// <summary>Only the shortcut is left, the program was removed.</summary>
    public bool Gone { get; init; }
}

/// <summary>
/// One thread for all talking to the Windows shell. The shell wants a thread of its own kind, and .NET remembers its objects
/// for later calls, which fail once the thread they came from has ended. So this one never ends.
/// </summary>
public static class ShellThread
{
    static readonly System.Collections.Concurrent.BlockingCollection<Action> _work = [];
    static ShellThread()
    {
        var t = new Thread(() => { foreach (var a in _work.GetConsumingEnumerable()) a(); }) { IsBackground = true, Name = "Shell" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    public static Task<T> Run<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _work.Add(() => { try { done.SetResult(work()); } catch (Exception ex) { done.SetException(ex); } });
        return done.Task;
    }
    public static dynamic Shell() => Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
}

/// <summary>Everything in the Start menu, as Windows lists it.</summary>
public sealed class AppList
{
    Dictionary<string, AppInfo> _byId = [], _byTarget = [];
    DateTime _read = DateTime.Now;
    public const string Explorer = "Microsoft.Windows.Explorer", ExePrefix = "exe:";

    public AppList(IEnumerable<AppInfo> apps) => Take(apps);

    void Take(IEnumerable<AppInfo> apps)
    {
        Dictionary<string, AppInfo> byId = new(StringComparer.OrdinalIgnoreCase), byTarget = new(StringComparer.OrdinalIgnoreCase);
        foreach (var a in apps)
        {
            byId.TryAdd(a.Id, a);
            if (a.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) byTarget.TryAdd(a.Target, a);
        }
        (_byId, _byTarget) = (byId, byTarget);
    }

    public IReadOnlyCollection<AppInfo> All => _byId.Values;

    /// <summary>Looks again, unless that was only just done. True if apps came or went.</summary>
    public async Task<bool> Renew(bool atOnce = false)
    {
        if (!atOnce && DateTime.Now - _read < TimeSpan.FromSeconds(5)) return false;
        _read = DateTime.Now;
        var now = await Task.Run(Read);
        if (now.Count == 0 || now.There().SetEquals(There())) return false;
        Take(now.All);
        return true;
    }

    HashSet<string> There() => _byId.Values.Where(a => !a.Gone).Select(a => a.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Read once, for everything that needs names and icons.</summary>
    public static Task<AppList> Shared => _shared ??= Task.Run(Read);
    static Task<AppList>? _shared;

    public int Count => _byId.Count;

    /// <summary>Takes about a second, so call it away from the screen's thread.</summary>
    public static AppList Read()
    {
        var found = new List<AppInfo>();
        try
        {
            ShellThread.Run(() =>
            {
                dynamic shell = ShellThread.Shell();
                foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items())
                {
                    string target = item.ExtendedProperty("System.Link.TargetParsingPath") as string ?? "";
                    found.Add(new((string)item.Path, (string)item.Name, target) { Gone = Missing(target) });
                }
                return true;
            }).GetAwaiter().GetResult();
        }
        catch (Exception ex) { Log.Write("App list: " + ex.Message); }
        return new(found);
    }

    /// <summary>Only when sure: a drive that isn't connected proves nothing.</summary>
    internal static bool Missing(string target) => target.Length > 3 && target[1] == ':' && target[2] == '\\' && Directory.Exists(target[..3]) && !Path.Exists(target);

    public AppInfo? ById(string id)
    {
        if (_byId.TryGetValue(id, out var a)) return a;
        return id.StartsWith(ExePrefix) && File.Exists(id[ExePrefix.Length..]) ? ByExe(id[ExePrefix.Length..]) : null;
    }

    public AppInfo ByExe(string exe)
    {
        if (_byTarget.TryGetValue(exe, out var a)) return a;
        string name = "";
        try { name = FileVersionInfo.GetVersionInfo(exe).FileDescription?.Trim() ?? ""; } catch (Exception ex) when (ex is IOException or ArgumentException) { }
        return new(ExePrefix + exe, name.Length > 0 ? name : Path.GetFileNameWithoutExtension(exe), exe);
    }

    /// <summary>What is pinned to the Windows taskbar, for the dock's first start.</summary>
    public List<string> TaskbarPins()
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        var pins = new List<string>();
        if (!Directory.Exists(dir)) return [Explorer];
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        foreach (string f in Directory.EnumerateFiles(dir, "*.lnk").Order())
        {
            string target = shell.CreateShortcut(f).TargetPath, name = Path.GetFileNameWithoutExtension(f);
            string id = target.Length > 0 && File.Exists(target) ? ByExe(target).Id : name == "File Explorer" ? Explorer : _byId.Values.FirstOrDefault(a => a.Name == name)?.Id ?? "";
            if (id.Length > 0 && !pins.Contains(id)) pins.Add(id);
        }
        return pins.Count > 0 ? pins : [Explorer];
    }

    /// <summary>Told about every app opened from the dock or from Start.</summary>
    public static Action<string> Launched = _ => { };

    public static void Launch(string id)
    {
        Process.Start(new ProcessStartInfo(id.StartsWith(ExePrefix) ? id[ExePrefix.Length..] : Native.AppPath(id)) { UseShellExecute = true })?.Dispose();
        Launched(id);
    }
}

/// <summary>Large icons, straight from the shell.</summary>
public static class Icons
{
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, uint flags, out IntPtr bitmap); }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int W, H; }
    [StructLayout(LayoutKind.Sequential)] struct HEADER { public int Size, W, H; public short Planes, Bits; public int Compression, ImageSize, X, Y, Used, Important; public int Mask; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void SHCreateItemFromParsingName(string path, IntPtr context, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);
    [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] bits, ref HEADER info, uint usage);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern int GetObjectW(IntPtr o, int size, out BITMAP b);
    [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int Type, W, H, Stride; public short Planes, Bits; public IntPtr Data; }
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);

    public static BitmapSource? ForApp(string id) => Load(id.StartsWith(AppList.ExePrefix) ? id[AppList.ExePrefix.Length..] : Native.AppPath(id));
    /// <summary>The four blue panes, drawn here because the real button isn't an icon anywhere.</summary>
    public static ImageSource Start()
    {
        var blue = new LinearGradientBrush(Color.FromRgb(0x6F, 0xD6, 0xFF), Color.FromRgb(0x0A, 0x7C, 0xE0), 50) { MappingMode = BrushMappingMode.Absolute, StartPoint = new(12, 12), EndPoint = new(132, 132) };
        var panes = new GeometryGroup();
        foreach (int x in new[] { 12, 75 }) foreach (int y in new[] { 12, 75 }) panes.Children.Add(new RectangleGeometry(new(x, y, 57, 57), 7, 7));
        var all = new DrawingGroup { Children = { new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new(0, 0, 144, 144))), new GeometryDrawing(blue, null, panes) } };
        var image = new DrawingImage(all);
        image.Freeze();
        return image;
    }

    public static BitmapSource? RecycleBin() => Load("shell:RecycleBinFolder");
    /// <summary>As sharp as Windows has them, for showing one or two big.</summary>
    public static BitmapSource? Large(string id) => Load(Native.AppPath(id), 256, 256);
    public static BitmapSource? LargeBin() => Load("shell:RecycleBinFolder", 256, 256);

    public static BitmapSource? Load(string path) => Load(path, 256, 144);

    /// <summary>What is in the file, no larger than this, or null if Windows has no picture for it.</summary>
    /// <param name="known">Only one that Windows already has, so that nothing is downloaded for it.</param>
    public static BitmapSource? Picture(string path, int most, bool known)
    {
        try
        {
            SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var item);
            int failed = item.GetImage(new() { W = most, H = most }, 0x8u | (known ? 0x10u : 0), out var bmp); // THUMBNAILONLY, INCACHEONLY
            Marshal.ReleaseComObject(item);
            if (failed != 0) return null;
            IntPtr dc = GetDC(IntPtr.Zero);
            try
            {
                if (GetObjectW(bmp, Marshal.SizeOf<BITMAP>(), out var b) == 0 || b.W < 1 || b.H < 1) return null;
                var bits = new byte[b.W * b.H * 4];
                var info = new HEADER { Size = 40, W = b.W, H = -b.H, Planes = 1, Bits = 32 };
                if (GetDIBits(dc, bmp, 0, (uint)b.H, bits, ref info, 0) == 0) return null;
                bool clear = true;
                for (int i = 3; i < bits.Length && clear; i += 4) clear = bits[i] == 0;
                var picture = BitmapSource.Create(b.W, b.H, 96, 96, clear ? PixelFormats.Bgr32 : PixelFormats.Pbgra32, null, bits, b.W * 4); // some come without any transparency
                picture.Freeze();
                return picture;
            }
            finally { ReleaseDC(IntPtr.Zero, dc); DeleteObject(bmp); }
        }
        catch (Exception ex) when (ex is COMException or IOException or ArgumentException or UnauthorizedAccessException) { return null; }
    }

    static BitmapSource? Load(string path, int n, int size)
    {
        try
        {
            SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var item);
            if (item.GetImage(new() { W = n, H = n }, 0x4, out var bmp) != 0) return null; // ICONONLY
            var bits = new byte[n * n * 4];
            var info = new HEADER { Size = 40, W = n, H = -n, Planes = 1, Bits = 32 };
            IntPtr dc = GetDC(IntPtr.Zero);
            try { if (GetDIBits(dc, bmp, 0, (uint)n, bits, ref info, 0) == 0) return null; }
            finally { ReleaseDC(IntPtr.Zero, dc); DeleteObject(bmp); Marshal.ReleaseComObject(item); }
            // An app with only a small icon gets it drawn tiny inside a big empty frame. Then the small one alone is better.
            return n > 48 && Framed(bits, n) ? Load(path, 48, size) : Fit(bits, n, size);
        }
        catch (Exception ex) when (ex is COMException or IOException or ArgumentException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>A line right around the edge and mostly nothing inside it.</summary>
    internal static bool Framed(byte[] bits, int n)
    {
        bool On(int x, int y) => bits[(y * n + x) * 4 + 3] > 24;
        int filled = 0;
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) if (On(x, y)) filled++;
        if (filled == 0 || filled > n * n / 4) return false;
        for (int inset = 0; inset < 6; inset++)
        {
            int around = 0, m = n - 1 - inset;
            for (int k = inset; k <= m; k++) around += (On(k, inset) ? 1 : 0) + (On(k, m) ? 1 : 0) + (On(inset, k) ? 1 : 0) + (On(m, k) ? 1 : 0);
            if (around > 4 * (m - inset + 1) * 0.9) return true;
        }
        return false;
    }

    /// <summary>
    /// Some icons fill their square and others float in the middle of it. Trimming the empty edge makes them all the same
    /// size. The result is close to the largest size ever drawn, so it stays sharp without costly scaling.
    /// </summary>
    static BitmapSource? Fit(byte[] bits, int n, int size)
    {
        int l = n, t = n, r = -1, b = -1;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                if (bits[(y * n + x) * 4 + 3] > 24) { l = Math.Min(l, x); r = Math.Max(r, x); t = Math.Min(t, y); b = Math.Max(b, y); }
        if (r < 0) return null;
        int side = Math.Max(r - l, b - t) + 1, left = Math.Clamp((l + r + 1 - side) / 2, 0, n - side), top = Math.Clamp((t + b + 1 - side) / 2, 0, n - side);
        var whole = BitmapSource.Create(n, n, 96, 96, PixelFormats.Pbgra32, null, bits, n * 4);
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen()) dc.DrawImage(new CroppedBitmap(whole, new(left, top, side, side)), new(0, 0, size, size));
        var small = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        small.Render(visual);
        small.Freeze();
        return small;
    }
}

public record Win(IntPtr Handle, string App, Native.RECT Where, bool Minimized);

/// <summary>The windows you could switch to, front one first, each with the app it belongs to.</summary>
public sealed class OpenWindows(AppList apps)
{
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern int GetWindowTextLengthW(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out Native.RECT v, int size);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr p, uint flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr p, ref int size, StringBuilder id);
    [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr h, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT v);
    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct KEY { public Guid Set; public int Id; }
    [StructLayout(LayoutKind.Sequential)] struct PROPVARIANT { public ushort Type; public ushort A, B, C; public IntPtr Value, More; }
    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore { void GetCount(out uint n); void GetAt(uint i, out KEY key); [PreserveSig] int GetValue(in KEY key, out PROPVARIANT v); }

    readonly Dictionary<IntPtr, (int Pid, string App)> _known = [];

    public List<Win> Read()
    {
        var all = new List<Win>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || GetWindowTextLengthW(h) == 0) return true;
            long style = Native.ExStyle(h);
            bool appWindow = (style & 0x40000) != 0;
            if (!appWindow && ((style & 0x80) != 0 || GetWindow(h, 4) != IntPtr.Zero)) return true; // tool window, or owned by another one
            if (DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true; // suspended, or on another desktop
            GetWindowThreadProcessId(h, out int pid);
            if (pid == Environment.ProcessId) return true;
            if (!_known.TryGetValue(h, out var k) || k.Pid != pid) _known[h] = k = (pid, Identify(h, pid));
            if (k.App.Length == 0) return true;
            // The frame as drawn, without the invisible resize border around it.
            if (DwmGetWindowAttribute(h, 9, out Native.RECT where, 16) != 0) Native.GetWindowRect(h, out where);
            all.Add(new(h, k.App, where, Native.IsIconic(h)));
            return true;
        }, IntPtr.Zero);
        foreach (var gone in _known.Keys.Except(all.Select(w => w.Handle)).ToList()) _known.Remove(gone);
        return all;
    }

    /// <summary>The id a window or its package states if the Start menu knows it, else whatever its program is.</summary>
    string Identify(IntPtr h, int pid)
    {
        // Start, quick settings and the like are part of Windows, not apps.
        if (Native.ClassOf(h) is "Windows.UI.Core.CoreWindow" or "ControlCenterWindow" or "TopLevelWindowForOverflowXamlIsland") return "";
        if (Stated(h) is { Length: > 0 } id && apps.ById(id) is { } a) return a.Id;
        IntPtr p = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (p == IntPtr.Zero) return "";
        try
        {
            var text = new StringBuilder(1024);
            int n = text.Capacity;
            if (GetApplicationUserModelId(p, ref n, text) == 0 && apps.ById(text.ToString()) is { } packaged) return packaged.Id;
            n = text.Capacity;
            if (!QueryFullProcessImageNameW(p, 0, text, ref n)) return "";
            string exe = text.ToString();
            return exe.EndsWith(@"\explorer.exe", StringComparison.OrdinalIgnoreCase) ? AppList.Explorer : apps.ByExe(exe).Id;
        }
        finally { CloseHandle(p); }
    }

    static string Stated(IntPtr h)
    {
        if (SHGetPropertyStoreForWindow(h, typeof(IPropertyStore).GUID, out var store) != 0) return "";
        try
        {
            var key = new KEY { Set = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
            if (store.GetValue(key, out var v) != 0) return "";
            try { return v.Type == 31 ? Marshal.PtrToStringUni(v.Value) ?? "" : ""; }
            finally { PropVariantClear(ref v); }
        }
        finally { Marshal.ReleaseComObject(store); }
    }
}
