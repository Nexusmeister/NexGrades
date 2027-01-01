using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using NexGrades.Data;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Data.Services;

/// <summary>Temporary, to be removed: what the first connections after a kill run into on Windows.</summary>
public sealed class KillDiagnosticsTests
{
    [Fact]
    public async Task Diagnose_AfterAKill()
    {
        var log = new StringBuilder();
        for (var round = 0; round < 16; round++)
        {
            var folder = Directory.CreateTempSubdirectory("nexgrades-diag-").FullName;
            var path = Path.Combine(folder, "app.db");
            var cs = SqliteTestDatabase.ConnectionStringFor(path);
            await using (var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(cs).Options))
            {
                await context.GetService<IMigrator>().MigrateAsync("20261027190646_AddNoteArchivedOn");
            }

            var exclusiveFirst = round % 2 == 1;
            await MigrationProcess.KillBeforeAsync(path, "CREATE TABLE \"FinalGrades\"");
            var clock = Stopwatch.StartNew();
            _ = log.Append(CultureInfo.InvariantCulture, $"\nround {round} exclusiveFirst={exclusiveFirst}:");
            for (var attempt = 0; attempt < 400; attempt++)
            {
                var at = clock.Elapsed.TotalMilliseconds;
                try
                {
                    await using var connection = new SqliteConnection(cs);
                    await connection.OpenAsync();
                    await using var command = connection.CreateCommand();
                    command.CommandText = exclusiveFirst
                        ? "PRAGMA locking_mode = EXCLUSIVE; SELECT COUNT(*) FROM \"__EFMigrationsLock\""
                        : "SELECT COUNT(*) FROM \"__EFMigrationsLock\"";
                    _ = await command.ExecuteScalarAsync();
                    _ = log.Append(CultureInfo.InvariantCulture, $" ok@{at:F0}ms(attempt {attempt})");
                    break;
                }
                catch (SqliteException ex)
                {
                    if (attempt < 6)
                    {
                        _ = log.Append(CultureInfo.InvariantCulture, $" {ex.SqliteErrorCode}/{ex.SqliteExtendedErrorCode}@{at:F0}ms");
                    }

                    await Task.Delay(10);
                }
            }
        }

        Assert.Fail(log.ToString());
    }
}
