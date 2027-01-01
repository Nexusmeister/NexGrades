using Microsoft.Data.Sqlite;

namespace NexGrades.Data.Services;

/// <summary>Finds the database file that a SQLite connection string points to.</summary>
public static class SqliteDatabaseFile
{
    /// <summary>
    /// The full path of the database file, or <see langword="null"/> for an in-memory or <c>file:</c> URI data
    /// source, which has no file that another process, a backup or a reset could work with. The file need not exist.
    /// </summary>
    /// <param name="connectionString">The SQLite connection string.</param>
    /// <returns>The full path, or <see langword="null"/> when there is no usable file path.</returns>
    public static string? GetPath(string? connectionString)
    {
        try
        {
            var builder = new SqliteConnectionStringBuilder(connectionString);
            var dataSource = builder.DataSource;
            if (builder.Mode == SqliteOpenMode.Memory
                || string.IsNullOrWhiteSpace(dataSource)
                || string.Equals(dataSource, ":memory:", StringComparison.OrdinalIgnoreCase)
                || dataSource.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return Path.GetFullPath(dataSource);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}
