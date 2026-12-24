using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.VisualBasic.FileIO;
using Com = System.Runtime.InteropServices.ComTypes;

namespace NockleApp;

public record ShelfItem(string Path, bool IsLink)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>
/// The drop shelf. Normal files are copied in, so they survive the original being moved or deleted.
/// Folders and very large files are only linked. Originals are never changed.
/// </summary>
public sealed class Shelf
{
    const long CopyLimit = 200L << 20;

    /// <summary>The item being dragged out right now. Other apps can only copy it; our own Recycle Bin may also take it away.</summary>
    public static ShelfItem? InHand { get; set; }
    /// <summary>It is over that bin, and then: it was let go there.</summary>
    public static bool OverBin { get; set; }
    public static bool Binned { get; set; }

    static string LinksFile => Paths.File("shelf-links.txt");
    static readonly string[] ImageTypes = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".ico", ".heic", ".jfif", ".avif"];

    public List<ShelfItem> Items()
    {
        var copies = new DirectoryInfo(Paths.Shelf).EnumerateFiles().Where(f => f.Extension != ".part")
            .OrderByDescending(f => f.CreationTimeUtc).Select(f => new ShelfItem(f.FullName, false));
        return [.. Links().Where(p => File.Exists(p) || Directory.Exists(p)).Select(p => new ShelfItem(p, true)), .. copies];
    }

    static List<string> Links() => File.Exists(LinksFile) ? [.. File.ReadAllLines(LinksFile).Where(l => l.Length > 0)] : [];

    public static bool CanTake(IDataObject d) =>
        d.GetDataPresent(DataFormats.FileDrop) || d.GetDataPresent("FileGroupDescriptorW") ||
        d.GetDataPresent(DataFormats.Bitmap) || d.GetDataPresent(DataFormats.UnicodeText);

    /// <summary>Must be called inside the drop, because the source app may withdraw its data afterwards.
    /// The returned task finishes once everything is on disk.</summary>
    public Task Add(IDataObject d)
    {
        if (d.GetDataPresent(DataFormats.FileDrop) && d.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
            return Task.Run(() => { foreach (string f in files) AddPath(f); });

        var virtualFiles = VirtualFiles.Read(d, CopyLimit);
        if (virtualFiles.Count > 0)
            return Task.Run(() => { foreach (var (name, bytes) in virtualFiles) Save(name, bytes); });

        if (d.GetDataPresent(DataFormats.Bitmap) && d.GetData(DataFormats.Bitmap) is BitmapSource bmp)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var ms = new MemoryStream();
            enc.Save(ms);
            Save($"Image {Paths.Stamp(DateTime.Now)}.png", ms.ToArray());
        }
        else if (d.GetData(DataFormats.UnicodeText) is string { Length: > 0 } text)
            Save($"Text {Paths.Stamp(DateTime.Now)}.txt", System.Text.Encoding.UTF8.GetBytes(text));
        return Task.CompletedTask;
    }

    void AddPath(string path)
    {
        if (string.Equals(Path.GetDirectoryName(path), Paths.Shelf, StringComparison.OrdinalIgnoreCase)) return;
        if (Directory.Exists(path) || new FileInfo(path).Length > CopyLimit)
        {
            AddLink(path);
            return;
        }
        string part = Path.Combine(Paths.Shelf, Guid.NewGuid() + ".part");
        File.Copy(path, part);
        File.SetAttributes(part, FileAttributes.Normal);
        File.SetCreationTimeUtc(part, DateTime.UtcNow);
        File.Move(part, FreeName(Path.GetFileName(path)));
    }

    /// <summary>Puts a file on the shelf without copying it.</summary>
    public void AddLink(string path)
    {
        var links = Links();
        if (links.Contains(path, StringComparer.OrdinalIgnoreCase)) return;
        links.Insert(0, path);
        File.WriteAllLines(LinksFile, links);
    }

    static void Save(string name, byte[] bytes) => File.WriteAllBytes(FreeName(name), bytes);

    /// <summary>A safe name inside the shelf that doesn't overwrite anything.</summary>
    public static string FreeName(string name)
    {
        name = Path.GetFileName(name.Replace('/', '\\'));
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = name.Trim().TrimEnd('.');
        string ext = Path.GetExtension(name), stem = Path.GetFileNameWithoutExtension(name);
        if (stem.Length == 0) stem = "file";
        if (stem.Length > 120) stem = stem[..120];
        string p = Path.Combine(Paths.Shelf, stem + ext);
        for (int i = 2; File.Exists(p); i++) p = Path.Combine(Paths.Shelf, $"{stem} ({i}){ext}");
        return p;
    }

    /// <summary>Copies go to the Recycle Bin. For a link, only the link is dropped.</summary>
    public void Remove(ShelfItem item)
    {
        if (item.IsLink) File.WriteAllLines(LinksFile, Links().Where(l => l != item.Path));
        else FileSystem.DeleteFile(item.Path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
    }

    public static bool IsImage(string path) => ImageTypes.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>A real thumbnail for images, the normal Windows icon for everything else.</summary>
    public static ImageSource? Thumbnail(string path, int wide = 200)
    {
        if (IsImage(path))
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.DecodePixelWidth = wide;
                b.StreamSource = fs;
                b.EndInit();
                b.Freeze();
                return b;
            }
            catch { /* unsupported or damaged image: use its icon */ }
        }
        var info = new SHFILEINFO();
        SHGetFileInfoW(path, 0, ref info, Marshal.SizeOf<SHFILEINFO>(), 0x100); // SHGFI_ICON
        if (info.hIcon == IntPtr.Zero) return null;
        try
        {
            var icon = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            icon.Freeze();
            return icon;
        }
        finally { DestroyIcon(info.hIcon); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEINFO
    {
        public IntPtr hIcon; public int iIcon; public uint attrs;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string display;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string type;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SHGetFileInfoW(string p, uint a, ref SHFILEINFO i, int cb, uint f);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
}

/// <summary>Files that exist only inside the drag: images from Chrome or Edge, mail attachments, zip contents.</summary>
static class VirtualFiles
{
    const int DescriptorSize = 592, AttributesAt = 36, NameAt = 72;

    public static List<(string Name, byte[] Bytes)> Read(IDataObject d, long limit)
    {
        var result = new List<(string, byte[])>();
        if (!d.GetDataPresent("FileGroupDescriptorW") || d is not Com.IDataObject com) return result;
        if (d.GetData("FileGroupDescriptorW") is not MemoryStream ms) return result;
        byte[] desc = ms.ToArray();
        int count = Math.Min(BitConverter.ToInt32(desc, 0), (desc.Length - 4) / DescriptorSize);
        short format = (short)DataFormats.GetDataFormat("FileContents").Id;
        for (int i = 0; i < count; i++)
        {
            int at = 4 + i * DescriptorSize;
            if ((BitConverter.ToUInt32(desc, at + AttributesAt) & 0x10) != 0) continue; // a folder entry
            string name = System.Text.Encoding.Unicode.GetString(desc, at + NameAt, 520).Split('\0')[0];
            var fe = new Com.FORMATETC
            {
                cfFormat = format, dwAspect = Com.DVASPECT.DVASPECT_CONTENT, lindex = i,
                tymed = Com.TYMED.TYMED_ISTREAM | Com.TYMED.TYMED_HGLOBAL,
            };
            try
            {
                com.GetData(ref fe, out var medium);
                try { result.Add((name, Bytes(medium, limit))); }
                finally { ReleaseStgMedium(ref medium); }
            }
            catch (Exception ex) { Log.Write($"Dropped item {i + 1} could not be read: {ex.Message}"); }
        }
        return result;
    }

    static unsafe byte[] Bytes(Com.STGMEDIUM m, long limit)
    {
        if (m.tymed == Com.TYMED.TYMED_HGLOBAL)
        {
            byte[] b = new byte[checked((int)GlobalSize(m.unionmember))];
            IntPtr p = GlobalLock(m.unionmember);
            try { Marshal.Copy(p, b, 0, b.Length); } finally { GlobalUnlock(m.unionmember); }
            return b;
        }
        var s = (Com.IStream)Marshal.GetObjectForIUnknown(m.unionmember);
        using var ms = new MemoryStream();
        byte[] buf = new byte[1 << 16];
        while (true)
        {
            int n = 0;
            s.Read(buf, buf.Length, (IntPtr)(&n));
            if (n == 0) return ms.ToArray();
            ms.Write(buf, 0, n);
            if (ms.Length > limit) throw new IOException("larger than 200 MB");
        }
    }

    [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref Com.STGMEDIUM m);
    [DllImport("kernel32.dll")] static extern nuint GlobalSize(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr h);
}
