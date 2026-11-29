using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using NexGrades.App.Updates;

namespace NexGrades.App.Infrastructure;

/// <summary>
/// <see cref="IAppRestarter"/> that starts the same executable with the same arguments once the exit handler has
/// released its files. When an update is installed on exit the updater restarts the app, so no second process is started.
/// </summary>
public sealed partial class AppRestarter : IAppRestarter
{
    private readonly UpdateCoordinator _coordinator;
    private readonly IAppShutdown _shutdown;
    private readonly ILogger<AppRestarter> _logger;
    private readonly Action<ProcessStartInfo> _launcher;
    private readonly Func<string?> _processPath;
    private readonly Func<IEnumerable<string>> _arguments;

    private bool _requested;

    /// <summary>Creates the restarter.</summary>
    /// <param name="coordinator">Told to restart the app after an update that is installed on exit.</param>
    /// <param name="shutdown">Ends the app.</param>
    /// <param name="logger">Logs a failed start with a constant message.</param>
    public AppRestarter(UpdateCoordinator coordinator, IAppShutdown shutdown, ILogger<AppRestarter> logger)
        : this(
            coordinator,
            shutdown,
            logger,
            startInfo => _ = Process.Start(startInfo),
            () => Environment.ProcessPath,
            () => Environment.GetCommandLineArgs().Skip(1))
    {
    }

    /// <summary>Creates the restarter with its own process start and command line, for tests.</summary>
    /// <param name="coordinator">Told to restart the app after an update that is installed on exit.</param>
    /// <param name="shutdown">Ends the app.</param>
    /// <param name="logger">Logs a failed start with a constant message.</param>
    /// <param name="launcher">Starts the process.</param>
    /// <param name="processPath">Gives the path of the running executable.</param>
    /// <param name="arguments">Gives the arguments of the running process, without the executable.</param>
    internal AppRestarter(
        UpdateCoordinator coordinator,
        IAppShutdown shutdown,
        ILogger<AppRestarter> logger,
        Action<ProcessStartInfo> launcher,
        Func<string?> processPath,
        Func<IEnumerable<string>> arguments)
    {
        _coordinator = coordinator;
        _shutdown = shutdown;
        _logger = logger;
        _launcher = launcher;
        _processPath = processPath;
        _arguments = arguments;
    }

    /// <inheritdoc />
    public void RequestRestart()
    {
        _requested = true;
        _coordinator.RequestRestartOnExit();
        _shutdown.Shutdown();
    }

    /// <inheritdoc />
    public void LaunchRequestedProcess(bool updateApplied)
    {
        if (!_requested || updateApplied)
        {
            return;
        }

        var path = _processPath();
        if (string.IsNullOrEmpty(path))
        {
            LogNoProcessPath();
            return;
        }

        var startInfo = new ProcessStartInfo { FileName = path, UseShellExecute = false };
        foreach (var argument in _arguments())
        {
            startInfo.ArgumentList.Add(argument);
        }

        try
        {
            _launcher(startInfo);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            // Only the type: the message can carry the path, which carries the Windows user name.
            LogStartFailed(ex.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The app could not restart because its executable path is unknown")]
    private partial void LogNoProcessPath();

    [LoggerMessage(Level = LogLevel.Error, Message = "The app could not start again after closing: {ExceptionType}")]
    private partial void LogStartFailed(string exceptionType);
}
