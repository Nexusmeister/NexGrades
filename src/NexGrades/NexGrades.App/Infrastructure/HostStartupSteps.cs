using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NexGrades.App.Localization;
using NexGrades.App.Logging;
using NexGrades.App.Storage;
using NexGrades.App.Theming;
using NexGrades.Data.Diagnostics;
using NexGrades.Domain.SchoolYears;
using NexGrades.ServiceDefaults;

namespace NexGrades.App.Infrastructure;

/// <summary>
/// The production <see cref="IStartupSteps"/>: each step works on the application host that
/// <see cref="CreateHost"/> builds. A step that needs the host before it exists fails with an
/// <see cref="InvalidOperationException"/>, which <see cref="StartupSequence"/> reports like any other failure.
/// </summary>
/// <param name="createHost">Builds the host; the caller keeps its own reference to it for shutdown.</param>
/// <param name="crashLogger">Resolves the crash logger, used to report a failure when the host's logger is not available.</param>
/// <param name="errorDialog">Shows the startup failure to the user.</param>
/// <param name="exit">Ends the application with the given exit code.</param>
public sealed partial class HostStartupSteps(
    Func<IHost> createHost,
    Func<ILogger?> crashLogger,
    IStartupErrorDialog errorDialog,
    Action<int> exit) : IStartupSteps
{
    private IHost? _host;
    private Activity? _startup;
    private AsyncServiceScope? _scope;

    /// <inheritdoc />
    public void CreateHost() => _host = createHost();

    /// <inheritdoc />
    public void InitializeDiagnostics()
    {
        var host = RequireHost();

        StartupDiagnostics.LogStartup(
            host.Services.GetRequiredService<ILogger<App>>(),
            host.Services.GetRequiredService<ILoggerFactory>(),
            host.Services.GetRequiredService<IHostEnvironment>(),
            host.Services.GetRequiredService<DatabaseLocation>(),
            host.Services.GetRequiredService<IAppDataPaths>());

        InitializeTelemetrySafely(host);

        _startup = NexGradesTelemetry.ActivitySource.StartActivity("App.Startup");
    }

    /// <inheritdoc />
    public Task InitializeLanguageAsync() =>
        RequireHost().Services.GetRequiredService<AppLanguageService>()
            .InitializeAsync(CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);

    /// <inheritdoc />
    public void ApplyLanguage()
    {
        var services = RequireHost().Services;
        if (!UiCultureApplier.Apply(services.GetRequiredService<AppLanguageService>().Cultures))
        {
            LogLanguageOverrideFailed(services.GetRequiredService<ILogger<App>>());
        }
    }

    /// <inheritdoc />
    public void RelocateLegacyDatabase()
    {
        var services = RequireHost().Services;
        if (services.GetRequiredService<DatabaseLocation>().IsOverride)
        {
            return;
        }

        var paths = services.GetRequiredService<IAppDataPaths>();
        paths.EnsureCreated();
        services.GetRequiredService<LegacyDatabaseRelocator>()
            .Relocate([AppContext.BaseDirectory, Environment.CurrentDirectory], paths.DatabaseFilePath);
    }

    /// <inheritdoc />
    public Task MigrateDatabaseAsync()
    {
        _scope = RequireHost().Services.CreateAsyncScope();

        // Backs up an existing database before migrating it; a failed backup stops the start with the data unchanged.
        return _scope.Value.ServiceProvider.GetRequiredService<StartupDatabaseMigrator>().RunAsync(CancellationToken.None);
    }

    /// <inheritdoc />
    public Task EnsureActiveYearAsync()
    {
        var scope = _scope ?? throw new InvalidOperationException("The database scope has not been created yet.");
        return scope.ServiceProvider.GetRequiredService<SchoolYearService>().EnsureActiveYearAsync(CancellationToken.None);
    }

    /// <inheritdoc />
    public Task ApplyThemeAsync() =>
        // Must run before the window is shown (StartHostAsync), so it opens in the saved theme without a flash.
        RequireHost().Services.GetRequiredService<AppThemeService>().InitializeAsync();

    /// <inheritdoc />
    public Task StartHostAsync() => RequireHost().StartAsync();

    /// <inheritdoc />
    public void RecordSuccess()
    {
        // The window is shown by ApplicationHostService.StartAsync, so this is the time to a usable UI.
        _ = _startup?.SetTag(NexGradesTelemetry.OutcomeTag, NexGradesTelemetry.Outcomes.Success);
        RecordStartupDuration(NexGradesTelemetry.Outcomes.Success);
    }

    /// <inheritdoc />
    public async ValueTask ReleaseDatabaseScopeAsync()
    {
        if (_scope is { } scope)
        {
            _scope = null;
            await scope.DisposeAsync();
        }
    }

    /// <summary>
    /// Hands a startup failure to <see cref="StartupFailureHandler"/>. Everything that can throw (telemetry, the log
    /// folder) is passed as a delegate so the handler runs it guarded and always reaches the dialog and the exit.
    /// </summary>
    /// <param name="exception">The startup failure.</param>
    public void ReportFailure(Exception exception)
    {
        var host = _host;
        var startup = _startup;
        new StartupFailureHandler(errorDialog, exit).Handle(
            exception,
            () => host?.Services.GetService<ILogger<App>>(),
            crashLogger,
            // Only mention the folder when the file logger was actually created.
            () => FileLogging.IsActive ? AppDataPaths.CreateDefault().LogDirectory : null,
            failure =>
            {
                if (host is null)
                {
                    return;
                }

                NexGradesTelemetry.MarkFailed(startup, failure);
                _ = startup?.SetTag(NexGradesTelemetry.OutcomeTag, NexGradesTelemetry.Outcomes.Error);
                RecordStartupDuration(NexGradesTelemetry.Outcomes.Error);
            });
    }

    /// <inheritdoc />
    public void EndStartupActivity()
    {
        _startup?.Dispose();
        _startup = null;
    }

    private IHost RequireHost() =>
        _host ?? throw new InvalidOperationException("The application host has not been created yet.");

    /// <summary>
    /// Creates the trace and meter listeners now rather than in <c>host.StartAsync</c>, so the startup span and the
    /// migration are not missed. Telemetry is a diagnostic aid: if it cannot be set up (for example the exporter
    /// rejects its configuration), the app runs without it instead of failing to start. Only this call is guarded.
    /// </summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Telemetry must never prevent the app from starting.")]
    private static void InitializeTelemetrySafely(IHost host)
    {
        try
        {
            _ = host.Services.InitializeTelemetry();
        }
        catch (Exception ex)
        {
            // Only the type is logged: the exception message could carry configuration values.
            var exceptionType = ex.GetType().Name;
            LogTelemetryDisabled(host.Services.GetRequiredService<ILogger<App>>(), exceptionType);
        }
    }

    private static void RecordStartupDuration(string outcome)
    {
        using var process = Process.GetCurrentProcess();
        NexGradesTelemetry.StartupDuration.Record(
            // Both sides in UTC so a daylight saving change since process start cannot skew the duration.
            (DateTime.UtcNow - process.StartTime.ToUniversalTime()).TotalSeconds,
            new KeyValuePair<string, object?>(NexGradesTelemetry.OutcomeTag, outcome));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Telemetry is disabled: {ExceptionType}")]
    private static partial void LogTelemetryDisabled(ILogger logger, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The WPF language default could not be overridden; XAML-bound dates and numbers use en-US formatting")]
    private static partial void LogLanguageOverrideFailed(ILogger logger);
}
