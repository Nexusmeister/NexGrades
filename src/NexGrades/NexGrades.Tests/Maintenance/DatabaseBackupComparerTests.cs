using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using NexGrades.Data;
using NexGrades.Domain.Maintenance;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Maintenance;

public sealed class DatabaseBackupComparerTests : IDisposable
{
    private const string EarlierMigration = "20261027190646_AddNoteArchivedOn";

    // The characters have a meaning in a URI, which is how the backups are opened.
    private readonly string _folder = Directory.CreateTempSubdirectory("nexgrades comparer #1 50% ä-").FullName;
    private readonly CapturingLogger<DatabaseBackupComparer> _logger = new();
    private readonly string _earlier;
    private readonly string _later;

    public DatabaseBackupComparerTests()
    {
        _earlier = Path.Combine(_folder, "earlier.db");
        _later = Path.Combine(_folder, "later.db");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task CompareAsync_ReturnsSameSchema_WhenOnlyRecordsWereAdded()
    {
        await CreateAsync(migrateLater: false);
        await ExecuteAsync("INSERT INTO Grades (Id, GradeBucketId, StudentId, Value, RecordedOn) VALUES (9, 1, 1, '1.0', '2026-03-01')");

        Assert.Equal(DatabaseBackupComparison.SameSchema, await CompareAsync());
    }

    [Fact]
    public async Task CompareAsync_ReturnsSameRecords_WhenTheDatabaseWasOnlyMigrated()
    {
        await CreateAsync(migrateLater: true);

        Assert.Equal(DatabaseBackupComparison.SameRecords, await CompareAsync());
        Assert.Equal([_earlier, _later], Directory.GetFiles(_folder).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task CompareAsync_IgnoresTheCopyOfAnUnfinishedTableRebuild()
    {
        await CreateAsync(migrateLater: true);
        await ExecuteAsync("CREATE TABLE ef_temp_Grades AS SELECT * FROM Grades");

        Assert.Equal(DatabaseBackupComparison.SameRecords, await CompareAsync());
    }

    [Theory]
    [InlineData("INSERT INTO Grades (Id, GradeBucketId, StudentId, Value, RecordedOn) VALUES (9, 1, 1, '1.0', '2026-03-01')")]
    [InlineData("UPDATE Grades SET Value = '2.30' WHERE Id = 1")]
    [InlineData("UPDATE Grades SET Comment = 'new' WHERE Id = 1")]
    [InlineData("UPDATE Students SET LastName = 'student one'")]
    [InlineData("DELETE FROM Grades WHERE Id = 1")]
    [InlineData("UPDATE Grades SET VoidedOn = '2026-03-01'")]
    [InlineData("INSERT INTO FinalGrades (Id, SubjectInstanceId, StudentId, OverrideValue) VALUES (1, 1, 1, '2.0')")]
    [InlineData("DROP TABLE Notes")]
    [InlineData("ALTER TABLE Notes DROP COLUMN Category")]
    public async Task CompareAsync_ReturnsRecordsMayDiffer_WhenAnythingElseChangedToo(string sql)
    {
        await CreateAsync(migrateLater: true);
        await ExecuteAsync(sql);

        Assert.Equal(DatabaseBackupComparison.RecordsMayDiffer, await CompareAsync());
    }

    [Theory]
    [InlineData("ALTER TABLE Items ADD COLUMN Count INTEGER NOT NULL DEFAULT 1", DatabaseBackupComparison.SameRecords)]
    [InlineData("ALTER TABLE Items ADD COLUMN Count INTEGER NOT NULL DEFAULT 1; UPDATE Items SET Count = 2", DatabaseBackupComparison.RecordsMayDiffer)]
    [InlineData("CREATE TABLE Others (Name TEXT)", DatabaseBackupComparison.SameRecords)]
    [InlineData("CREATE TABLE Others (Name TEXT); INSERT INTO Others VALUES (NULL)", DatabaseBackupComparison.RecordsMayDiffer)]
    [InlineData("CREATE TABLE Others (Name TEXT); UPDATE Items SET Name = 'ABC'", DatabaseBackupComparison.RecordsMayDiffer)]
    [InlineData("CREATE TABLE Others (Name TEXT); INSERT INTO Items VALUES ('abc')", DatabaseBackupComparison.RecordsMayDiffer)]
    public async Task CompareAsync_DecidesByContent_ForSchemasTheAppDoesNotHaveYet(string sql, DatabaseBackupComparison expected)
    {
        await ExecuteAsync(
            """
            CREATE TABLE __EFMigrationsHistory (MigrationId TEXT, ProductVersion TEXT);
            CREATE TABLE Items (Name TEXT COLLATE NOCASE);
            INSERT INTO Items VALUES ('abc');
            """);
        File.Copy(_later, _earlier);
        await ExecuteAsync(sql);

        Assert.Equal(expected, await CompareAsync());
    }

    [Fact]
    public async Task CompareAsync_ReturnsRecordsMayDifferAndLogsNoPath_WhenABackupIsUnreadable()
    {
        await CreateAsync(migrateLater: false);
        await File.WriteAllTextAsync(_earlier, new string('x', 5000));

        Assert.Equal(DatabaseBackupComparison.RecordsMayDiffer, await CompareAsync());
        Assert.DoesNotContain("earlier", Assert.Single(_logger.Entries).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CompareAsync_ReturnsRecordsMayDiffer_WhenSomebodyOpenedABackup()
    {
        await CreateAsync(migrateLater: false);
        await File.WriteAllTextAsync(_earlier + "-wal", string.Empty);

        Assert.Equal(DatabaseBackupComparison.RecordsMayDiffer, await CompareAsync());
    }

    private Task<DatabaseBackupComparison> CompareAsync() => new DatabaseBackupComparer(_logger).CompareAsync(_earlier, _later);

    private async Task CreateAsync(bool migrateLater)
    {
        await using (var context = CreateContext(_later))
        {
            await context.GetService<IMigrator>().MigrateAsync(EarlierMigration);
        }

        await ExecuteAsync(
            """
            INSERT INTO SchoolYears (Id, Label, StartDate, EndDate, Status) VALUES (1, '2025/26', '2025-08-01', '2026-07-31', 'Active');
            INSERT INTO Students (Id, FirstName, LastName, Status) VALUES (1, 'Test', 'Student One', 'Active');
            INSERT INTO ClassGroups (Id, CohortLabel, FoundedInSchoolYearId, Status) VALUES (1, 'Test cohort', 1, 'Active');
            INSERT INTO ClassInstances (Id, ClassGroupId, Name, SchoolYearId, Status) VALUES (1, 1, '5A', 1, 'Active');
            INSERT INTO Subjects (Id, IsActive, Name, ShortCode) VALUES (1, 1, 'Subject A', 'SA');
            INSERT INTO SubjectInstances (Id, ClassInstanceId, SubjectId) VALUES (1, 1, 1);
            INSERT INTO GradeBuckets (Id, SubjectInstanceId, Name, Weight, SortOrder) VALUES (1, 1, 'Written', '100.0', 1);
            INSERT INTO Grades (Id, GradeBucketId, StudentId, Value, RecordedOn) VALUES (1, 1, 1, '2.3', '2026-01-10'), (2, 1, 1, '2.7', '2026-02-10');
            """);
        File.Copy(_later, _earlier);
        if (migrateLater)
        {
            await using var context = CreateContext(_later);
            await context.Database.MigrateAsync();
        }
    }

    private static AppDbContext CreateContext(string path) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(SqliteTestDatabase.ConnectionStringFor(path)).Options);

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Every caller passes a constant.")]
    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqliteConnection(SqliteTestDatabase.ConnectionStringFor(_later));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        _ = await command.ExecuteNonQueryAsync();
    }
}
