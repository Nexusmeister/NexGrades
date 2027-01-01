using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using NexGrades.Data;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Data.Migrations;

/// <summary>
/// No migration may rebuild a table. On SQLite EF Core commits a rebuild in several transactions, so a process killed
/// between two of them leaves the schema half changed, and the migration can neither go on nor start again (issue 381).
/// The migrations come from the context, so every new one is checked without a change here.
/// </summary>
public sealed class NoTableRebuildMigrationTests
{
    // The prefix of the table EF Core copies into when it rebuilds one.
    private const string RebuildMarker = "ef_temp_";

    // The one exception: it adds the foreign key from Grades to Assessments, which SQLite can only do with a rebuild,
    // and it had already been released when the rule was made. A released migration must not be edited, because
    // databases that applied it would not be migrated again. Do not add further names here.
    private const string ReleasedRebuild = "20261114150618_AddAssessmentsAndGradeVoidedOn";

    [Fact]
    public void GenerateScript_RebuildsNoTable_ForAnyMigrationButTheReleasedException()
    {
        using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(SqliteTestDatabase.ConnectionStringFor(":memory:"))
            .Options);
        var migrator = context.GetService<IMigrator>();
        var previous = Migration.InitialDatabase;
        var rebuilding = new List<string>();

        // One script per migration, so the failure names the migration. Nothing is applied to a database.
        foreach (var migration in context.Database.GetMigrations())
        {
            if (migrator.GenerateScript(previous, migration).Contains(RebuildMarker, StringComparison.OrdinalIgnoreCase))
            {
                rebuilding.Add(migration);
            }

            previous = migration;
        }

        // Fails also when the exception is no longer found, which would mean the check no longer detects a rebuild.
        Assert.Equal([ReleasedRebuild], rebuilding);
    }
}
