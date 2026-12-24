using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace NockleApp;

/// <summary>The setup page of the AI apps: which ones, how each looks, and its accounts.</summary>
public sealed class AiSetupView : Grid
{
    static readonly int[] Colours = [0xD97757, 0xFFB65C, 0xF2D34F, 0x3FBF9B, 0x35C9E0, 0x5A9FF5, 0x8E8BFF, 0xE87BC0, 0xE5E5EA];

    readonly Settings _s;
    readonly string _home;
    readonly StackPanel _list = new() { Margin = new(6) }, _one = new() { VerticalAlignment = VerticalAlignment.Top };
    readonly Dictionary<string, bool> _installed = [];
    string _picked = "";

    public AiSetupView(Settings s, string userHome)
    {
        (_s, _home) = (s, userHome);
        ColumnDefinitions.Add(new() { Width = new(372) });
        ColumnDefinitions.Add(new() { Width = new(568) });
        var left = Box(new Glider { Upright = true, Child = _list }, new(0));
        var right = Box(_one, new(34, 30, 34, 30));
        (left.Height, right.Height) = (Tall, Tall);
        right.Margin = new(28, 0, 0, 0);
        SetColumn(right, 1);
        Children.Add(left);
        Children.Add(right);
        Look();
    }
    const double Tall = 560;

    static Border Box(UIElement inside, Thickness padding) => new() { CornerRadius = new(22), Background = StartTile.Tint(0x1A), BorderBrush = StartTile.Tint(0x2C), BorderThickness = new(1), Padding = padding, Child = inside };
    static TextBlock Text(string text, double size, byte light = 0xFF, bool bold = false) => new() { Text = text, FontSize = size, Foreground = light == 0xFF ? Brushes.White : StartTile.Tint(light), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap };

    /// <summary>Checks what is installed again and shows everything.</summary>
    public void Look()
    {
        foreach (var k in AiApps.All(_s)) _installed[k.Id] = AiApps.Installed(k);
        Fill();
    }

    AiSetup Setup(AiKind k) => _s.Ais.TryGetValue(k.Id, out var x) ? x : _s.Ais[k.Id] = new();
    void Change(Action how) { _s.Change(Settings.AisChanged, how); Fill(); }
    bool IsOn(AiKind k) => _installed[k.Id] && AiApps.IsOn(_s, k);

    void Fill()
    {
        Keyboard.ClearFocus(); // a name still being typed is kept
        var all = AiApps.All(_s).ToList();
        var here = all.Where(k => _installed.GetValueOrDefault(k.Id)).ToList();
        if (all.All(k => k.Id != _picked)) _picked = (here.FirstOrDefault() ?? all[0]).Id;
        _list.Children.Clear();
        foreach (var k in here) _list.Children.Add(Row(k, true));
        if (here.Count < all.Count) _list.Children.Add(new TextBlock { Text = "Not installed", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = StartTile.Tint(0x90), Margin = new(14, 14, 0, 6) });
        foreach (var k in all.Except(here)) _list.Children.Add(Row(k, false));
        var add = SettingsView.Press("Add another program", AddOwn);
        add.HorizontalAlignment = HorizontalAlignment.Center;
        add.Margin = new(0, 14, 0, 10);
        _list.Children.Add(add);
        ShowOne(all.First(k => k.Id == _picked));
    }

    Critter Figure(AiKind k, double wide, Mood mood) => new() { Look = AiApps.LookOf(_s, k), Tint = AiApps.ColourOf(_s, k), Width = wide, Height = wide * 0.75, Mood = mood, Pace = 1.5 };

    internal Dictionary<string, FrameworkElement> Rows { get; } = [];

    FrameworkElement Row(AiKind k, bool here)
    {
        var figure = Figure(k, 40, here && IsOn(k) ? Mood.Idle : Mood.Off);
        figure.Margin = new(0, 0, 14, 0);
        DockPanel.SetDock(figure, Dock.Left);
        var inside = new DockPanel { Children = { figure } };
        if (here)
        {
            var toggle = new Toggle { VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
            toggle.Set(IsOn(k), false);
            toggle.MouseLeftButtonUp += (_, e) => { e.Handled = true; _picked = k.Id; bool on = !IsOn(k); Change(() => Setup(k).On = on); };
            DockPanel.SetDock(toggle, Dock.Right);
            inside.Children.Add(toggle);
        }
        var name = Text(k.Name, 15);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.TextWrapping = TextWrapping.NoWrap;
        inside.Children.Add(name);
        var row = new Border { Height = 58, CornerRadius = new(16), Padding = new(14, 0, 14, 0), Background = StartTile.Tint((byte)(k.Id == _picked ? 0x26 : 0x01)), Child = inside, Cursor = Cursors.Hand, Opacity = here ? 1 : 0.5 };
        System.Windows.Automation.AutomationProperties.SetName(row, k.Name);
        row.MouseLeftButtonUp += (_, _) => { _picked = k.Id; Fill(); };
        Rows[k.Id] = row;
        return row;
    }

    void ShowOne(AiKind k)
    {
        bool here = _installed[k.Id];
        _one.Children.Clear();
        var figure = Figure(k, 104, !here ? Mood.Off : IsOn(k) ? Mood.Working : Mood.Idle);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(24, 0, 0, 0), Children = { Text(k.Name, 24, bold: true), Text(here ? k.Tells : "Install it and it shows up here", 14, 0xB0) } };
        DockPanel.SetDock(figure, Dock.Left);
        var top = new DockPanel { Children = { figure } };
        if (here)
        {
            var order = AiApps.All(_s).Where(x => _installed.GetValueOrDefault(x.Id)).Select(x => x.Id).ToList();
            int at = order.IndexOf(k.Id);
            foreach (var (glyph, name, step) in new[] { ("\uE70D", "Move down", 1), ("\uE70E", "Move up", -1) })
            {
                var move = SettingsView.Press(glyph, () => Move(k.Id, step));
                move.FontFamily = (FontFamily)Application.Current.Resources["Icons"];
                (move.FontSize, move.Padding, move.Margin, move.VerticalAlignment) = (12, new(12, 9, 12, 9), new(8, 0, 0, 0), VerticalAlignment.Center);
                move.IsEnabled = at + step >= 0 && at + step < order.Count;
                move.ToolTip = name;
                System.Windows.Automation.AutomationProperties.SetName(move, name);
                DockPanel.SetDock(move, Dock.Right);
                top.Children.Add(move);
            }
        }
        top.Children.Add(words);
        _one.Children.Add(top);
        if (!here && k.Own == null) return;

        _one.Children.Add(Title("Character"));
        var looks = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var l in Enum.GetValues<Look>())
        {
            var c = new Critter { Look = l, Tint = l == NockleApp.Look.Floater && AiApps.ColourOf(_s, k) == null ? null : AiApps.ColourOf(_s, k) ?? AiApps.Rgb(k.Colour), Width = 48, Height = 36, Mood = Mood.Waiting, Pace = 3 };
            looks.Children.Add(Pick(c, 70, 58, 16, l == AiApps.LookOf(_s, k), () => Change(() => Setup(k).Look = l)));
        }
        _one.Children.Add(looks);

        _one.Children.Add(Title("Colour"));
        var colours = new StackPanel { Orientation = Orientation.Horizontal };
        int? own = _s.Ais.GetValueOrDefault(k.Id)?.Colour;
        foreach (int c in Colours.Contains(k.Colour) ? Colours : [k.Colour, .. Colours])
        {
            bool usual = c == k.Colour;
            colours.Children.Add(Pick(new System.Windows.Shapes.Ellipse { Width = 26, Height = 26, Fill = new SolidColorBrush(AiApps.Rgb(c)) }, 42, 42, 21, usual ? own == null || own == c : own == c, () => Change(() => Setup(k).Colour = usual ? null : c)));
        }
        _one.Children.Add(colours);

        if (k.Login != null) ShowAccounts(k);
        if (k.Own != null)
        {
            var gone = SettingsView.Press("Remove", () => Change(() => { _s.OwnAis.RemoveAll(o => o.Id == k.Id); _s.Ais.Remove(k.Id); }));
            gone.HorizontalAlignment = HorizontalAlignment.Left;
            gone.Margin = new(0, 26, 0, 0);
            _one.Children.Add(gone);
        }
    }

    /// <summary>One place up or down among those that are installed; the others keep their place at the end.</summary>
    internal void Move(string id, int step)
    {
        var order = AiApps.All(_s).Where(k => _installed.GetValueOrDefault(k.Id)).Select(k => k.Id).ToList();
        int at = order.IndexOf(id), to = at + step;
        if (at < 0 || to < 0 || to >= order.Count) return;
        (order[at], order[to]) = (order[to], order[at]);
        Change(() => _s.AiOrder = order);
    }

    static TextBlock Title(string text) { var t = Text(text, 13, 0xA8, true); t.Margin = new(0, 24, 0, 8); return t; }

    static Border Pick(FrameworkElement what, double w, double h, double round, bool on, Action click)
    {
        what.HorizontalAlignment = HorizontalAlignment.Center;
        what.VerticalAlignment = VerticalAlignment.Center;
        var b = new Border { Width = w, Height = h, CornerRadius = new(round), Margin = new(0, 0, 8, 0), Background = StartTile.Tint((byte)(on ? 0x30 : 0x10)), BorderBrush = on ? Brushes.White : Brushes.Transparent, BorderThickness = new(2), Child = what, Cursor = Cursors.Hand };
        b.MouseLeftButtonUp += (_, _) => click();
        return b;
    }

    // ---------- accounts ----------

    void ShowAccounts(AiKind k)
    {
        _one.Children.Add(Title("Accounts"));
        var folders = AiApps.Folders(k.Login!, _home, _s.HiddenAccounts);
        bool canSign = k.Command.Length > 0 && (AiApps.Pretend != null || AiApps.FindCommand(k.Command) != null);
        for (int i = 0; i < folders.Length; i++)
        {
            string id = Path.GetFileName(folders[i]), folder = folders[i];
            bool main = i == 0;
            var box = new TextBox { Text = _s.Names.GetValueOrDefault(id) ?? "", MaxLength = 14, FontSize = 15, Background = Brushes.Transparent, BorderThickness = new(0), Foreground = Brushes.White, CaretBrush = Brushes.White, VerticalAlignment = VerticalAlignment.Center, FocusVisualStyle = null };
            var hint = Text(main ? "Main account" : "Account " + (i + 1), 15, 0x90);
            (hint.IsHitTestVisible, hint.VerticalAlignment, hint.Margin) = (false, VerticalAlignment.Center, new(2, 0, 0, 0));
            hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            void Name() { string to = box.Text.Trim(); if (to == (_s.Names.GetValueOrDefault(id) ?? "")) return; _s.Change(Settings.AisChanged, () => { if (to.Length == 0) _s.Names.Remove(id); else _s.Names[id] = to; }); }
            box.LostKeyboardFocus += (_, _) => Name();
            box.Unloaded += (_, _) => Name();
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Name(); } };
            var row = new DockPanel { Margin = new(0, 0, 0, 8) };
            var sign = SettingsView.Press("Sign in", () => SignIn(k, main ? null : folder));
            sign.IsEnabled = canSign;
            sign.Margin = new(8, 0, 0, 0);
            DockPanel.SetDock(sign, Dock.Right);
            row.Children.Add(sign);
            if (!main)
            {
                var gone = SettingsView.Press("Remove", () => Change(() => _s.HiddenAccounts.Add(id)));
                gone.ToolTip = "Takes it out of Nockle. The account itself and its folder stay.";
                gone.Margin = new(8, 0, 0, 0);
                DockPanel.SetDock(gone, Dock.Right);
                row.Children.Add(gone);
            }
            row.Children.Add(new Border { Height = 38, CornerRadius = new(11), Background = StartTile.Tint(0x14), Padding = new(12, 0, 12, 0), Child = new Grid { Children = { box, hint } } });
            _one.Children.Add(row);
        }
        if (folders.Length >= 3) return;
        var more = SettingsView.Press("Add account", () => SignIn(k, Back(k) ?? AiApps.NextFolder(k.Login!, _home)));
        more.HorizontalAlignment = HorizontalAlignment.Left;
        more.IsEnabled = canSign;
        more.Margin = new(0, 2, 0, 0);
        _one.Children.Add(more);
    }

    /// <summary>One you removed before comes back first, and is already signed in.</summary>
    string? Back(AiKind k)
    {
        string? id = _s.HiddenAccounts.FirstOrDefault(h => h.StartsWith(k.Login!.Folder + "-") && Directory.Exists(Path.Combine(_home, h)));
        if (id != null) Change(() => _s.HiddenAccounts.Remove(id));
        return id == null ? null : "";
    }

    void SignIn(AiKind k, string? folder)
    {
        if (folder == "") return; // it was only hidden
        try
        {
            var p = Process.Start(AiApps.SignIn(k, folder))!;
            p.EnableRaisingEvents = true;
            var to = Application.Current.Dispatcher;
            p.Exited += (_, _) =>
            {
                p.Dispose();
                to.BeginInvoke(() =>
                {
                    // Nobody signed in after all: don't leave an empty folder behind.
                    if (folder != null && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
                    AiApps.SignedIn = folder ?? Path.Combine(_home, k.Login!.Folder);
                    Change(() => { });
                });
            };
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException) { Log.Write($"Sign in to {k.Name}: {ex.Message}"); }
    }

    void AddOwn()
    {
        var ask = new OpenFileDialog { Title = "Choose a program", Filter = "Programs|*.exe", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) };
        if (ask.ShowDialog(Window.GetWindow(this)) == true) Add(ask.FileName);
    }

    internal void Add(string program)
    {
        string id = "own:" + program.ToLowerInvariant();
        if (_s.OwnAis.All(o => o.Id != id))
        {
            string name = "";
            try { name = FileVersionInfo.GetVersionInfo(program).FileDescription?.Trim() ?? ""; } catch (IOException) { }
            _s.Change(Settings.AisChanged, () => _s.OwnAis.Add(new(id, name.Length is > 0 and < 24 ? name : Path.GetFileNameWithoutExtension(program), program)));
        }
        _picked = id;
        Look();
    }
}
