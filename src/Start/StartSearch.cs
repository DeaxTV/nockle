using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace NockleApp;

/// <summary>Works out sums like "45*12" or "200 + 15%".</summary>
public static class Sum
{
    /// <returns>The sum written neatly, the answer to read and the answer to copy. Null when it isn't a whole sum.</returns>
    public static (string Asked, string Answer, string Copy)? Of(string typed, CultureInfo? culture = null)
    {
        var c = culture ?? CultureInfo.CurrentCulture;
        string s = typed.Trim().TrimEnd('=').Trim();
        if (s.Length is < 3 or > 100 || Regex.IsMatch(s, @"^\d{4}-\d{1,2}-\d{1,2}$|^\d{1,2}([./-])\d{1,2}\1\d{2,4}$")) return null; // a date
        var parts = new List<(char Kind, double Value)>();
        for (int i = 0; i < s.Length;)
        {
            char ch = s[i];
            if (char.IsWhiteSpace(ch)) { i++; continue; }
            if (ch is >= '0' and <= '9' or '.' or ',')
            {
                int from = i;
                while (i < s.Length && s[i] is >= '0' and <= '9' or '.' or ',') i++;
                if (Number(s[from..i], c) is not { } n) return null;
                parts.Add(('n', n));
                continue;
            }
            char op = ch switch { '*' or '×' or 'x' or 'X' or '·' => '*', '/' or '÷' => '/', '-' or '−' or '–' => '-', '+' or '^' or '%' or '(' or ')' => ch, _ => '?' };
            if (op == '?') return null;
            parts.Add((op, 0));
            i++;
        }
        int at = 0, joined = 0;
        bool bad = false;
        double answer = Add();
        if (bad || at != parts.Count || joined == 0 || !double.IsFinite(answer)) return null;
        answer = double.Parse(answer.ToString("G15", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture); // 0.1 + 0.2 is 0.3
        return (Neat(), Write(answer, "#,0.##########"), Write(answer, "0.##########"));

        char Next() => at < parts.Count ? parts[at].Kind : '\0';
        double Add()
        {
            double v = Times(out _);
            while (!bad && Next() is '+' or '-')
            {
                bool minus = parts[at++].Kind == '-';
                joined++;
                double by = Times(out bool percent);
                if (percent) by *= v; // 200 + 15% is 230
                v += minus ? -by : by;
            }
            return v;
        }
        double Times(out bool percent)
        {
            double v = Signed(out percent);
            while (!bad && Next() is '*' or '/' or '(')
            {
                bool over = Next() == '/';
                if (Next() != '(') at++;
                joined++;
                double by = Signed(out _);
                v = over ? v / by : v * by;
                percent = false;
            }
            return v;
        }
        double Signed(out bool percent)
        {
            if (Next() is '-' or '+') return parts[at++].Kind == '-' ? -Signed(out percent) : Signed(out percent);
            percent = false;
            double v = 0;
            if (Next() == 'n') v = parts[at++].Value;
            else if (Next() == '(') { at++; v = Add(); if (Next() == ')') at++; else bad = true; }
            else { bad = true; return 0; }
            if (Next() == '%') { at++; v /= 100; percent = true; }
            if (Next() == '^') { at++; joined++; v = Math.Pow(v, Signed(out _)); percent = false; }
            return v;
        }
        string Write(double v, string how) => Math.Abs(v) >= 1e15 || v != 0 && Math.Abs(v) < 1e-9 ? v.ToString("G10", c) : v.ToString(how, c);
        string Neat()
        {
            var b = new StringBuilder();
            char before = '(';
            foreach (var (kind, value) in parts)
            {
                bool between = before is 'n' or ')' or '%';
                b.Append(kind switch { 'n' => Write(value, "#,0.##########"), '+' or '-' when !between => kind == '-' ? "−" : "", '-' => " − ", '+' => " + ", '*' => " × ", '/' => " ÷ ", _ => kind.ToString() });
                before = kind;
            }
            return b.ToString();
        }
    }

    /// <summary>With a point or a comma. "1.000" is a thousand only where Windows is set to write it that way.</summary>
    internal static double? Number(string s, CultureInfo c)
    {
        int dot = s.LastIndexOf('.'), comma = s.LastIndexOf(',');
        char last = dot > comma ? '.' : ',';
        if (dot >= 0 || comma >= 0)
        {
            string whole = s[..s.IndexOfAny(['.', ','])];
            bool thousands = Regex.IsMatch(s, @"^[1-9]\d{0,2}([.,])\d{3}(\1\d{3})*$") && (s.Count(x => x == last) > 1 || c.NumberFormat.NumberGroupSeparator == last.ToString());
            if (dot >= 0 && comma >= 0)
            {
                string other = last == '.' ? "," : ".";
                if (!Regex.IsMatch(s, $@"^\d{{1,3}}(\{other}\d{{3}})+\{last}\d+$")) return null;
                s = s.Replace(other, "").Replace(last, '.');
            }
            else if (thousands) s = s.Replace(last.ToString(), "");
            else if (s.Count(x => x == last) > 1) return null;
            else s = s.Replace(last, '.');
        }
        return double.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double v) ? v : null;
    }
}

/// <summary>A page of Windows' settings, or one of its older tools.</summary>
public sealed record SettingsPage(string Open, string Glyph, string Name, string Words)
{
    /// <summary>Our own, not Windows'.</summary>
    public const string Ours = "notch:settings";
    static SettingsPage P(string page, int glyph, string name, string words) => new("ms-settings:" + page, ((char)glyph).ToString(), name, words);

    /// <summary>Found by their English and Turkish names and by what people call them.</summary>
    public static readonly SettingsPage[] All =
    [
        new(Ours, "\uE713", "Nockle settings", "notch,dock,ayarlar,çentik,badges,alt tab,top bar,screenshots,extensions,eklentiler,start with windows"),
        P("bluetooth", 0xE702, "Bluetooth", "headphones,kulaklık,devices,cihazlar"),
        P("network-wifi", 0xE701, "Wi-Fi", "wifi,wireless,kablosuz,internet"),
        P("network", 0xE774, "Network and internet", "ağ,internet"),
        P("network-vpn", 0xE705, "VPN", "vpn"),
        P("network-ethernet", 0xE839, "Ethernet", "cable,kablo,dns,ip address"),
        P("network-proxy", 0xE774, "Proxy", "vekil sunucu"),
        P("network-mobilehotspot", 0xE88A, "Mobile hotspot", "tethering,etkin nokta"),
        P("network-airplanemode", 0xE709, "Airplane mode", "flight mode,uçak modu"),
        P("datausage", 0xE9D2, "Data usage", "veri kullanımı"),
        P("display", 0xE7F4, "Display", "screen,monitor,ekran,resolution,çözünürlük,scale,ölçek,brightness,parlaklık"),
        P("nightlight", 0xE708, "Night light", "blue light,gece ışığı"),
        P("display-advanced", 0xE7F4, "Refresh rate", "hz,hertz,yenileme hızı,advanced display"),
        P("display-advancedgraphics", 0xE7F4, "Graphics", "gpu,grafik,ekran kartı"),
        P("sound", 0xE767, "Sound", "volume,speaker,ses,hoparlör,audio,microphone"),
        P("apps-volume", 0xE9E9, "Volume mixer", "ses karıştırıcı,app volume"),
        P("notifications", 0xE7E7, "Notifications", "bildirimler,do not disturb,rahatsız etme"),
        P("powersleep", 0xE83F, "Power and battery", "battery,güç,pil,sleep,uyku,energy"),
        P("storagesense", 0xEDA2, "Storage", "disk space,depolama,free up,clean"),
        P("multitasking", 0xE7C4, "Multitasking", "snap,windows,çoklu görev,desktops"),
        P("clipboard", 0xE77F, "Clipboard", "pano,copy history,kopyalama"),
        P("about", 0xE946, "About this PC", "hakkında,specs,özellikler,ram,processor,pc name,windows version,sürüm"),
        P("recovery", 0xE777, "Recovery", "reset this pc,kurtarma,sıfırla"),
        P("troubleshoot", 0xE90F, "Troubleshoot", "sorun giderme,fix problems"),
        P("remotedesktop", 0xE8AF, "Remote Desktop", "uzak masaüstü,rdp"),
        P("project", 0xEBC6, "Projecting to this PC", "yansıtma,cast"),
        P("crossdevice", 0xE72D, "Nearby sharing", "yakındaki paylaşım,share"),
        P("printers", 0xE749, "Printers and scanners", "yazıcı,tarayıcı,scanner"),
        P("mousetouchpad", 0xE962, "Mouse", "fare,cursor speed,scroll"),
        P("devices-touchpad", 0xEFA5, "Touchpad", "dokunmatik yüzey,gestures"),
        P("typing", 0xE765, "Typing", "keyboard,klavye,yazma,autocorrect,suggestions"),
        P("usb", 0xE88E, "USB", "usb"),
        P("autoplay", 0xE768, "AutoPlay", "otomatik kullan"),
        P("mobile-devices", 0xE8EA, "Phone Link", "phone,telefon,mobile devices"),
        P("personalization", 0xE771, "Personalization", "kişiselleştirme"),
        P("personalization-background", 0xE91B, "Background", "wallpaper,duvar kağıdı,arka plan"),
        P("personalization-colors", 0xE790, "Colors", "dark mode,light mode,koyu mod,karanlık,renkler,accent,transparency"),
        P("themes", 0xE771, "Themes", "tema,desktop icons"),
        P("lockscreen", 0xE72E, "Lock screen", "kilit ekranı"),
        P("fonts", 0xE8D2, "Fonts", "yazı tipi"),
        P("appsfeatures", 0xE71D, "Installed apps", "uninstall,apps,yüklü uygulamalar,programs,kaldır"),
        P("defaultapps", 0xE71D, "Default apps", "varsayılan uygulamalar,default browser,open with"),
        P("startupapps", 0xE7B5, "Startup apps", "başlangıç uygulamaları,autostart"),
        P("optionalfeatures", 0xE710, "Optional features", "isteğe bağlı özellikler"),
        P("yourinfo", 0xE77B, "Your account", "hesap,profile,profil,microsoft account"),
        P("signinoptions", 0xE8D7, "Sign-in options", "password,pin,fingerprint,face,windows hello,oturum açma,parola,şifre,parmak izi"),
        P("emailandaccounts", 0xE715, "Email and accounts", "e-posta,mail"),
        P("otherusers", 0xE716, "Other users", "diğer kullanıcılar,family,aile"),
        P("backup", 0xE753, "Windows Backup", "yedekleme,onedrive sync"),
        P("dateandtime", 0xE823, "Date and time", "clock,saat,tarih,time zone,saat dilimi"),
        P("regionlanguage", 0xE775, "Language and region", "dil,bölge,keyboard layout,klavye düzeni,number format"),
        P("gaming-gamebar", 0xE7FC, "Game Bar", "oyun çubuğu,xbox,controller"),
        P("gaming-gamemode", 0xE7FC, "Game Mode", "oyun modu"),
        P("gaming-gamedvr", 0xE714, "Captures", "screen recording,ekran kaydı,clips"),
        P("easeofaccess", 0xE776, "Accessibility", "erişilebilirlik"),
        P("easeofaccess-display", 0xE8D2, "Text size", "bigger text,metin boyutu,yazı boyutu"),
        P("easeofaccess-visualeffects", 0xE776, "Visual effects", "animations,animasyon,scrollbars,görsel efektler"),
        P("easeofaccess-mousepointer", 0xE7C9, "Mouse pointer", "cursor size,işaretçi,imleç"),
        P("easeofaccess-magnifier", 0xE71E, "Magnifier", "zoom,büyüteç"),
        P("easeofaccess-colorfilter", 0xE790, "Color filters", "color blind,renk filtreleri,grayscale"),
        P("easeofaccess-keyboard", 0xE765, "Sticky keys", "yapışkan tuşlar,on-screen keyboard,print screen"),
        P("privacy", 0xEA18, "Privacy and security", "gizlilik,güvenlik"),
        P("privacy-location", 0xE81D, "Location", "konum,gps"),
        P("privacy-webcam", 0xE722, "Camera access", "webcam,kamera"),
        P("privacy-microphone", 0xE720, "Microphone access", "mikrofon"),
        P("cortana-windowssearch", 0xE721, "Searching Windows", "file index,arama,dizin"),
        P("windowsdefender", 0xEA18, "Windows Security", "virus,antivirus,defender,firewall,güvenlik duvarı,virüs"),
        P("windowsupdate", 0xE895, "Windows Update", "updates,güncelleştirme,güncelleme"),
        P("developers", 0xEC7A, "For developers", "developer mode,geliştirici"),
        new("devmgmt.msc", "\uE772", "Device Manager", "drivers,aygıt yöneticisi,sürücü"),
        new("diskmgmt.msc", "\uEDA2", "Disk Management", "partition,disk yönetimi,format drive"),
        new("SystemPropertiesAdvanced.exe", "\uE756", "Environment variables", "path,ortam değişkenleri,advanced system settings"),
    ];

    static double Fits(SettingsPage p, string typed) => Math.Max(AppSearch.Fit(p.Name, "", typed), p.Words.Split(',').Max(w => AppSearch.Fit(w, "", typed)) - 8);

    /// <summary>Only by the start of a word: with a few letters somewhere inside, half the list would come up.</summary>
    public static List<(SettingsPage Page, double Fit)> Find(string typed) => typed.Trim().Length < 2 ? [] : [.. All.Select(p => (Page: p, Fit: Fits(p, typed))).Where(x => x.Fit > 50).OrderByDescending(x => x.Fit)];
}

public sealed record FoundFile(string Path, bool IsFolder, double Fit)
{
    public string Name => System.IO.Path.GetFileName(Path);
    /// <summary>Where it is, in short: the last two folders.</summary>
    public string Place
    {
        get
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), at = System.IO.Path.GetDirectoryName(Path) ?? "";
            if (at.Equals(home, StringComparison.OrdinalIgnoreCase)) return "Your folder";
            if (at.StartsWith(home + "\\", StringComparison.OrdinalIgnoreCase)) at = at[(home.Length + 1)..];
            return string.Join(" › ", at.Split('\\', StringSplitOptions.RemoveEmptyEntries).TakeLast(2));
        }
    }
}

/// <summary>Finds files and folders by name in the index that Windows keeps. When that is off, it looks through your own folders itself.</summary>
public static class FileSearch
{
    static dynamic? _index;
    static bool _told;
    static int _asked;

    /// <summary>Best first. Null when something newer was asked in the meantime.</summary>
    public static Task<List<FoundFile>?> Find(string typed)
    {
        int mine = Interlocked.Increment(ref _asked);
        return ShellThread.Run<List<FoundFile>?>(() =>
        {
            if (mine != Volatile.Read(ref _asked)) return null;
            string[] words = Words(typed);
            if (words.Sum(w => w.Length) < 2) return [];
            var found = OwnFiles.Find(words);
            try
            {
                var rows = Ask(Where(words, false), 200);
                // Typed without the Turkish letters, which the index takes literally.
                if (rows.Count < 5 && words.All(w => w.Length > 3) && Where(words, true) is var loose && loose != Where(words, false)) rows = [.. rows, .. Ask(loose, 600)];
                found = [.. found.Concat(rows).DistinctBy(r => r.Path, StringComparer.OrdinalIgnoreCase)];
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or InvalidCastException or ArgumentException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
            {
                _index = null;
                if (!_told) Log.Write("Windows' file index can't be used, so only your own folders are searched: " + ex.Message);
                _told = true;
            }
            return [.. Best(found, typed, DateTime.Now).Where(f => f.IsFolder ? Directory.Exists(f.Path) : File.Exists(f.Path)).Take(5)];
        });
    }

    internal static string[] Words(string typed) => typed.Split([' ', '"', '\'', '\\', '/', '*', '?', '<', '>', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <param name="loose">Any letter where a Turkish one could be meant. What comes back is checked again.</param>
    internal static string Where(string[] words, bool loose) => string.Join(" AND ", words.Select(w => $"System.FileName LIKE '%{string.Concat((loose ? AppSearch.Fold(w) : w).Select(c => loose && "cgiosu".Contains(c) ? "_" : c is '%' or '_' or '[' ? $"[{c}]" : c == '\'' ? "''" : c.ToString()))}%'"));

    static List<Hit> Ask(string where, int most)
    {
        if (_index == null)
        {
            dynamic c = Activator.CreateInstance(Type.GetTypeFromProgID("ADODB.Connection") ?? throw new InvalidOperationException("no ADO"))!;
            c.CommandTimeout = 3;
            c.Open("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';");
            _index = c;
        }
        dynamic r = _index.Execute($"SELECT TOP {most} System.ItemUrl, System.DateModified, System.ItemType FROM SystemIndex WHERE SCOPE='file:' AND {where} ORDER BY System.DateModified DESC");
        var rows = new List<Hit>();
        if (!(bool)r.EOF)
        {
            var all = (object[,])r.GetRows(); // in one go: asking for each value would take longer than the search
            for (int i = 0; i < all.GetLength(1); i++)
                if (all[0, i] is string url && url.StartsWith("file:")) rows.Add(new(url[5..].Replace('/', '\\'), all[1, i] is DateTime d ? d : default, all[2, i] as string == "Directory"));
        }
        r.Close();
        return rows;
    }

    static readonly HashSet<string> Dull = new(StringComparer.OrdinalIgnoreCase) { "AppData", "node_modules", "obj", "__pycache__", "$RECYCLE.BIN", "ProgramData", "Windows" };
    /// <summary>What programs keep for themselves. Shortcuts are left to the apps.</summary>
    internal static bool Hidden(string path)
    {
        string name = Path.GetFileName(path);
        return name.StartsWith("~$") || Path.GetExtension(path).ToLowerInvariant() is ".lnk" or ".ini" or ".tmp" or ".db" or ".import" or ".uid" or ".meta" or ".pyc" or ".pdb" || path.Split('\\').Any(p => p.StartsWith('.') || Dull.Contains(p));
    }

    internal static IEnumerable<FoundFile> Best(IEnumerable<Hit> found, string typed, DateTime now)
    {
        string[] words = [.. Words(typed).Select(AppSearch.Fold)];
        return found.Where(f => !Hidden(f.Path)).Select(f =>
        {
            string name = AppSearch.Fold(Path.GetFileName(f.Path));
            double fit = words.All(name.Contains) ? Math.Max(30, AppSearch.Fit(f.Folder ? name : Path.GetFileNameWithoutExtension(name), "", typed)) : 0;
            return (File: new FoundFile(f.Path, f.Folder, fit), Sort: fit + 16 * Math.Pow(0.5, Math.Max(0, (now - f.At).TotalDays) / 30) + (f.Folder ? 3 : 0) - Math.Clamp(2.5 * (f.Deep - 1), 0, 15));
        }).Where(x => x.File.Fit > 0).OrderByDescending(x => x.Sort).ThenBy(x => x.File.Path.Length).Select(x => x.File);
    }
}

/// <param name="Deep">How far down in a programming project it is: 0 outside of one, 1 right in its main folder.</param>
public readonly record struct Hit(string Path, DateTime At, bool Folder, int Deep = 0);

/// <summary>
/// The names of everything in your own folders. Windows' index leaves out every folder with a git project in it, and
/// can be switched off altogether.
/// </summary>
public static class OwnFiles
{
    sealed record Place(string Path, int Deep);
    readonly record struct Item(Place In, string Name, string Plain, DateTime At, bool Folder);
    static List<Item> _all = [];
    static Task _reading = Task.CompletedTask;
    static DateTime _read;
    static readonly Lock _one = new();

    static IEnumerable<string> Roots() => new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.MyMusic }
        .Select(Environment.GetFolderPath).Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")).Where(Directory.Exists).Distinct();

    /// <summary>Reads them again, in the background.</summary>
    public static Task Renew()
    {
        lock (_one)
        {
            if (!_reading.IsCompleted || DateTime.UtcNow - _read < TimeSpan.FromSeconds(3)) return _reading;
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            new Thread(() =>
            {
                try { _all = Walk(Roots(), TimeSpan.FromSeconds(20)); }
                catch (Exception ex) { Log.Write("Your own folders can't be read: " + ex.Message); }
                _read = DateTime.UtcNow;
                done.SetResult();
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Own files" }.Start();
            return _reading = done.Task;
        }
    }

    /// <summary>All with these words in their name. Waits a moment if they are just being read.</summary>
    public static List<Hit> Find(string[] words)
    {
        if (_read == default) Renew();
        Task now;
        lock (_one) now = _reading;
        now.Wait(_all.Count == 0 ? 700 : 250);
        return Find(_all, words);
    }

    static List<Hit> Find(List<Item> all, string[] words)
    {
        string[] want = [.. words.Select(AppSearch.Fold)];
        return [.. all.Where(i => want.All(w => i.Plain.Contains(w, StringComparison.Ordinal))).Select(i => new Hit(Path.Combine(i.In.Path, i.Name), i.At, i.Folder, i.In.Deep))];
    }

    internal static List<Hit> Find(string root, string[] words) => Find(Walk([root], TimeSpan.FromSeconds(5)), words);
    internal static int Count => _all.Count;

    /// <summary>The nearest folders first, for as long as there is time.</summary>
    static List<Item> Walk(IEnumerable<string> roots, TimeSpan time)
    {
        var clock = Stopwatch.StartNew();
        var found = new List<Item>();
        var next = new Queue<(string Path, int Deep)>(roots.Select(r => (r, 0)));
        while (next.TryDequeue(out var at) && clock.Elapsed < time && found.Count < 300_000)
            try
            {
                var inside = new DirectoryInfo(at.Path).GetFileSystemInfos();
                int deep = at.Deep > 0 || inside.Any(e => e.Name == ".git") ? at.Deep + 1 : 0;
                var place = new Place(at.Path, deep);
                foreach (var e in inside)
                {
                    if ((e.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 || FileSearch.Hidden(e.Name)) continue;
                    bool folder = e is DirectoryInfo;
                    string plain = AppSearch.Fold(e.Name);
                    found.Add(new(place, e.Name, plain == e.Name ? e.Name : plain, e.LastWriteTime, folder));
                    if (folder && ((e.Attributes & FileAttributes.ReparsePoint) == 0 || e.LinkTarget == null)) next.Enqueue((e.FullName, deep));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return found;
    }
}

/// <summary>Looks something up with the browser you use and the search engine set there. Nothing is sent before you choose it.</summary>
public static class WebSearch
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int AssocQueryStringW(uint flags, int what, string about, string? verb, StringBuilder? text, ref int size);

    static string Browser()
    {
        int size = 520;
        var b = new StringBuilder(size);
        return AssocQueryStringW(0, 2, "https", "open", b, ref size) == 0 ? b.ToString() : ""; // EXECUTABLE
    }

    internal static ProcessStartInfo How(string browser, string text) => Path.GetFileNameWithoutExtension(browser).ToLowerInvariant() switch
    {
        "brave" or "chrome" or "msedge" or "vivaldi" or "chromium" => new(browser) { ArgumentList = { "? " + text } }, // like typing it in the address bar
        "firefox" => new(browser) { ArgumentList = { "-search", text } },
        _ => new("https://www.google.com/search?q=" + Uri.EscapeDataString(text)) { UseShellExecute = true },
    };

    public static void Open(string text) => Process.Start(How(Browser(), text.Trim()))?.Dispose();
    internal static string BrowserName => Path.GetFileNameWithoutExtension(Browser());
}
