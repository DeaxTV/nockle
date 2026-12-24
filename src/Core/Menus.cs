using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>
/// Looks after our right-click menus. Our windows never take the focus, so Windows doesn't tell a menu that you clicked in
/// another app, and it would stay open for good. Nothing of ours may be raised above an open menu either.
/// </summary>
public static class Menus
{
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    static readonly int[] Buttons = [1, 2, 4], Keys = [0x1B, 0x5B, 0x5C]; // Esc and the Windows keys

    static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    static ContextMenu? _menu;
    static IntPtr _front;
    static bool _shut;

    public static bool IsOpen => _menu is { IsOpen: true };

    public static void Watch()
    {
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((s, _) => Opened((ContextMenu)s)));
        Timer.Tick += (_, _) => Tick();
    }

    internal static void Opened(ContextMenu menu)
    {
        if (_menu != menu && _menu is { IsOpen: true } old) old.IsOpen = false; // never two
        _menu = menu;
        _shut = false;
        _front = Native.GetForegroundWindow();
        foreach (int k in Buttons.Concat(Keys)) GetAsyncKeyState(k); // forget the click that opened it
        Timer.Start();
    }

    static void Tick()
    {
        if (_menu is not { IsOpen: true } menu) { _menu = null; Timer.Stop(); return; }
        if (_shut) { menu.IsOpen = false; return; } // a click on something of ours has already closed it by now
        IntPtr now = Native.GetForegroundWindow();
        if (Native.IsOurs(now)) _front = now;
        bool key = false, click = false;
        foreach (int k in Keys) key |= GetAsyncKeyState(k) != 0; // also since the last look
        foreach (int k in Buttons) click |= GetAsyncKeyState(k) != 0;
        _shut = key || now != 0 && now != _front || click && !UnderMouse();
    }

    /// <summary>Whether the mouse is on a menu, or on a list that opens from it.</summary>
    static bool UnderMouse() => Native.GetCursorPos(out var p) && HwndSource.FromHwnd(Native.WindowFromPoint(p))?.RootVisual?.GetType().Name == "PopupRoot";
}
