using System.Runtime.InteropServices;
using System.Text;

namespace filelens.Services;

/// <summary>
/// Read-only SQLite access through winsqlite3.dll, a system component present
/// on Windows 10 1809+ (our minimum target). Avoids shipping a NuGet package
/// or a native SQLite binary alongside the app.
/// </summary>
internal static class NativeSqlite
{
    private const string Dll = "winsqlite3.dll";

    private const int SQLITE_OK = 0;
    private const int SQLITE_ROW = 100;
    private const int SQLITE_DONE = 101;
    private const int SQLITE_OPEN_READONLY = 0x00000001;

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string filename, out IntPtr db, int flags, IntPtr vfs);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr db);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    private static extern int sqlite3_prepare_v2(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int nByte, out IntPtr stmt, IntPtr tail);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_step(IntPtr stmt);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_finalize(IntPtr stmt);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_column_count(IntPtr stmt);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_column_name(IntPtr stmt, int col);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_column_text(IntPtr stmt, int col);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_column_type(IntPtr stmt, int col);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_column_blob(IntPtr stmt, int col);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_column_bytes(IntPtr stmt, int col);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_errmsg(IntPtr db);

    public sealed class QueryResult
    {
        public List<string> Columns { get; } = new();
        public List<List<string>> Rows { get; } = new();
        public bool Truncated { get; set; }
    }

    /// <summary>Opens read-only, runs a query, and materialises up to maxRows rows.</summary>
    public static QueryResult Query(string path, string sql, int maxRows = 250)
    {
        var result = new QueryResult();
        IntPtr db = IntPtr.Zero, stmt = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(path, out db, SQLITE_OPEN_READONLY, IntPtr.Zero) != SQLITE_OK || db == IntPtr.Zero)
                throw new InvalidOperationException("无法以只读方式打开数据库（可能不是有效的 SQLite 文件）");

            int rc = sqlite3_prepare_v2(db, sql, -1, out stmt, IntPtr.Zero);
            if (rc != SQLITE_OK || stmt == IntPtr.Zero)
                throw new InvalidOperationException($"SQL 准备失败（代码 {rc}）");

            int cols = sqlite3_column_count(stmt);
            for (int c = 0; c < cols; c++)
            {
                var ptr = sqlite3_column_name(stmt, c);
                result.Columns.Add(ptr == IntPtr.Zero ? $"col{c}" : Marshal.PtrToStringUTF8(ptr) ?? $"col{c}");
            }

            while (true)
            {
                int step = sqlite3_step(stmt);
                if (step == SQLITE_DONE) break;
                if (step != SQLITE_ROW) break;
                if (result.Rows.Count >= maxRows) { result.Truncated = true; break; }
                var row = new List<string>(cols);
                for (int c = 0; c < cols; c++)
                {
                    int type = sqlite3_column_type(stmt, c);
                    if (type == 5) { row.Add("NULL"); continue; } // SQLITE_NULL
                    if (type == 4) // SQLITE_BLOB
                    {
                        int n = sqlite3_column_bytes(stmt, c);
                        row.Add($"<{FileItemFormat(n)} 二进制>");
                        continue;
                    }
                    var p = sqlite3_column_text(stmt, c);
                    var s = p == IntPtr.Zero ? "" : (Marshal.PtrToStringUTF8(p) ?? "");
                    row.Add(s.Length > 500 ? s[..500] + "…" : s);
                }
                result.Rows.Add(row);
            }
        }
        finally
        {
            if (stmt != IntPtr.Zero) sqlite3_finalize(stmt);
            if (db != IntPtr.Zero) sqlite3_close(db);
        }
        return result;
    }

    private static string FileItemFormat(long n) => n < 1024 ? $"{n} B" : $"{n / 1024.0:0.#} KB";
}
