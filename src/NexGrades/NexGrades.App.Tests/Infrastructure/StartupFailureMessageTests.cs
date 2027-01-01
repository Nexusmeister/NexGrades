using System.Globalization;
using System.IO;
using NexGrades.App.Infrastructure;
using NexGrades.App.Localization;
using NexGrades.Data.Services;

namespace NexGrades.App.Tests.Infrastructure;

public sealed class StartupFailureMessageTests
{
    private const string BackupPath = @"C:\Users\someone\AppData\Local\NexGrades\backups\app-20261115-103000-v0.1.0.db";
    private const string EarlierBackupPath = @"C:\Users\someone\AppData\Local\NexGrades\backups\app-20261114-080000-v0.1.0.db";
    private const string LogFolder = @"C:\Users\someone\AppData\Local\NexGrades\logs";
    private const string Secret = "secret-cause-Zebra42";

    private static readonly DateTime _backupDate = new(2026, 11, 15, 10, 30, 0);
    private static readonly DateTime _earlierBackupDate = new(2026, 11, 14, 8, 0, 0);

    [Fact]
    public void BuildMessage_UsesBackupFailedText_WithLogFolder()
    {
        var message = StartupFailureHandler.BuildMessage(new DatabaseBackupFailedException(new IOException(Secret)), LogFolder);

        Assert.Equal(TextResources.Format("Infrastructure_Startup_BackupFailed_WithLogFolder_Format", LogFolder), message);
        Assert.Contains("data is unchanged", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void BuildMessage_UsesBackupFailedText_WithoutLogFolder(string? logFolder)
    {
        var message = StartupFailureHandler.BuildMessage(new DatabaseBackupFailedException(new IOException(Secret)), logFolder);

        Assert.Equal(TextResources.Text("Infrastructure_Startup_BackupFailed"), message);
    }

    [Fact]
    public void BuildMessage_NamesTheBackup_WhenTheMigrationFailedAndTheLogFolderIsKnown()
    {
        var message = StartupFailureHandler.BuildMessage(new DatabaseMigrationFailedException(BackupPath, new InvalidOperationException(Secret)), LogFolder);

        Assert.Equal(TextResources.Format("Infrastructure_Startup_MigrationFailed_WithLogFolder_Format", BackupPath, LogFolder), message);
        Assert.Contains(BackupPath, message, StringComparison.Ordinal);
        Assert.Contains(LogFolder, message, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildMessage_NamesTheBackup_WhenTheMigrationFailedAndNoLogFolderIsKnown()
    {
        var message = StartupFailureHandler.BuildMessage(new DatabaseMigrationFailedException(BackupPath, new InvalidOperationException(Secret)), null);

        Assert.Equal(TextResources.Format("Infrastructure_Startup_MigrationFailed_Format", BackupPath), message);
        Assert.DoesNotContain(LogFolder, message, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildMessage_UsesTheGenericText_ForAnyOtherFailure()
    {
        var withFolder = StartupFailureHandler.BuildMessage(new InvalidOperationException(Secret), LogFolder);
        var withoutFolder = StartupFailureHandler.BuildMessage(new InvalidOperationException(Secret), null);

        Assert.Equal(TextResources.Format("Infrastructure_Startup_Failed_WithLogFolder_Format", LogFolder), withFolder);
        Assert.Equal(TextResources.Text("Infrastructure_Startup_Failed"), withoutFolder);
    }

    [Fact]
    public void BuildMessage_IsGerman_ForGermanUiCulture()
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var message = StartupFailureHandler.BuildMessage(new DatabaseMigrationFailedException(BackupPath, new IOException(Secret)), LogFolder);

            Assert.StartsWith("NexGrades konnte seine Datenbank nicht aktualisieren.", message, StringComparison.Ordinal);
            Assert.Contains(BackupPath, message, StringComparison.Ordinal);
            Assert.Contains(LogFolder, message, StringComparison.Ordinal);
            Assert.DoesNotContain(Secret, message, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void BuildMessage_ShowsTheBackupPathOnlyForAFailedMigration()
    {
        var backupFailed = StartupFailureHandler.BuildMessage(new DatabaseBackupFailedException(new IOException(BackupPath)), LogFolder);
        var generic = StartupFailureHandler.BuildMessage(new IOException(BackupPath), LogFolder);

        Assert.DoesNotContain(BackupPath, backupFailed, StringComparison.Ordinal);
        Assert.DoesNotContain(BackupPath, generic, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildMessage_NeverShowsExceptionText()
    {
        var messages = new[]
        {
            StartupFailureHandler.BuildMessage(new DatabaseBackupFailedException(new IOException(Secret)), LogFolder),
            StartupFailureHandler.BuildMessage(new DatabaseMigrationFailedException(BackupPath, new IOException(Secret)), LogFolder),
            StartupFailureHandler.BuildMessage(new IOException(Secret), LogFolder),
        };

        Assert.All(messages, m => Assert.DoesNotContain(Secret, m, StringComparison.Ordinal));
    }

    [Fact]
    public void Handle_ShowsTheMigrationFailedTextOnceAndExits_ForADatabaseMigrationFailedException()
    {
        var messages = new List<string>();
        var exitCodes = new List<int>();
        var handler = new StartupFailureHandler(new RecordingDialog(messages), exitCodes.Add);

        handler.Handle(new DatabaseMigrationFailedException(BackupPath, new IOException(Secret)), () => null, () => null, () => LogFolder);

        Assert.Equal([TextResources.Format("Infrastructure_Startup_MigrationFailed_WithLogFolder_Format", BackupPath, LogFolder)], messages);
        Assert.Equal([StartupFailureHandler.FailureExitCode], exitCodes);
    }

    [Fact]
    public void BuildMessage_UsesResetFailedText_WithLogFolder()
    {
        var message = StartupFailureHandler.BuildMessage(new DatabaseResetFailedException(new IOException(Secret)), LogFolder);

        Assert.Equal(TextResources.Format("Infrastructure_Startup_ResetFailed_WithLogFolder_Format", LogFolder), message);
        Assert.Contains(LogFolder, message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, message, StringComparison.Ordinal);
        Assert.DoesNotContain(DatabaseResetFailedException.DefaultMessage, message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void BuildMessage_UsesResetFailedText_WithoutLogFolder(string? logFolder)
    {
        var message = StartupFailureHandler.BuildMessage(new DatabaseResetFailedException(new IOException(Secret)), logFolder);

        Assert.Equal(TextResources.Text("Infrastructure_Startup_ResetFailed"), message);
        Assert.DoesNotContain(Secret, message, StringComparison.Ordinal);
        Assert.NotEqual(TextResources.Text("Infrastructure_Startup_Failed"), message);
    }

    [Fact]
    public void Handle_ShowsTheResetFailedTextOnceAndExits_ForADatabaseResetFailedException()
    {
        var messages = new List<string>();
        var exitCodes = new List<int>();
        var handler = new StartupFailureHandler(new RecordingDialog(messages), exitCodes.Add);

        handler.Handle(new DatabaseResetFailedException(new IOException(Secret)), () => null, () => null, () => LogFolder);

        Assert.Equal([TextResources.Format("Infrastructure_Startup_ResetFailed_WithLogFolder_Format", LogFolder)], messages);
        Assert.Equal([StartupFailureHandler.FailureExitCode], exitCodes);
    }

    [Theory]
    [InlineData("en-US", "Nothing was changed.")]
    [InlineData("de-DE", "Es wurde nichts geändert.")]
    public void BuildMessage_UsesDatabaseNewerText_WithAndWithoutLogFolder(string culture, string expected)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            var withFolder = StartupFailureHandler.BuildMessage(new DatabaseNewerThanAppException(), LogFolder);
            var withoutFolder = StartupFailureHandler.BuildMessage(new DatabaseNewerThanAppException(), null);

            Assert.Equal(TextResources.Format("Infrastructure_Startup_DatabaseNewer_WithLogFolder_Format", LogFolder), withFolder);
            Assert.Equal(TextResources.Text("Infrastructure_Startup_DatabaseNewer"), withoutFolder);
            Assert.Contains(expected, withFolder, StringComparison.Ordinal);
            Assert.Contains(expected, withoutFolder, StringComparison.Ordinal);
            Assert.Contains(LogFolder, withFolder, StringComparison.Ordinal);
            Assert.DoesNotContain(DatabaseNewerThanAppException.DefaultMessage, withFolder, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Theory]
    [InlineData("en-US", "Nothing was changed.")]
    [InlineData("de-DE", "Es wurde nichts geändert.")]
    public void BuildMessage_UsesDatabaseLockedText_WithAndWithoutLogFolder(string culture, string expected)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            var withFolder = StartupFailureHandler.BuildMessage(new DatabaseMigrationLockedException(new IOException(Secret)), LogFolder);
            var withoutFolder = StartupFailureHandler.BuildMessage(new DatabaseMigrationLockedException(), null);

            Assert.Equal(TextResources.Format("Infrastructure_Startup_DatabaseLocked_WithLogFolder_Format", LogFolder), withFolder);
            Assert.Equal(TextResources.Text("Infrastructure_Startup_DatabaseLocked"), withoutFolder);
            Assert.Contains(expected, withFolder, StringComparison.Ordinal);
            Assert.Contains(expected, withoutFolder, StringComparison.Ordinal);
            Assert.Contains(LogFolder, withFolder, StringComparison.Ordinal);
            Assert.DoesNotContain(Secret, withFolder, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Theory]
    [InlineData("en-US", "restore this backup")]
    [InlineData("de-DE", "stellen Sie diese Sicherung wieder her")]
    public void BuildMessage_RecommendsTheEarlierBackup_WhenItHoldsAllRecords(string culture, string expected)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            var failure = new DatabaseMigrationFailedException(BackupPath, new IOException(Secret), new EarlierMigrationBackup(EarlierBackupPath, HoldsAllRecords: true));
            var withFolder = StartupFailureHandler.BuildMessage(failure, LogFolder);
            var withoutFolder = StartupFailureHandler.BuildMessage(failure, null);

            Assert.Equal(TextResources.Format("Infrastructure_Startup_MigrationFailedAgain_WithLogFolder_Format", _earlierBackupDate, EarlierBackupPath, _backupDate, BackupPath, LogFolder), withFolder);
            Assert.Equal(TextResources.Format("Infrastructure_Startup_MigrationFailedAgain_Format", _earlierBackupDate, EarlierBackupPath, _backupDate, BackupPath), withoutFolder);
            Assert.All([withFolder, withoutFolder], message =>
            {
                AssertInOrder(message, EarlierBackupPath, expected, BackupPath);
                Assert.DoesNotContain(Secret, message, StringComparison.Ordinal);
            });
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Theory]
    [InlineData("en-US", "restore this backup", "do not delete them")]
    [InlineData("de-DE", "stellen Sie diese Sicherung wieder her", "löschen Sie sie daher nicht")]
    public void BuildMessage_GivesTheDateOfBothBackupsAndRecommendsNeither_WhenTheEarlierOneMayLackRecords(string culture, string recommendation, string expected)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            var failure = new DatabaseMigrationFailedException(BackupPath, new IOException(Secret), new EarlierMigrationBackup(EarlierBackupPath, HoldsAllRecords: false));
            var withFolder = StartupFailureHandler.BuildMessage(failure, LogFolder);
            var withoutFolder = StartupFailureHandler.BuildMessage(failure, null);

            Assert.Contains(LogFolder, withFolder, StringComparison.Ordinal);
            Assert.DoesNotContain(LogFolder, withoutFolder, StringComparison.Ordinal);
            Assert.All([withFolder, withoutFolder], message =>
            {
                // Each date stands before the path it belongs to, the newer backup first.
                AssertInOrder(
                    message,
                    expected,
                    _backupDate.ToString("g", TextResources.FormatCulture),
                    BackupPath,
                    _earlierBackupDate.ToString("g", TextResources.FormatCulture),
                    EarlierBackupPath);
                Assert.DoesNotContain(recommendation, message, StringComparison.Ordinal);
                Assert.DoesNotContain(Secret, message, StringComparison.Ordinal);
            });
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Theory]
    [InlineData("en-US", "enough free space")]
    [InlineData("de-DE", "genügend Speicherplatz")]
    public void BuildMessage_UsesFolderNotWritableText_WithAndWithoutLogFolder(string culture, string expected)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            var withFolder = StartupFailureHandler.BuildMessage(new DatabaseFolderNotWritableException(new IOException(Secret)), LogFolder);
            var withoutFolder = StartupFailureHandler.BuildMessage(new DatabaseFolderNotWritableException(new IOException(Secret)), null);

            Assert.Equal(TextResources.Format("Infrastructure_Startup_FolderNotWritable_WithLogFolder_Format", LogFolder), withFolder);
            Assert.Equal(TextResources.Text("Infrastructure_Startup_FolderNotWritable"), withoutFolder);
            Assert.Contains(expected, withFolder, StringComparison.Ordinal);
            Assert.Contains(expected, withoutFolder, StringComparison.Ordinal);
            Assert.DoesNotContain(Secret, withFolder, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    private static void AssertInOrder(string message, params string[] parts)
    {
        var position = 0;
        foreach (var part in parts)
        {
            var found = message.IndexOf(part, position, StringComparison.Ordinal);
            Assert.True(found >= 0, $"\"{part}\" is missing or out of order in: {message}");
            position = found + part.Length;
        }
    }

    [Fact]
    public void Constructor_KeepsConstantMessages_ThatNameNoPath()
    {
        var backup = new DatabaseBackupFailedException(new IOException(BackupPath));
        var migration = new DatabaseMigrationFailedException(BackupPath, new IOException(BackupPath));

        Assert.Equal(DatabaseBackupFailedException.DefaultMessage, backup.Message);
        Assert.Equal(DatabaseMigrationFailedException.DefaultMessage, migration.Message);
        Assert.Equal(BackupPath, migration.BackupFilePath);
    }

    private sealed class RecordingDialog(List<string> messages) : IStartupErrorDialog
    {
        public void Show(string message) => messages.Add(message);
    }
}
