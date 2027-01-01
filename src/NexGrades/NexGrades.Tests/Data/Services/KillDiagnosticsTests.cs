using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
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
    internal static readonly ConcurrentQueue<string> SqliteLog = new();

    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255", Justification = "Temporary.")]
    internal static void CaptureSqliteLog()
    {
        SQLitePCL.Batteries_V2.Init();
        _ = SQLitePCL.raw.sqlite3_config_log((_, code, message) => SqliteLog.Enqueue($"[{DateTime.Now:ss.fff} {code}: {message}]"), null);
    }

    [Fact]
    public async Task Diagnose_AfterAKill()
    {
        var log = new StringBuilder();
        for (var round = 0; round < 20; round++)
        {
            var folder = Directory.CreateTempSubdirectory("nexgrades-diag-").FullName;
            var path = Path.Combine(folder, "app.db");
            var cs = SqliteTestDatabase.ConnectionStringFor(path);
            await using (var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(cs).Options))
            {
                await context.GetService<IMigrator>().MigrateAsync("20261027190646_AddNoteArchivedOn");
            }

            await MigrationProcess.KillBeforeAsync(path, "CREATE TABLE \"FinalGrades\"");
            var clock = Stopwatch.StartNew();
            _ = log.Append(CultureInfo.InvariantCulture, $"\nround {round}:");
            for (var attempt = 0; attempt < 4000; attempt++)
            {
                var at = clock.Elapsed.TotalMilliseconds;
                try
                {
                    await using var connection = new SqliteConnection(cs);
                    await connection.OpenAsync();
                    await using var command = connection.CreateCommand();
                    command.CommandText = "SELECT COUNT(*) FROM \"__EFMigrationsLock\"";
                    _ = await command.ExecuteScalarAsync();
                    _ = log.Append(CultureInfo.InvariantCulture, $" ok@{at:F1}ms(attempt {attempt})");
                    break;
                }
                catch (SqliteException ex)
                {
                    if (attempt < 3)
                    {
                        _ = log.Append(CultureInfo.InvariantCulture, $" {ex.SqliteExtendedErrorCode}@{at:F1}ms");
                    }
                }
            }
        }

        Assert.Fail(log + "\nround logs: " + string.Join("\nround log ", SqliteLog.Where(m => !m.Contains(" 14: ", StringComparison.Ordinal)).Take(30)));
    }
}
