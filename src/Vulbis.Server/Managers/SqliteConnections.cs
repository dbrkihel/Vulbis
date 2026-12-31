using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Vulbis.Server.Managers;

/// <summary>
/// How every connection to the databases writes and waits. SQLite keeps neither with the file: a
/// connection that sets nothing goes to the disk and back at each commit, about two milliseconds of
/// it, and Microsoft.Data.Sqlite answers a busy database by sleeping 150. With some hundreds of
/// characters walking, each step of theirs a commit, writers queued for seconds behind one another,
/// a purchase or a change of map among them. In WAL mode, which the databases are in, NORMAL leaves
/// the disk to the checkpoints: a power cut may undo the last moments, never damage the file.
/// </summary>
/// <remarks>
/// sqlite3_auto_extension is SQLite's own way to run something on each new connection, so the
/// hundreds of places that open one need not know.
/// </remarks>
public static class SqliteConnections
{
    private const string Library = "e_sqlite3";

    /// <summary>How long a writer waits for its turn, asking again within milliseconds, before the command starts over.</summary>
    private const int TurnMilliseconds = 5000;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int OnOpen(IntPtr connection, IntPtr error, IntPtr api);

    // Held for as long as the process lives: SQLite keeps only the pointer.
    private static readonly OnOpen Opened = Prepare;
    private static int _set;

    /// <summary>From now on, every connection opened. Asking twice changes nothing.</summary>
    public static void Configure()
    {
        if (Interlocked.Exchange(ref _set, 1) != 0) return;
        SQLitePCL.Batteries_V2.Init();
        int result = sqlite3_auto_extension(Marshal.GetFunctionPointerForDelegate(Opened));
        if (result != 0) Console.WriteLine($"[SQLite] The connections keep their default settings (code {result}).");
    }

    private static int Prepare(IntPtr connection, IntPtr error, IntPtr api)
    {
        sqlite3_busy_timeout(connection, TurnMilliseconds);
        sqlite3_exec(connection, "PRAGMA synchronous=NORMAL;", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        return 0; // Whatever came of it, the connection is as good as before.
    }

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_auto_extension(IntPtr entry);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_busy_timeout(IntPtr connection, int milliseconds);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_exec(IntPtr connection, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, IntPtr callback, IntPtr argument, IntPtr error);
}
