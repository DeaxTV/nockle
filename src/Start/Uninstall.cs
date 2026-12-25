using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace NockleApp;

/// <summary>A line in Windows' list of installed programs.</summary>
/// <param name="Key">Where it is in the registry, to see later whether it is gone.</param>
public sealed record Installed(string Key, string Name, string Location, string Icon, string Command);

public enum How { Store, Own, Beside, Java, Folder, Refused }

/// <summary>What would happen, worked out before anything is touched.</summary>
/// <param name="Folder">Where the program lives, when that is certain. Otherwise empty.</param>
/// <param name="Also">Other apps in Start that go with it.</param>
public sealed record Removal(AppInfo App, How How, string File, string Args, string Folder, Installed? Entry, IReadOnlyList<string> Also, string Why = "");

public enum LeftKind { Program, Data, Shortcut }
public sealed record Left(string Path, LeftKind Kind, long Size);

/// <summary>
/// Works out how an app is removed and what it leaves behind. Never touches Windows' own parts, folders that other programs
/// live in, services or the registry. It only looks: running and moving to the bin is done by <see cref="Uninstaller"/>.
/// </summary>
public sealed class RemovalPlan(IReadOnlyList<string> roots, IReadOnlyList<Installed> installed, IEnumerable<AppInfo> apps)
{
    readonly List<AppInfo> _apps = [.. apps.Where(a => !a.Gone && !AppSearch.IsExtra(a))];

    // ---------- which apps ----------

    static readonly string[] Fixed = ["Microsoft.Windows.", "MicrosoftWindows.", "windows.", "Microsoft.SecHealthUI", "Microsoft.WindowsStore", "Microsoft.DesktopAppInstaller"];

    /// <summary>False for Windows' own parts, which can't or shouldn't be removed.</summary>
    public static bool Allowed(AppInfo a)
    {
        if (a.Id.Contains('!')) return !Fixed.Any(f => a.Id.StartsWith(f, StringComparison.OrdinalIgnoreCase));
        return !AppSearch.IsWindows(a) && !a.Id.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !a.Id.StartsWith(AppList.ExePrefix);
    }

    // ---------- folders ----------

    // Shared by many programs, whoever they are named after.
    static readonly HashSet<string> Shared = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Windows", "Common Files", "Programs", "Packages", "Package Cache", "Temp", "WindowsApps", "ModifiableWindowsApps", "Microsoft Shared", "Microsoft SDKs", "Microsoft Visual Studio", "Windows Kits", "Windows Defender",
        "Windows NT", "Windows Mail", "Windows Media Player", "Windows Security", "WindowsPowerShell", "Internet Explorer", "Reference Assemblies", "MSBuild", "dotnet", "NVIDIA", "NVIDIA Corporation", "Intel", "AMD", "Realtek", "Acer", "ASUS", "Dell", "HP", "Lenovo", "MSI", "Samsung", "Logitech", "Google",
        "Adobe", "Java", "Oracle", "Sun", "Apple", "Mozilla", "Epic Games", "Rockstar Games", "Razer", "Kaspersky Lab", "InstallShield Installation Information", "Installer", "Uninstall Information", "Start Menu", "Desktop", "Documents", "Application Data",
        "regid.1991-06.com.microsoft", "ssh", "npm", "npm-cache", "pip", "Nockle", "CrashDumps", "D3DSCache", "VirtualStore", "History", "ConnectedDevicesPlatform", "Comms", "Publishers",
    };

    // Nothing in these is one program's own, however deep.
    static readonly HashSet<string> Never = new(StringComparer.OrdinalIgnoreCase) { "Microsoft", "Windows Kits", "Common Files", "WindowsApps", "Package Cache", "Packages", "Microsoft Shared", "Microsoft SDKs", "Windows Defender", "Reference Assemblies", "dotnet", "Start Menu" };

    static string Clean(string path)
    {
        path = Regex.Replace(path.Trim().Trim('"'), @""",?-?\d*$|,-?\d+$", "").Trim('"');
        return path.Length > 3 && path[1] == ':' && path[2] == '\\' ? path.TrimEnd('\\') : "";
    }

    static bool Inside(string path, string folder) => folder.Length > 0 && path.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase);
    static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a folder belongs to one program alone, so that it can go. In doubt it can't.</summary>
    /// <param name="mine">The program being removed, which may of course live there.</param>
    public bool Safe(string folder, Installed? mine)
    {
        string path;
        try { path = Path.GetFullPath(folder).TrimEnd('\\'); } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
        if (!Same(path, folder.TrimEnd('\\')) || !Directory.Exists(path)) return false; // no .. or other tricks
        string? root = roots.Where(r => Inside(path, r)).MaxBy(r => r.Length);
        if (root == null || roots.Any(r => Same(r, path) || Inside(r, path)) || Shared.Contains(Path.GetFileName(path))) return false;
        for (string? p = path; p != null && !Same(p, root); p = Path.GetDirectoryName(p))
            if (Never.Contains(Path.GetFileName(p)) || (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) return false; // or a link to somewhere else
        if (Inside(Environment.ProcessPath ?? "", path)) return false;
        foreach (var e in installed)
        {
            if (e.Key == mine?.Key) continue;
            foreach (string at in new[] { Clean(e.Location), Clean(e.Icon), Clean(Split(e.Command).File) })
                if (at != "" && (Same(at, path) || Inside(at, path)) && !(mine != null && Same(e.Name, mine.Name))) return false;
        }
        return true;
    }

    static readonly HashSet<string> Inner = new(StringComparer.OrdinalIgnoreCase) { "bin", "app", "application", "x64", "x86", "win64", "win32", "win-x64", "binaries", "program", "current", "cef" };

    /// <summary>The program's own folder, seen from its exe.</summary>
    static string FolderOf(string target)
    {
        string dir = Path.GetDirectoryName(target) ?? "";
        while (Inner.Contains(Path.GetFileName(dir))) dir = Path.GetDirectoryName(dir) ?? "";
        return dir;
    }

    // ---------- names ----------

    /// <summary>Without version, bits and brackets: "Python 3.10.11 (64-bit)" and "Microsoft OneDrive" become "python 3.10.11" and "onedrive".</summary>
    public static string Plain(string name)
    {
        string s = Regex.Replace(AppSearch.Fold(name), @"\([^)]*\)|\b(x64|x86|64-bit|32-bit)\b", " ");
        s = Regex.Replace(s, @"\s+", " ").Trim(' ', '-');
        return s.StartsWith("microsoft ") ? s[10..] : s;
    }

    static bool SameApp(string entry, string app)
    {
        (entry, app) = (Plain(entry), Plain(app));
        return app.Length >= 3 && (entry == app || entry.StartsWith(app) && Regex.IsMatch(entry[app.Length..], @"^[\s.\-]*v?\d[\d.]*$"));
    }

    // ---------- finding out how ----------

    /// <summary>The program to run and what to tell it. Many entries forget the quotes.</summary>
    public static (string File, string Args) Split(string command)
    {
        command = Environment.ExpandEnvironmentVariables(command.Trim());
        if (command.StartsWith('"'))
        {
            int end = command.IndexOf('"', 1);
            return end < 0 ? ("", "") : (command[1..end], command[(end + 1)..].Trim());
        }
        var ends = Regex.Matches(command, @"\.exe(?=\s|$)", RegexOptions.IgnoreCase).Select(m => m.Index + 4).ToList();
        // "winget uninstall ..." and "MsiExec /X{...}"
        if (ends.Count == 0) return command.Split(' ', 2) is [var word, var rest] && Named(word + ".exe") is { Length: > 0 } full ? (full, rest.Trim()) : ("", "");
        int at = ends.FirstOrDefault(e => File.Exists(command[..e]), ends[0]);
        return (Named(command[..at]) is { Length: > 0 } known ? known : command[..at], command[at..].Trim());
    }

    /// <summary>Where a program is that is only called by its name, or "". Only Windows' own places count.</summary>
    static string Named(string file)
    {
        if (!Regex.IsMatch(file, @"^[\w.\-]+$")) return "";
        foreach (string dir in new[] { Environment.SystemDirectory, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps") })
            if (File.Exists(Path.Combine(dir, file))) return Path.Combine(dir, file);
        return "";
    }

    /// <summary>
    /// A program's folder on any drive, to find its uninstaller. Not a place where all kinds of things lie side by side, such as Downloads.
    /// What may be thrown away is up to <see cref="Safe"/> alone.
    /// </summary>
    bool IsHome(string dir)
    {
        string you = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), up = Path.GetDirectoryName(dir) ?? "";
        return up != "" && !Same(dir, you) && !Same(up, you) && !Same(dir, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)) && !Same(dir, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments))
            && !Shared.Contains(Path.GetFileName(dir)) && !dir.Contains(@"\Package Cache\", StringComparison.OrdinalIgnoreCase) && !roots.Any(r => Same(r, dir) || Inside(r, dir)) && !Inside(dir + "\\", Environment.GetFolderPath(Environment.SpecialFolder.Windows));
    }

    Installed? Find(AppInfo a)
    {
        if (Regex.Match(a.Id, @"^steam://rungameid/(\d+)$") is { Success: true } game) return installed.FirstOrDefault(e => e.Command.EndsWith("steam://uninstall/" + game.Groups[1].Value));
        // The name says it best: several entries can point into the same folder.
        if (installed.FirstOrDefault(e => SameApp(e.Name, a.Name)) is { } named) return named;
        string t = a.Target;
        // An entry that says where it lives counts for nothing else, or everything installed by Steam would look like Steam.
        IEnumerable<string> Homes(Installed e) => Clean(e.Location) is { Length: > 0 } l ? [l] : new[] { Clean(e.Icon), Clean(Split(e.Command).File) }.Where(f => f != "").Select(f => Path.GetDirectoryName(f) ?? "");
        var near = installed.SelectMany(e => Homes(e).Where(d => IsHome(d) && Inside(t, d)).Select(d => (Entry: e, d.Length))).OrderByDescending(x => x.Length).Select(x => x.Entry).FirstOrDefault();
        return near;
    }

    /// <param name="arguments">What the app's shortcut says after the program.</param>
    public Removal For(AppInfo a, string arguments = "")
    {
        Removal No(string why) => new(a, How.Refused, "", "", "", null, [], why);
        if (!Allowed(a)) return No("It is part of Windows.");
        if (a.Id.Contains('!'))
        {
            string family = a.Id[..a.Id.IndexOf('!')];
            return Regex.IsMatch(family, @"^[\w.\-]+_[a-z0-9]{13}$") ? new(a, How.Store, family, "", "", null, []) : No("Windows doesn't say how it was installed.");
        }
        // These run inside Java. Removing what the shortcut points to would remove Java.
        if (Same(Path.GetFileName(a.Target), "javaws.exe"))
            return Regex.Match(arguments, @"https?://[^\s""]+?\.jnlp") is { Success: true } m ? new(a, How.Java, a.Target, m.Value, "", null, []) : No("It runs inside Java. Remove it under \"Configure Java\".");

        var entry = Find(a) ?? _apps.Where(x => x.Id != a.Id && a.Target != "" && Same(Path.GetDirectoryName(x.Target) ?? "", Path.GetDirectoryName(a.Target) ?? "")).Select(Find).FirstOrDefault(e => e != null);
        string home = "";
        if (a.Target.Length > 3 && a.Target[1] == ':')
        {
            home = FolderOf(a.Target);
            if (entry != null && Clean(entry.Location) is { Length: > 0 } l && Inside(a.Target, l)) home = l;
        }
        List<string> also = home == "" ? [] : [.. _apps.Where(x => x.Id != a.Id && !Same(x.Name, a.Name) && Inside(x.Target, home)).Select(x => x.Name).Distinct().Order(StringComparer.CurrentCulture)];
        string folder = home != "" && Safe(home, entry) ? home : "";
        if (entry != null)
        {
            var (file, args) = Split(entry.Command);
            if (Same(Path.GetFileName(file), "msiexec.exe"))
            {
                file = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
                if (!args.Contains("REMOVE=", StringComparison.OrdinalIgnoreCase)) args = Regex.Replace(args, @"^/I\s*(?=\{)", "/X", RegexOptions.IgnoreCase);
            }
            if (File.Exists(file)) return new(a, How.Own, file, args, folder, entry, also);
        }
        // Not in Windows' list, but it may have brought an uninstaller along.
        foreach (string dir in new[] { Path.GetDirectoryName(a.Target) ?? "", home }.Where(d => d != "" && IsHome(d)).Distinct())
            if (Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.exe").Where(f => Regex.IsMatch(Path.GetFileName(f), @"^(unins\d+|uninst|uninstall.*)\.exe$", RegexOptions.IgnoreCase)).ToList() is [var only])
                return new(a, How.Beside, only, "", folder, entry, also);
        if (folder != "") return new(a, How.Folder, "", "", folder, entry, also);
        return No(home == "" ? "Windows doesn't say how it was installed." : "I couldn't find an uninstaller for it.");
    }

    // ---------- what is left ----------

    public sealed record Link(string File, string Target, string Args);

    /// <summary>What is still there. Data only counts when the folder has exactly the app's name.</summary>
    /// <param name="linkRoots">The Start menu and desktop folders themselves, which stay.</param>
    public List<Left> Leftovers(Removal r, IEnumerable<Link> links, IReadOnlyList<string> linkRoots)
    {
        var found = new List<Left>();
        void Add(string path, LeftKind kind)
        {
            if (!found.Any(f => Same(f.Path, path) || Inside(path, f.Path))) found.Add(new(path, kind, Size(path)));
        }
        if (r.How != How.Store && r.Folder != "" && Safe(r.Folder, r.Entry)) Add(r.Folder, LeftKind.Program);

        var names = new[] { Plain(r.App.Name), r.Entry == null ? "" : Regex.Replace(Plain(r.Entry.Name), @"[\s\-]+v?\d+(\.\d+)+$", "") }
            .Select(n => n.Replace(" ", "")).Where(n => n.Length >= 4).ToHashSet();
        if (r.How != How.Java)
            foreach (string root in roots.Where(Directory.Exists))
                foreach (string dir in Directory.EnumerateDirectories(root, "*", new EnumerationOptions { IgnoreInaccessible = true }))
                {
                    string n = AppSearch.Fold(Path.GetFileName(dir)).Replace(" ", "");
                    if ((names.Contains(n) || n.EndsWith("-updater") && names.Contains(n[..^8])) && Safe(dir, r.Entry) && !_apps.Any(a => a.Id != r.App.Id && !r.Also.Contains(a.Name) && Inside(a.Target, dir))) Add(dir, LeftKind.Data);
                }

        var mine = links.Where(l => r.How == How.Java ? l.Args.Contains(r.Args) : r.Folder != "" && Inside(l.Target, r.Folder) || r.App.Target.Length > 3 && Same(l.Target, r.App.Target) && !File.Exists(l.Target)).Select(l => l.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string f in mine)
        {
            string dir = Path.GetDirectoryName(f)!;
            bool all = !linkRoots.Any(x => Same(x, dir)) && linkRoots.Any(x => Inside(dir, x)) && !Directory.EnumerateDirectories(dir).Any() && Directory.EnumerateFiles(dir).All(x => mine.Contains(x) || Same(Path.GetFileName(x), "desktop.ini"));
            Add(all ? dir : f, LeftKind.Shortcut);
        }
        return [.. found.OrderBy(f => f.Kind)];
    }

    static long Size(string path)
    {
        if (File.Exists(path)) return new FileInfo(path).Length;
        long sum = 0;
        var clock = Stopwatch.StartNew();
        try
        {
            foreach (var f in new DirectoryInfo(path).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            {
                sum += f.Length;
                if (clock.ElapsedMilliseconds > 4000) break;
            }
        }
        catch (IOException) { }
        return sum;
    }
}

/// <summary>Does what the plan says, on this PC.</summary>
public static class Uninstaller
{
    static string Of(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
    static readonly string Local = Of(Environment.SpecialFolder.LocalApplicationData);
    public static readonly string[] Roots = [.. new[] { Of(Environment.SpecialFolder.ProgramFiles), Of(Environment.SpecialFolder.ProgramFilesX86), Path.Combine(Local, "Programs"), Local, Local + "Low", Of(Environment.SpecialFolder.ApplicationData), Of(Environment.SpecialFolder.CommonApplicationData) }.Where(r => r.Length > 3).Distinct()];
    static readonly string[] LinkRoots = [Of(Environment.SpecialFolder.Programs), Of(Environment.SpecialFolder.CommonPrograms), Of(Environment.SpecialFolder.StartMenu), Of(Environment.SpecialFolder.CommonStartMenu), Of(Environment.SpecialFolder.DesktopDirectory), Of(Environment.SpecialFolder.CommonDesktopDirectory)];

    const string List = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    static readonly (string Name, RegistryHive Hive, RegistryView View)[] Places = [("user", RegistryHive.CurrentUser, RegistryView.Registry64), ("all", RegistryHive.LocalMachine, RegistryView.Registry64), ("all32", RegistryHive.LocalMachine, RegistryView.Registry32)];

    public static List<Installed> Read()
    {
        var found = new List<Installed>();
        foreach (var (name, hive, view) in Places)
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var list = root.OpenSubKey(List);
            foreach (string k in list?.GetSubKeyNames() ?? [])
            {
                using var e = list!.OpenSubKey(k);
                string S(string v) => e?.GetValue(v) as string ?? "";
                if (S("DisplayName") == "" || S("UninstallString") == "" || e!.GetValue("SystemComponent") is 1 || S("ParentKeyName") != "") continue;
                found.Add(new(name + "|" + k, S("DisplayName"), S("InstallLocation"), S("DisplayIcon"), S("UninstallString")));
            }
        }
        return found;
    }

    static bool StillListed(Installed e)
    {
        string[] at = e.Key.Split('|', 2);
        var (_, hive, view) = Places.First(p => p.Name == at[0]);
        using var root = RegistryKey.OpenBaseKey(hive, view);
        using var key = root.OpenSubKey(List + "\\" + at[1]);
        return key?.GetValue("DisplayName") != null;
    }

    /// <summary>For moving files, which can take long and may ask something.</summary>
    static Task<T> Sta<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var t = new Thread(() => { try { done.SetResult(work()); } catch (Exception ex) { done.SetException(ex); } }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA); // the shell insists
        t.Start();
        return done.Task;
    }

    public static Task<Removal> Plan(AppInfo a, AppList apps) => ShellThread.Run(() =>
    {
        string args = "";
        if (a.Target.EndsWith("javaws.exe", StringComparison.OrdinalIgnoreCase)) args = ShellThread.Shell().NameSpace("shell:AppsFolder").ParseName(a.Id)?.ExtendedProperty("System.Link.Arguments") as string ?? "";
        return new RemovalPlan(Roots, Read(), apps.All).For(a, args);
    });

    internal static List<RemovalPlan.Link> Links() => ShellThread.Run(ReadLinks).Result;
    static List<RemovalPlan.Link> ReadLinks()
    {
        var found = new List<RemovalPlan.Link>();
        dynamic shell = ShellThread.Shell();
        foreach (string file in LinkRoots.Where(Directory.Exists).SelectMany(r => Directory.EnumerateFiles(r, "*.lnk", new EnumerationOptions { RecurseSubdirectories = !r.EndsWith("Desktop", StringComparison.OrdinalIgnoreCase), IgnoreInaccessible = true })).Distinct(StringComparer.OrdinalIgnoreCase))
            try
            {
                dynamic? item = shell.NameSpace(Path.GetDirectoryName(file))?.ParseName(Path.GetFileName(file));
                if (item != null) found.Add(new(file, item.ExtendedProperty("System.Link.TargetParsingPath") as string ?? "", item.ExtendedProperty("System.Link.Arguments") as string ?? ""));
            }
            catch (COMException) { }
        return found;
    }

    public static Task<List<Left>> Leftovers(Removal r, AppList apps) => ShellThread.Run(() => new RemovalPlan(Roots, Read(), apps.All).Leftovers(r, ReadLinks(), LinkRoots));

    /// <summary>Whether it is gone, as far as Windows or the disk can tell.</summary>
    public static bool Gone(Removal r) => r.How switch
    {
        How.Own => !StillListed(r.Entry!) || r.App.Target.Length > 3 && r.App.Target[1] == ':' && !File.Exists(r.App.Target) && !File.Exists(r.File),
        How.Beside => !File.Exists(r.App.Target),
        How.Folder => !Directory.Exists(r.Folder),
        _ => false,
    };

    /// <summary>Starts its uninstaller and waits. False if it stopped and the app is still there.</summary>
    /// <param name="programs">Told which programs belong to it, so that their windows can stay in front. Says whether something else still asks, which counts for ten minutes.</param>
    public static async Task<bool> Run(Removal r, CancellationToken stop, Func<int[], bool>? programs = null)
    {
        try
        {
            if (r.How == How.Store)
            {
                var i = new ProcessStartInfo("powershell.exe") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true };
                foreach (string s in new[] { "-NoProfile", "-NonInteractive", "-Command", "$ErrorActionPreference='Stop'; $p = Get-AppxPackage | ? PackageFamilyName -eq $env:NOCKLE_FAMILY; if (!$p) { exit 0 }; $p | Remove-AppxPackage; if (Get-AppxPackage | ? PackageFamilyName -eq $env:NOCKLE_FAMILY) { exit 2 }" }) i.ArgumentList.Add(s);
                i.Environment["NOCKLE_FAMILY"] = r.File;
                return await Quiet(i, stop);
            }
            if (r.How == How.Java)
            {
                var i = new ProcessStartInfo(r.File) { UseShellExecute = false };
                i.ArgumentList.Add("-uninstall");
                i.ArgumentList.Add(r.Args);
                return await Quiet(i, stop);
            }
            using var p = Process.Start(new ProcessStartInfo(r.File, r.Args) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(r.File) });
            // Most uninstallers copy themselves elsewhere, start that copy and stop, so everything they start counts too.
            var family = new HashSet<int>();
            if (p != null) family.Add(p.Id);
            var since = Stopwatch.StartNew();
            for (int calm = 0, n = 0; calm < 12; n++)
            {
                bool asks = programs?.Invoke([.. family]) == true && since.Elapsed.TotalMinutes < 10;
                await Task.Delay(n < 20 ? 200 : 400, stop);
                if (n < 20 && n % 2 == 0) { await Task.Run(() => AnyAlive(family)); continue; }
                if (await Task.Run(() => Gone(r))) { await Task.Delay(1500, stop); return true; }
                calm = await Task.Run(() => AnyAlive(family)) || asks ? 0 : calm + 1;
            }
            return false;
        }
        catch (Win32Exception ex) { Log.Write($"Uninstall {r.App.Name}: {ex.Message}"); return false; } // also when you say no to Windows' question
    }

    static async Task<bool> Quiet(ProcessStartInfo i, CancellationToken stop)
    {
        using var p = Process.Start(i)!;
        var said = i.RedirectStandardError ? p.StandardError.ReadToEndAsync(stop) : Task.FromResult("");
        await p.WaitForExitAsync(stop);
        if (p.ExitCode != 0) Log.Write($"Uninstall: code {p.ExitCode} {(await said).Trim().Split('\n')[0]}");
        return p.ExitCode == 0;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PROCESSENTRY32 { public int Size, Usage, Id; public IntPtr Heap; public int Module, Threads, Parent, Priority, Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string File; }
    [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint what, int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr s, ref PROCESSENTRY32 e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr s, ref PROCESSENTRY32 e);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    /// <summary>Adds the children that came since the last look. True while any of the family runs.</summary>
    internal static bool AnyAlive(HashSet<int> family)
    {
        IntPtr s = CreateToolhelp32Snapshot(2, 0);
        if (s == -1) return false;
        var now = new List<(int Id, int Parent)>();
        var e = new PROCESSENTRY32 { Size = Marshal.SizeOf<PROCESSENTRY32>() };
        for (bool more = Process32FirstW(s, ref e); more; more = Process32NextW(s, ref e)) now.Add((e.Id, e.Parent));
        CloseHandle(s);
        while (now.Count(p => family.Contains(p.Parent) && family.Add(p.Id)) > 0) { }
        return now.Any(p => family.Contains(p.Id));
    }

    /// <summary>Programs that still run from a folder. Their files can't be moved.</summary>
    public static List<string> RunningIn(string folder)
    {
        var found = new List<string>();
        foreach (var p in Process.GetProcesses())
            using (p)
                try { if (p.MainModule?.FileName is { } f && f.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase)) found.Add(p.ProcessName); }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
        return [.. found.Distinct()];
    }

    /// <summary>To the Recycle Bin. Windows asks by itself when it needs an administrator, or when something doesn't fit in the bin.</summary>
    public static Task<bool> Bin(IntPtr window, IEnumerable<string> paths) => Sta(() => { string[] there = [.. paths.Where(Path.Exists)]; return there.Length == 0 || RecycleBin.Add(window, there) && !there.Any(Path.Exists); });
}
