using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using NockleApp;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

// The setup, which is also what removes Nockle again. It is made for the .NET Framework that is part of Windows,
// so it runs before anything is installed. Nockle itself comes packed inside, together with the .NET it needs.
namespace NockleSetup
{
    /// <summary>Something went wrong that the person can read and act on.</summary>
    public sealed class Trouble : Exception { public Trouble(string text) : base(text) { } }

    public static class Work
    {
        static string Local { get { return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); } }
        public static readonly string Folder = Path.Combine(Local, "Programs", "Nockle"), Data = Path.Combine(Local, "Nockle");
        static readonly string Exe = Path.Combine(Folder, "Nockle.exe"), Link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Nockle.lnk");
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Nockle", Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public static string Version { get { return Assembly.GetExecutingAssembly().GetName().Version.ToString(3); } }

        /// <summary>The version that is installed, or null.</summary>
        public static string Installed()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(Key)) return File.Exists(Exe) && k != null ? k.GetValue("DisplayVersion") as string : null;
        }

        /// <summary>Why it can't run here, or null.</summary>
        public static string Unfit()
        {
            using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                int build;
                if (!Environment.Is64BitOperatingSystem || k == null || !int.TryParse(k.GetValue("CurrentBuild") as string, out build) || build < 19041) return "Nockle needs Windows 11, or a 64-bit Windows 10 from 2020 or later.";
            }
            return null;
        }

        // ---------- installing and updating ----------

        /// <summary>Puts everything into a new folder first and swaps it in at the end, so that a failure leaves what was there.</summary>
        public static void Install(Action<double> at)
        {
            string fresh = Folder + ".new", old = Folder + ".old";
            Erase(fresh);
            Erase(old);
            if (new DriveInfo(Path.GetPathRoot(Folder)).AvailableFreeSpace < 400L << 20) throw new Trouble("There isn't enough free space. Nockle needs about 400 MB while it installs.");
            Unpack(fresh, at);
            bool was = Quit();
            bool moved = false;
            try
            {
                if (Directory.Exists(Folder)) { Move(Folder, old); moved = true; }
                Move(fresh, Folder);
            }
            catch
            {
                if (moved && !Directory.Exists(Folder)) Move(old, Folder);
                if (was && File.Exists(Exe)) Start();
                try { Erase(fresh); } catch (Trouble) { }
                throw;
            }
            Register();
            try { Erase(old); } catch (Trouble) { } // the next update clears it away
            at(1);
        }

        static void Unpack(string to, Action<double> at)
        {
            byte[] all;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Nockle.pack"))
            {
                if (s == null) throw new Trouble("This file only removes Nockle. To install it, use the setup.");
                var r = new BinaryReader(s);
                byte[] mark = r.ReadBytes(32);
                all = new byte[r.ReadInt32()];
                int parts = r.ReadInt32(), done = 0;
                IntPtr h;
                if (!CreateDecompressor(5, IntPtr.Zero, out h)) throw new Win32Exception();
                try
                {
                    for (int i = 0; i < parts; i++)
                    {
                        int size = r.ReadInt32();
                        byte[] packed = r.ReadBytes(r.ReadInt32()), plain = new byte[size];
                        IntPtr got;
                        if (!Decompress(h, packed, (IntPtr)packed.Length, plain, (IntPtr)size, out got) || got.ToInt64() != size) throw new Trouble("This setup file is damaged. Please download it again.");
                        Buffer.BlockCopy(plain, 0, all, done, size);
                        done += size;
                        at(0.6 * done / all.Length);
                    }
                }
                finally { CloseDecompressor(h); }
                using (var sha = SHA256.Create()) if (!sha.ComputeHash(all).SequenceEqual(mark)) throw new Trouble("This setup file is damaged. Please download it again.");
            }
            string root = Path.GetFullPath(to) + "\\";
            var files = new BinaryReader(new MemoryStream(all, false));
            for (string name; (name = files.ReadString()).Length > 0;)
            {
                string file = Path.GetFullPath(root + name);
                if (!file.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new Trouble("This setup file is damaged. Please download it again.");
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllBytes(file, files.ReadBytes(files.ReadInt32()));
                at(0.6 + 0.35 * files.BaseStream.Position / all.Length);
            }
        }

        static void Register()
        {
            string remove = Path.Combine(Folder, "Remove.exe");
            using (var k = Registry.CurrentUser.CreateSubKey(Key))
            {
                k.SetValue("DisplayName", "Nockle");
                k.SetValue("DisplayVersion", Version);
                k.SetValue("DisplayIcon", Exe);
                k.SetValue("InstallLocation", Folder);
                k.SetValue("UninstallString", "\"" + remove + "\" --remove");
                k.SetValue("QuietUninstallString", "\"" + remove + "\" --remove --quiet");
                k.SetValue("EstimatedSize", (int)(new DirectoryInfo(Folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) >> 10), RegistryValueKind.DWord);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
            var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            var link = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { Link });
            foreach (var p in new[] { new[] { "TargetPath", Exe }, new[] { "WorkingDirectory", Folder }, new[] { "Description", "Nockle" } }) link.GetType().InvokeMember(p[0], BindingFlags.SetProperty, null, link, new object[] { p[1] });
            link.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
        }

        /// <summary>Through the desktop, so that it never gets the rights of an administrator from this program.</summary>
        public static void Start() { using (Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Exe + "\"") { UseShellExecute = false })) { } }

        /// <summary>Notes, shelf and settings from before are here, so there is nothing to ask.</summary>
        public static bool Known { get { return File.Exists(Path.Combine(Data, "settings.json")); } }

        /// <summary>Leaves what was picked for Nockle's first start.</summary>
        public static void Keep(Parts picked)
        {
            Directory.CreateDirectory(Data);
            File.WriteAllText(Path.Combine(Data, Parts.FileName), picked.ToString());
        }

        // ---------- removing ----------

        public static void Remove(bool dataToo)
        {
            Quit();
            using (var k = Registry.CurrentUser.OpenSubKey(Run, true))
                if (k != null && (k.GetValue("Nockle") as string ?? "").IndexOf(Folder + "\\", StringComparison.OrdinalIgnoreCase) >= 0) k.DeleteValue("Nockle", false);
            if (File.Exists(Exe)) Erase(Folder);
            Erase(Folder + ".old");
            Erase(Folder + ".new");
            if (File.Exists(Link)) File.Delete(Link);
            Registry.CurrentUser.DeleteSubKeyTree(Key, false);
            // Nockle puts the taskbar back when it quits. This is for the case that it could not.
            IntPtr bar = FindWindowW("Shell_TrayWnd", null);
            if (bar != IntPtr.Zero && !IsWindowVisible(bar)) ShowWindow(bar, 8);
            if (dataToo && Directory.Exists(Data)) ToBin(Data);
        }

        static void ToBin(string folder)
        {
            var op = new FILEOP { What = 3, From = folder + "\0\0", Flags = 0x40 | 0x10 | 0x4 | 0x400 }; // DELETE; ALLOWUNDO, NOCONFIRMATION, SILENT, NOERRORUI
            if (SHFileOperationW(ref op) != 0 || Directory.Exists(folder)) throw new Trouble("Nockle is removed, but your notes and settings couldn't be moved to the Recycle Bin. They are in " + folder);
        }

        // ---------- the running one ----------

        /// <summary>Asks Nockle to leave properly, which puts the taskbar back, and waits for it. True when one was running.</summary>
        static bool Quit()
        {
            EventWaitHandle leave;
            bool was = EventWaitHandle.TryOpenExisting("NockleApp.Quit", out leave);
            if (was) using (leave) leave.Set();
            bool ended = false;
            for (var since = Stopwatch.StartNew(); ; Thread.Sleep(100))
            {
                Mutex one;
                bool up = Mutex.TryOpenExisting("NockleApp.SingleInstance", out one);
                if (up) one.Dispose();
                if (!up && !Process.GetProcessesByName("Nockle").Any(Ours)) return was;
                if (!ended && since.ElapsedMilliseconds > 9000) { ended = true; End(); }
                if (since.ElapsedMilliseconds > 18000) throw new Trouble("Nockle is still running. Right-click it, choose \"Quit Nockle\", then try again.");
            }
        }
        /// <summary>It doesn't answer. Only the one that was started first: the other is its guard, which then puts the taskbar back and leaves by itself.</summary>
        static void End()
        {
            var first = Process.GetProcessesByName("Nockle").Where(p => { try { return p.MainModule.FileName.StartsWith(Folder + "\\", StringComparison.OrdinalIgnoreCase); } catch (Win32Exception) { return false; } catch (InvalidOperationException) { return false; } }).OrderBy(p => p.StartTime).FirstOrDefault();
            if (first == null) return;
            try { first.Kill(); } catch (Win32Exception) { } catch (InvalidOperationException) { }
        }
        static bool Ours(Process p)
        {
            try { return p.MainModule.FileName.StartsWith(Folder + "\\", StringComparison.OrdinalIgnoreCase); }
            catch (Win32Exception) { return false; }
            catch (InvalidOperationException) { return false; } // it just ended
            finally { p.Dispose(); }
        }

        // A virus scanner may still be reading a file that was just written.
        static void Move(string from, string to) { Patiently(() => Directory.Move(from, to)); }
        static void Erase(string folder) { if (Directory.Exists(folder)) Patiently(() => Directory.Delete(folder, true)); }
        static void Patiently(Action what)
        {
            for (int i = 0; ; i++)
                try { what(); return; }
                catch (DirectoryNotFoundException) { return; }
                catch (Exception e)
                {
                    if (!(e is IOException || e is UnauthorizedAccessException)) throw;
                    if (i >= 24) throw new Trouble("Some of Nockle's files are still in use. Close other programs, then try again.");
                    Thread.Sleep(250);
                }
        }

        [DllImport("cabinet.dll", SetLastError = true)] static extern bool CreateDecompressor(uint how, IntPtr routines, out IntPtr h);
        [DllImport("cabinet.dll", SetLastError = true)] static extern bool Decompress(IntPtr h, byte[] from, IntPtr n, byte[] to, IntPtr room, out IntPtr got);
        [DllImport("cabinet.dll")] static extern bool CloseDecompressor(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowW(string cls, string name);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int how);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct FILEOP { public IntPtr Window; public uint What; public string From, To; public ushort Flags; [MarshalAs(UnmanagedType.Bool)] public bool Stopped; public IntPtr Names; public string Title; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperationW(ref FILEOP op);
    }

    /// <summary>One card, in the look of the notch. It is large while you pick the parts, and small for everything else.</summary>
    public sealed class Card : Window
    {
        readonly StackPanel _page = new StackPanel();
        readonly Border _card;
        Parts _parts; // null when there is nothing to pick
        bool _busy, _leaving;

        static Brush White(byte a) { var b = new SolidColorBrush(Color.FromArgb(a, 255, 255, 255)); b.Freeze(); return b; }

        public Card(bool remove)
        {
            Title = remove ? "Remove Nockle" : "Nockle Setup";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanMinimize;
            AllowsTransparency = true;
            Topmost = true; // see Front
            Background = Brushes.Transparent;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            // The window is as large as the card ever gets, and what is around the card lets clicks through.
            double wide = remove ? 480 : 960, high = remove ? 440 : 560, fits = Math.Min(1, Math.Min(SystemParameters.WorkArea.Width / wide, SystemParameters.WorkArea.Height / high));
            Width = wide * fits;
            Height = high * fits;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            Icon = Picture(32);
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            var cross = new TextBlock { Text = "\uE711", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12, Foreground = White(0x90), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var close = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Background = White(1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(14), Child = cross, Cursor = Cursors.Hand };
            System.Windows.Automation.AutomationProperties.SetName(close, "Close");
            close.MouseEnter += (s, e) => close.Background = White(0x20);
            close.MouseLeave += (s, e) => close.Background = White(1);
            close.MouseLeftButtonDown += (s, e) => e.Handled = true;
            close.MouseLeftButtonUp += (s, e) => Leave();
            Content = _card = new Border
            {
                Width = 440, Height = 400, LayoutTransform = new ScaleTransform(fits, fits), CornerRadius = new CornerRadius(30), Background = Brushes.Black, BorderBrush = White(0x38), BorderThickness = new Thickness(1),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 26, ShadowDepth = 5, Direction = 270, Opacity = 0.4 },
                Child = new Grid { ClipToBounds = true, Children = { _page, close } },
            };
            MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
            KeyDown += (s, e) => { if (e.Key == Key.Escape) Leave(); };
            Closing += (s, e) => e.Cancel = _busy; // in the middle of it, there is nothing to go back to
            Loaded += (s, e) =>
            {
                Opacity = 0;
                BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)));
                Later(700, () => { if (_leaving) return; Opacity = 1; BeginAnimation(OpacityProperty, null); }); // seen even if the animation never ran
                Front();
            };
            if (remove) AskRemove(); else AskInstall();
        }

        static void Later(int ms, Action what)
        {
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (s, e) => { t.Stop(); what(); };
            t.Start();
        }

        /// <summary>
        /// Windows often refuses the front to a program that was started from a browser or from its settings, and then the window
        /// opens behind the others. Being above all of them is allowed, if it is so from the beginning. It also comes back from a screen that is gone.
        /// </summary>
        public void Front()
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            RECT r;
            if (GetWindowRect(h, out r))
            {
                int w = r.Right - r.Left, high = r.Bottom - r.Top, x = r.Left + w / 2, y = r.Top + high / 2;
                if (MonitorFromPoint(new POINT { X = x, Y = y }, 0) == IntPtr.Zero)
                    SetWindowPos(h, IntPtr.Zero, (GetSystemMetrics(0) - w) / 2, (GetSystemMetrics(1) - high) / 2, 0, 0, 0x15); // the main screen; NOSIZE, NOZORDER, NOACTIVATE
            }
            Topmost = true;
            Activate();
            Later(1500, Down);
        }

        /// <summary>An ordinary window again, but only once it has the focus. Without it, it would fall behind the one in front.</summary>
        void Down()
        {
            if (!IsVisible) return;
            if (GetForegroundWindow() == new System.Windows.Interop.WindowInteropHelper(this).Handle) Topmost = false;
            else Later(500, Down);
        }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        struct RECT { public int Left, Top, Right, Bottom; }
        struct POINT { public int X, Y; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, uint otherwise);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int high, uint how);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int what);

        void Leave()
        {
            if (_busy) return;
            _leaving = true;
            var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(180));
            a.Completed += (s, e) => Close();
            BeginAnimation(OpacityProperty, a);
        }

        /// <summary>The icon, from the size that is nearest above.</summary>
        static BitmapSource Picture(int size)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Nockle.ico"))
                return BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.Where(f => f.PixelWidth >= size).OrderBy(f => f.PixelWidth).First();
        }

        // ---------- pages ----------

        void Show(string title, string line, params UIElement[] rest)
        {
            Turn(440, 400, 58); // from the top, so that the icon stays where it is
            var icon = new Image { Source = Picture(256), Width = 92, Height = 92 };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            _page.Children.Add(icon);
            _page.Children.Add(new TextBlock { Text = title, FontSize = 25, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 0) });
            _page.Children.Add(new TextBlock { Text = line, FontSize = 14.5, Foreground = White(0xB0), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 376, Margin = new Thickness(0, 7, 0, 0) });
            foreach (var r in rest) _page.Children.Add(r);
        }

        /// <summary>A new page, and the card grows or shrinks to its size.</summary>
        void Turn(double wide, double high, double top)
        {
            _page.Children.Clear();
            _page.Margin = new Thickness(0, top, 0, 0);
            if (_card.Width == wide || !IsLoaded) { _card.Width = wide; _card.Height = high; return; }
            PartsPage.Glide(_card, WidthProperty, wide, 420, false);
            PartsPage.Glide(_card, HeightProperty, high, 420, false);
            _page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(420)));
        }

        /// <summary>Somebody new picks what Nockle is to have.</summary>
        void Pick()
        {
            Turn(920, 520, 34);
            if (_parts == null) _parts = new Parts();
            var go = Press("Install", true, Install);
            Action any = () => { go.IsEnabled = _parts.Any; go.Opacity = go.IsEnabled ? 1 : 0.4; };
            any();
            var row = Row(go);
            row.Margin = new Thickness(0, 38, 0, 0);
            _page.Children.Add(new TextBlock { Text = "What would you like?", FontSize = 25, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center });
            _page.Children.Add(new TextBlock { Text = "You can change it at any time in the settings.", FontSize = 14.5, Foreground = White(0xB0), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 5, 0, 32) });
            _page.Children.Add(new PartsPage(_parts, any) { HorizontalAlignment = HorizontalAlignment.Center });
            _page.Children.Add(row);
        }

        static StackPanel Row(params UIElement[] all)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 28, 0, 0) };
            foreach (var x in all) row.Children.Add(x);
            return row;
        }

        static Button Press(string text, bool main, Action does)
        {
            var frame = new FrameworkElementFactory(typeof(Border));
            frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
            frame.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
            var inside = new FrameworkElementFactory(typeof(ContentPresenter));
            inside.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            inside.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            frame.AppendChild(inside);
            var b = new Button { Content = text, FontSize = 14.5, MinWidth = 132, Height = 40, Margin = new Thickness(6, 0, 6, 0), Cursor = Cursors.Hand, IsDefault = main, FocusVisualStyle = null, Background = main ? Brushes.White : White(0x24), Foreground = main ? Brushes.Black : Brushes.White, Template = new ControlTemplate(typeof(Button)) { VisualTree = frame } };
            b.MouseEnter += (s, e) => b.Opacity = 0.86;
            b.MouseLeave += (s, e) => b.Opacity = 1;
            b.Click += (s, e) => does();
            return b;
        }

        void AskInstall()
        {
            string no = Work.Unfit(), had = Work.Installed();
            if (no != null) Show("Nockle", no, Row(Press("Close", true, Leave)));
            else if (had == null && !Work.Known) Pick();
            else if (had == null) Show("Welcome back", "Your notes, shelf and settings are still here.", Row(Press("Install", true, Install)));
            else if (had == Work.Version) Show("Nockle is already here", "Installing it again keeps your notes, shelf and settings.", Row(Press("Install again", true, Install)));
            else if (Newer(had)) Show("A newer Nockle is here", "Version " + had + " is installed. This setup has " + Work.Version + ".", Row(Press("Close", true, Leave)));
            else Show("Update Nockle", "Version " + Work.Version + " replaces " + had + ". Your notes and settings stay.", Row(Press("Update", true, Install)));
        }

        static bool Newer(string had) { Version v; return Version.TryParse(had, out v) && v > new Version(Work.Version); }

        async void Install()
        {
            var fill = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            Show(Work.Installed() == null ? "Installing" : "Updating", "This takes a few seconds.", new Border { Width = 230, Height = 6, CornerRadius = new CornerRadius(3), Background = White(0x28), Margin = new Thickness(0, 45, 0, 17), Child = fill });
            Action<double> at = v => Dispatcher.BeginInvoke(new Action(() => fill.BeginAnimation(WidthProperty, new DoubleAnimation(230 * v, TimeSpan.FromMilliseconds(260)))));
            if (!await Try(() => { Work.Install(at); if (_parts != null) Work.Keep(_parts); }, Install)) return;
            await Task.Delay(450);
            Work.Start(); // its first start goes on from here
            Leave();
        }

        void AskRemove()
        {
            bool too = false;
            var tick = new TextBlock { Text = "\uE73E", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12, Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Hidden };
            var box = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(6), BorderBrush = White(0x80), BorderThickness = new Thickness(1.5), Background = White(1), Child = tick, Margin = new Thickness(0, 0, 10, 0) };
            var frame = new FrameworkElementFactory(typeof(ContentPresenter));
            var ask = new CheckBox { Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 24, 0, 0), Template = new ControlTemplate(typeof(CheckBox)) { VisualTree = frame }, Content = new StackPanel { Orientation = Orientation.Horizontal, Background = White(1), Children = { box, new TextBlock { Text = "Also throw away my notes, shelf and settings", FontSize = 14, Foreground = White(0xD0), VerticalAlignment = VerticalAlignment.Center } } } };
            System.Windows.Automation.AutomationProperties.SetName(ask, "Also throw away my notes, shelf and settings");
            RoutedEventHandler turned = (s, e) => { too = ask.IsChecked == true; tick.Visibility = too ? Visibility.Visible : Visibility.Hidden; box.Background = too ? Brushes.White : White(1); };
            ask.Checked += turned;
            ask.Unchecked += turned;
            if (!Directory.Exists(Work.Data)) ask.Visibility = Visibility.Collapsed;
            var row = Row(Press("Cancel", false, Leave), Press("Remove", true, () => Remove(too)));
            Show("Remove Nockle?", "Your Windows taskbar comes back.", ask, row);
        }

        async void Remove(bool too)
        {
            Show("Removing", "This takes a moment.");
            if (!await Try(() => Work.Remove(too), () => Remove(too))) return;
            if (too) Show("Nockle is gone", "Your notes, shelf and settings are in the Recycle Bin.", Row(Press("Close", true, Leave)));
            else if (!Directory.Exists(Work.Data)) Show("Nockle is gone", "Nothing of it is left.", Row(Press("Close", true, Leave)));
            else Show("Nockle is gone", "Your notes, shelf and settings are still here.", Row(Press("Show them", false, () => Process.Start(Work.Data)), Press("Close", true, Leave)));
        }

        async Task<bool> Try(Action what, Action again)
        {
            _busy = true;
            string why = null;
            try { await Task.Run(what); }
            catch (Trouble t) { why = t.Message; }
            catch (Exception e) { why = "Windows says: " + e.Message; }
            _busy = false;
            if (why == null) return true;
            Show("That didn't work", why, Row(Press("Close", false, Leave), Press("Try again", true, again)));
            return false;
        }
    }

    public static class Program
    {
        /// <summary>--quiet does it without a window and says how it went with its exit code. --remove takes Nockle away.</summary>
        [STAThread]
        public static int Main(string[] a)
        {
            bool remove = a.Contains("--remove"), quiet = a.Contains("--quiet");
            try { return Go(remove, quiet); }
            catch (Exception e)
            {
                Trace(e);
                if (!quiet) Tell("That didn't work. Windows says: " + e.Message, false);
                return 1;
            }
        }

        static int Go(bool remove, bool quiet)
        {
            string self = Assembly.GetExecutingAssembly().Location;
            if (remove && self.StartsWith(Work.Folder + "\\", StringComparison.OrdinalIgnoreCase))
            {
                // It can't delete itself, so a copy outside does the work.
                string copy = Path.Combine(Path.GetTempPath(), "Nockle-remove-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe");
                File.Copy(self, copy);
                AllowSetForegroundWindow(-1);
                using (Process.Start(new ProcessStartInfo(copy, "--remove" + (quiet ? " --quiet" : "")) { UseShellExecute = false })) { }
                return 0;
            }
            int code = 0;
            using (var one = new Mutex(false, "NockleSetup.SingleInstance"))
            {
                bool mine = false;
                for (int i = 0; !mine; i++)
                {
                    // Another one may just be closing.
                    try { mine = one.WaitOne(quiet ? 10000 : 1500); } catch (AbandonedMutexException) { mine = true; }
                    if (mine) break;
                    if (quiet) { code = 3; break; }
                    // The one that is open comes to the front. If it doesn't answer, it is stuck, and there is no other way to get rid of it.
                    if (Call()) break;
                    if (i > 0 || !Tell("Another Nockle setup is open, but it doesn't answer. Close it and go on?", true)) { code = 3; break; }
                    EndOthers();
                }
                if (mine && quiet)
                {
                    try
                    {
                        if (remove) Work.Remove(false);
                        else if (Work.Unfit() != null) code = 2;
                        else { Work.Install(v => { }); Work.Start(); }
                    }
                    catch (Exception e) { code = 1; Trace(e); }
                }
                else if (mine)
                {
                    // Drawn without the graphics card: it is one small card, and it has to be seen on every PC.
                    RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
                    var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                    app.DispatcherUnhandledException += (s, e) => Trace(e.Exception);
                    var card = new Card(remove);
                    using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignal))
                    using (var here = new EventWaitHandle(false, EventResetMode.AutoReset, HereSignal))
                    {
                        var wait = ThreadPool.RegisterWaitForSingleObject(show, (s, late) => card.Dispatcher.BeginInvoke(new Action(() => { card.Front(); here.Set(); })), null, -1, false);
                        app.Run(card);
                        wait.Unregister(null);
                    }
                }
                if (mine) one.ReleaseMutex();
            }
            if (Path.GetFileName(self).StartsWith("Nockle-remove-")) // the copy goes too, a moment after it has ended
                using (Process.Start(new ProcessStartInfo("cmd.exe", "/d /c ping -n 3 127.0.0.1 >nul & del \"" + self + "\"") { UseShellExecute = false, CreateNoWindow = true })) { }
            return code;
        }

        const string ShowSignal = "NockleSetup.Show", HereSignal = "NockleSetup.Here";
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int id);

        /// <summary>Asks the one that is already open to show itself. False if nothing comes back.</summary>
        static bool Call()
        {
            EventWaitHandle show, here;
            if (!EventWaitHandle.TryOpenExisting(ShowSignal, out show)) return false;
            using (show)
            {
                if (!EventWaitHandle.TryOpenExisting(HereSignal, out here)) return false;
                using (here)
                {
                    AllowSetForegroundWindow(-1);
                    show.Set();
                    return here.WaitOne(3000);
                }
            }
        }

        static void EndOthers()
        {
            int me = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcesses())
                using (p)
                    try { if (p.Id != me && p.MainModule.FileVersionInfo.FileDescription == "Nockle Setup") { p.Kill(); p.WaitForExit(3000); } }
                    catch (Win32Exception) { }
                    catch (InvalidOperationException) { } // it just ended
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int MessageBoxW(IntPtr owner, string text, string title, uint how);
        /// <summary>In front of everything. True for "Yes".</summary>
        static bool Tell(string text, bool ask) { return MessageBoxW(IntPtr.Zero, text, "Nockle Setup", (ask ? 4u : 0u) | 0x50000) == 6; } // YESNO; TOPMOST, SETFOREGROUND

        static void Trace(Exception e)
        {
            try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "Nockle-setup.log"), DateTime.Now.ToString("s") + "  " + e + Environment.NewLine); }
            catch (IOException) { }
        }
    }
}
