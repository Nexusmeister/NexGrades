using System.Text;
using Microsoft.Extensions.Logging;

namespace NexGrades.Domain.Maintenance;

/// <summary>
/// Remembers, in a small file next to the database, which backup was taken before a migration that has not finished
/// yet. A migration that rebuilds a table commits in several steps, so a killed one can leave the schema half
/// changed: every record is still there, but the migration can neither go on nor start again. Each later start then
/// backs up that half-changed database, and only the backup of the first attempt can be restored and migrated. This
/// file is what tells them apart. It can be out of date, because an older version of the app may have used the database
/// for weeks since, so <see cref="DatabaseBackupComparer"/> decides what the remembered backup is still good for.
/// </summary>
/// <param name="logger">Receives fixed messages and exception types; never a path.</param>
public sealed partial class MigrationBackupMarker(ILogger<MigrationBackupMarker> logger)
{
    /// <summary>The suffix of the marker file, appended to the database file name.</summary>
    public const string MarkerSuffix = ".migration-pending";

    /// <summary>The marker file of <paramref name="databaseFilePath"/>.</summary>
    /// <param name="databaseFilePath">The database file.</param>
    /// <returns>The marker path, next to the database.</returns>
    public static string MarkerPathFor(string databaseFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseFilePath);
        return databaseFilePath + MarkerSuffix;
    }

    /// <summary>The backup taken before the first attempt of an unfinished migration.</summary>
    /// <param name="databaseFilePath">The database file.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>
    /// The full path of the backup, or <see langword="null"/> when no migration is unfinished, the marker cannot be
    /// read, or that backup no longer exists under a name made by <see cref="DatabaseBackupFileName"/>, which says when
    /// it was taken.
    /// </returns>
    public async Task<string?> ReadAsync(string databaseFilePath, CancellationToken cancellationToken = default)
    {
        var markerPath = MarkerPathFor(databaseFilePath);
        try
        {
            if (!File.Exists(markerPath))
            {
                return null;
            }

            var backupPath = (await File.ReadAllTextAsync(markerPath, cancellationToken)).Trim();
            return DatabaseBackupFileName.TryParse(Path.GetFileName(backupPath), out _) && File.Exists(backupPath) ? backupPath : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogMarkerFailed(ex.GetType().Name);
            return null;
        }
    }

    /// <summary>
    /// Records <paramref name="backupPath"/> before the migration starts. The file is written through to the disk
    /// first, because a power cut during the migration is the case it exists for. A failure to write it is logged and
    /// does not stop the migration: the backup itself exists.
    /// </summary>
    /// <param name="databaseFilePath">The database file.</param>
    /// <param name="backupPath">The full path of the backup.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    public async Task WriteAsync(string databaseFilePath, string backupPath, CancellationToken cancellationToken = default)
    {
        var markerPath = MarkerPathFor(databaseFilePath);
        var temporaryPath = markerPath + ".tmp";
        try
        {
            await using (var file = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await file.WriteAsync(Encoding.UTF8.GetBytes(backupPath), cancellationToken);
                file.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, markerPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogMarkerFailed(ex.GetType().Name);
        }
    }

    /// <summary>Forgets the backup, once the database is up to date or was replaced. A failure is logged only.</summary>
    /// <param name="databaseFilePath">The database file.</param>
    public void Clear(string databaseFilePath)
    {
        try
        {
            File.Delete(MarkerPathFor(databaseFilePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogMarkerFailed(ex.GetType().Name);
        }
    }

    // Only the type is logged: the exception message names the path, which carries the Windows user name.
    [LoggerMessage(Level = LogLevel.Warning, Message = "The marker of the pre-migration backup could not be read, written or removed: {ExceptionType}")]
    private partial void LogMarkerFailed(string exceptionType);
}
