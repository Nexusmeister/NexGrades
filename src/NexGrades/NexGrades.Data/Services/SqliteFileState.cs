using Microsoft.Data.Sqlite;

namespace NexGrades.Data.Services;

/// <summary>Recognises the SQLite errors that say something about the other users of a database file, not about its content.</summary>
internal static class SqliteFileState
{
    private const int Busy = 5;
    private const int Locked = 6;
    private const int TruncateFailed = 1546;

    /// <summary>Whether another connection has the database open in a way that excludes this one.</summary>
    public static bool IsInUse(SqliteException exception) => exception.SqliteErrorCode is Busy or Locked;

    /// <summary>
    /// Whether the last user of the database was killed a moment ago and Windows is still cleaning up after it. The
    /// first connection to a database in WAL mode empties its <c>-shm</c> file. Windows refuses that while the file is
    /// mapped into a process, and the mapping of a killed process can outlive its file locks by some milliseconds.
    /// SQLite then reports an I/O error (<c>SQLITE_IOERR_TRUNCATE</c>), although nothing is wrong with the database or
    /// the disk. It never happens while somebody uses the database, because only the first connection does this.
    /// </summary>
    public static bool IsLastUserStillEnding(SqliteException exception) => exception.SqliteExtendedErrorCode == TruncateFailed;
}
