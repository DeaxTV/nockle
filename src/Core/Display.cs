using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace NockleApp;

/// <param name="Id">Stays the same when the screen is unplugged and comes back.</param>
public sealed record Screen(string Id, Native.RECT Area, bool Main)
{
    internal IntPtr Handle { get; init; }
}

/// <summary>
/// The screen that everything of ours is on, as it is now: Windows' main one, or another one that was chosen. While that one
/// is unplugged, the main one stands in. WPF only knows the scaling from when the user signed in, so it isn't asked.
/// </summary>
public static class Display
{
    delegate bool Each(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct INFO { public int Size; public Native.RECT Area, Work; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DEVICE
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, Each each, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr monitor, ref INFO info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevicesW(string device, uint index, ref DEVICE found, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Native.POINT p, uint flags);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint x, out uint y);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);

    static readonly Lock Gate = new();
    static string? _wanted;
    static IntPtr _found;
    static bool _looked;

    /// <summary>Another screen was chosen, or Windows' screens changed.</summary>
    public static event Action? Changed;

    /// <summary>Once, at the start.</summary>
    public static void Watch(string? wanted)
    {
        Choose(wanted);
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => { Forget(); Changed?.Invoke(); };
    }

    /// <param name="id">Null follows Windows' main screen, whichever that is.</param>
    public static void Choose(string? id)
    {
        if (_wanted == id) return;
        _wanted = id;
        Forget();
        Changed?.Invoke();
    }

    static void Forget() { lock (Gate) (_looked, _found) = (false, 0); }

    public static List<Screen> All()
    {
        var all = new List<Screen>();
        EnumDisplayMonitors(0, 0, (m, _, _, _) =>
        {
            var i = new INFO { Size = Marshal.SizeOf<INFO>() };
            if (!GetMonitorInfoW(m, ref i)) return true;
            var d = new DEVICE { Size = Marshal.SizeOf<DEVICE>() };
            string id = EnumDisplayDevicesW(i.Device, 0, ref d, 1) && d.Id.Length > 0 ? d.Id : i.Device; // the screen itself, not the socket it is in
            all.Add(new(id, i.Area, (i.Flags & 1) != 0) { Handle = m });
            return true;
        }, 0);
        return [.. all.OrderBy(s => s.Area.L).ThenBy(s => s.Area.T)];
    }

    /// <summary>The chosen one, or the main one when that isn't there.</summary>
    internal static Screen? Pick(List<Screen> all, string? wanted) => all.Find(s => s.Id == wanted) ?? all.Find(s => s.Main) ?? all.FirstOrDefault();

    static IntPtr Main => MonitorFromPoint(default, 1);
    static IntPtr Now
    {
        get
        {
            if (_wanted == null) return Main;
            lock (Gate)
            {
                if (!_looked) (_looked, _found) = (true, Pick(All(), _wanted)?.Handle ?? 0);
                return _found != 0 ? _found : Main;
            }
        }
    }

    static double ScaleOf(IntPtr monitor) => GetDpiForMonitor(monitor, 0, out uint x, out _) == 0 && x > 0 ? x / 96.0 : 1;

    /// <summary>Used instead of the real screen, when set.</summary>
    internal static Native.RECT? Pretend { get; set; }

    /// <summary>In real pixels. The corner of Windows' main screen is 0, 0.</summary>
    public static Native.RECT Area
    {
        get
        {
            if (Pretend is { } p) return p;
            var i = new INFO { Size = Marshal.SizeOf<INFO>() };
            return GetMonitorInfoW(Now, ref i) ? i.Area : new() { R = Native.ScreenW, B = Native.ScreenH };
        }
    }

    /// <summary>Real pixels for each unit that windows are measured in: 1.5 at 150%.</summary>
    public static double Scale => ScaleOf(Now);
    /// <summary>The same for Windows' main screen, where Windows' own pop-ups are.</summary>
    public static double MainScale => ScaleOf(Main);

    // In the units that windows are measured in.
    public static double Left => Area.L / Scale;
    public static double Top => Area.T / Scale;
    public static double Right => Area.R / Scale;
    public static double Bottom => Area.B / Scale;
    public static double W { get { var a = Area; return (a.R - a.L) / Scale; } }
    public static double H { get { var a = Area; return (a.B - a.T) / Scale; } }

    /// <summary>Whether this window of Windows', a taskbar, is on our screen. Tucked away, only its top line still is.</summary>
    public static bool Holds(IntPtr window) => Native.GetWindowRect(window, out var r) && MonitorFromPoint(new() { X = (r.L + r.R) / 2, Y = r.T }, 2) == Now;
    public static bool IsMain => Now == Main;

    /// <summary>
    /// Keeps a window at its place through everything that can change about the screens. Its place is only understood in the
    /// scaling of the screen it is on, so it goes there first.
    /// </summary>
    public static void Keep(Window w, Action place)
    {
        void Go()
        {
            IntPtr h = new WindowInteropHelper(w).Handle;
            if (h != 0 && !(w.Left <= Offstage) && GetDpiForWindow(h) != (uint)Math.Round(Scale * 96)) { var a = Area; Native.MoveTo(h, a.L, a.T); }
            place();
        }
        void Later() => w.Dispatcher.BeginInvoke(() => { if (new WindowInteropHelper(w).Handle != 0) Go(); });
        w.SourceInitialized += (_, _) => Go();
        w.DpiChanged += (_, _) => Later();
        Changed += Later;
        w.Closed += (_, _) => Changed -= Later;
    }

    /// <summary>Windows left of this stay out of sight and are left alone.</summary>
    public const double Offstage = -12000;

    /// <summary>In pixels: above every screen, also one that stands on top of the main one.</summary>
    public static int OutOfSight => AwayFrom(GetSystemMetrics(77)); // SM_YVIRTUALSCREEN
    internal static int AwayFrom(int highest) => Math.Min(0, highest) - 3000;
    public static bool IsAway(int top) => top < OutOfSight + 2000;

    /// <summary>Smaller when there isn't room for all of it, but never too small to hit.</summary>
    internal static double Fit(double needed, double room) => Math.Clamp(room / Math.Max(1, needed), 0.5, 1);

    /// <summary>Windows 11, where some of Windows' own parts have other names than before.</summary>
    public static bool Is11 { get; } = Environment.OSVersion.Version.Build >= 22000;
}
