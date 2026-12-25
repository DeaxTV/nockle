using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace NockleApp;

/// <summary>What the whole PC can be told to do.</summary>
public static class Pc
{
    [DllImport("powrprof.dll")] static extern bool SetSuspendState(bool hibernate, bool force, bool noWake);
    [DllImport("user32.dll")] static extern bool LockWorkStation();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeoutW(IntPtr h, uint m, IntPtr w, string l, uint how, uint wait, out IntPtr result);
    public const string Lock = "lock", Sleep = "sleep", Restart = "restart", Off = "off";

    /// <summary>Tests only write down what was asked.</summary>
    internal static Action<string> Do { get; set; } = what =>
    {
        try
        {
            if (what == Lock) LockWorkStation();
            else if (what == Sleep) Task.Run(async () => { await Task.Delay(400); if (!SetSuspendState(false, false, false)) Log.Write("The PC couldn't go to sleep"); });
            else Process.Start(new ProcessStartInfo("shutdown.exe", what == Restart ? "/r /t 0" : "/s /hybrid /t 0") { CreateNoWindow = true, UseShellExecute = false })?.Dispose();
        }
        catch (Exception ex) { Log.Write($"{what}: {ex.Message}"); }
    };

    const string Look = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    /// <summary>Dark or light for Windows and its apps, the same as in its settings.</summary>
    internal static Func<bool> IsDark { get; set; } = () => Registry.GetValue(@"HKEY_CURRENT_USER\" + Look, "AppsUseLightTheme", 1) is 0;
    internal static Action<bool> Darken { get; set; } = dark =>
    {
        using (var k = Registry.CurrentUser.CreateSubKey(Look))
            foreach (string of in new[] { "AppsUseLightTheme", "SystemUsesLightTheme" }) k.SetValue(of, dark ? 0 : 1, RegistryValueKind.DWord);
        SendMessageTimeoutW(0xFFFF, 0x1A, 0, "ImmersiveColorSet", 2, 300, out _); // everyone, SETTINGCHANGE, unless it hangs
    };
}

/// <summary>A menu of the top bar: a sign, words, and sometimes something small at the end of a line.</summary>
public abstract class BarMenu : BarPage
{
    protected const double SignSize = 15;
    protected Button Item(string glyph, string text, Action does, string? after = null, bool leaves = true)
    {
        var b = Row(Glyph(glyph, SignSize), Text(text), after == null ? null : Text(after, 12, dim: true), () => { if (leaves) Done(); does(); });
        b.Padding = new(10, 8, 12, 9);
        System.Windows.Automation.AutomationProperties.SetName(b, text);
        return b;
    }
    protected static Border Line() => new() { Height = 1, Background = Res("CardHover"), Margin = new(10, 6, 10, 6) };
    protected void Add(params UIElement[] all) { foreach (var e in all) Children.Add(e); }
}

/// <summary>What opens from our face: Nockle itself, and the PC.</summary>
public sealed class FacePage : BarMenu
{
    public FacePage(Action settings, Action looks)
    {
        Width = 236;
        Add(Item("\uE713", "Nockle settings", settings), Item("\uE790", "Looks", looks), Line(),
            Item("\uE7F4", "About this PC", () => Go("ms-settings:about")), Item("\uE9D9", "Stop a stuck app", () => Go("taskmgr.exe")), Line(),
            Item("\uE72E", "Lock", () => Pc.Do(Pc.Lock)), Item("\uE708", "Sleep", () => Pc.Do(Pc.Sleep)), Asks("\uE72C", "Restart", Pc.Restart), Asks("\uE7E8", "Shut down", Pc.Off));
    }

    /// <summary>One wrong click must not close everything, so its line turns into the question.</summary>
    Grid Asks(string glyph, string text, string what)
    {
        var place = new Grid();
        long since = 0;
        Button Answer(string say, bool main, Action does)
        {
            var b = new Button { Style = (Style)Application.Current.Resources[main ? "Main" : "Flat"], Content = say, FontSize = 12.5, Background = Res(main ? "Strong" : "Raised"), Foreground = Res(main ? "OnStrong" : "Text"), Padding = new(11, 4, 11, 5), Margin = new(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            b.Click += (_, _) => does();
            return b;
        }
        Button item = null!;
        var ask = new DockPanel { Visibility = Visibility.Collapsed, LastChildFill = false, Margin = new(10, 0, 6, 0) };
        // The second click of a double-click lands here as well, and must not count as the answer.
        var yes = Answer(text, true, () => { if (Environment.TickCount64 - since < 700) return; Done(); Pc.Do(what); });
        var no = Answer("Cancel", false, () => { ask.Visibility = Visibility.Collapsed; item.Visibility = Visibility.Visible; Motion.Enter(item, -10, 0); });
        DockPanel.SetDock(yes, Dock.Right);
        DockPanel.SetDock(no, Dock.Right);
        ask.Children.Add(yes);
        ask.Children.Add(no);
        ask.Children.Add(Text("Now?"));
        item = Item(glyph, text, () =>
        {
            foreach (var other in Children.OfType<Grid>()) if (other != place) (other.Children[0].Visibility, other.Children[1].Visibility) = (Visibility.Visible, Visibility.Collapsed);
            since = Environment.TickCount64;
            place.Height = place.ActualHeight; // the lines below stay where they are
            item.Visibility = Visibility.Collapsed;
            ask.Visibility = Visibility.Visible;
            Motion.Enter(ask, 14, 0);
        }, leaves: false);
        place.Children.Add(item);
        place.Children.Add(ask);
        return place;
    }
}

/// <summary>The app in front: its windows, and what can be done with all of them.</summary>
public sealed class AppPage : BarMenu
{
    const int Most = 6;
    /// <summary>Tests only write down what was asked: "close", "hide" and the windows.</summary>
    internal static Action<string, List<Win>> Do { get; set; } = (what, windows) =>
    {
        foreach (var w in windows) if (what == "close") Native.PostMessageW(w.Handle, 0x10, 0, 0); else if (!w.Minimized) Native.ShowWindowAsync(w.Handle, 6);
    };
    readonly List<(Win Window, Border Face)> _faces = [];
    bool _gone;

    public AppPage(BarApp app, Action<IntPtr> bring)
    {
        Width = 290;
        if (app.Id is not { } id)
        {
            Add(Item("\uE8B7", "Open the Desktop folder", () => Go(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory))), Item("\uE771", "Change the wallpaper", () => Go("ms-settings:personalization-background")));
            return;
        }
        IntPtr front = Native.GetForegroundWindow();
        foreach (var w in app.Windows.Take(Most))
        {
            // Its icon, until there is a picture.
            var face = new Border { Width = 66, Height = 42, CornerRadius = new(Skin.Of(7)), Background = Res("Tile"), Child = Icons.ForApp(id) is { } icon ? new Image { Source = icon, Width = 24, Height = 24 } : null };
            _faces.Add((w, face));
            string title = Native.TitleOf(w.Handle);
            var line = new DockPanel();
            var sign = new Border { Margin = new(0, 0, 12, 0), Child = face };
            DockPanel.SetDock(sign, Dock.Left);
            line.Children.Add(sign);
            if (w.Handle == front && app.Windows.Count > 1) { var tick = Glyph("\uE73E", 12); tick.Margin = new(10, 0, 0, 0); DockPanel.SetDock(tick, Dock.Right); line.Children.Add(tick); }
            var words = Text(title.Length > 0 ? title : app.Name);
            if (w.Minimized) words.Foreground = Res("Dim");
            line.Children.Add(words);
            var b = new Button { Content = line, Style = (Style)Application.Current.Resources["PanelRow"], Padding = new(8, 7, 12, 7) };
            b.Click += (_, _) => { Done(); bring(w.Handle); };
            Add(b);
        }
        if (_faces.Count > 0) Add(Line());
        Add(Item("\uE710", "New window", () => AppList.Launch(id)));
        if (app.Windows.Any(w => !w.Minimized)) Add(Item("\uE921", app.Windows.Count == 1 ? "Hide its window" : "Hide all its windows", () => Do("hide", app.Windows)));
        if (app.Others.Any(w => !w.Minimized)) Add(Item("\uE7C4", "Show only this app", () => Do("hide", app.Others)));
        if (app.Windows.Count > 0) Add(Line(), Item("\uE711", "Quit " + app.Name, () => Do("close", app.Windows)));
    }

    public override async void Start()
    {
        foreach (var (w, face) in _faces)
        {
            var picture = w.Minimized ? null : await Ask("Picture of a window", () => ScreenPicture.Of(w.Handle, 200));
            if (_gone) return;
            if (picture != null) Show(face, picture);
        }
    }
    public override void Stop() => _gone = true;

    internal IEnumerable<Border> Faces => _faces.Select(f => f.Face);
    internal static void Show(Border face, ImageSource picture)
    {
        face.Child = new Border { CornerRadius = face.CornerRadius, Background = new ImageBrush(picture) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Top } };
        RenderOptions.SetBitmapScalingMode(face, BitmapScalingMode.HighQuality);
        Motion.To(face.Child, OpacityProperty, 1, 200, 1, 0, 0);
    }
}

/// <summary>Your folders, and the files you had open last.</summary>
public sealed class PlacesPage : BarMenu
{
    public sealed record Recent(string Path, bool IsFolder, DateTime When);
    /// <param name="New">What came into Downloads today.</param>
    public sealed record Found(int New, List<Recent> Files);
    const int Most = 5;

    public PlacesPage(Found found)
    {
        Width = 274;
        static string Of(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        Add(Item("\uE896", "Downloads", () => Go("shell:Downloads"), found.New > 0 ? found.New + " new" : null), Item("\uE8A5", "Documents", () => Go(Of(Environment.SpecialFolder.MyDocuments))),
            Item("\uE91B", "Pictures", () => Go(Of(Environment.SpecialFolder.MyPictures))), Item("\uE7F4", "Desktop", () => Go(Of(Environment.SpecialFolder.DesktopDirectory))));
        if (found.Files.Count == 0) return;
        Add(Line());
        foreach (var f in found.Files) Add(Item(f.IsFolder ? "\uE8B7" : Shelf.IsImage(f.Path) ? "\uE8B9" : "\uE7C3", DockFolder.NameOf(f.Path), () => Go(f.Path), Toast.Ago(DateTime.Now - f.When)));
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW { [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] char[] path, int size, IntPtr data, uint how); }
    [ComImport, Guid("0000010b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPersistFile { void GetClassID(out Guid id); [PreserveSig] int IsDirty(); [PreserveSig] int Load([MarshalAs(UnmanagedType.LPWStr)] string file, uint how); }

    /// <summary>Tests bring their own.</summary>
    internal static Func<Found> Source { get; set; } = () => new(NewDownloads(), Last(Environment.GetFolderPath(Environment.SpecialFolder.Recent)));
    /// <summary>Read before it opens, so that it doesn't grow afterwards.</summary>
    public static async Task<Found> Ready()
    {
        var all = Ask("Places", Source);
        await Task.WhenAny(all, Task.Delay(400)); // a slow disk: then only the folders
        return all is { IsCompletedSuccessfully: true, Result: { } found } ? found : new(0, []);
    }

    static int NewDownloads() => DockFolder.In(new()) is [var path] ? DockFolder.Read(path, 40)?.Newest.Count(f => f.When.Date == DateTime.Today) ?? 0 : 0;

    /// <summary>Windows keeps a shortcut to everything you open. Only what is still there counts, and nothing over a network, which could take long.</summary>
    internal static List<Recent> Last(string folder)
    {
        var all = new List<Recent>();
        if (!Directory.Exists(folder)) return all;
        foreach (var link in new DirectoryInfo(folder).EnumerateFiles("*.lnk").OrderByDescending(f => f.LastWriteTime).Take(40))
        {
            if (Target(link.FullName) is not { Length: > 3 } path || path[1] != ':' || all.Any(r => r.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) continue;
            if (new DriveInfo(path[..1]).DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
            bool isFolder = Directory.Exists(path);
            if (isFolder || File.Exists(path)) all.Add(new(path, isFolder, link.LastWriteTime));
            if (all.Count == Most) break;
        }
        return all;
    }

    static string? Target(string link)
    {
        object? o = null;
        try
        {
            o = Activator.CreateInstance(Type.GetTypeFromCLSID(new("00021401-0000-0000-C000-000000000046"))!);
            if (((IPersistFile)o!).Load(link, 0) != 0) return null;
            var path = new char[1024];
            return ((IShellLinkW)o).GetPath(path, path.Length, 0, 0) == 0 ? new string(path).Split('\0')[0] : null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { return null; }
        finally { if (o != null) Marshal.ReleaseComObject(o); }
    }
}

/// <summary>Pictures of the screen, a film of it, or one of its colours.</summary>
public sealed class CapturePage : BarMenu
{
    /// <summary>Tests only write down what was asked.</summary>
    internal static Action<string, IntPtr> Do { get; set; } = async (what, window) =>
    {
        await Task.Delay(420); // the menu must not be on it
        if (what == "part") Panels.Press(Panels.Win, 0x10, (byte)'S'); // Windows' own, with Shift
        else if (what == "film") Panels.Press(Panels.Win, 0x10, (byte)'R');
        else if (what == "colour") ColourPicker.Open();
        else await ScreenPicture.Keep(what == "window" ? window : 0);
    };

    public CapturePage(IntPtr window)
    {
        Width = 236;
        Add(Item("\uF407", "Part of the screen", () => Do("part", 0)));
        if (window != 0) Add(Item("\uE737", "This window", () => Do("window", window)));
        Add(Item("\uE7F4", "Whole screen", () => Do("screen", 0)), Line());
        if (Display.Is11) Add(Item("\uE714", "Record a video", () => Do("film", 0)));
        Add(Item("\uEF3C", "Pick a colour", () => Do("colour", 0)));
    }
}

/// <summary>Everything that is switched or pulled now and then, in one place.</summary>
public sealed class ControlPage : BarPage
{
    public sealed record Found(bool? Wifi, bool? Bluetooth, int? Light, List<Output> Outputs);
    readonly PadTile _wifi = new("\uE701", "Wi-Fi"), _bluetooth = new("\uE702", "Bluetooth"), _quiet = new("\uE708", "Quiet"), _dark = new("\uE793", "Dark");
    readonly Slide _sound = new() { Margin = new(0, 8, 0, 0) }, _light = new() { Margin = new(0, 8, 0, 0) };
    readonly Settings _settings;
    readonly Lazily _bright;
    Net? _net;
    /// <summary>Shows another panel in its place: "network" or "sound".</summary>
    public Action<string> Open { get; set; } = _ => { };

    public ControlPage(Settings settings, Found found)
    {
        (_settings, Width) = (settings, 320);
        var tiles = new Grid { ColumnDefinitions = { new(), new() { Width = new(8) }, new() }, RowDefinitions = { new(), new() { Height = new(8) }, new() } };
        foreach (var (t, x, y) in new[] { (_wifi, 0, 0), (_bluetooth, 2, 0), (_quiet, 0, 2), (_dark, 2, 2) }) { Grid.SetColumn(t, x); Grid.SetRow(t, y); tiles.Children.Add(t); }
        // Without Bluetooth, the first one has the whole row.
        if (found.Bluetooth == null) { _bluetooth.Visibility = Visibility.Collapsed; Grid.SetColumnSpan(_wifi, 3); }
        Children.Add(tiles);
        _bright = new(v => Brightness.Set(v), "Brightness");
        _sound.Moved = v => Volume.Set(v);
        _light.Moved = v => _bright.To((int)Math.Round(v * 100));
        Children.Add(_sound);
        if (found.Light is { } l) { _light.Set(l / 100.0, "\uE706"); Children.Add(_light); }

        (_wifi.On, _bluetooth.On, _quiet.On, _dark.On) = (found.Wifi, found.Bluetooth, settings.Quiet, Pc.IsDark());
        _quiet.ToolTip = "Notifications wait in the calendar panel. Calls and alarms still come through.";
        _wifi.Click += (_, _) => Radio(_wifi, RadioKind.Wifi);
        _bluetooth.Click += (_, _) => Radio(_bluetooth, RadioKind.Bluetooth);
        _quiet.Click += (_, _) => { settings.Change(nameof(NockleApp.Settings.Quiet), () => settings.Quiet = !settings.Quiet); _quiet.On = settings.Quiet; };
        _dark.Click += async (_, _) => { bool on = _dark.On != true; _dark.On = on; await Ask("Dark", () => { Pc.Darken(on); return true; }); };

        var more = new StackPanel { Margin = new(0, 8, 0, 0) };
        Button Leads(string glyph, string text, string to)
        {
            var b = Row(Glyph(glyph, 15), Text(text), Glyph("\uE76C", 11, true), () => Open(to));
            System.Windows.Automation.AutomationProperties.SetName(b, text);
            return b;
        }
        if (found.Wifi != null) more.Children.Add(Leads("\uE774", "Networks", "network"));
        if (found.Outputs.Find(o => o.Now) is { } now) more.Children.Add(Leads(now.OnEars ? "\uE7F6" : "\uE7F5", now.Name.Length > 0 ? now.Name : now.Maker, "sound"));
        else (_sound.Visibility) = Visibility.Collapsed;
        Children.Add(more);
    }

    static Found? _last;
    internal static Func<Found> Source { get; set; } = () => new(Radios.IsOn(RadioKind.Wifi), Radios.IsOn(RadioKind.Bluetooth), Brightness.Read(), Volume.Outputs());
    /// <summary>Everything is known before it opens. If that takes too long, it is what was known last.</summary>
    public static async Task<Found> Ready()
    {
        var all = Ask("Switches", Source);
        await Task.WhenAny(all, Task.Delay(_last == null ? 1500 : 300));
        return all is { IsCompletedSuccessfully: true, Result: { } found } ? _last = found : _last ?? new(null, null, null, []);
    }

    async void Radio(PadTile t, RadioKind kind)
    {
        if (t.On is not { } was) return;
        t.On = !was; // answers right away, and is corrected if Windows refuses
        await Ask($"Switching {kind}", () => { Radios.Turn(kind, !was); return true; });
        t.On = await Ask(kind.ToString(), () => Radios.IsOn(kind));
        ShowName();
    }

    /// <summary>The network it is on, instead of only "On".</summary>
    void ShowName()
    {
        if (_wifi.On == null) { _wifi.Be("\uE839", "Cable", _net is { Online: true }, _net is { Online: true } ? "On" : "Not connected"); return; }
        _wifi.Note = _wifi.On == true && _net is { Online: true, Wifi: true } n ? n.Name : null;
    }

    public override void Show(Status s)
    {
        if (s.Sound is { } v) _sound.Set(v.Muted ? 0 : v.Level, BarView.GlyphFor(v));
        if (_net == s.Net) return;
        _net = s.Net;
        ShowName();
    }
}

/// <summary>For what takes a moment to change: while something is being pulled, only the newest value counts.</summary>
sealed class Lazily(Action<int> set, string what)
{
    int _wanted = -1;
    bool _busy;
    public async void To(int v)
    {
        _wanted = v;
        if (_busy) return;
        _busy = true;
        for (int now = -1; now != _wanted;) { now = _wanted; try { await Task.Run(() => set(now)); } catch (Exception ex) { Log.Write($"{what}: {ex.Message}"); } }
        _busy = false;
    }
}

/// <summary>A switch the size of a thumb.</summary>
public sealed class PadTile : Button
{
    readonly Border _disc = new() { Width = 32, Height = 32, CornerRadius = new(16) };
    readonly TextBlock _sign, _name, _state;
    bool? _on;
    string? _note;

    static TextBlock Text(string s, double size, bool strong, string ink) => new() { Text = s, FontSize = size, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, Foreground = Skin.Dock[ink], VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    public PadTile(string glyph, string name)
    {
        Style = (Style)Application.Current.Resources["PanelRow"];
        Background = Skin.Dock["Tile"];
        Padding = new(10, 10, 8, 10);
        (_sign, _name, _state) = (Text(glyph, 15, false, "Text"), Text(name, 13, true, "Text"), Text("", 11.5, false, "Dim"));
        (_sign.FontFamily, _sign.HorizontalAlignment, _sign.TextTrimming) = ((FontFamily)Application.Current.Resources["Icons"], HorizontalAlignment.Center, TextTrimming.None);
        _disc.Child = _sign;
        _state.Margin = new(0, 1, 0, 0);
        System.Windows.Automation.AutomationProperties.SetName(this, name);
        DockPanel.SetDock(_disc, Dock.Left);
        Content = new DockPanel { Children = { _disc, new StackPanel { Margin = new(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _name, _state } } } };
        On = null;
    }

    /// <summary>Null when this PC doesn't have it, or it isn't known yet.</summary>
    public bool? On { get => _on; set { _on = value; Paint(value == true); } }
    /// <summary>Said instead of "On".</summary>
    public string? Note { set { _note = value; Paint(_on == true); } }
    /// <summary>Something else that only shows how it is.</summary>
    public void Be(string glyph, string name, bool lit, string state) { (_sign.Text, _name.Text, _note) = (glyph, name, null); Paint(lit); _state.Text = state; }

    void Paint(bool lit)
    {
        _disc.Background = Skin.Dock[lit ? "Accent" : "CardHover"];
        _sign.Foreground = lit ? Brushes.White : Skin.Dock["Text"];
        _state.Text = _on switch { true => _note ?? "On", false => "Off", _ => "" };
    }
}
