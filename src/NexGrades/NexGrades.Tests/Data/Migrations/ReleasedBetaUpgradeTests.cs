#nullable enable

using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.Data.Services;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Data.Migrations;

/// <summary>
/// The upgrade of a school that a released beta wrote through its own services: every row stays as it was, and every
/// average, proposal, final grade and export cell is the one the beta computed.
/// </summary>
/// <remarks>
/// <c>ReleasedBeta/school.sql</c> holds the rows of that database as text, and <c>ReleasedBeta/school.answers.txt</c>
/// what <c>v0.1.0-beta.190</c> computed from it (<see cref="ReleasedBetaAnswers"/>). It has a closed, an active and a
/// planned year, archived and renamed classes, voided grades and assessments, overrides, notes, exempt students and an
/// unlocked correction, all with synthetic names. <c>v0.1.0-beta.166</c> wrote the same rows.
/// </remarks>
public sealed class ReleasedBetaUpgradeTests() : MigrationUpgradeTestBase(PreviousMigration, Migration, ReadSeed())
{
    // The newest migration of the released betas.
    private const string PreviousMigration = "20261209134011_AddGradeBucketArchivedOn";

    private const string Migration = "20270101060722_AddGradeLevels";

    // The day the answers were computed for.
    private static readonly DateTime Now = new(2026, 10, 1);

    private static string Read(string file) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "Migrations", "ReleasedBeta", file)).ReplaceLineEndings("\n");

    // The rows are listed table by table, so the foreign keys can only be checked once all of them are there.
    private static string ReadSeed() => "PRAGMA foreign_keys = OFF;\n" + Read("school.sql");

    [Fact]
    public async Task RunAsync_KeepsEveryRowAndEveryGrade_OfASchoolThatAReleasedBetaWrote()
    {
        await SeedPreviousVersionAsync();
        Assert.Empty(await QueryAsync(DatabasePath, "PRAGMA foreign_key_check"));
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
        Assert.Contains(Migration, await AppliedMigrationsAsync(DatabasePath));
        AssertSameData(before, await DumpAsync(DatabasePath, before));
        Assert.Equal(["integrity_check=ok"], await QueryAsync(DatabasePath, "PRAGMA integrity_check"));
        var expected = Read("school.answers.txt");
        var actual = await ReleasedBetaAnswers.ReadAsync(new Factory(Options()), Now);
        Assert.Equal(expected.Split('\n'), actual.Split('\n'));
    }
}
