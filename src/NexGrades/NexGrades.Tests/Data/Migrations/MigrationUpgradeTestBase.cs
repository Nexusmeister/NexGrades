#nullable enable

using System.Data.Common;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using NexGrades.Data;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Data.Migrations;

/// <summary>
/// The upgrade of a seeded database by one migration: seeding the version before it, comparing every row, and
/// interrupting the migration. The seed is SQL, because the model already has the new columns.
/// </summary>
/// <param name="previousMigration">The migration that the database has before the upgrade.</param>
/// <param name="migration">The migration under test.</param>
/// <param name="seed">The SQL that fills the database before the upgrade.</param>
public abstract class MigrationUpgradeTestBase(string previousMigration, string migration, string seed) : IDisposable
{
    private readonly List<string> _copies = [];

    /// <summary>The database of this test.</summary>
    protected string DatabasePath { get; } = Path.Combine(Path.GetTempPath(), $"nexgrades-upgrade-{Guid.NewGuid():N}.db");

    protected DbContextOptions<AppDbContext> Options(params IInterceptor[] interceptors) => OptionsFor(DatabasePath, interceptors);

    protected static DbContextOptions<AppDbContext> OptionsFor(string path, params IInterceptor[] interceptors) =>
        new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(SqliteTestDatabase.ConnectionStringFor(path))
            .AddInterceptors(interceptors)
            .Options;

    public void Dispose()
    {
        foreach (var path in _copies.Prepend(DatabasePath))
        {
            try
            {
                File.Delete(path);
                File.Delete(path + "-wal");
                File.Delete(path + "-shm");
            }
            catch (IOException)
            {
                // Best-effort cleanup of the temp file.
            }
        }
    }

    protected virtual async Task SeedPreviousVersionAsync()
    {
        await using var context = new AppDbContext(Options());
        await context.GetService<IMigrator>().MigrateAsync(previousMigration);
        await context.Database.ExecuteSqlRawAsync(seed);
    }

    protected async Task MigrateAsync()
    {
        await using var context = new AppDbContext(Options());
        await context.GetService<IMigrator>().MigrateAsync(migration);
    }

    /// <summary>Migrates on to the newest schema, the one that the services of this build read.</summary>
    protected async Task MigrateToLatestAsync()
    {
        await using var context = new AppDbContext(Options());
        await context.Database.MigrateAsync();
    }

    /// <summary>Registers another database file that the test creates.</summary>
    protected void DeleteOnDispose(string path) => _copies.Add(path);

    protected static async Task<List<string>> QueryAsync(string path, string sql)
    {
        await using var connection = new SqliteConnection(SqliteTestDatabase.ConnectionStringFor(path));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
        {
            rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount).Select(i =>
                reader.GetName(i) + "=" + (reader.IsDBNull(i)
                    ? "<null>"
                    : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture)))));
        }

        return rows;
    }

    /// <summary>Every row of every data table, limited to the columns that <paramref name="columns"/> names.</summary>
    protected static async Task<Dictionary<string, (string Columns, List<string> Rows)>> DumpAsync(
        string path, Dictionary<string, (string Columns, List<string> Rows)>? columns = null)
    {
        var tables = await QueryAsync(
            path, "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE '\\_\\_EF%' ESCAPE '\\' ORDER BY name");
        var dump = new Dictionary<string, (string Columns, List<string> Rows)>(StringComparer.Ordinal);
        foreach (var table in tables.Select(t => t["name=".Length..]))
        {
            // sqlite_sequence holds the id counters; it is compared like the other tables.
            var names = columns is null
                // Quoted, because some columns are named like SQL keywords.
                ? string.Join(", ", (await QueryAsync(path, $"SELECT name FROM pragma_table_info('{table}') ORDER BY cid"))
                    .Select(c => $"\"{c["name=".Length..]}\""))
                : columns[table].Columns;
            dump[table] = (names, await QueryAsync(path, $"SELECT {names} FROM {table} ORDER BY 1"));
        }

        return dump;
    }

    protected static void AssertSameData(
        Dictionary<string, (string Columns, List<string> Rows)> expected,
        Dictionary<string, (string Columns, List<string> Rows)> actual)
    {
        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), actual.Keys.Order(StringComparer.Ordinal));
        Assert.All(expected, table => Assert.Equal(table.Value.Rows, actual[table.Key].Rows));
    }

    protected static async Task<bool> HasColumnAsync(string path, string table, string column) =>
        (await QueryAsync(path, $"SELECT name FROM pragma_table_info('{table}') WHERE name = '{column}'")).Count == 1;

    protected static async Task<List<string>> AppliedMigrationsAsync(string path)
    {
        await using var context = new AppDbContext(OptionsFor(path));
        return [.. await context.Database.GetAppliedMigrationsAsync()];
    }

    /// <summary>Copies a file that SQLite holds open.</summary>
    protected static void CopyOpenFile(string source, string target)
    {
        using var from = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var to = File.Create(target);
        from.CopyTo(to);
    }

    protected sealed class Factory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);
    }

    /// <summary>Fails the first command that contains a text, after running <c>onHit</c>.</summary>
    protected sealed class FailOnCommand(string text, Action? onHit = null) : DbCommandInterceptor
    {
        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            ThrowIfMatching(command);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            ThrowIfMatching(command);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            ThrowIfMatching(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            ThrowIfMatching(command);
            return ValueTask.FromResult(result);
        }

        private void ThrowIfMatching(DbCommand command)
        {
            if (command.CommandText.Contains(text, StringComparison.Ordinal))
            {
                onHit?.Invoke();
                throw new InvalidOperationException("Simulated interruption.");
            }
        }
    }
}
