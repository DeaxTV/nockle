using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace NockleApp;

/// <summary>All settings as one file, to keep or to take to another PC, and the way back to how Nockle came. Notes and the shelf are not part of it and always stay.</summary>
public static class Backup
{
    public const string Kind = ".nocklesettings";
    const string Mark = "Nockle settings";
    /// <summary>What only counts on this PC and right now.</summary>
    static readonly string[] Here = [nameof(Settings.TaskbarBefore), nameof(Settings.Screen), nameof(Settings.LookedForUpdate), nameof(Settings.Newest), nameof(Settings.ToldAbout), nameof(Settings.ToastsCleared), nameof(Settings.Welcomed), nameof(Settings.Glass)];

    static string Now => Paths.File("settings.json");
    static string Next => Paths.File("settings-next.json");
    static string Before => Paths.File("settings-before.json");
    /// <summary>When the settings were replaced last, if they ever were.</summary>
    public static DateTime? Replaced => File.Exists(Before) ? File.GetLastWriteTime(Before) : null;
    /// <summary>Starts Nockle again, which is when new settings are taken over.</summary>
    internal static Action Again { get; set; } = App.Restart;

    public static string Write(Settings s)
    {
        var all = (JsonObject)JsonSerializer.SerializeToNode(s)!;
        foreach (string name in Here) all.Remove(name);
        all.Insert(0, "File", Mark);
        return all.ToJsonString(new() { WriteIndented = true });
    }
    /// <summary>Null if that isn't one of ours.</summary>
    public static Settings? Read(string text)
    {
        try
        {
            if (JsonNode.Parse(text) is not JsonObject all || all["File"] is not JsonValue v || !v.TryGetValue(out string? mark) || mark != Mark) return null;
            foreach (string name in Here) all.Remove(name);
            return all.Deserialize<Settings>()?.Mended();
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException) { return null; }
    }

    /// <summary>These from the next start on, which is now.</summary>
    public static void Use(Settings s) { File.WriteAllText(Next, JsonSerializer.Serialize(s)); Again(); }
    public static void UseBefore() { File.Copy(Before, Next, true); Again(); }
    public static void StartOver() => Use(Settings.First());

    /// <summary>At the very start: takes over what was laid ready, and keeps what was there until then.</summary>
    public static void Adopt()
    {
        if (!File.Exists(Next)) return;
        Settings? next = null;
        try { next = JsonSerializer.Deserialize<Settings>(File.ReadAllText(Next))?.Mended(); }
        catch (JsonException ex) { Log.Write("Settings to bring back: " + ex.Message); }
        if (next != null)
        {
            next.TaskbarBefore = Settings.Load().TaskbarBefore; // if the taskbar is still hidden, that must not be forgotten
            if (File.Exists(Now)) { File.Copy(Now, Before, true); File.SetLastWriteTime(Before, DateTime.Now); }
            next.Save();
        }
        File.Delete(Next);
    }
}

/// <summary>The page for keeping the settings, bringing them back, and starting over.</summary>
public sealed class BackupView : StackPanel
{
    readonly Settings _s;
    internal Dictionary<string, Button> Buttons { get; } = [];
    readonly DispatcherTimer _calm = new() { Interval = TimeSpan.FromSeconds(4) };
    Action _back = () => { };

    public BackupView(Settings s)
    {
        _s = s;
        Width = 620;
        var list = new StackPanel();
        list.Children.Add(Row("backup", "Save all settings", "Your look, the dock, your AI apps and every switch", "Save", SaveFile));
        list.Children.Add(Row("restore", "Bring settings back", "From a file you saved", "Open", OpenFile));
        if (Backup.Replaced is { } at) list.Children.Add(Row("restore", "Undo", $"The settings from before {at:d MMMM, HH:mm}", "Bring back", Backup.UseBefore));
        list.Children.Add(Row("over", "Start over", "Like on the first day. Notes and shelf stay.", "Start over", () =>
        {
            if (Buttons["Start over"].Tag == null) Say("Start over", "Really?", true); else Backup.StartOver();
        }));
        Children.Add(new Border { CornerRadius = new(22), Background = StartTile.Tint(0x1A), BorderBrush = StartTile.Tint(0x2C), BorderThickness = new(1), Padding = new(6), Child = list });
        _calm.Tick += (_, _) => { _calm.Stop(); _back(); };
        Unloaded += (_, _) => _calm.Stop();
    }

    DockPanel Row(string icon, string name, string about, string press, Action does)
    {
        var sign = new Border { Width = 32, Height = 32, Margin = new(0, 0, 14, 0), Child = Sign.Of(icon) };
        var b = Buttons[name] = SettingsView.Press(press, () =>
        {
            try { does(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write($"{name}: {ex.Message}"); Say(name, "Didn't work"); }
        });
        b.MinWidth = 112;
        b.VerticalAlignment = VerticalAlignment.Center;
        b.Margin = new(16, 0, 0, 0);
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        DockPanel.SetDock(sign, Dock.Left);
        DockPanel.SetDock(b, Dock.Right);
        return new() { Height = 72, Margin = new(12, 0, 12, 0), Children = { sign, b, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children =
        {
            new TextBlock { Text = name, FontSize = 15, Foreground = Brushes.White },
            new TextBlock { Text = about, FontSize = 13, Foreground = StartTile.Tint(0xA8), Margin = new(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis },
        } } } };
    }

    /// <summary>The button answers, and is itself again a little later.</summary>
    void Say(string row, string text, bool sure = false)
    {
        _calm.Stop();
        _back();
        var b = Buttons[row];
        var (was, ground) = (b.Content, b.Background);
        (b.Content, b.Tag) = (text, sure ? this : null);
        if (sure) b.Background = new SolidColorBrush(Color.FromRgb(0xD9, 0x3A, 0x36));
        _back = () => { (b.Content, b.Background, b.Tag) = (was, ground, null); _back = () => { }; };
        _calm.Start();
    }

    const string Filter = "Nockle settings|*" + Backup.Kind;
    void SaveFile()
    {
        var ask = new Microsoft.Win32.SaveFileDialog { Title = "Save all settings", FileName = "Nockle", DefaultExt = Backup.Kind, Filter = Filter };
        if (ask.ShowDialog(Window.GetWindow(this)) != true) return;
        File.WriteAllText(ask.FileName, Backup.Write(_s));
        Say("Save all settings", "Saved");
    }
    void OpenFile()
    {
        var ask = new Microsoft.Win32.OpenFileDialog { Title = "Bring settings back", DefaultExt = Backup.Kind, Filter = Filter };
        if (ask.ShowDialog(Window.GetWindow(this)) == true) Take(ask.FileName);
    }
    internal void Take(string file)
    {
        if (new FileInfo(file).Length < 1_000_000 && Backup.Read(File.ReadAllText(file)) is { } s) Backup.Use(s);
        else Say("Bring settings back", "Not one of ours");
    }
}
