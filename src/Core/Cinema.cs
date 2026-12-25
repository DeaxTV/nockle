namespace NockleApp;

/// <summary>
/// Whether an app fills the whole screen. The notch, the top bar and the dock all ask here, so they leave together and come back
/// together, whoever of them notices it first.
/// </summary>
public static class Cinema
{
    public static bool On { get; private set; }
    public static event Action? Changed;

    /// <summary>How long the way out and the way back take.</summary>
    public const int Out = 380, Back = 520;

    /// <param name="self">A window of ours on the screen in question.</param>
    public static void Look(IntPtr self)
    {
        bool now = Native.FullscreenAppInFront(self);
        if (now == On) return;
        On = now;
        Changed?.Invoke();
    }
}
