using System.Diagnostics;
using System.Windows.Automation;

namespace NockleApp;

/// <summary>What a notification asks: its buttons, and sometimes a list to choose from.</summary>
/// <param name="Chosen">-1 when nothing is chosen yet.</param>
/// <param name="There">Whether it can still be answered.</param>
/// <param name="Press">Which button, and what is chosen by then. False when it didn't work.</param>
public sealed record ToastAnswer(IReadOnlyList<string> Buttons, IReadOnlyList<string> Choices, int Chosen, Func<bool> There, Func<int, int, Task<bool>> Press);

/// <summary>
/// The buttons of the pop-up Windows is showing, wherever it is on the screen. Only Windows can pass an answer on to the app,
/// so the notch has the real button pressed. Windows keeps a pop-up for some seconds, and after that there is nothing to press.
/// These wait for Windows, so never call them where our own windows are drawn.
/// </summary>
public static class ToastHands
{
    static AutomationElement? One(AutomationElement from, string id) => from.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));
    static List<AutomationElement> All(AutomationElement from, Condition what) => [.. from.FindAll(TreeScope.Descendants, what).Cast<AutomationElement>()];
    static string Plain(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Null unless exactly this notification is in the window, with all of its buttons.</summary>
    static (List<AutomationElement> Buttons, AutomationElement? List)? Look(IntPtr h, Toast t)
    {
        var root = AutomationElement.FromHandle(h);
        if (!All(root, new PropertyCondition(AutomationElement.AutomationIdProperty, "Title")).Any(e => Plain(e.Current.Name) == t.Title)) return null;
        var buttons = All(root, new PropertyCondition(AutomationElement.AutomationIdProperty, "VerbButton"));
        var list = One(root, "Picker");
        return buttons.Count == t.Buttons && (list != null) == t.Choices.Count > 0 ? (buttons, list) : null;
    }

    static string Chosen(AutomationElement list) => ((SelectionPattern)list.GetCurrentPattern(SelectionPattern.Pattern)).Current.GetSelection().FirstOrDefault()?.Current.Name ?? "";

    /// <summary>The names as Windows shows them. It needs a moment to fill its pop-up. Null when it isn't as expected.</summary>
    public static (List<string> Buttons, int Chosen)? Find(IntPtr h, Toast t)
    {
        for (var c = Stopwatch.StartNew(); c.ElapsedMilliseconds < 1000; Thread.Sleep(40))
            try
            {
                if (Look(h, t) is not var (buttons, list)) continue;
                var names = buttons.Select(b => Plain(b.Current.Name)).ToList();
                if (names.Any(n => n.Length == 0)) return null; // only a picture
                string now = list == null ? "" : Chosen(list);
                int at = t.Choices.ToList().IndexOf(now);
                return now.Length > 0 && at < 0 ? null : (names, at);
            }
            catch (Exception ex) when (Gone(ex)) { }
        return null;
    }

    /// <summary>While a pop-up is still arriving, Windows says yes to a press and does nothing. That takes up to half a second.</summary>
    const int Arrives = 900;

    /// <param name="found">When its buttons were found, as Environment.TickCount64.</param>
    public static bool Press(IntPtr h, Toast t, int button, int choice, long found)
    {
        if (found + Arrives - Environment.TickCount64 is > 0 and var left) Thread.Sleep((int)left);
        IntPtr front = Native.GetForegroundWindow();
        try
        {
            if (Look(h, t) is not var (buttons, list) || button >= buttons.Count) return false;
            if (list != null && choice >= 0 && Chosen(list) != t.Choices[choice] && !Choose(h, list, t.Choices[choice])) return false;
            StartView.AllowFront(); // the button may open the app
            ((InvokePattern)buttons[button].GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            return true;
        }
        catch (Exception ex) when (Gone(ex)) { return false; }
        finally
        {
            GiveFocusBack(h, front);
        }
    }

    /// <summary>
    /// The pop-up takes the focus when it is pressed. Once it is gone, Windows gives it to a window of its own that nobody
    /// sees, and typing goes nowhere. An app that the button opens may keep it.
    /// </summary>
    static void GiveFocusBack(IntPtr h, IntPtr front)
    {
        if (front == 0 || front == h || !Panels.IsWindowVisible(front)) return;
        for (var c = Stopwatch.StartNew(); c.ElapsedMilliseconds < 400; Thread.Sleep(15))
        {
            IntPtr now = Native.GetForegroundWindow();
            if (now != front && (now == 0 || now == h || !Panels.IsWindowVisible(now))) Native.SetForegroundWindow(front);
        }
    }

    const string ListWindow = "Xaml_WindowedPopupClass";
    /// <summary>
    /// Its list can only be used once it is open. Windows opens it on the screen, even when the pop-up isn't there, and gives
    /// it the focus. So it is moved away in the moment it appears.
    /// </summary>
    static bool Choose(IntPtr h, AutomationElement list, string name)
    {
        var open = (ExpandCollapsePattern)list.GetCurrentPattern(ExpandCollapsePattern.Pattern);
        bool done = false;
        var away = new Thread(() =>
        {
            while (!Volatile.Read(ref done))
            {
                for (IntPtr w = 0; (w = Native.Find(ListWindow, w)) != 0;)
                    if (Panels.IsWindowVisible(w) && PopUps.SameProgram(w, h) && Native.GetWindowRect(w, out var r) && !Display.IsAway(r.T)) Native.MoveTo(w, r.L, Display.OutOfSight);
                Thread.Sleep(1);
            }
        }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
        away.Start();
        try { return Choose(open, list, name); } finally { Volatile.Write(ref done, true); }
    }

    static bool Choose(ExpandCollapsePattern open, AutomationElement list, string name)
    {
        open.Expand();
        for (var c = Stopwatch.StartNew(); c.ElapsedMilliseconds < 600; Thread.Sleep(20))
            if (All(list, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem)).Find(i => i.Current.Name == name) is { } item)
            {
                ((SelectionItemPattern)item.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
                if (open.Current.ExpandCollapseState == ExpandCollapseState.Expanded) open.Collapse();
                break;
            }
        for (var c = Stopwatch.StartNew(); c.ElapsedMilliseconds < 400; Thread.Sleep(20)) if (Chosen(list) == name) return true;
        return false;
    }

    /// <summary>It went away in the middle of it, or Windows doesn't answer.</summary>
    static bool Gone(Exception ex) => ex is ElementNotAvailableException or ElementNotEnabledException or InvalidOperationException or System.Runtime.InteropServices.COMException or TimeoutException or ArgumentException;
}
