using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>
/// When the graphics card draws for us. Its driver alone takes more memory than all the rest of Nockle, and a bar, a dock and
/// a closed notch are drawn as quickly without it. So it is only used while a whole screen of ours is open, which needs it to
/// move evenly, and for glass, which can't be drawn any other way. Within half a minute after
/// that, Windows has the memory back.
/// </summary>
public static class Card
{
    static readonly HashSet<object> _screens = [];
    static readonly DispatcherTimer _after = new() { Interval = TimeSpan.FromSeconds(8) }, _letGo = new() { Interval = TimeSpan.FromSeconds(1) };
    static int _tries;

    static Card()
    {
        Skin.Changed += what => { if ((what & Fresh.Made) != 0) Renew(); };
        _letGo.Tick += (_, _) =>
        {
            if (InUse || ++_tries > 12) { _letGo.Stop(); return; }
            // WPF only looks for a card that nobody uses any more when a window is made. This is one, too small to see and never shown.
            new HwndSource(new HwndSourceParameters("Nockle, nothing", 1, 1) { WindowStyle = unchecked((int)0x80000000) }) { RootVisual = new FrameworkElement() }.Dispose();
        };
        _after.Tick += (_, _) => { _after.Stop(); if (_screens.Count == 0) { Renew(); Tidy(); } };
    }

    public static bool InUse => RenderOptions.ProcessRenderMode == RenderMode.Default;

    /// <summary>A window over the whole screen. Called before it is there.</summary>
    public static void Large(Window w)
    {
        _after.Stop();
        _screens.Add(w);
        Renew();
        // Not at once: the next one often follows, like from Start to uninstalling.
        w.Closed += (_, _) => { _screens.Remove(w); _after.Stop(); _after.Start(); };
    }

    /// <summary>One that is always there. It is drawn without the card, also while something else needs it, unless it is glass.</summary>
    public static void Small(Window w, Suit of)
    {
        Renew();
        void Set() { if (PresentationSource.FromVisual(w) is HwndSource { CompositionTarget: { } to }) to.RenderMode = of.Clear ? RenderMode.Default : RenderMode.SoftwareOnly; }
        void Rewear(Fresh what) { if ((what & Fresh.Made) != 0) Set(); }
        w.SourceInitialized += (_, _) => Set();
        Skin.Changed += Rewear;
        w.Closed += (_, _) => Skin.Changed -= Rewear;
    }

    internal static void Renew()
    {
        var how = _screens.Count > 0 || _after.IsEnabled || Skin.Notch.Clear || Skin.Dock.Clear ? RenderMode.Default : RenderMode.SoftwareOnly;
        if (RenderOptions.ProcessRenderMode == how) return;
        RenderOptions.ProcessRenderMode = how;
        _tries = 0;
        _letGo.IsEnabled = !InUse;
    }

    [StructLayout(LayoutKind.Sequential)] struct HEAP { public int Version, Flags; }
    [DllImport("kernel32.dll")] static extern bool HeapSetInformation(IntPtr heap, int what, ref HEAP info, nint size);

    /// <summary>Gives back what was only needed for a moment, like after the start or a large screen.</summary>
    public static void Tidy() => Task.Run(() =>
    {
        GC.Collect(2, GCCollectionMode.Aggressive, true, true);
        GC.WaitForPendingFinalizers(); // pictures are let go of here
        GC.Collect(2, GCCollectionMode.Aggressive, true, true);
        var now = new HEAP { Version = 1 };
        HeapSetInformation(0, 3, ref now, Marshal.SizeOf<HEAP>()); // HeapOptimizeResources
    });
}
