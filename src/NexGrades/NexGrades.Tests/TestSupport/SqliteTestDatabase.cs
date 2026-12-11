using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NexGrades.Data;

namespace NexGrades.Tests.TestSupport;

/// <summary>
/// A real SQLite database file (migrated, on disk, not in-memory), so tests exercise the actual provider
/// (decimal-as-TEXT mapping, string-enum conversions, unique indexes, transactions) rather than a fake.
/// <para>
/// Pooling is off so each context releases its file handle on dispose and <see cref="Dispose"/> can delete the file
/// without <c>SqliteConnection.ClearAllPools</c>. That call is process-wide: run from one test's teardown it closes
/// native handles that another, parallel test is just opening, which surfaced as intermittent
/// <c>ObjectDisposedException: SQLitePCL.sqlite3</c> failures.
/// </para>
/// </summary>
internal sealed class SqliteTestDatabase : IDisposable
{
    public string DbPath { get; }

    /// <summary>The unpooled connection string, for contexts that need different interceptors than <see cref="Options"/>.</summary>
    public string ConnectionString => ConnectionStringFor(DbPath);

    public DbContextOptions<AppDbContext> Options { get; }

    /// <summary>An unpooled connection string for any database file, so no handle outlives its context.</summary>
    public static string ConnectionStringFor(string path) => $"Data Source={path};Pooling=False";

    public SqliteTestDatabase(params IInterceptor[] interceptors)
    {
        DbPath = Path.Combine(Path.GetTempPath(), $"nexgrades-test-{Guid.NewGuid():N}.db");

        // Row-limiting guard: Take/First/Single without OrderBy gives an unspecified row, so a regression fails the test
        // instead of only logging a warning in production (issue 339).
        var builder = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(ConnectionString)
            .ConfigureWarnings(w => w.Throw(CoreEventId.RowLimitingOperationWithoutOrderByWarning));
        if (interceptors.Length > 0)
        {
            builder.AddInterceptors(interceptors);
        }

        Options = builder.Options;

        File.Copy(MigratedTemplate.Value, DbPath);
    }

    /// <summary>
    /// One fully migrated, closed database file per test process. Migrating is the slow part of building a test
    /// database, so each test copies this file instead. The copy is a plain file: the template connection is unpooled and
    /// disposed before the file is used, so no journal or WAL file is left beside it.
    /// </summary>
    private static readonly Lazy<string> MigratedTemplate = new(CreateTemplate, LazyThreadSafetyMode.ExecutionAndPublication);

    private static string CreateTemplate()
    {
        var path = Path.Combine(Path.GetTempPath(), $"nexgrades-test-template-{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(ConnectionStringFor(path)).Options;
        using (var context = new AppDbContext(options))
        {
            context.Database.Migrate();
        }

        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
                // Best-effort cleanup of a temp file.
            }
        };
        return path;
    }

    public AppDbContext CreateContext() => new(Options);

    /// <summary>
    /// A factory over this database, for the Domain services, which open their own short-lived context per
    /// operation. Assert against a fresh <see cref="CreateContext"/> afterwards: a context that seeded the
    /// data still tracks the old values and would not see the service's writes.
    /// </summary>
    public IDbContextFactory<AppDbContext> CreateContextFactory() => new TestDbContextFactory(Options);

    private sealed class TestDbContextFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);
    }

    public void Dispose()
    {
        try
        {
            File.Delete(DbPath);
        }
        catch (IOException)
        {
            // Best-effort cleanup; a lingering temp file doesn't fail the test run.
        }
    }
}
