using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using NexGrades.Data;
using NexGrades.Data.Services;

namespace NexGrades.Tests.TestSupport;

/// <summary>
/// The entry point of the test assembly, which the test runner never calls. <see cref="MigrationProcess"/> starts the
/// assembly as a real second process with it: the process migrates a database and stops right before one command, so a
/// test can kill it there or let it go on.
/// </summary>
internal static class MigrationProcessProgram
{
    internal const string PausedLine = "paused";
    internal const string AppStartArgument = "--app-start";
    internal const string ReadyLine = "ready";
    internal const string PreMigrationStepLine = "pre-migration step";

    /// <summary>
    /// Migrates the database, stopping once before the given command. With <see cref="AppStartArgument"/> instead of
    /// the command, runs what the start of the app runs.
    /// </summary>
    /// <param name="args">The database file, and a part of the SQL command to stop before.</param>
    public static async Task<int> Main(string[] args)
    {
        if (args.Length != 2)
        {
            await Console.Error.WriteLineAsync("Expected a database file and a part of a SQL command.");
            return 2;
        }

        if (args[1] == AppStartArgument)
        {
            return await StartLikeTheAppAsync(args[0]);
        }

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(SqliteTestDatabase.ConnectionStringFor(args[0]))
            .AddInterceptors(new PausingInterceptor(args[1]))
            .Options;
        await using var context = new AppDbContext(options);
        await context.Database.MigrateAsync();
        return 0;
    }

    // Connections are pooled, as in the app. Prints every log message, so a test can see how far the start got.
    private static async Task<int> StartLikeTheAppAsync(string databasePath)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={databasePath}").Options;
        var service = new DatabaseMigrationService(new OptionsFactory(options), new ConsoleLogger());
        await WriteLineAsync(ReadyLine);
        _ = await Console.In.ReadLineAsync();
        try
        {
            await service.RunAsync(_ => WriteLineAsync(PreMigrationStepLine));
            return 0;
        }
        catch (DatabaseMigrationLockedException)
        {
            return 1;
        }
    }

    private static async Task WriteLineAsync(string line)
    {
        await Console.Out.WriteLineAsync(line);
        await Console.Out.FlushAsync();
    }

    private sealed class OptionsFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);
    }

    private sealed class ConsoleLogger : ILogger<DatabaseMigrationService>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Console.Out.WriteLine(formatter(state, exception));
            Console.Out.Flush();
        }
    }

    private sealed class PausingInterceptor(string commandPart) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            PauseIfReached(command);
            return ValueTask.FromResult(result);
        }

        // EF Core inserts and deletes its lock row with scalar commands.
        public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
        {
            PauseIfReached(command);
            return result;
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<object> result,
            CancellationToken cancellationToken = default)
        {
            PauseIfReached(command);
            return ValueTask.FromResult(result);
        }

        private void PauseIfReached(DbCommand command)
        {
            if (command.CommandText.Contains(commandPart, StringComparison.Ordinal))
            {
                Console.Out.WriteLine(PausedLine);
                Console.Out.Flush();
                _ = Console.In.ReadLine();
            }
        }
    }
}
