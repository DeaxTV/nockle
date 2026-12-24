using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Tasks;

/// <summary>Packs a folder into one file for the setup, with the strong compression that Windows itself can undo (LZMS).</summary>
public static class Pack
{
    [DllImport("cabinet.dll", SetLastError = true)] static extern bool CreateCompressor(uint how, IntPtr routines, out IntPtr h);
    [DllImport("cabinet.dll", SetLastError = true)] static extern bool Compress(IntPtr h, byte[] from, IntPtr n, byte[] to, IntPtr room, out IntPtr used);
    [DllImport("cabinet.dll")] static extern bool CloseCompressor(IntPtr h);

    public static void Folder(string dir, string to)
    {
        dir = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
        var m = new MemoryStream();
        var w = new BinaryWriter(m);
        var files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories);
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        foreach (var f in files) { var b = File.ReadAllBytes(f); w.Write(f.Substring(dir.Length)); w.Write(b.Length); w.Write(b); }
        w.Write("");
        byte[] all = m.ToArray();
        // In parts, so that they can be done side by side and the setup can show how far it is.
        const int size = 32 << 20;
        var parts = new byte[(all.Length + size - 1) / size][];
        Parallel.For(0, parts.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            var part = new byte[Math.Min(size, all.Length - i * size)];
            Buffer.BlockCopy(all, i * size, part, 0, part.Length);
            var room = new byte[part.Length + 4096];
            IntPtr h, used;
            if (!CreateCompressor(5, IntPtr.Zero, out h) || !Compress(h, part, (IntPtr)part.Length, room, (IntPtr)room.Length, out used)) throw new System.ComponentModel.Win32Exception();
            CloseCompressor(h);
            Array.Resize(ref room, (int)used);
            parts[i] = room;
        });
        using (var o = new BinaryWriter(File.Create(to)))
        using (var sha = SHA256.Create())
        {
            o.Write(sha.ComputeHash(all));
            o.Write(all.Length);
            o.Write(parts.Length);
            for (int i = 0; i < parts.Length; i++) { o.Write(Math.Min(size, all.Length - i * size)); o.Write(parts[i].Length); o.Write(parts[i]); }
        }
    }
}
