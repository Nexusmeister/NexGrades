#nullable enable

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.Data.Services;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Data.Migrations;

/// <summary>
/// The upgrade of a school that a released beta wrote through its own services: every row stays as it was, every
/// average, proposal, final grade and export cell is the one the beta computed, and the schema ends up as that of a new
/// database.
/// </summary>
/// <remarks>
/// <c>ReleasedBeta/school.sql</c> is that database as text: the schema and the migration history as the beta wrote them,
/// and every row. So a released migration that was edited afterwards is noticed, because it does not run again on such a
/// database. <c>ReleasedBeta/school.answers.txt</c> is what the beta computed from it
/// (<see cref="ReleasedBetaAnswers"/>). <c>tools/released-beta-fixture</c> writes both files. The school has a closed, an
/// active and a planned year, archived and renamed classes, voided grades and assessments, overrides, notes, exempt
/// students and an unlocked correction, all with synthetic names.
/// </remarks>
public sealed class ReleasedBetaUpgradeTests() : MigrationUpgradeTestBase(PreviousMigration, Migration, Read("school.sql"))
{
    // The newest migration of the released betas.
    private const string PreviousMigration = "20261209134011_AddGradeBucketArchivedOn";

    private const string Migration = "20270101060722_AddGradeLevels";

    // The day the answers were computed for.
    private static readonly DateTime Now = new(2026, 10, 1);

    private static string Read(string file) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "Migrations", "ReleasedBeta", file)).ReplaceLineEndings("\n");

    /// <summary>Creates the database from the beta's script alone, without running any migration of this build.</summary>
    protected override async Task SeedPreviousVersionAsync()
    {
        await using var connection = new SqliteConnection(SqliteTestDatabase.ConnectionStringFor(DatabasePath));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = Read("school.sql");
        _ = await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task RunAsync_KeepsEveryRowAndEveryGrade_OfASchoolThatAReleasedBetaWrote()
    {
        await SeedPreviousVersionAsync();
        Assert.Empty(await QueryAsync(DatabasePath, "PRAGMA foreign_key_check"));
        var released = await AppliedMigrationsAsync(DatabasePath);
        Assert.Equal(PreviousMigration, released[^1]);
        var before = await DumpAsync(DatabasePath);
        Assert.Equal(1013, before["Grades"].Rows.Count);
        var backups = 0;

        await new DatabaseMigrationService(new Factory(Options()), NullLogger<DatabaseMigrationService>.Instance)
            .RunAsync(_ =>
            {
                backups++;
                return Task.CompletedTask;
            });

        Assert.Equal(1, backups);
        var applied = await AppliedMigrationsAsync(DatabasePath);
        Assert.Equal(released, applied.Take(released.Count));
        Assert.Contains(Migration, applied);
        AssertSameData(before, await DumpAsync(DatabasePath, before));
        Assert.Equal(["integrity_check=ok"], await QueryAsync(DatabasePath, "PRAGMA integrity_check"));
        var expected = Read("school.answers.txt");
        var actual = await ReleasedBetaAnswers.ReadAsync(new Factory(Options()), Now);
        Assert.Equal(expected.Split('\n'), actual.Split('\n'));
    }

    // A released migration that was edited would change a new database, but not one that had applied it already.
    [Fact]
    public async Task RunAsync_GivesTheSchemaOfANewDatabase_ToADatabaseOfAReleasedBeta()
    {
        await SeedPreviousVersionAsync();
        var fresh = DatabasePath + ".new";
        DeleteOnDispose(fresh);
        await new DatabaseMigrationService(new Factory(OptionsFor(fresh)), NullLogger<DatabaseMigrationService>.Instance).RunAsync();

        await new DatabaseMigrationService(new Factory(Options()), NullLogger<DatabaseMigrationService>.Instance).RunAsync();

        Assert.Equal(await SchemaAsync(fresh), await SchemaAsync(DatabasePath));
        Assert.Equal(await AppliedMigrationsAsync(fresh), await AppliedMigrationsAsync(DatabasePath));
    }

    // Tables, columns, indexes and foreign keys, without the spelling of the statements that created them.
    private static async Task<List<string>> SchemaAsync(string path)
    {
        const string Tables = "sqlite_master AS m";
        const string IsTable = "m.type = 'table' AND m.name NOT LIKE 'sqlite\\_%' ESCAPE '\\'";
        return
        [
            .. await QueryAsync(path, $"SELECT m.name AS t, instr(m.sql, 'AUTOINCREMENT') > 0 AS counter, c.name, c.type, c.\"notnull\", c.dflt_value, c.pk FROM {Tables}, pragma_table_info(m.name) AS c WHERE {IsTable} ORDER BY t, c.name"),
            .. await QueryAsync(path, $"SELECT m.name AS t, i.name, i.\"unique\", i.partial, x.seqno, x.name AS col FROM {Tables}, pragma_index_list(m.name) AS i, pragma_index_info(i.name) AS x WHERE {IsTable} ORDER BY t, i.name, x.seqno"),
            .. await QueryAsync(path, $"SELECT m.name AS t, f.\"from\", f.\"table\", f.\"to\", f.on_delete FROM {Tables}, pragma_foreign_key_list(m.name) AS f WHERE {IsTable} ORDER BY t, f.\"from\""),
            .. await QueryAsync(path, "SELECT name, sql FROM sqlite_master WHERE type = 'index' AND sql LIKE '% WHERE %' ORDER BY name"),
        ];
    }
}
