using System.Runtime.InteropServices;

namespace FixFinder.Core.Sql;

/// <summary>
/// The SQLite that is a part of Windows 10 and every Windows since: winsqlite3.dll, kept in System32 and signed by Microsoft. Nothing
/// has to be installed for a script to be read and run by it. macOS has one of its own too, and a Linux has the library nearly every
/// program of it that keeps anything uses.
/// </summary>
internal static class SqliteLibrary
{
    private const string Library = "winsqlite3.dll";

    /// <summary>"the SQLite that is a part of Windows", to follow "and" or "in".</summary>
    public static string Named => "the SQLite " + Whose;

    /// <summary>Which SQLite it is, to follow "the SQLite" or "the one".</summary>
    public static string Whose => OperatingSystem.IsWindows() ? "that is a part of Windows" : OperatingSystem.IsMacOS() ? "that is a part of macOS" : "on this computer";

    /// <summary>Has the library found under the name it has on this system.</summary>
    public static void FindOnThisSystem()
    {
        if (OperatingSystem.IsWindows()) return;

        NativeLibrary.SetDllImportResolver(typeof(SqliteLibrary).Assembly, (name, _, _) =>
        {
            if (name != Library) return 0;
            foreach (var here in OperatingSystem.IsMacOS() ? ["/usr/lib/libsqlite3.dylib"] : new[] { "libsqlite3.so.0", "libsqlite3.so" })
                if (NativeLibrary.TryLoad(here, out var loaded)) return loaded;
            return 0;
        });
    }

    public const int Ok = 0;
    public const int Row = 100;
    public const int Done = 101;
    public const int OutOfMemory = 7;
    public const int Interrupted = 9;
    public const int Full = 13;

    public const int OpenReadWrite = 0x2;
    public const int OpenCreate = 0x4;
    public const int OpenInMemory = 0x80;

    public const int TypeInteger = 1;
    public const int TypeReal = 2;
    public const int TypeText = 3;
    public const int TypeBlob = 4;
    public const int TypeNull = 5;

    /// <summary>What a script may ask for, and is asked about before it is done: opening another database file.</summary>
    public const int AskedToAttach = 24;

    public const int Allowed = 0;
    public const int Denied = 1;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    public delegate int Authorizer(nint data, int action, nint first, nint second, nint database, nint trigger);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    public delegate int Progress(nint data);

    /// <summary>A function of SQL's: what it gives goes to the answer, and the values it is given are a list of so many.</summary>
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    public delegate void Function(nint answer, int count, nint values);

    [DllImport(Library, EntryPoint = "sqlite3_libversion"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern nint Version();

    [DllImport(Library, EntryPoint = "sqlite3_open_v2"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern int Open(byte[] name, out nint database, int flags, nint system);

    [DllImport(Library, EntryPoint = "sqlite3_close_v2"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern int Close(nint database);

    [DllImport(Library, EntryPoint = "sqlite3_prepare_v2"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern int Prepare(nint database, nint text, int bytes, out nint statement, out nint rest);

    [DllImport(Library, EntryPoint = "sqlite3_step"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern int Step(nint statement);

    [DllImport(Library, EntryPoint = "sqlite3_finalize"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern int Finish(nint statement);

    [DllImport(Library, EntryPoint = "sqlite3_errmsg"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern nint Message(nint database);

    [DllImport(Library, EntryPoint = "sqlite3_extended_errcode"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern int ExtendedCode(nint database);

    /// <summary>Where in the text the error is, in bytes, or -1. SQLite has it from 3.38, and so not in the first of Windows 10.</summary>
    [DllImport(Library, EntryPoint = "sqlite3_error_offset"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern int ErrorOffset(nint database);

    [DllImport(Library, EntryPoint = "sqlite3_column_count"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern int ColumnCount(nint statement);

    [DllImport(Library, EntryPoint = "sqlite3_column_name"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern nint ColumnName(nint statement, int column);

    [DllImport(Library, EntryPoint = "sqlite3_column_type"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern int ColumnType(nint statement, int column);

    [DllImport(Library, EntryPoint = "sqlite3_column_int64"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern long ColumnInteger(nint statement, int column);

    [DllImport(Library, EntryPoint = "sqlite3_column_double"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern double ColumnReal(nint statement, int column);

    [DllImport(Library, EntryPoint = "sqlite3_column_text"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern nint ColumnText(nint statement, int column);

    [DllImport(Library, EntryPoint = "sqlite3_column_blob"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern nint ColumnBlob(nint statement, int column);

    [DllImport(Library, EntryPoint = "sqlite3_column_bytes"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern int ColumnBytes(nint statement, int column);

    [DllImport(Library, EntryPoint = "sqlite3_changes"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern int Changes(nint database);

    [DllImport(Library, EntryPoint = "sqlite3_stmt_readonly"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern int ChangesNothing(nint statement);

    [DllImport(Library, EntryPoint = "sqlite3_set_authorizer"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern int SetAuthorizer(nint database, Authorizer? asked, nint data);

    [DllImport(Library, EntryPoint = "sqlite3_create_function"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern int AddFunction(nint database, byte[] name, int takes, int flags, nint data, Function function, nint step, nint end);

    [DllImport(Library, EntryPoint = "sqlite3_value_numeric_type"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern int NumberType(nint value);

    [DllImport(Library, EntryPoint = "sqlite3_value_int64"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern long ValueInteger(nint value);

    [DllImport(Library, EntryPoint = "sqlite3_value_double"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern double ValueReal(nint value);

    [DllImport(Library, EntryPoint = "sqlite3_result_int64"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern void GiveInteger(nint answer, long number);

    [DllImport(Library, EntryPoint = "sqlite3_result_double"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern void GiveReal(nint answer, double number);

    [DllImport(Library, EntryPoint = "sqlite3_progress_handler"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern void SetProgress(nint database, int everySoManySteps, Progress? asked, nint data);
}
