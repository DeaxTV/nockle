using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NockleApp;

/// <summary>The buttons of a notification, under its words.</summary>
public partial class NotchWindow
{
    ToastAnswer? _answer;
    ContextMenu? _list;
    int _choice;
    DateTime _calmUntil;

    void SetAnswer(ToastAnswer? a)
    {
        if (_list != null) { _list.IsOpen = false; _list = null; }
        _answer = a;
        ToastButtons.Children.Clear();
        Show(ToastButtons, a != null);
        if (a == null) return;
        _choice = a.Chosen;
        double room = ToastW - ToastButtonsLeft, wide = 0;
        var row = new WrapPanel();
        for (int i = 0; i < a.Buttons.Count; i++)
        {
            int n = i;
            var b = new Button { Style = (Style)FindResource("Flat"), Height = 28, Padding = new(14, 0, 14, 0), Margin = new(i == 0 ? 0 : 8, 0, 0, 6), Content = new TextBlock { Text = a.Buttons[i], FontSize = 13, MaxWidth = room - 28, TextTrimming = TextTrimming.CharacterEllipsis } };
            b.SetResourceReference(BackgroundProperty, "CardHover");
            System.Windows.Automation.AutomationProperties.SetName(b, a.Buttons[i]);
            b.Click += (_, _) => Answer(n);
            row.Children.Add(b);
            b.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            wide += b.DesiredSize.Width;
        }
        if (wide > room) foreach (Button b in row.Children) b.Margin = new(0, 0, 8, 6); // more than one line, all of them from the left
        if (a.Choices.Count > 0)
        {
            var pick = Picker(a);
            pick.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            DockPanel.SetDock(pick, wide + 16 + pick.DesiredSize.Width > room ? Dock.Top : Dock.Left);
            DockPanel.SetDock(row, wide + 16 + pick.DesiredSize.Width > room ? Dock.Top : Dock.Right);
            ToastButtons.Children.Add(pick);
        }
        else DockPanel.SetDock(row, Dock.Left);
        ToastButtons.Children.Add(row);
    }
    /// <summary>The edges, the icon and the space next to it.</summary>
    const double ToastButtonsLeft = 30 + 32 + 14 + 30;

    /// <summary>What is chosen, and the rest of the list when it is clicked.</summary>
    Button Picker(ToastAnswer a)
    {
        var now = new TextBlock { FontSize = 13, MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis };
        var arrow = new TextBlock { Text = "\uE70D", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 9, Margin = new(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        now.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
        arrow.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
        // Its words stand exactly under the ones above it; what the mouse lights up reaches a little further.
        var b = new Button { Style = (Style)FindResource("Flat"), Background = Brushes.Transparent, Height = 28, Padding = new(10, 0, 10, 0), Margin = new(-10, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Left, Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { now, arrow } } };
        void Say() { now.Text = _choice < 0 ? "Choose" : a.Choices[_choice]; System.Windows.Automation.AutomationProperties.SetName(b, now.Text); }
        Say();
        var list = new ContextMenu { PlacementTarget = b, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        for (int i = 0; i < a.Choices.Count; i++)
        {
            int n = i;
            var item = new MenuItem { Header = a.Choices[i] };
            item.Click += (_, _) => { _choice = n; Say(); };
            list.Items.Add(item);
        }
        list.Opened += (_, _) => _menuOpen = true;
        list.Closed += (_, _) => _menuOpen = false;
        b.Click += (_, _) =>
        {
            if (DateTime.Now < _calmUntil) return;
            for (int i = 0; i < list.Items.Count; i++) ((MenuItem)list.Items[i]).IsChecked = i == _choice;
            list.IsOpen = true;
        };
        _list = list;
        return b;
    }

    async void Answer(int button)
    {
        if (_answer is not { } a || DateTime.Now < _calmUntil) return;
        string app = _toast?.App ?? "";
        int choice = _choice;
        _answer = null; // once is enough; the buttons go together with the rest
        _toastUntil = default;
        LiveTick();
        if (!await a.Press(button, choice)) OpenSender(app);
    }

    /// <summary>Windows' own pop-up is gone, and with it what the buttons would have pressed.</summary>
    void AnswerOver()
    {
        SetAnswer(null);
        _calmUntil = DateTime.Now.AddSeconds(1); // the mouse may be on its way to one of them
        if (!_over) { _toastUntil = default; return; }
        FitToast(true);
        ShowClosed();
    }
}
