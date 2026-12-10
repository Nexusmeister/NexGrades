using System.Globalization;
using NexGrades.App.Infrastructure;

namespace NexGrades.App.Tests.TestSupport;

/// <summary>
/// An <see cref="IStartupSteps"/> that records the order of the calls and can fail at one named step, either
/// synchronously or as a faulted task after the first await.
/// </summary>
internal sealed class RecordingStartupSteps : IStartupSteps
{
    public const string CreateHostStep = "CreateHost";
    public const string InitializeDiagnosticsStep = "InitializeDiagnostics";
    public const string InitializeLanguageStep = "InitializeLanguage";
    public const string ApplyLanguageStep = "ApplyLanguage";
    public const string RelocateLegacyDatabaseStep = "RelocateLegacyDatabase";
    public const string MigrateDatabaseStep = "MigrateDatabase";
    public const string EnsureActiveYearStep = "EnsureActiveYear";
    public const string ApplyThemeStep = "ApplyTheme";
    public const string StartHostStep = "StartHost";
    public const string RecordSuccessStep = "RecordSuccess";
    public const string ReleaseDatabaseScopeStep = "ReleaseDatabaseScope";
    public const string ReportFailureStep = "ReportFailure";
    public const string EndStartupActivityStep = "EndStartupActivity";

    /// <summary>The steps of the startup sequence itself, in order, up to and including the success record.</summary>
    public static readonly string[] SequenceSteps =
    [
        CreateHostStep,
        InitializeDiagnosticsStep,
        InitializeLanguageStep,
        ApplyLanguageStep,
        RelocateLegacyDatabaseStep,
        MigrateDatabaseStep,
        EnsureActiveYearStep,
        ApplyThemeStep,
        StartHostStep,
        RecordSuccessStep,
    ];

    public List<string> Calls { get; } = [];

    /// <summary>The step that fails, or <see langword="null"/> for none.</summary>
    public string? FailAt { get; set; }

    /// <summary>For a task-returning step: fail as a faulted task after <c>Task.Yield()</c> instead of synchronously.</summary>
    public bool FailAsynchronously { get; set; }

    public InvalidOperationException Failure { get; } = new("startup step failed");

    public List<Exception> Reported { get; } = [];

    /// <summary>The culture the thread had when <see cref="StartHostAsync"/> ran.</summary>
    public CultureInfo? CultureAtStartHost { get; private set; }

    /// <summary>A culture <see cref="ApplyLanguage"/> sets on the current thread, or <see langword="null"/> to leave it.</summary>
    public CultureInfo? CultureToApply { get; set; }

    public void CreateHost() => Run(CreateHostStep);

    public void InitializeDiagnostics() => Run(InitializeDiagnosticsStep);

    public Task InitializeLanguageAsync() => RunAsync(InitializeLanguageStep);

    public void ApplyLanguage()
    {
        if (CultureToApply is not null)
        {
            CultureInfo.CurrentCulture = CultureToApply;
        }

        Run(ApplyLanguageStep);
    }

    public void RelocateLegacyDatabase() => Run(RelocateLegacyDatabaseStep);

    public Task MigrateDatabaseAsync() => RunAsync(MigrateDatabaseStep);

    public Task EnsureActiveYearAsync() => RunAsync(EnsureActiveYearStep);

    public Task ApplyThemeAsync() => RunAsync(ApplyThemeStep);

    public Task StartHostAsync()
    {
        CultureAtStartHost = CultureInfo.CurrentCulture;
        return RunAsync(StartHostStep);
    }

    public void RecordSuccess() => Run(RecordSuccessStep);

    public async ValueTask ReleaseDatabaseScopeAsync() => await RunAsync(ReleaseDatabaseScopeStep);

    public void ReportFailure(Exception exception)
    {
        Calls.Add(ReportFailureStep);
        Reported.Add(exception);
    }

    public void EndStartupActivity() => Calls.Add(EndStartupActivityStep);

    private void Run(string step)
    {
        Calls.Add(step);
        if (FailAt == step)
        {
            throw Failure;
        }
    }

    private Task RunAsync(string step)
    {
        Calls.Add(step);
        if (FailAt != step)
        {
            return Task.CompletedTask;
        }

        // A task-returning step may fail before it returns (a thrown exception) or inside the task.
        return FailAsynchronously ? FailAfterYieldAsync() : throw Failure;
    }

    private async Task FailAfterYieldAsync()
    {
        await Task.Yield();
        throw Failure;
    }
}
