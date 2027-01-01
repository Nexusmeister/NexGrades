namespace NexGrades.App.Infrastructure;

/// <summary>The backup from before an earlier migration that did not finish, which can still be restored and migrated.</summary>
/// <param name="FilePath">The full path of the backup. It carries the Windows user name.</param>
/// <param name="HoldsAllRecords">
/// Whether it is proved that nothing was entered after it. Otherwise restoring it may lose data, and the user must not
/// be told to do so.
/// </param>
public sealed record EarlierMigrationBackup(string FilePath, bool HoldsAllRecords);
