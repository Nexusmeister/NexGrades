using System.Diagnostics;

namespace NexGrades.Tests.TestSupport;

/// <summary>
/// A second process that is in the middle of migrating a database, as a killed or a second instance of the app would
/// be. Disposing it kills it.
/// </summary>
internal sealed class MigrationProcess : IDisposable
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(60);

    private readonly Process _process;

    private MigrationProcess(Process process) => _process = process;

    /// <summary>Starts the process and returns once it is about to run the command that contains <paramref name="commandPart"/>.</summary>
    public static async Task<MigrationProcess> StartAndPauseBeforeAsync(string databasePath, string commandPart)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add(typeof(MigrationProcess).Assembly.Location);
        start.ArgumentList.Add(databasePath);
        start.ArgumentList.Add(commandPart);

        var process = Process.Start(start) ?? throw new InvalidOperationException("The migration process did not start.");
        var migration = new MigrationProcess(process);
        try
        {
            using var timeout = new CancellationTokenSource(_timeout);
            var line = await process.StandardOutput.ReadLineAsync(timeout.Token);
            return line == MigrationProcessProgram.PausedLine
                ? migration
                : throw new InvalidOperationException($"The migration process did not reach the command: {line}");
        }
        catch
        {
            migration.Dispose();
            throw;
        }
    }

    /// <summary>Kills a process that migrates <paramref name="databasePath"/> right before the command that contains <paramref name="commandPart"/>.</summary>
    public static async Task KillBeforeAsync(string databasePath, string commandPart)
    {
        using var migration = await StartAndPauseBeforeAsync(databasePath, commandPart);
        await migration.KillAsync();
    }

    public async Task KillAsync()
    {
        using var timeout = new CancellationTokenSource(_timeout);
        _process.Kill();
        await _process.WaitForExitAsync(timeout.Token);
    }

    /// <summary>Lets the migration go on, and waits until the process has ended by itself.</summary>
    /// <returns>The exit code; 0 means that the migration succeeded.</returns>
    public async Task<int> ContinueToEndAsync()
    {
        using var timeout = new CancellationTokenSource(_timeout);
        await _process.StandardInput.WriteLineAsync();
        await _process.StandardInput.FlushAsync(timeout.Token);
        await _process.WaitForExitAsync(timeout.Token);
        return _process.ExitCode;
    }

    public void Dispose()
    {
        if (!_process.HasExited)
        {
            _process.Kill();
            _ = _process.WaitForExit(_timeout);
        }

        _process.Dispose();
    }
}
