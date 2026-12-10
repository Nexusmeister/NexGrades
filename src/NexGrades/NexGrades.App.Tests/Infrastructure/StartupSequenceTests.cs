using System.Globalization;
using NexGrades.App.Infrastructure;
using NexGrades.App.Tests.TestSupport;

namespace NexGrades.App.Tests.Infrastructure;

public sealed class StartupSequenceTests
{
    public static TheoryData<string, bool> FailingSteps()
    {
        var data = new TheoryData<string, bool>();
        foreach (var step in RecordingStartupSteps.SequenceSteps)
        {
            data.Add(step, false);
        }

        // Only the steps that return a task can fail inside the task.
        foreach (var step in new[]
        {
            RecordingStartupSteps.InitializeLanguageStep,
            RecordingStartupSteps.MigrateDatabaseStep,
            RecordingStartupSteps.EnsureActiveYearStep,
            RecordingStartupSteps.ApplyThemeStep,
            RecordingStartupSteps.StartHostStep,
        })
        {
            data.Add(step, true);
        }

        return data;
    }

    [Fact]
    public async Task RunAsync_RunsEveryStepInOrderAndNeverReportsAFailure_WhenNothingFails()
    {
        var steps = new RecordingStartupSteps();

        await new StartupSequence(steps).RunAsync();

        string[] expected =
        [
            .. RecordingStartupSteps.SequenceSteps,
            RecordingStartupSteps.ReleaseDatabaseScopeStep,
            RecordingStartupSteps.EndStartupActivityStep,
        ];
        Assert.Equal(expected, steps.Calls);
        Assert.Empty(steps.Reported);
        Assert.DoesNotContain(RecordingStartupSteps.ReportFailureStep, steps.Calls);
    }

    [Fact]
    public async Task RunAsync_MigratesTheDatabase_BeforeEnsuringTheActiveYear()
    {
        var steps = new RecordingStartupSteps();

        await new StartupSequence(steps).RunAsync();

        Assert.True(steps.Calls.IndexOf(RecordingStartupSteps.MigrateDatabaseStep) < steps.Calls.IndexOf(RecordingStartupSteps.EnsureActiveYearStep));
    }

    [Fact]
    public async Task RunAsync_RelocatesTheLegacyDatabase_BeforeMigrating()
    {
        var steps = new RecordingStartupSteps();

        await new StartupSequence(steps).RunAsync();

        Assert.True(steps.Calls.IndexOf(RecordingStartupSteps.RelocateLegacyDatabaseStep) < steps.Calls.IndexOf(RecordingStartupSteps.MigrateDatabaseStep));
    }

    [Fact]
    public async Task RunAsync_AppliesTheLanguage_BeforeAnyDatabaseStep()
    {
        var steps = new RecordingStartupSteps();

        await new StartupSequence(steps).RunAsync();

        var language = steps.Calls.IndexOf(RecordingStartupSteps.ApplyLanguageStep);
        Assert.True(language < steps.Calls.IndexOf(RecordingStartupSteps.RelocateLegacyDatabaseStep));
        Assert.True(language < steps.Calls.IndexOf(RecordingStartupSteps.MigrateDatabaseStep));
        Assert.True(language < steps.Calls.IndexOf(RecordingStartupSteps.EnsureActiveYearStep));
    }

    [Theory]
    [MemberData(nameof(FailingSteps))]
    public async Task RunAsync_ReportsTheFailureOnceAndRunsNoLaterStep_WhenAStepFails(string failingStep, bool failInsideTask)
    {
        var steps = new RecordingStartupSteps { FailAt = failingStep, FailAsynchronously = failInsideTask };

        var exception = await Record.ExceptionAsync(new StartupSequence(steps).RunAsync);

        Assert.Null(exception);
        Assert.Same(steps.Failure, Assert.Single(steps.Reported));
        var failedAt = steps.Calls.IndexOf(failingStep);
        string[] expectedAfterFailure =
        [
            RecordingStartupSteps.ReleaseDatabaseScopeStep,
            RecordingStartupSteps.ReportFailureStep,
            RecordingStartupSteps.EndStartupActivityStep,
        ];
        Assert.Equal(expectedAfterFailure, steps.Calls.Skip(failedAt + 1));
    }

    [Fact]
    public async Task RunAsync_ReportsTheFailure_WhenReleasingTheDatabaseScopeFails()
    {
        var steps = new RecordingStartupSteps { FailAt = RecordingStartupSteps.ReleaseDatabaseScopeStep };

        var exception = await Record.ExceptionAsync(new StartupSequence(steps).RunAsync);

        Assert.Null(exception);
        Assert.Same(steps.Failure, Assert.Single(steps.Reported));
        Assert.Equal(RecordingStartupSteps.EndStartupActivityStep, steps.Calls[^1]);
    }

    [Fact]
    public async Task RunAsync_KeepsTheCultureSetByApplyLanguage_ForTheHostStart()
    {
        var original = CultureInfo.CurrentCulture;
        var german = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var steps = new RecordingStartupSteps { CultureToApply = german };

            await new StartupSequence(steps).RunAsync();

            Assert.Equal(german, steps.CultureAtStartHost);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
