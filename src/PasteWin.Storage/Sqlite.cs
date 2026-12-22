using System.Runtime.InteropServices;

namespace PasteWin.Storage;

internal sealed class Sqlite : IDisposable
{
    private nint db;

    public Sqlite(string path)
    {
        try
        {
            Check(Native.sqlite3_open_v2(path, out db, 6, 0));
            Check(Native.sqlite3_busy_timeout(db, 1500));
            Run("PRAGMA foreign_keys=ON");
            Run("PRAGMA secure_delete=ON");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public List<string[]> Run(string sql, params string?[] arguments)
    {
        var result = Native.sqlite3_prepare_v2(db, sql, -1, out var statement, 0);
        try
        {
            Check(result);
            for (var index = 0; index < arguments.Length; index++)
                Check(Native.sqlite3_bind_text(statement, index + 1, arguments[index], -1, -1));

            var rows = new List<string[]>();
            while ((result = Native.sqlite3_step(statement)) == 100)
            {
                var row = new string[Native.sqlite3_column_count(statement)];
                for (var column = 0; column < row.Length; column++)
                {
                    var value = Native.sqlite3_column_text(statement, column);
                    row[column] = Marshal.PtrToStringUTF8(value) ?? "";
                }
                rows.Add(row);
            }

            if (result != 101)
                Check(result);

            return rows;
        }
        finally
        {
            if (statement != 0)
                Native.sqlite3_finalize(statement);
        }
    }

    public void Dispose()
    {
        if (db == 0)
            return;

        Native.sqlite3_close(db);
        db = 0;
    }

    // Report error codes without SQL text, filenames, clip contents or search terms.
    private static void Check(int result)
    {
        if (result != 0)
            throw new InvalidOperationException($"SQLite error {result}.");
    }

    private static class Native
    {
        private const string Library = "winsqlite3.dll";

        [DllImport(Library)] internal static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string name, out nint db, int flags, nint vfs);
        [DllImport(Library)] internal static extern int sqlite3_close(nint db);
        [DllImport(Library)] internal static extern int sqlite3_busy_timeout(nint db, int milliseconds);
        [DllImport(Library)] internal static extern int sqlite3_prepare_v2(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out nint statement, nint tail);
        [DllImport(Library)] internal static extern int sqlite3_bind_text(nint statement, int index, [MarshalAs(UnmanagedType.LPUTF8Str)] string? value, int length, nint destructor);
        [DllImport(Library)] internal static extern int sqlite3_step(nint statement);
        [DllImport(Library)] internal static extern int sqlite3_finalize(nint statement);
        [DllImport(Library)] internal static extern int sqlite3_column_count(nint statement);
        [DllImport(Library)] internal static extern nint sqlite3_column_text(nint statement, int column);
    }
}
