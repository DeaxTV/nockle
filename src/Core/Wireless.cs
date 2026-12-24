using System.Runtime.InteropServices;
using System.Text;

namespace NockleApp;

/// <param name="Bars">Strength, 1 to 4.</param>
/// <param name="Saved">Windows has its password already.</param>
public record WifiNetwork(string Name, int Bars, bool Locked, bool Saved, bool Connected);

/// <summary>The Wi-Fi networks nearby. Passwords are never asked for or read here: a new network is left to Windows itself.</summary>
public static class Wifi
{
    [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(int version, IntPtr zero, out int used, out IntPtr h);
    [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(IntPtr h, IntPtr zero);
    [DllImport("wlanapi.dll")] static extern int WlanEnumInterfaces(IntPtr h, IntPtr zero, out IntPtr list);
    [DllImport("wlanapi.dll")] static extern int WlanGetAvailableNetworkList(IntPtr h, in Guid card, int flags, IntPtr zero, out IntPtr list);
    [DllImport("wlanapi.dll")] static extern int WlanScan(IntPtr h, in Guid card, IntPtr ssid, IntPtr data, IntPtr zero);
    [DllImport("wlanapi.dll")] static extern int WlanConnect(IntPtr h, in Guid card, in HOW how, IntPtr zero);
    [DllImport("wlanapi.dll")] static extern int WlanDisconnect(IntPtr h, in Guid card, IntPtr zero);
    [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr p);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct HOW { public int Mode; [MarshalAs(UnmanagedType.LPWStr)] public string Profile; public IntPtr Ssid, Bssids; public int Kind, Flags; }

    static T With<T>(T none, Func<IntPtr, Guid, T> use)
    {
        if (WlanOpenHandle(2, 0, out _, out IntPtr h) != 0) return none;
        try
        {
            if (WlanEnumInterfaces(h, 0, out IntPtr cards) != 0) return none;
            try { return Marshal.ReadInt32(cards) == 0 ? none : use(h, Marshal.PtrToStructure<Guid>(cards + 8)); }
            finally { WlanFreeMemory(cards); }
        }
        finally { WlanCloseHandle(h, 0); }
    }

    public static void LookAround() => With(0, (h, card) => WlanScan(h, card, 0, 0, 0));

    /// <summary>Strongest first, the connected one on top. Null when Windows doesn't allow it, which is its location setting.</summary>
    public static List<WifiNetwork>? Nearby() => With<List<WifiNetwork>?>([], (h, card) =>
    {
        int error = WlanGetAvailableNetworkList(h, card, 0, 0, out IntPtr list);
        if (error == 5) return null;
        if (error != 0) return [];
        try
        {
            var found = new Dictionary<string, WifiNetwork>();
            for (int i = 0, n = Marshal.ReadInt32(list); i < n; i++)
            {
                IntPtr p = list + 8 + i * 628; // WLAN_AVAILABLE_NETWORK
                var raw = new byte[Math.Clamp(Marshal.ReadInt32(p, 512), 0, 32)];
                Marshal.Copy(p + 516, raw, 0, raw.Length);
                string name = Encoding.UTF8.GetString(raw);
                if (name.Trim('\0', ' ').Length == 0) continue; // a hidden one
                int flags = Marshal.ReadInt32(p, 620);
                var now = new WifiNetwork(name, Math.Clamp((Marshal.ReadInt32(p, 604) + 24) / 25, 1, 4), Marshal.ReadInt32(p, 608) != 0, (flags & 2) != 0, (flags & 1) != 0);
                // The same network is listed once per saved profile, and once without.
                found[name] = found.TryGetValue(name, out var was) ? now with { Bars = Math.Max(was.Bars, now.Bars), Saved = was.Saved || now.Saved, Connected = was.Connected || now.Connected } : now;
            }
            return [.. found.Values.OrderByDescending(x => x.Connected).ThenByDescending(x => x.Bars).ThenByDescending(x => x.Saved).ThenBy(x => x.Name)];
        }
        finally { WlanFreeMemory(list); }
    });

    /// <summary>Only for a network Windows already knows.</summary>
    public static bool Connect(string name) => With(false, (h, card) => WlanConnect(h, card, new HOW { Profile = name, Kind = 1 }, 0) == 0);
    public static bool Disconnect() => With(false, (h, card) => WlanDisconnect(h, card, 0) == 0);
}

public enum RadioKind { Wifi = 1, Bluetooth = 3 }

/// <summary>The on and off switches of Wi-Fi and Bluetooth, through Windows' published Radio interfaces.</summary>
public static class Radios
{
    static T? Find<T>(RadioKind kind, Func<nint, T> use) where T : struct
    {
        nint all = 0, op = 0, list = 0;
        try
        {
            all = Media.Factory("Windows.Devices.Radios.Radio", new("5fb6a12e-67cb-46ae-aae9-65919f86eff4"));
            op = Media.Ptr(all, 6); // GetRadiosAsync
            Media.Finish(op);
            list = Media.Ptr(op, 8);
            for (int i = 0, n = Media.Int(list, 7); i < n; i++)
            {
                nint radio = Media.At(list, 6, i);
                try { if (Media.Int(radio, 11) == (int)kind) return use(radio); }
                finally { Media.Free(radio); }
            }
            return null;
        }
        finally { Media.Free(list); Media.Free(op); Media.Free(all); }
    }

    /// <summary>Null when this PC doesn't have it.</summary>
    public static bool? IsOn(RadioKind kind) => Find(kind, r => Media.Int(r, 9) == 1);

    public static void Turn(RadioKind kind, bool on) => Find(kind, r =>
    {
        nint op = Media.At(r, 6, on ? 1 : 2);
        try { Media.Finish(op); return true; } finally { Media.Free(op); }
    });
}
