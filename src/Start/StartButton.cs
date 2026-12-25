using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NockleApp;

/// <summary>
/// A button on Windows' own taskbar that opens our Start, for those who keep that taskbar. No program may pin itself there, so
/// it is the button of a small window that is always minimized. Pinned by hand it stays where you put it, and then it also
/// starts Nockle.
/// </summary>
public sealed class StartButton : IDisposable
{
    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct KEY { public Guid Set; public int Id; }
    [StructLayout(LayoutKind.Sequential)] struct PROPVARIANT { public ushort Type, A, B, C; public IntPtr Value, More; }
    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore { void GetCount(out uint n); void GetAt(uint i, out KEY key); void GetValue(in KEY key, out PROPVARIANT v); void SetValue(in KEY key, in PROPVARIANT v); void Commit(); }
    [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr h, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadImageW(IntPtr module, string name, uint type, int w, int h, uint how);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr h, int m, IntPtr w, IntPtr l);

    public const string Name = "Nockle Start", Argument = "--start";
    static readonly Guid App = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"); // System.AppUserModel
    readonly HwndSource _window;
    readonly IntPtr _small, _large;
    readonly Action _open, _close;
    long _last;

    /// <param name="close">Somebody chose "Close window" on it.</param>
    public StartButton(Action open, Action close)
    {
        (_open, _close) = (open, close);
        string icon = Paths.File("start-button.ico");
        try { Write(icon); } catch (IOException ex) { Log.Write("Start button: " + ex.Message); } // the one from last time is there then
        _window = new(new HwndSourceParameters(Name, 200, 120)
        {
            PositionX = -32000, PositionY = -32000,
            WindowStyle = 0x00CA0000 | 0x20000000, // CAPTION, SYSMENU, MINIMIZEBOX; MINIMIZE
            ExtendedWindowStyle = 0x40000, // APPWINDOW. As a tool window it would stay out of Windows' Alt+Tab, but then Windows 11 gives it no button.
        });
        _window.AddHook(OnMessage);
        (_small, _large) = (LoadImageW(0, icon, 1, 24, 24, 0x10), LoadImageW(0, icon, 1, 64, 64, 0x10)); // LOADFROMFILE
        SendMessageW(_window.Handle, 0x80, 0, _small); // SETICON
        SendMessageW(_window.Handle, 0x80, 1, _large);
        // What Windows remembers when you pin it. All of it has to be there before the window is.
        if (SHGetPropertyStoreForWindow(_window.Handle, typeof(IPropertyStore).GUID, out var store) == 0)
        {
            void Set(int id, string text)
            {
                var v = new PROPVARIANT { Type = 31, Value = Marshal.StringToCoTaskMemUni(text) }; // LPWSTR
                try { store.SetValue(new KEY { Set = App, Id = id }, v); } finally { Marshal.FreeCoTaskMem(v.Value); }
            }
            try
            {
                Set(2, $"\"{Environment.ProcessPath}\" {Argument}"); // RelaunchCommand
                Set(3, icon + ",0"); // RelaunchIconResource
                Set(4, Name); // RelaunchDisplayNameResource
                Set(5, "Nockle.Start"); // ID
                store.Commit();
            }
            catch (COMException ex) { Log.Write("Start button: " + ex.Message); }
            Marshal.ReleaseComObject(store);
        }
        Native.ShowWindow(_window.Handle, 7); // SHOWMINNOACTIVE
    }

    IntPtr OnMessage(IntPtr h, int m, IntPtr w, IntPtr l, ref bool handled)
    {
        int what = m == 0x112 ? (int)w & 0xFFF0 : 0; // SYSCOMMAND
        if (what == 0xF060 || m == 0x10) { handled = true; _window.Dispatcher.BeginInvoke(_close); } // CLOSE
        else if (m == 0x13 || what is 0xF120 or 0xF030) // QUERYOPEN, RESTORE, MAXIMIZE: it never opens itself
        {
            handled = true;
            if (Environment.TickCount64 - _last > 300) _window.Dispatcher.BeginInvoke(_open);
            _last = Environment.TickCount64;
        }
        return IntPtr.Zero;
    }

    /// <summary>Nine colourful squares, as an icon file with a picture in each size Windows asks for.</summary>
    static void Write(string file)
    {
        int[] sizes = [16, 20, 24, 32, 40, 48, 64, 256];
        var pictures = sizes.Select(n =>
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen()) Draw(dc, n);
            var b = new RenderTargetBitmap(n, n, 96, 96, PixelFormats.Pbgra32);
            b.Render(v);
            var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(b) } };
            var m = new MemoryStream();
            png.Save(m);
            return m.ToArray();
        }).ToList();
        using var all = new MemoryStream();
        using var to = new BinaryWriter(all);
        to.Write((short)0); to.Write((short)1); to.Write((short)sizes.Length);
        int at = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            to.Write((byte)sizes[i]); to.Write((byte)sizes[i]); to.Write((short)0); // 256 is written as 0
            to.Write((short)1); to.Write((short)32); to.Write(pictures[i].Length); to.Write(at);
            at += pictures[i].Length;
        }
        foreach (var p in pictures) to.Write(p);
        var bytes = all.ToArray();
        if (!File.Exists(file) || !File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes)) File.WriteAllBytes(file, bytes);
    }

    static void Draw(DrawingContext dc, double n)
    {
        string[] colours = ["#FF5F57", "#FF9F2E", "#FFD23D", "#3DDC6B", "#2CC9C0", "#3E9BFF", "#7A6BFF", "#C35BF0", "#FF5FA2"];
        double side = n * 0.255, gap = n * 0.085, from = (n - 3 * side - 2 * gap) / 2;
        for (int i = 0; i < 9; i++)
            dc.DrawRoundedRectangle(new SolidColorBrush((Color)ColorConverter.ConvertFromString(colours[i])), null, new(from + i % 3 * (side + gap), from + i / 3 * (side + gap), side, side), side * 0.32, side * 0.32);
    }

    public void Dispose()
    {
        _window.Dispose();
        DestroyIcon(_small);
        DestroyIcon(_large);
    }
}
