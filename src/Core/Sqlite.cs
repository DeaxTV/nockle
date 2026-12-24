using System.IO;
using System.Runtime.InteropServices;

namespace NockleApp;

/// <summary>A tiny reader on top of winsqlite3.dll, the SQLite that ships with Windows, so nothing extra is installed.</summary>
sealed class Sqlite : IDisposable
{
    IntPtr _db;

    public Sqlite(string path, bool write = false)
    {
        int rc = sqlite3_open_v2(path, out _db, write ? 6 : 1, IntPtr.Zero); // READWRITE|CREATE or READONLY
        if (rc != 0) { Dispose(); throw new IOException($"Couldn't open {Path.GetFileName(path)} (SQLite {rc})"); }
        sqlite3_busy_timeout(_db, 200);
    }

    public List<string[]> Query(string sql)
    {
        int rc = sqlite3_prepare_v2(_db, sql, -1, out IntPtr st, IntPtr.Zero);
        if (rc != 0) throw new IOException("SQLite: " + Marshal.PtrToStringUTF8(sqlite3_errmsg(_db)));
        try
        {
            var rows = new List<string[]>();
            while ((rc = sqlite3_step(st)) == 100)
            {
                var row = new string[sqlite3_column_count(st)];
                for (int i = 0; i < row.Length; i++) row[i] = Marshal.PtrToStringUTF8(sqlite3_column_text(st, i)) ?? "";
                rows.Add(row);
            }
            if (rc != 101) throw new IOException("SQLite: " + Marshal.PtrToStringUTF8(sqlite3_errmsg(_db)));
            return rows;
        }
        finally { sqlite3_finalize(st); }
    }

    public void Dispose() { if (_db != IntPtr.Zero) sqlite3_close_v2(_db); _db = IntPtr.Zero; }

    const string Dll = "winsqlite3.dll";
    [DllImport(Dll)] static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string file, out IntPtr db, int flags, IntPtr vfs);
    [DllImport(Dll)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
    [DllImport(Dll)] static extern int sqlite3_prepare_v2(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int n, out IntPtr st, IntPtr tail);
    [DllImport(Dll)] static extern int sqlite3_step(IntPtr st);
    [DllImport(Dll)] static extern int sqlite3_column_count(IntPtr st);
    [DllImport(Dll)] static extern IntPtr sqlite3_column_text(IntPtr st, int i);
    [DllImport(Dll)] static extern int sqlite3_finalize(IntPtr st);
    [DllImport(Dll)] static extern IntPtr sqlite3_errmsg(IntPtr db);
    [DllImport(Dll)] static extern int sqlite3_close_v2(IntPtr db);
}
