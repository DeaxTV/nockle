using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>Tells a Windows key pressed by itself from one that is part of a shortcut. It remembers no other key.</summary>
public sealed class WinKeyJudge
{
    bool _held, _alone;
    public bool Held => _held;

    /// <param name="fresh">The key wasn't down before: not one of the repeats that come while it is held.</param>
    /// <param name="others">Ctrl, Alt, Shift or the other Windows key is down as well.</param>
    /// <returns>True when a Windows key was just let go and nothing else was pressed with it.</returns>
    public bool Key(int key, bool up, bool fresh, bool others)
    {
        if (key is not (0x5B or 0x5C)) { if (!up) _alone = false; return false; }
        if (!up)
        {
            // After Win+L the letting go is never seen, so a fresh press always starts over.
            if (fresh || !_held) (_held, _alone) = (true, !others);
            return false;
        }
        bool alone = _held && _alone && !others;
        _held = false;
        return alone;
    }
}

public enum SwitchKey { None, Next, Back, Left, Right, Up, Down, Take, Stop, Close }

/// <summary>Follows Alt+Tab from the first Tab until Alt is let go. It remembers no other key.</summary>
public sealed class AltTabJudge
{
    const int Tab = 0x09, Enter = 0x0D, Esc = 0x1B, Space = 0x20, Delete = 0x2E;
    readonly HashSet<int> _kept = [];
    public bool On { get; private set; }

    /// <param name="alt">Alt is down, whatever happened to its own messages.</param>
    /// <param name="other">Ctrl or a Windows key is down as well: that is another shortcut.</param>
    /// <returns>What to do, and whether the app in front must not get to see the key.</returns>
    public (SwitchKey Do, bool Keep) Key(int key, bool up, bool alt, bool other, bool shift)
    {
        bool isAlt = key is 0x12 or 0xA4 or 0xA5;
        if (up && _kept.Remove(key)) return (SwitchKey.None, true); // whoever didn't see it go down shouldn't see it come up
        if (!On)
        {
            if (key != Tab || up || !alt || other) return default;
            On = true;
            _kept.Add(key);
            return (shift ? SwitchKey.Back : SwitchKey.Next, true);
        }
        if (isAlt) { if (!up) return default; On = false; return (SwitchKey.Take, false); }
        // Alt was let go where nobody could see it, like on the lock screen. No key may ever get stuck because of that.
        if (!alt) { On = false; return (SwitchKey.Stop, false); }
        if (up || other) return default;
        var what = key switch
        {
            Tab => shift ? SwitchKey.Back : SwitchKey.Next, Enter or Space => SwitchKey.Take, Esc => SwitchKey.Stop, Delete => SwitchKey.Close,
            0x25 => SwitchKey.Left, 0x26 => SwitchKey.Up, 0x27 => SwitchKey.Right, 0x28 => SwitchKey.Down, _ => SwitchKey.None,
        };
        // Letters, numbers and F keys together with Alt would open menus in the app behind, or close it.
        if (what == SwitchKey.None && key is not (>= 0x21 and <= 0x5A or >= 0x60 and <= 0x7B) || key == 0x2C) return default; // PrtSc
        if (what is SwitchKey.Take or SwitchKey.Stop) On = false;
        _kept.Add(key);
        return (what, true);
    }
}

/// <summary>
/// The Windows key opens our Start, and Alt+Tab our own screen. All other shortcuts go to Windows untouched. It works through
/// a listener that ends with this app, so without the app, or when the app hangs, the keys do what they always did.
/// </summary>
public sealed class KeyListener : IDisposable
{
    delegate IntPtr Hook(int code, IntPtr what, IntPtr info);
    [StructLayout(LayoutKind.Sequential)] struct KEY { public int Code, Scan, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Explicit, Size = 40)] struct INPUT { [FieldOffset(0)] public int Type; [FieldOffset(8)] public short Code; [FieldOffset(12)] public int Flags; [FieldOffset(24)] public IntPtr Extra; }
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookExW(int what, Hook hook, IntPtr module, int thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr what, IntPtr info);
    [DllImport("user32.dll")] static extern int SendInput(int n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string? name);

    /// <summary>On every key that this app presses itself.</summary>
    public static readonly IntPtr Ours = 0x4E6F7463;

    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

    readonly WinKeyJudge _judge = new();
    readonly AltTabJudge _tab = new();
    readonly Action? _open;
    readonly Action<SwitchKey>? _switch;
    readonly Hook _hook; // kept here, or it would be cleaned away while Windows still calls it
    Dispatcher? _thread;
    IntPtr _handle;
    long _alive = Environment.TickCount64;
    volatile bool _over;

    /// <summary>Both are called on the listener's thread. Without one, Windows keeps that key.</summary>
    public KeyListener(Action? open, Action<SwitchKey>? switching)
    {
        (_open, _switch) = (open, switching);
        _hook = Heard;
        // Its own thread: Windows holds every key press back until the listener has answered.
        var t = new Thread(() =>
        {
            _thread = Dispatcher.CurrentDispatcher;
            Listen();
            // Windows drops a listener that was once too slow, and doesn't say so.
            var again = new DispatcherTimer(DispatcherPriority.Normal, _thread) { Interval = TimeSpan.FromSeconds(20) };
            again.Tick += (_, _) => { if (!_judge.Held && !_tab.On) Listen(); };
            again.Start();
            if (!_over) Dispatcher.Run();
            if (_handle != 0) UnhookWindowsHookEx(_handle);
        }) { IsBackground = true, Name = "Keys", Priority = ThreadPriority.Highest };
        t.Start();
    }

    /// <summary>To be called a few times a second by the thread that shows Start.</summary>
    public void Beat() => Volatile.Write(ref _alive, Environment.TickCount64);

    void Listen()
    {
        IntPtr old = _handle, now = SetWindowsHookExW(13, _hook, GetModuleHandleW(null), 0); // WH_KEYBOARD_LL
        if (now == 0) { if (old != 0) return; Log.Write($"The keys can't be listened to ({Marshal.GetLastWin32Error()}), so Start and Alt+Tab are Windows' own"); return; }
        _handle = now;
        if (old != 0) UnhookWindowsHookEx(old);
    }

    static bool Down(int key) => GetAsyncKeyState(key) < 0;

    IntPtr Heard(int code, IntPtr what, IntPtr info)
    {
        if (code == 0 && !_over)
        {
            var k = Marshal.PtrToStructure<KEY>(info);
            if (k.Extra != Ours)
            {
                bool win = k.Code is 0x5B or 0x5C, up = (k.Flags & 0x80) != 0;
                bool others = win && (Down(0x10) || Down(0x11) || Down(0x12) || Down(k.Code == 0x5B ? 0x5C : 0x5B));
                bool well = Environment.TickCount64 - Volatile.Read(ref _alive) < 1500;
                if (_switch != null && (_tab.On || k.Code != 9 || well && !FullscreenGame()))
                {
                    bool was = _tab.On;
                    var (does, keep) = _tab.Key(k.Code, up, (k.Flags & 0x20) != 0 || Down(0x12), Down(0x11) || Down(0x5B) || Down(0x5C), Down(0x10));
                    // Alt pressed and let go with nothing in between would open the menu of the app in front.
                    if (!was && _tab.On) Send(Key(0xE8, 0), Key(0xE8, 2));
                    if (does != SwitchKey.None) _switch(does);
                    if (keep) { _judge.Key(k.Code, up, false, false); return 1; }
                }
                if (_judge.Key(k.Code, up, win && !up && !Down(k.Code), others) && _open != null && well && LetGo(k.Code))
                {
                    _open();
                    return 1; // the letting go was just sent again, after a key that means nothing
                }
            }
        }
        return CallNextHookEx(0, code, what, info);
    }

    /// <summary>Windows opens its own Start only when nothing was pressed in between, so something is: a key that no app knows.</summary>
    static bool LetGo(int key) => Send(Key(0xE8, 0), Key(0xE8, 2), Key(key, 2 | 1)); // KEYUP | EXTENDED
    static INPUT Key(int code, int flags) => new() { Type = 1, Code = (short)code, Flags = flags, Extra = Ours };
    static bool Send(params INPUT[] all) => SendInput(all.Length, all, Marshal.SizeOf<INPUT>()) == all.Length;

    /// <summary>A game that has the screen to itself. Only Windows can put something in front of it.</summary>
    static bool FullscreenGame() => SHQueryUserNotificationState(out int s) == 0 && s == 3; // QUNS_RUNNING_D3D_FULL_SCREEN

    public void Dispose()
    {
        _over = true;
        _thread?.InvokeShutdown();
    }
}
