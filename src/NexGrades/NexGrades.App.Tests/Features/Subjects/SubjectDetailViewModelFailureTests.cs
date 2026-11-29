using System.Reflection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NexGrades.App.Features.Subjects;
using NexGrades.App.Localization;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Services;
using Wpf.Ui;

namespace NexGrades.App.Tests.Features.Subjects;

/// <summary>
/// Failed and in-flight loads and failed saves of the subject form: the form must not be saveable while it shows a
/// placeholder state, and a failed read or write must be logged without record content and worded for the user.
/// </summary>
public class SubjectDetailViewModelFailureTests
{
    private const string SeededName = "Subject A";
    private const string SeededShortCode = "SA";

    /// <summary>Counts <c>GoBack</c> calls and reports success; every other member returns its default.</summary>
    public class GoBackRecordingNavigation : DispatchProxy
    {
        private int _goBackCalls;

        public int GoBackCalls => Volatile.Read(ref _goBackCalls);

        public static (INavigationService Service, GoBackRecordingNavigation Fake) Create()
        {
            var proxy = Create<INavigationService, GoBackRecordingNavigation>();
            return (proxy, (GoBackRecordingNavigation)(object)proxy);
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is { Name: nameof(INavigationService.GoBack) })
            {
                Interlocked.Increment(ref _goBackCalls);
                return true;
            }

            return targetMethod is { ReturnType: { IsValueType: true } type } && type != typeof(void) ? Activator.CreateInstance(type) : null;
        }
    }

    /// <summary>A neutral exception text, so a test can tell the exception apart from record content.</summary>
    private const string NeutralFailureText = "Database unavailable.";

    private static Exception MakeException(string kind) => kind switch
    {
        "sqlite" => new SqliteException(NeutralFailureText, 1),
        "dbupdate" => new DbUpdateException(NeutralFailureText),
        "invalidoperation" => new InvalidOperationException(NeutralFailureText),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>Delegates to the real factory until told to fail with the given exception.</summary>
    private sealed class FailingFactory(IDbContextFactory<AppDbContext> inner) : IDbContextFactory<AppDbContext>
    {
        public Exception? Failure { get; set; }

        public AppDbContext CreateDbContext() =>
            Failure is { } failure ? throw failure : inner.CreateDbContext();

        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Failure is { } failure ? throw failure : inner.CreateDbContextAsync(cancellationToken);
    }

    /// <summary>
    /// Makes the first context request wait for a release and then fail, so an older load can be frozen and then
    /// fail after a newer one has finished. Later requests use the real factory.
    /// </summary>
    private sealed class FailLaterOnceFactory(IDbContextFactory<AppDbContext> inner) : IDbContextFactory<AppDbContext>
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "VSTHRD003:Avoid awaiting foreign Tasks", Justification = "The test deliberately waits for a gate it controls.")]
        public Task Entered => _entered.Task;

        public void Release() => _release.TrySetResult();

        public AppDbContext CreateDbContext() => inner.CreateDbContext();

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "VSTHRD003:Avoid awaiting foreign Tasks", Justification = "The test deliberately waits for a gate it controls.")]
        public async Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                _entered.TrySetResult();
                await _release.Task;
                throw new InvalidOperationException(NeutralFailureText);
            }

            return await inner.CreateDbContextAsync(cancellationToken);
        }
    }

    private sealed class TestViewModel(
        LockTestEnvironment env,
        IDbContextFactory<AppDbContext> factory,
        INavigationService navigation,
        ILogger<SubjectDetailViewModel> logger)
        : SubjectDetailViewModel(navigation, env.Snackbar, new SubjectService(factory, env.Clock), null!,
            new SubjectClassAssigner(new SubjectAssignmentService(factory, env.Clock), new FakeSelectItemsDialog(null), env.Snackbar, Microsoft.Extensions.Logging.Abstractions.NullLogger<SubjectClassAssigner>.Instance), logger)
    {
        public Task OpenAsync(int subjectId) => OnNavigatedToAsync(subjectId);
    }

    private static async Task<int> SeedSubjectAsync(LockTestEnvironment env, string name = SeededName, string shortCode = SeededShortCode)
    {
        await using var context = new AppDbContext(env.Options);
        var subject = new Subject { Name = name, ShortCode = shortCode };
        context.Subjects.Add(subject);
        await context.SaveChangesAsync();
        return subject.Id;
    }

    private static async Task<int> CountSubjectsAsync(LockTestEnvironment env)
    {
        await using var context = new AppDbContext(env.Options);
        return await context.Subjects.CountAsync();
    }

    private static string LoadFailedText => TextResources.Text("Subjects_DetailPage_LoadFailed");

    private static string GenericSaveFailedText => TextResources.Text("Subjects_DetailPage_Save_Failed_Generic");

    private static string LengthLimitSaveFailedText => TextResources.Format(
        "Subjects_DetailPage_Save_Failed_Format", SubjectService.MaxNameLength, SubjectService.MaxShortCodeLength);

    // ----- Failed edit load -----

    [Theory]
    [InlineData("sqlite")]
    [InlineData("invalidoperation")]
    public Task OnNavigatedToAsync_LogsErrorShowsErrorAndLeaves_WhenTheReadFailsAsync(string kind) => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var id = await SeedSubjectAsync(env);
        var logger = new CapturingLogger<SubjectDetailViewModel>();
        var (navigation, fakeNavigation) = GoBackRecordingNavigation.Create();
        var viewModel = new TestViewModel(env, new FailingFactory(env.Factory) { Failure = MakeException(kind) }, navigation, logger);

        await viewModel.OpenAsync(id);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.NotNull(entry.Exception);
        Assert.Equal(MakeException(kind).GetType(), entry.Exception.GetType());
        Assert.DoesNotContain(SeededName, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(SeededName, entry.Exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(id.ToString(System.Globalization.CultureInfo.InvariantCulture), entry.Message, StringComparison.Ordinal);
        Assert.Equal(["Error"], env.FakeSnackbar.Titles);
        Assert.Equal([LoadFailedText], env.FakeSnackbar.Messages);
        Assert.Equal(1, fakeNavigation.GoBackCalls);
        Assert.False(viewModel.IsLoading);
    });

    [Theory]
    [InlineData("sqlite")]
    [InlineData("invalidoperation")]
    public Task SaveCommand_CannotExecuteAndCreatesNothing_AfterTheReadFailedAsync(string kind) => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var id = await SeedSubjectAsync(env);
        var factory = new FailingFactory(env.Factory) { Failure = MakeException(kind) };
        var viewModel = new TestViewModel(env, factory, GoBackRecordingNavigation.Create().Service, new CapturingLogger<SubjectDetailViewModel>());
        await viewModel.OpenAsync(id);
        factory.Failure = null;
        viewModel.Name = "Subject B";
        viewModel.ShortCode = "SB";

        Assert.False(viewModel.SaveCommand.CanExecute(null));
        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(1, await CountSubjectsAsync(env));
        Assert.Equal(["Error"], env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task SaveCommand_CannotExecuteAndCreatesNothing_ForUnknownSubjectIdAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var viewModel = new TestViewModel(env, env.Factory, GoBackRecordingNavigation.Create().Service, new CapturingLogger<SubjectDetailViewModel>());
        await viewModel.OpenAsync(999);
        viewModel.Name = "Subject B";
        viewModel.ShortCode = "SB";

        Assert.False(viewModel.IsLoading);
        Assert.False(viewModel.SaveCommand.CanExecute(null));
        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(0, await CountSubjectsAsync(env));
        Assert.Equal(["Error"], env.FakeSnackbar.Titles);
    });

    // ----- Load in flight -----

    [Fact]
    public Task SaveCommand_CannotExecuteAndCreatesNothing_WhileTheEditLoadIsInFlightAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var id = await SeedSubjectAsync(env);
        var gate = new QueryGatedContextFactory(env.Options);
        var (navigation, fakeNavigation) = GoBackRecordingNavigation.Create();
        var viewModel = new TestViewModel(env, gate, navigation, new CapturingLogger<SubjectDetailViewModel>());

        var held = gate.HoldNextQueryAsync(out var release);
        var load = Task.CompletedTask;
        try
        {
            load = viewModel.OpenAsync(id);
            await held.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.True(viewModel.IsLoading);
            Assert.False(viewModel.IsEditing);
            Assert.False(viewModel.SaveCommand.CanExecute(null));

            viewModel.Name = "Subject B";
            viewModel.ShortCode = "SB";
            await viewModel.SaveCommand.ExecuteAsync(null);

            Assert.Equal(1, await CountSubjectsAsync(env));
            Assert.Empty(env.FakeSnackbar.Titles);
            Assert.Equal(0, fakeNavigation.GoBackCalls);
        }
        finally
        {
            release();
            await load;
        }

        Assert.False(viewModel.IsLoading);
        Assert.True(viewModel.IsEditing);
        Assert.Equal(SeededName, viewModel.Name);
        Assert.Equal(SeededShortCode, viewModel.ShortCode);
        Assert.True(viewModel.SaveCommand.CanExecute(null));
    });

    // ----- Version guard -----

    [Fact]
    public Task OnNavigatedToAsync_KeepsIsLoadingUntilTheNewerRunFinishes_WhenAnOlderRunFinishesFirstAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var older = await SeedSubjectAsync(env);
        var newer = await SeedSubjectAsync(env, "Subject C", "SC");
        var gate = new QueryGatedContextFactory(env.Options);
        var viewModel = new TestViewModel(env, gate, GoBackRecordingNavigation.Create().Service, new CapturingLogger<SubjectDetailViewModel>());

        var olderHeld = gate.HoldNextQueryAsync(out var releaseOlder);
        var olderLoad = Task.CompletedTask;
        var newerLoad = Task.CompletedTask;
        var releaseNewer = () => { };
        try
        {
            olderLoad = viewModel.OpenAsync(older);
            await olderHeld.WaitAsync(TimeSpan.FromSeconds(10));
            var newerHeld = gate.HoldNextQueryAsync(out releaseNewer);
            newerLoad = viewModel.OpenAsync(newer);
            await newerHeld.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            releaseOlder();
        }

        try
        {
            await olderLoad;

            Assert.True(viewModel.IsLoading);
            Assert.False(viewModel.SaveCommand.CanExecute(null));
            Assert.Equal(string.Empty, viewModel.Name);
            Assert.False(viewModel.IsEditing);
        }
        finally
        {
            releaseNewer();
            await newerLoad;
        }

        Assert.False(viewModel.IsLoading);
        Assert.Equal("Subject C", viewModel.Name);
        Assert.True(viewModel.SaveCommand.CanExecute(null));
    });

    [Fact]
    public Task OnNavigatedToAsync_LogsButDoesNotShowErrorOrLeave_WhenASupersededRunFailsAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var older = await SeedSubjectAsync(env);
        var newer = await SeedSubjectAsync(env, "Subject C", "SC");
        var factory = new FailLaterOnceFactory(env.Factory);
        var logger = new CapturingLogger<SubjectDetailViewModel>();
        var (navigation, fakeNavigation) = GoBackRecordingNavigation.Create();
        var viewModel = new TestViewModel(env, factory, navigation, logger);

        Task olderLoad;
        try
        {
            olderLoad = viewModel.OpenAsync(older);
            await factory.Entered.WaitAsync(TimeSpan.FromSeconds(10));
            await viewModel.OpenAsync(newer);
        }
        finally
        {
            factory.Release();
        }

        await olderLoad;

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.IsType<InvalidOperationException>(entry.Exception);
        Assert.Empty(env.FakeSnackbar.Titles);
        Assert.Equal(0, fakeNavigation.GoBackCalls);
        Assert.Equal("Subject C", viewModel.Name);
        Assert.False(viewModel.IsLoading);
        Assert.True(viewModel.SaveCommand.CanExecute(null));
    });

    // ----- Save failures -----

    [Fact]
    public Task SaveCommand_ShowsTheLengthLimitMessageAndLogsWarning_WhenTheDomainRejectsTheSaveAsync() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var logger = new CapturingLogger<SubjectDetailViewModel>();
        var (navigation, fakeNavigation) = GoBackRecordingNavigation.Create();
        var viewModel = new TestViewModel(env, env.Factory, navigation, logger) { Name = "   ", ShortCode = "SB" };

        await viewModel.SaveCommand.ExecuteAsync(null);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.IsType<NexGrades.Domain.Exceptions.InvariantViolationException>(entry.Exception);
        Assert.Equal("Saving the subject was rejected by a business rule.", entry.Message);
        Assert.Equal(["Error"], env.FakeSnackbar.Titles);
        Assert.Equal([LengthLimitSaveFailedText], env.FakeSnackbar.Messages);
        Assert.Equal(0, fakeNavigation.GoBackCalls);
        Assert.Equal(0, await CountSubjectsAsync(env));
    });

    [Theory]
    [InlineData("sqlite")]
    [InlineData("dbupdate")]
    [InlineData("invalidoperation")]
    public Task SaveCommand_ShowsTheGenericMessageAndLogsWarning_WhenTheDatabaseFailsAsync(string kind) => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(new DateTime(2025, 10, 1));
        var logger = new CapturingLogger<SubjectDetailViewModel>();
        var (navigation, fakeNavigation) = GoBackRecordingNavigation.Create();
        var factory = new FailingFactory(env.Factory);
        var viewModel = new TestViewModel(env, factory, navigation, logger) { Name = "Subject B", ShortCode = "SB" };
        factory.Failure = MakeException(kind);

        await viewModel.SaveCommand.ExecuteAsync(null);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal(MakeException(kind).GetType(), entry.Exception?.GetType());
        Assert.Equal("Saving the subject failed.", entry.Message);
        Assert.DoesNotContain("Subject B", entry.Message, StringComparison.Ordinal);
        Assert.Equal(["Error"], env.FakeSnackbar.Titles);
        Assert.Equal([GenericSaveFailedText], env.FakeSnackbar.Messages);
        Assert.NotEqual(LengthLimitSaveFailedText, GenericSaveFailedText);
        Assert.Equal(0, fakeNavigation.GoBackCalls);
        Assert.Equal(0, await CountSubjectsAsync(env));
    });
}
