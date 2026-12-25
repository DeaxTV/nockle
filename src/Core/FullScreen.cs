using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace NockleApp;

/// <summary>A window over the whole screen that fades in and out, for Start and for uninstalling.</summary>
public abstract class FullScreen : Window
{
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [StructLayout(LayoutKind.Sequential)] struct WINDOWPOS { public IntPtr Window, After; public int X, Y, W, H; public uint Flags; }

    // Fading the window as a whole is done by Windows. WPF's own see-through windows would copy the full screen on every frame.
    const int Layered = 0x80000;
    static readonly DependencyProperty VeilProperty = DependencyProperty.Register("Veil", typeof(double), typeof(FullScreen), new(0.0, (d, e) => ((FullScreen)d).SetVeil((double)e.NewValue)));
    void SetVeil(double v) { if (Handle != 0) SetLayeredWindowAttributes(Handle, 0, (byte)Math.Round(255 * Math.Clamp(v, 0, 1)), 2); }

    protected IntPtr Handle { get; private set; }
    /// <summary>What it has to stay behind, or 0. Windows lifts a window to the top whenever it gets the focus or opens a menu.</summary>
    public Func<IntPtr> Behind = () => 0;
    /// <summary>Its page can take any size, instead of being drawn larger or smaller.</summary>
    protected virtual bool Flows => false;
    protected virtual void Message(int m, IntPtr w) { }

    protected FullScreen(string title, bool top)
    {
        Card.Large(this);
        Title = title;
        Resources.MergedDictionaries.Add(Skin.Dark.Book);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Topmost = top;
        ShowInTaskbar = false;
        Background = Brushes.Black;
        FontFamily = new("Segoe UI Variable Text, Segoe UI");
        (Left, Top, Width, Height) = (Display.Left, Display.Top, Display.W, Display.H);
        var (wide, tall) = (Width, Height);
        // The screen changed underneath it: the same page, as large as fits.
        Display.Keep(this, () =>
        {
            (Left, Top, Width, Height) = (Display.Left, Display.Top, Display.W, Display.H);
            if (Flows && Content is FrameworkElement any) { (any.Width, any.Height) = (Width, Height); return; }
            double k = Math.Min(Width / wide, Height / tall);
            if (Content is FrameworkElement page) page.LayoutTransform = Math.Abs(k - 1) < 0.001 ? Transform.Identity : new ScaleTransform(k, k);
        });
        SourceInitialized += (_, _) =>
        {
            Handle = new WindowInteropHelper(this).Handle;
            Native.MakeOverlay(Handle);
            HwndSource.FromHwnd(Handle)!.AddHook((IntPtr h, int m, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (m == 0x46) StayBehind(l);
                else if (m == 0x7C && w == -20) { Marshal.WriteInt32(l, 4, Marshal.ReadInt32(l, 4) | Layered); handled = true; } // WPF would take it off again, and nothing would fade
                else Message(m, w);
                return IntPtr.Zero;
            });
            SetWindowLongPtr(Handle, -20, (IntPtr)(Native.ExStyle(Handle) | Layered));
            SetVeil(0);
        };
    }

    protected void FadeIn(int ms = 200) => Motion.To(this, VeilProperty, 1, ms, 1, 0, 0);
    protected void FadeOut(int delay = 0, int ms = 190) { IsHitTestVisible = false; Motion.To(this, VeilProperty, 0, ms, 1, delay, then: Close); }

    void StayBehind(IntPtr place)
    {
        var p = Marshal.PtrToStructure<WINDOWPOS>(place);
        if ((p.Flags & 4) != 0 || Behind() is not (var it and not 0)) return; // NOZORDER
        p.After = it;
        Marshal.StructureToPtr(p, place, false);
    }
}
