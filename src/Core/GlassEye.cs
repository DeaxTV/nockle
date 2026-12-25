using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>
/// Sees what is behind our windows, the way Windows' own magnifier does: it leaves them out of its picture, while they stay in
/// every screenshot and recording. Windows allows one thread per program to do this, so all the glass shares it. It looks often
/// while something back there changes, and only now and then while nothing does.
/// </summary>
sealed unsafe partial class GlassEye
{
    [StructLayout(LayoutKind.Sequential)] struct HEADER { public uint W, H; public Guid Format; public uint Stride, Offset; public nuint Size; }
    [DllImport("Magnification.dll")] static extern bool MagInitialize();
    [DllImport("Magnification.dll")] static extern bool MagSetWindowSource(IntPtr h, Native.RECT r);
    [DllImport("Magnification.dll")] static extern bool MagSetWindowFilterList(IntPtr h, uint mode, int n, IntPtr[] list);
    [DllImport("Magnification.dll")] static extern bool MagSetImageScalingCallback(IntPtr h, delegate* unmanaged<IntPtr, byte*, HEADER, byte*, HEADER, Native.RECT, Native.RECT, IntPtr, int> f);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowExW(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr data);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int t, uint flags);
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr H; public uint M; public nint W, L; public uint Time; public int X, Y; }
    [DllImport("user32.dll")] static extern bool PeekMessageW(out MSG m, IntPtr h, uint a, uint b, uint remove);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessageW(in MSG m);
    delegate bool Each(IntPtr h, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread, Each each, IntPtr data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

    static readonly Lock Gate = new();
    static readonly List<GlassEye> All = [];
    static readonly AutoResetEvent Wake = new(false);
    static Thread? _worker;
    static uint _ours;
    /// <summary>Windows' magnifier can't be used.</summary>
    static bool _failed;

    readonly GlassPane _pane;
    readonly Dispatcher _on;
    Native.RECT _want;
    bool _small, _closed;
    volatile bool _busy; // the last pictures are still being used

    IntPtr _host, _lens;
    IntPtr[] _without = [];
    int _w, _h;
    Native.RECT _last;
    byte[] _now = [], _shown = [];
    (byte[] Pixels, int W, int H) _soft = ([], 0, 0), _wide = ([], 0, 0);
    byte[] _spare = [];
    bool _wasSmall;

    GlassEye(GlassPane pane) => (_pane, _on) = (pane, pane.Dispatcher);

    /// <summary>From the thread that has the windows.</summary>
    public static GlassEye Open(GlassPane pane)
    {
        var eye = new GlassEye(pane);
        lock (Gate)
        {
            All.Add(eye);
            _ours = GetCurrentThreadId();
            if (_worker == null) { (_worker = new(Work) { IsBackground = true, Name = "Glass" }).SetApartmentState(ApartmentState.STA); _worker.Start(); }
        }
        return eye;
    }

    /// <summary>At this part of the screen, in pixels.</summary>
    public void Look(Native.RECT area, bool small)
    {
        lock (Gate) { if (_want.Equals(area) && _small == small) return; (_want, _small) = (area, small); }
        Wake.Set();
    }

    public void Close() { lock (Gate) _closed = true; Wake.Set(); }

    static void Work()
    {
        if (!MagInitialize()) { _failed = true; Log.Write("Glass: Windows' magnifier isn't there, so it shows the wallpaper"); }
        var since = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            GlassEye[] eyes;
            lock (Gate)
            {
                foreach (var gone in All.Where(e => e._closed).ToList()) { if (gone._host != 0) DestroyWindow(gone._host); All.Remove(gone); }
                eyes = [.. All];
            }
            while (PeekMessageW(out var m, 0, 0, 0, 1)) DispatchMessageW(m);
            if (eyes.Length == 0) { Wake.WaitOne(); continue; }
            try
            {
                var without = OurWindows();
                foreach (var e in eyes) if (e.See(without)) since.Restart();
            }
            catch (Exception ex) { Log.Write("Glass: " + ex.Message); Wake.WaitOne(2000); }
            bool saving = Power.Battery() is { Plugged: false };
            Wake.WaitOne(since.ElapsedMilliseconds < 500 ? saving ? 25 : 9 : saving ? 200 : 100);
        }
    }

    /// <summary>All of ours that lie on top and can be seen through: the glass, and the menus and panels above it. Not the full screens, which belong behind it.</summary>
    static IntPtr[] OurWindows()
    {
        var found = new List<IntPtr>();
        var screen = Display.Area;
        EnumThreadWindows(_ours, (h, _) =>
        {
            if (IsWindowVisible(h) && (Native.ExStyle(h) & 0x80008) == 0x80008 && Native.GetWindowRect(h, out var r) && !(r.L <= screen.L && r.T <= screen.T && r.R >= screen.R && r.B >= screen.B)) found.Add(h);
            return true;
        }, 0);
        found.Sort();
        return [.. found];
    }

    Native.RECT _asked, _area;
    readonly System.Diagnostics.Stopwatch _steady = new(), _black = new();

    /// <summary>
    /// What to look at. While the glass is shrinking it stays as large as it was, because every new size costs time, and Windows
    /// may answer the first question after it with nothing but black.
    /// </summary>
    Native.RECT Settle(Native.RECT want)
    {
        if (!want.Equals(_asked)) { _asked = want; _steady.Restart(); }
        bool inside = want.L >= _area.L && want.T >= _area.T && want.R <= _area.R && want.B <= _area.B;
        if (!inside || _steady.ElapsedMilliseconds > 600) _area = want;
        return _area;
    }

    /// <summary>A picture without anything in it. It only counts once it stays like that for a while: with a busy graphics card, such as during a game, Windows goes on answering with black for some time.</summary>
    bool OnlyBlack()
    {
        if (MemoryMarshal.Cast<byte, uint>(_now.AsSpan()).IndexOfAnyExcept(0u, 0xFF000000u) >= 0) { _black.Reset(); return false; }
        _black.Start();
        return _black.ElapsedMilliseconds < 1000;
    }

    /// <summary>True when it looks different from the last time.</summary>
    bool See(IntPtr[] without)
    {
        Native.RECT area;
        bool small;
        lock (Gate) (area, small) = (_want, _small);
        area = Settle(area);
        int w = area.R - area.L, h = area.B - area.T;
        if (_busy || w < 8 || h < 8) return false;
        int size = w * h * 4;
        if (_now.Length != size) _now = new byte[size];
        if (_failed) { if (area.Equals(_last)) return false; Wallpaper(_now, area); }
        else if (!Capture(area, w, h, without)) return false;
        else if (OnlyBlack()) return true; // look again right away
        if (area.Equals(_last) && small == _wasSmall && _now.AsSpan().SequenceEqual(_shown)) return false;

        (_now, _shown) = (_shown, _now);
        (_last, _wasSmall) = (area, small);
        // Much smaller first: a blur is quick then, and nobody can tell.
        Shrink(_shown, w, h, ref _soft);
        Blur(ref _soft, small ? 2 : 1);
        Shrink(_soft.Pixels, _soft.W, _soft.H, ref _wide);
        Blur(ref _wide, 2);
        _busy = true;
        _on.BeginInvoke(DispatcherPriority.Render, () =>
        {
            try { _pane.Take(this, area, [(_shown, w, h), _soft, _wide]); }
            finally { _busy = false; }
        });
        return true;
    }

    // ---------- Windows' magnifier ----------

    [ThreadStatic] static byte[]? _into;
    [ThreadStatic] static bool _got;

    bool Capture(Native.RECT area, int w, int h, IntPtr[] without)
    {
        const uint quiet = 0x4 | 0x10 | 0x2; // NOZORDER | NOACTIVATE | NOMOVE
        if (_host == 0)
        {
            _host = CreateWindowExW(0x80000 | 0x80 | 0x8000000, "Static", "", 0x80000000, 0, 0, w, h, 0, 0, 0, 0); // never shown
            _lens = CreateWindowExW(0, "Magnifier", "", 0x40000000, 0, 0, w, h, _host, 0, 0, 0);
            (_w, _h) = (w, h);
            if (_lens == 0 || !MagSetImageScalingCallback(_lens, &Taken)) { Fail("no lens"); return false; }
        }
        if (_w != w || _h != h) { SetWindowPos(_host, 0, 0, 0, w, h, quiet); SetWindowPos(_lens, 0, 0, 0, w, h, quiet); (_w, _h) = (w, h); }
        if (!without.SequenceEqual(_without)) { if (!MagSetWindowFilterList(_lens, 0, without.Length, without)) { Fail("can't leave our windows out"); return false; } _without = without; }
        (_into, _got) = (_now, false);
        MagSetWindowSource(_lens, area);
        _into = null;
        if (_got) _missed = 0; else if (++_missed > 50) Fail("no pictures");
        return _got;
    }
    int _missed;

    static void Fail(string why) { _failed = true; Log.Write($"Glass: {why}, so it shows the wallpaper"); }

    [UnmanagedCallersOnly]
    static int Taken(IntPtr h, byte* from, HEADER a, byte* to, HEADER b, Native.RECT all, Native.RECT part, IntPtr dirty)
    {
        if (_into is not { } into || from == null || a.W * a.H * 4 != into.Length || a.Stride < a.W * 4) return 0;
        int line = (int)a.W * 4;
        for (int y = 0; y < a.H; y++) new ReadOnlySpan<byte>(from + a.Offset + y * (long)a.Stride, line).CopyTo(into.AsSpan(y * line));
        _got = true;
        return 1;
    }

    /// <summary>If a Windows update ever takes the magnifier away.</summary>
    static void Wallpaper(byte[] into, Native.RECT area)
    {
        var screen = Display.Area;
        Array.Fill(into, (byte)0x28);
        Backdrop.Part(into, new(area.L - screen.L, area.T - screen.T, area.R - area.L, area.B - area.T), screen.R - screen.L, screen.B - screen.T);
    }

    // ---------- smaller and softer ----------

    static void Shrink(byte[] from, int w, int h, ref (byte[] Pixels, int W, int H) to)
    {
        int sw = Math.Max(2, w / 4), sh = Math.Max(2, h / 4);
        if (to.W != sw || to.H != sh) to = (new byte[sw * sh * 4], sw, sh);
        fixed (byte* f = from, t = to.Pixels)
            for (int y = 0; y < sh; y++)
            {
                int row = Math.Min(h - 4, y * h / sh);
                byte* a = f + Math.Max(0, row) * w * 4, b = f + Math.Min(h - 1, Math.Max(0, row) + 2) * w * 4, o = t + y * sw * 4;
                for (int x = 0; x < sw; x++, o += 4)
                {
                    int l = Math.Max(0, Math.Min(w - 4, x * w / sw)) * 4, r = Math.Min((w - 1) * 4, l + 8);
                    for (int c = 0; c < 3; c++) o[c] = (byte)((a[l + c] + a[r + c] + b[l + c] + b[r + c] + 2) >> 2);
                }
            }
    }

    void Blur(ref (byte[] Pixels, int W, int H) p, int radius)
    {
        if (_spare.Length < p.Pixels.Length) _spare = new byte[p.Pixels.Length];
        Backdrop.Blur(p.Pixels, _spare, p.W, p.H, radius);
    }
}
