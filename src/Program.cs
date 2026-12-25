using System.Diagnostics;

namespace NockleApp;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args is ["--guard", var pid]) { Guard(int.Parse(pid)); return; }
        if (args is ["--again", var last])
        {
            // The one before has to be gone first: there is only ever one.
            try { using var p = Process.GetProcessById(int.Parse(last)); if (!p.WaitForExit(15_000)) return; }
            catch (ArgumentException) { }
        }
        App.Main();
    }

    static bool _guarded;

    /// <summary>Starts a second, tiny copy that does nothing but wait for this one to end.</summary>
    public static void StartGuard()
    {
        if (_guarded) return;
        _guarded = true;
        Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--guard", Environment.ProcessId.ToString()]) { UseShellExecute = false })?.Dispose();
    }

    /// <summary>However the app ended, even crashed or killed, nobody is left without a taskbar.</summary>
    static void Guard(int pid)
    {
        try { using var p = Process.GetProcessById(pid); p.WaitForExit(); }
        catch (ArgumentException) { } // already gone
        Thread.Sleep(400);
        if (Mutex.TryOpenExisting("NockleApp.SingleInstance", out var again)) { again.Dispose(); return; } // started again, and in charge again
        var settings = Settings.Load();
        if (settings.TaskbarBefore == null) return; // left properly
        new Taskbar(settings).PutBack();
        Log.Write("Nockle ended without cleaning up, so the guard put the taskbar back");
    }
}
