using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Windows;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Infrastructure;
using NexGrades.App.Shell;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Domain.Maintenance;
using Wpf.Ui.Controls;
using Wpf.Ui.Markup;

namespace NexGrades.App.Tests.Shell;

[Collection(SharedTelemetryState.Name)]
public sealed class AbandonedResetNoticeTests
{
    public static TheoryData<DatabaseResetAbandonReason> Reasons => [with(Enum.GetValues<DatabaseResetAbandonReason>())];

    [Theory]
    [MemberData(nameof(Reasons))]
    public void MessageFor_ReturnsText_ForEveryReason(DatabaseResetAbandonReason reason)
    {
        Assert.False(string.IsNullOrWhiteSpace(AbandonedResetNotice.MessageFor(reason)));
    }

    [Fact]
    public void MessageFor_ReturnsDistinctTexts_PerReason()
    {
        var texts = Enum.GetValues<DatabaseResetAbandonReason>().Select(AbandonedResetNotice.MessageFor).ToList();

        Assert.Equal(texts.Count, texts.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void MessageFor_Throws_ForUndefinedReason()
    {
        _ = Assert.Throws<UnreachableException>(() => AbandonedResetNotice.MessageFor((DatabaseResetAbandonReason)999));
    }

    [Fact]
    public void ShowIfAbandonedAsync_ShowsNothing_WhenNothingWasRecorded()
    {
        var shown = Run(new StartupResetOutcome(), failure: null, calls: 1);

        Assert.Empty(shown);
    }

    [Fact]
    public void ShowIfAbandonedAsync_ShowsNothing_AfterASuccessfulReset()
    {
        var outcome = new StartupResetOutcome();
        outcome.Record(new DatabaseResetResult(DatabaseResetOutcome.Applied));

        Assert.Empty(Run(outcome, failure: null, calls: 1));
    }

    [Theory]
    [MemberData(nameof(Reasons))]
    public void ShowIfAbandonedAsync_ShowsTheReasonsMessageOnce_WhenTheResetWasAbandoned(DatabaseResetAbandonReason reason)
    {
        var outcome = new StartupResetOutcome();
        outcome.Record(new DatabaseResetResult(DatabaseResetOutcome.Abandoned, reason));

        var shown = Run(outcome, failure: null, calls: 2);

        var content = Assert.Single(shown);
        Assert.Equal(AbandonedResetNotice.MessageFor(reason), content);
    }

    [Fact]
    public void ShowIfAbandonedAsync_SwallowsTheFailure_WhenTheDialogCannotBeShown()
    {
        var outcome = new StartupResetOutcome();
        outcome.Record(new DatabaseResetResult(DatabaseResetOutcome.Abandoned, DatabaseResetAbandonReason.FileInUse));

        var shown = Run(outcome, new InvalidOperationException("boom"), calls: 1);

        Assert.Empty(shown);
    }

    [Fact]
    public void ShowIfAbandonedAsync_Rethrows_WhenTheDialogIsCancelled()
    {
        var outcome = new StartupResetOutcome();
        outcome.Record(new DatabaseResetResult(DatabaseResetOutcome.Abandoned, DatabaseResetAbandonReason.FileInUse));
        Exception? thrown = null;

        SharedStaThread.Run(() =>
        {
            EnsureApplicationResources();
            var (service, fake) = FakeContentDialogService.Create(ContentDialogResult.None);
            fake.Failure = new OperationCanceledException();
            var notice = new AbandonedResetNotice(outcome, service, NullLogger<AbandonedResetNotice>.Instance);
            thrown = Record.Exception(() => ObserveSynchronously(notice.ShowIfAbandonedAsync()));
        });

        _ = Assert.IsAssignableFrom<OperationCanceledException>(thrown);
    }

    // Returns the content of every dialog the notice asked for, calling ShowIfAbandonedAsync `calls` times.
    private static List<object?> Run(StartupResetOutcome outcome, Exception? failure, int calls)
    {
        var contents = new List<object?>();
        SharedStaThread.Run(() =>
        {
            EnsureApplicationResources();
            var (service, fake) = FakeContentDialogService.Create(ContentDialogResult.None);
            fake.Failure = failure;
            var notice = new AbandonedResetNotice(outcome, service, NullLogger<AbandonedResetNotice>.Instance);
            for (var i = 0; i < calls; i++)
            {
                ObserveSynchronously(notice.ShowIfAbandonedAsync());
            }

            // A failing request is counted but never reaches the list of dialogs; only a shown one has content.
            contents.AddRange(fake.Dialogs.Select(d => d.Content));
        });
        return contents;
    }

    // The fake answers at once, so the task is already completed; waiting stays on the shared STA thread.
    [SuppressMessage("Usage", "VSTHRD002:Avoid problematic synchronous waits", Justification = "The task is already completed; the test must stay on the shared STA thread that owns the WPF application.")]
    private static void ObserveSynchronously(Task task)
    {
        Assert.True(task.IsCompleted);
        task.GetAwaiter().GetResult();
    }

    private static void EnsureApplicationResources()
    {
        if (Application.Current is not null)
        {
            return;
        }

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.Resources.MergedDictionaries.Add(new ThemesDictionary());
        application.Resources.MergedDictionaries.Add(new ControlsDictionary());
        application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/NexGrades.App;component/Shell/ShellControlStyles.xaml") });
    }
}
