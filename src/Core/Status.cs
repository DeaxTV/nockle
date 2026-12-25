using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NockleApp;

/// <param name="Bars">Wi-Fi strength, 0 to 5.</param>
public record Net(bool Online, bool Wifi, int Bars, string Name);
public record Sound(double Level, bool Muted);

/// <summary>What the top bar shows. Read in the background, and only passed on when something changed.</summary>
public record Status(Net Net, Sound? Sound, (int Percent, bool Plugged)? Battery)
{
    public static async Task Watch(Action<Status> changed, CancellationToken stop)
    {
        Status? last = null;
        Net net = new(false, false, 0, "");
        for (int i = 0; !stop.IsCancellationRequested; i++)
        {
            if (i % 10 == 0) net = await Task.Run(ReadNet);
            var now = new Status(net, await Task.Run(Volume.Read), Power.Battery());
            if (now != last) changed(last = now);
            try { await Task.Delay(300, stop); } catch (OperationCanceledException) { }
        }
    }

    static nint _network;
    static string _error = "";
    internal static Net ReadNet()
    {
        nint profile = 0, more = 0, bars = 0;
        try
        {
            if (_network == 0) _network = Media.Factory("Windows.Networking.Connectivity.NetworkInformation", new("5074f851-950d-4165-9c15-365619481eea"));
            profile = Media.Ptr(_network, 7); // GetInternetConnectionProfile
            if (profile == 0) return new(false, false, 0, "");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(profile, new Guid("e2045145-4c9f-400c-9150-7ec7d6e2888a"), out more));
            bool wifi = (Media.Int(more, 7) & 0xFF) != 0;
            if (wifi) bars = Media.Ptr(more, 11);
            return new(Media.Int(profile, 7) > 0, wifi, bars == 0 ? 0 : Media.Int(bars, 6) & 0xFF, Media.Str(profile, 6));
        }
        catch (Exception ex)
        {
            if (ex.Message != _error) Log.Write("Network: " + (_error = ex.Message));
            return new(false, false, 0, "");
        }
        finally { Media.Free(bars); Media.Free(more); Media.Free(profile); }
    }
}

/// <param name="Name">What it is, like Speakers.</param>
/// <param name="Maker">Who made it, to tell apart two with the same name.</param>
public record Output(string Id, string Name, string Maker, bool Now, bool OnEars = false);

/// <summary>How bright the built-in screen is, 0 to 100, asked from the screen itself.</summary>
public static class Brightness
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint how, uint flags, IntPtr like);
    [DllImport("kernel32.dll")] static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[]? give, int giveSize, byte[]? take, int takeSize, out int taken, IntPtr wait);
    static SafeFileHandle Screen() => CreateFileW(@"\\.\LCD", 0xC0000000, 3, 0, 3, 0, 0);

    /// <summary>Null when there is no such screen, like on a desktop PC.</summary>
    public static int? Read()
    {
        using var s = Screen();
        var b = new byte[3]; // which power source counts, then the level for plugged in and for battery
        if (s.IsInvalid || !DeviceIoControl(s, 0x230498, null, 0, b, 3, out _, 0)) return null; // IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS
        return b[Power.Battery() is { Plugged: false } ? 2 : 1];
    }

    public static bool Set(int percent)
    {
        using var s = Screen();
        byte to = (byte)Math.Clamp(percent, 0, 100);
        return !s.IsInvalid && DeviceIoControl(s, 0x23049C, [3, to, to], 3, null, 0, out _, 0); // IOCTL_VIDEO_SET_DISPLAY_BRIGHTNESS
    }
}

/// <summary>The volume of whatever is playing sound now, headphones or speakers.</summary>
public static class Volume
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Devices { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevices { [PreserveSig] int List(int flow, int states, out IDeviceList list); [PreserveSig] int GetDefault(int flow, int role, out IDevice device); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice
    {
        [PreserveSig] int Activate(in Guid iid, int context, IntPtr options, out IVolume volume);
        [PreserveSig] int Open(int access, out IStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceList { [PreserveSig] int Count(out int n); [PreserveSig] int Item(int i, out IDevice device); }
    [StructLayout(LayoutKind.Sequential)] struct KEY { public Guid Id; public int Number; }
    [StructLayout(LayoutKind.Sequential)] struct VALUE { public ushort Kind; ushort _1, _2, _3; public IntPtr Text; IntPtr _4; }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IStore { void S1(); void S2(); [PreserveSig] int Get(in KEY key, out VALUE value); }
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref VALUE v);
    // The one thing Windows has no published way for: choosing where sound comes out. Every sound switcher uses this, and
    // if an update ever takes it away, the choice opens Windows' own sound settings instead.
    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] class Policy { }
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicy { void P1(); void P2(); void P3(); void P4(); void P5(); void P6(); void P7(); void P8(); void P9(); void P10(); [PreserveSig] int SetDefault([MarshalAs(UnmanagedType.LPWStr)] string id, int role); }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVolume
    {
        void S1(); void S2(); void S3(); void S4();
        [PreserveSig] int SetLevel(float level, in Guid context);
        void S6();
        [PreserveSig] int GetLevel(out float level);
        void S8(); void S9(); void S10(); void S11();
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, in Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    static T? With<T>(Func<IVolume, T?> use) where T : class
    {
        object? devices = null;
        IDevice? device = null;
        IVolume? volume = null;
        try
        {
            devices = new Devices();
            if (((IDevices)devices).GetDefault(0, 1, out device) != 0 || device.Activate(typeof(IVolume).GUID, 23, IntPtr.Zero, out volume) != 0) return null;
            return use(volume);
        }
        catch (COMException) { return null; } // unplugged this very moment
        finally { foreach (object? o in new[] { volume, device, devices }) if (o != null) Marshal.ReleaseComObject(o); }
    }

    public static Sound? Read() => With(v => v.GetLevel(out float l) == 0 && v.GetMute(out bool m) == 0 ? new Sound(Math.Round(l, 2), m) : null);

    /// <summary>Everything sound can come out of now.</summary>
    public static List<Output> Outputs()
    {
        var found = new List<Output>();
        var devices = (IDevices)new Devices();
        try
        {
            string now = "";
            if (devices.GetDefault(0, 1, out var main) == 0) { main.GetId(out now); Marshal.ReleaseComObject(main); }
            if (devices.List(0, 1, out var list) != 0) return found; // the ones that are plugged in
            list.Count(out int n);
            for (int i = 0; i < n; i++)
            {
                if (list.Item(i, out var d) != 0) continue;
                d.GetId(out string id);
                if (d.Open(0, out var store) == 0)
                {
                    string Read(string key, int number)
                    {
                        if (store.Get(new() { Id = new(key), Number = number }, out var v) != 0) return "";
                        string text = v.Kind == 31 ? Marshal.PtrToStringUni(v.Text) ?? "" : v.Kind == 19 ? ((int)v.Text).ToString() : "";
                        PropVariantClear(ref v);
                        return text;
                    }
                    found.Add(new(id, Read("a45c254e-df1c-4efd-8020-67d146a850e0", 2), Read("026e516e-b814-414b-83cd-856d6fef4822", 2), id == now, Read("1da5d803-d492-4edd-8c23-e0c0ffee7f0e", 0) is "3" or "5"));
                    Marshal.ReleaseComObject(store);
                }
                Marshal.ReleaseComObject(d);
            }
            Marshal.ReleaseComObject(list);
        }
        catch (COMException) { } // unplugged this very moment
        finally { Marshal.ReleaseComObject(devices); }
        return found;
    }

    public static bool SendTo(string id)
    {
        try
        {
            var p = (IPolicy)new Policy();
            try { return p.SetDefault(id, 0) == 0 & p.SetDefault(id, 1) == 0 & p.SetDefault(id, 2) == 0; }
            finally { Marshal.ReleaseComObject(p); }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { Log.Write("Choosing the speaker: " + ex.Message); return false; }
    }

    public static Sound? Set(double level) => With(v => { v.SetLevel((float)Math.Clamp(level, 0, 1), Guid.Empty); if (level > 0) v.SetMute(false, Guid.Empty); return new Sound(Math.Round(level, 2), level <= 0); });
    public static Sound? Mute(bool on) => With(v => { v.SetMute(on, Guid.Empty); return v.GetLevel(out float l) == 0 ? new Sound(Math.Round(l, 2), on) : null; });

    /// <summary>Changes it by this much and tells the new state.</summary>
    public static Sound? Nudge(double by) => With(v =>
    {
        if (v.GetLevel(out float l) != 0) return null;
        float to = (float)Math.Clamp(Math.Round(l + by, 2), 0, 1);
        v.SetLevel(to, Guid.Empty);
        if (by > 0) v.SetMute(false, Guid.Empty);
        v.GetMute(out bool m);
        return new Sound(to, m);
    });
}
