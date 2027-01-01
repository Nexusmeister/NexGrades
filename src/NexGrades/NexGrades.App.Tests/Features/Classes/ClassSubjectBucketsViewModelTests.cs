using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Core.YearLock;
using NexGrades.App.Features.Classes;
using NexGrades.App.Features.Subjects;
using NexGrades.App.Localization;
using NexGrades.App.Tests.Core;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Auditing;
using NexGrades.Domain.Subjects;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace NexGrades.App.Tests.Features.Classes;

/// <summary>Tests the class-level grade bucket editor: loading, the live checks, the year lock, saving and the leave guard.</summary>
[Collection(NavigationParametersState.Name)]
public class ClassSubjectBucketsViewModelTests
{
    private static readonly DateTime Now = new(2025, 10, 1);

    private sealed class OpenableViewModel(
        LockTestEnvironment env,
        GradeBucketService service,
        INavigationService navigation,
        IContentDialogService dialogs)
        : ClassSubjectBucketsViewModel(
            navigation, env.Snackbar, service, dialogs,
            new YearLockViewModelFactory(env.Monitor, new FakeUnlockDialog(), env.Snackbar, env.Clock, NullLogger<YearLockViewModel>.Instance),
            NullLogger<ClassSubjectBucketsViewModel>.Instance)
    {
        public Task OpenAsync(object? parameter) => OnNavigatedToAsync(parameter);
    }

    private sealed record Seeded(int YearId, int SubjectInstanceId, int WrittenId, int OralId);

    private static async Task<Seeded> SeedAsync(
        LockTestEnvironment env, SchoolYearStatus status = SchoolYearStatus.Active, DateTime? unlockedUntil = null)
    {
        await using var context = new AppDbContext(env.Options);
        var year = new SchoolYear
        {
            Label = "2025/26",
            StartDate = new DateTime(2025, 8, 1),
            EndDate = new DateTime(2026, 7, 31),
            Status = status,
            ClosedOn = status == SchoolYearStatus.Closed ? new DateTime(2026, 7, 31) : null,
            UnlockedUntil = unlockedUntil,
            UnlockReason = unlockedUntil is null ? null : "Test unlock",
        };
        var group = new ClassGroup { CohortLabel = "Test cohort", FoundedInSchoolYear = year };
        var instance = new ClassInstance { ClassGroup = group, SchoolYear = year, Name = "5A" };
        var subject = new Subject { Name = "Testkunde", ShortCode = "TK" };
        var subjectInstance = new SubjectInstance { ClassInstance = instance, Subject = subject };
        var written = new GradeBucket { SubjectInstance = subjectInstance, Name = "Written", Weight = 60m, SortOrder = 1 };
        var oral = new GradeBucket { SubjectInstance = subjectInstance, Name = "Oral", Weight = 40m, SortOrder = 2 };
        context.AddRange(year, group, instance, subject, subjectInstance, written, oral);
        await context.SaveChangesAsync();
        return new Seeded(year.Id, subjectInstance.Id, written.Id, oral.Id);
    }

    private static async Task AddGradeAsync(LockTestEnvironment env, int bucketId)
    {
        await using var context = new AppDbContext(env.Options);
        var student = new Student { FirstName = "Test", LastName = "Alpha" };
        context.Add(new Grade { GradeBucketId = bucketId, Student = student, Value = 2.0m, RecordedOn = new DateOnly(2025, 9, 15) });
        await context.SaveChangesAsync();
    }

    private static async Task ArchiveDirectlyAsync(LockTestEnvironment env, int bucketId)
    {
        await using var context = new AppDbContext(env.Options);
        (await context.GradeBuckets.FindAsync(bucketId))!.ArchivedOn = Now;
        await context.SaveChangesAsync();
    }

    private static async Task<List<(string Name, decimal Weight, bool Archived)>> LoadStoredAsync(LockTestEnvironment env)
    {
        await using var context = new AppDbContext(env.Options);
        return [.. (await context.GradeBuckets.AsNoTracking().OrderBy(b => b.Id).ToListAsync())
            .Select(b => (b.Name, b.Weight, b.ArchivedOn is not null))];
    }

    private static OpenableViewModel Create(
        LockTestEnvironment env,
        out FormLeaveGuardTests.CountingNavigation navigation,
        IDbContextFactory<AppDbContext>? serviceFactory = null,
        IContentDialogService? dialogs = null) =>
        new(env, new GradeBucketService(serviceFactory ?? env.Factory, env.Clock),
            FormLeaveGuardTests.CountingNavigation.Create(out navigation),
            dialogs ?? FakeContentDialogService.Create(ContentDialogResult.None).Service);

    [Fact]
    public Task OpenAsync_FillsActiveAndArchivedRows_AndTheTitle() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        await ArchiveDirectlyAsync(env, seeded.OralId);
        var viewModel = Create(env, out _);

        await viewModel.OpenAsync(seeded.SubjectInstanceId);

        Assert.Equal("Written", Assert.Single(viewModel.Buckets).Name);
        var archived = Assert.Single(viewModel.ArchivedBuckets);
        Assert.Equal("Oral", archived.Name);
        Assert.True(archived.IsArchived);
        Assert.True(viewModel.HasArchivedBuckets);
        Assert.Equal(TextResources.Format("Classes_BucketsPage_Header_Format", "Testkunde", "5A"), viewModel.Title);
        Assert.Equal(TextResources.Format("Classes_BucketsPage_SchoolYear_Format", "2025/26"), viewModel.SchoolYearLabel);
        Assert.Equal(seeded.YearId, viewModel.YearLock.SchoolYearId);
    });

    [Fact]
    public Task ArchiveBucketCommand_IsDisabled_ForRowWithGradeRecords() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        await AddGradeAsync(env, seeded.WrittenId);
        var viewModel = Create(env, out _);

        await viewModel.OpenAsync(seeded.SubjectInstanceId);

        var written = viewModel.Buckets.Single(b => b.Id == seeded.WrittenId);
        var oral = viewModel.Buckets.Single(b => b.Id == seeded.OralId);
        Assert.False(viewModel.ArchiveBucketCommand.CanExecute(written));
        Assert.True(viewModel.ArchiveBucketCommand.CanExecute(oral));
    });

    [Fact]
    public Task ArchiveBucketCommand_IsDisabled_ForTheLastActiveRow() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        var viewModel = Create(env, out _);
        await viewModel.OpenAsync(seeded.SubjectInstanceId);
        var oral = viewModel.Buckets.Single(b => b.Id == seeded.OralId);
        var written = viewModel.Buckets.Single(b => b.Id == seeded.WrittenId);
        written.WeightText = "100";

        viewModel.ArchiveBucketCommand.Execute(oral);

        Assert.Single(viewModel.Buckets);
        Assert.Single(viewModel.ArchivedBuckets);
        Assert.False(viewModel.ArchiveBucketCommand.CanExecute(written));
    });

    [Fact]
    public Task ArchiveBucketCommand_ShowsTheStoredWeight_WhenAnotherWeightWasTyped() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        var viewModel = Create(env, out _);
        await viewModel.OpenAsync(seeded.SubjectInstanceId);
        var oral = viewModel.Buckets.Single(b => b.Id == seeded.OralId);
        var storedWeight = oral.LoadedWeight;
        oral.WeightText = "30";

        viewModel.ArchiveBucketCommand.Execute(oral);

        var archived = Assert.Single(viewModel.ArchivedBuckets);
        Assert.NotNull(storedWeight);
        Assert.True(archived.TryGetWeight(System.Globalization.CultureInfo.CurrentCulture, out var shown));
        Assert.Equal(storedWeight, shown);
        Assert.NotEqual(30m, shown);
    });

    [Fact]
    public Task IssueText_ReportsDuplicateName_WhenTwoActiveRowsShareAName() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        var viewModel = Create(env, out _);
        await viewModel.OpenAsync(seeded.SubjectInstanceId);
        Assert.False(viewModel.HasIssue);

        viewModel.Buckets[1].Name = " written ";

        var expected = BucketTemplateIssueText.Format(
            new BucketTemplateIssue(BucketTemplateIssueKind.NameDuplicate, 1),
            System.Globalization.CultureInfo.CurrentUICulture, System.Globalization.CultureInfo.CurrentCulture);
        Assert.True(viewModel.HasIssue);
        Assert.Equal(expected, viewModel.IssueText);
    });

    [Fact]
    public Task IssueText_ReportsTotalNotHundred_WhenAWeightIsChanged() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        var viewModel = Create(env, out _);
        await viewModel.OpenAsync(seeded.SubjectInstanceId);

        viewModel.Buckets[0].WeightText = "50";

        var expected = BucketTemplateIssueText.Format(
            new BucketTemplateIssue(BucketTemplateIssueKind.WeightTotalNotHundred, Value: 90m),
            System.Globalization.CultureInfo.CurrentUICulture, System.Globalization.CultureInfo.CurrentCulture);
        Assert.Equal(expected, viewModel.IssueText);
        Assert.False(viewModel.IsLoading);
    });

    [Fact]
    public Task SaveCommand_IsDisabled_InLockedClosedYear() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env, SchoolYearStatus.Closed);
        var viewModel = Create(env, out _);

        await viewModel.OpenAsync(seeded.SubjectInstanceId);

        Assert.True(viewModel.IsReadOnly);
        Assert.False(viewModel.SaveCommand.CanExecute(null));
        Assert.False(viewModel.AddBucketCommand.CanExecute(null));
        Assert.Equal(2, viewModel.Buckets.Count);
    });

    [Fact]
    public Task SaveCommand_IsEnabledAfterUnlock_AndKeepsTheTypedInput() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env, SchoolYearStatus.Closed);
        var viewModel = Create(env, out _);
        await viewModel.OpenAsync(seeded.SubjectInstanceId);
        viewModel.Buckets[0].Name = "Typed name";

        await env.Monitor.UnlockAsync(seeded.YearId, Now.AddHours(1), "Test unlock");

        Assert.False(viewModel.IsReadOnly);
        Assert.True(viewModel.SaveCommand.CanExecute(null));
        Assert.Equal("Typed name", viewModel.Buckets[0].Name);
    });

    [Fact]
    public Task SaveCommand_SavesTheLayoutAndGoesBack_WhenValid() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        var viewModel = Create(env, out var navigation);
        await viewModel.OpenAsync(seeded.SubjectInstanceId);
        viewModel.Buckets[0].Name = "Exams";
        viewModel.Buckets[0].WeightText = "70";
        viewModel.Buckets[1].WeightText = "30";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal([("Exams", 70m, false), ("Oral", 30m, false)], await LoadStoredAsync(env));
        Assert.Equal(1, navigation.BackCalls);
        Assert.Equal(TextResources.Text("Common_Success"), Assert.Single(env.FakeSnackbar.Titles));
    });

    [Fact]
    public Task SaveCommand_RefreshesTheLockAndKeepsInput_WhenTheYearWasLockedBehindTheBack() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env, SchoolYearStatus.Closed, unlockedUntil: Now.AddHours(1));
        var enforcing = new QueryGatedContextFactory(
            new DbContextOptionsBuilder<AppDbContext>(env.Options).AddInterceptors(new ClosedYearAuditInterceptor(env.Clock)).Options);
        var viewModel = Create(env, out var navigation, enforcing);
        await viewModel.OpenAsync(seeded.SubjectInstanceId);
        viewModel.Buckets[0].WeightText = "70";
        viewModel.Buckets[1].WeightText = "30";
        Assert.True(viewModel.SaveCommand.CanExecute(null));

        await env.SetUnlockedUntilAsync(seeded.YearId, null);
        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.False(viewModel.YearLock.IsWritable);
        Assert.False(viewModel.SaveCommand.CanExecute(null));
        Assert.Equal("70", viewModel.Buckets[0].WeightText);
        Assert.Equal(TextResources.Text("Classes_BucketsPage_Save_ClosedYear"), Assert.Single(env.FakeSnackbar.Messages));
        Assert.Equal(0, navigation.BackCalls);
        Assert.Equal([("Written", 60m, false), ("Oral", 40m, false)], await LoadStoredAsync(env));
    });

    [Fact]
    public Task SaveCommand_ShowsTheRejectedMessageAndKeepsInput_WhenTheDomainRefusesTheSave() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        var viewModel = Create(env, out var navigation);
        await viewModel.OpenAsync(seeded.SubjectInstanceId);
        var oral = viewModel.Buckets.Single(b => b.Id == seeded.OralId);
        viewModel.ArchiveBucketCommand.Execute(oral);
        viewModel.Buckets[0].WeightText = "100";

        // A grade arrives after the page was loaded, so the page did not know the category had records.
        await AddGradeAsync(env, seeded.OralId);
        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(TextResources.Text("Classes_BucketsPage_Save_Rejected"), Assert.Single(env.FakeSnackbar.Messages));
        Assert.Equal(0, navigation.BackCalls);
        Assert.Equal("100", viewModel.Buckets[0].WeightText);
        Assert.Single(viewModel.ArchivedBuckets);
        Assert.Equal([("Written", 60m, false), ("Oral", 40m, false)], await LoadStoredAsync(env));
    });

    [Fact]
    public Task CanLeaveAsync_AsksAndStays_WhenTheBucketsHaveChanges() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        var (dialogs, fake) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = Create(env, out _, dialogs: dialogs);
        await viewModel.OpenAsync(seeded.SubjectInstanceId);
        viewModel.Buckets[0].WeightText = "50";

        Assert.False(await viewModel.CanLeaveAsync());
        Assert.Equal(1, fake.Shown);
    });

    [Fact]
    public Task CanLeaveAsync_AllowsWithoutAsking_WhenNothingChanged() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        var (dialogs, fake) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = Create(env, out _, dialogs: dialogs);
        await viewModel.OpenAsync(seeded.SubjectInstanceId);

        Assert.True(await viewModel.CanLeaveAsync());
        Assert.Equal(0, fake.Shown);
    });

    [Theory]
    [InlineData(9999)]
    [InlineData(null)]
    public Task OpenAsync_ShowsNotFoundAndDisablesSave_ForUnknownSubjectInstance(int? id) => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SeedAsync(env);
        var viewModel = Create(env, out _);

        await viewModel.OpenAsync(id is { } value ? value : null);

        Assert.Equal(TextResources.Text("Classes_BucketsPage_NotFound"), Assert.Single(env.FakeSnackbar.Messages));
        Assert.Empty(viewModel.Buckets);
        Assert.False(viewModel.SaveCommand.CanExecute(null));
    });

    [Fact]
    public Task SaveCommand_ShowsTheIssueAndSavesNothing_WhenTheLiveCheckFindsAProblem() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        var viewModel = Create(env, out var navigation);
        await viewModel.OpenAsync(seeded.SubjectInstanceId);
        viewModel.Buckets[0].WeightText = "50";
        var issue = viewModel.IssueText;
        Assert.NotNull(issue);

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(issue, Assert.Single(env.FakeSnackbar.Messages));
        Assert.Equal(0, navigation.BackCalls);
        Assert.Equal([("Written", 60m, false), ("Oral", 40m, false)], await LoadStoredAsync(env));
    });

    // Subcategories

    /// <summary>The stored categories as lines: name, weight, the name of the one it is in, and whether it is archived.</summary>
    private static async Task<List<string>> LoadStoredTreeAsync(LockTestEnvironment env)
    {
        await using var context = new AppDbContext(env.Options);
        var buckets = await context.GradeBuckets.AsNoTracking().OrderBy(b => b.Id).ToListAsync();
        return [.. buckets.Select(b =>
        {
            var parent = buckets.SingleOrDefault(p => p.Id == b.ParentId);
            return $"{b.Name} {b.Weight:0}{(parent is null ? string.Empty : $" in {parent.Name}")}{(b.ArchivedOn is null ? string.Empty : " archived")}";
        })];
    }

    /// <summary>Divides the category "Oral", which has a grade: 75 for the old one and 25 for a new "Poem".</summary>
    private static void DivideOral(OpenableViewModel viewModel, int oralId)
    {
        var oral = viewModel.Buckets.Single(b => b.Id == oralId);
        viewModel.Editor.AddSubcategoryCommand.Execute(oral);
        viewModel.Buckets[1].Name = "Speaking";
        oral.WeightText = "75";
        viewModel.Buckets[3].Name = "Poem";
        viewModel.Buckets[3].WeightText = "25";
    }

    [Fact]
    public Task SaveCommand_DividesACategoryWithGrades_AndTheGradeStaysInIt() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        await AddGradeAsync(env, seeded.OralId);
        var viewModel = Create(env, out var navigation);
        await viewModel.OpenAsync(seeded.SubjectInstanceId);

        DivideOral(viewModel, seeded.OralId);
        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(1, navigation.BackCalls);
        Assert.Equal(["Written 60", "Oral 75 in Speaking", "Speaking 40", "Poem 25 in Speaking"], await LoadStoredTreeAsync(env));
        await using var context = new AppDbContext(env.Options);
        Assert.Equal(seeded.OralId, (await context.Grades.SingleAsync()).GradeBucketId);
    });

    [Fact]
    public Task OpenAsync_ShowsASavedDivision_AndRemoveLevelUndoesIt() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        await AddGradeAsync(env, seeded.OralId);
        var viewModel = Create(env, out _);
        await viewModel.OpenAsync(seeded.SubjectInstanceId);
        DivideOral(viewModel, seeded.OralId);
        await viewModel.SaveCommand.ExecuteAsync(null);

        await viewModel.OpenAsync(seeded.SubjectInstanceId);

        Assert.Equal(["Written", "Speaking", "Speaking > Oral", "Speaking > Poem"], viewModel.Buckets.Select(b => b.Path));
        Assert.True(await viewModel.CanLeaveAsync());
        viewModel.ArchiveBucketCommand.Execute(viewModel.Buckets[3]);
        viewModel.Editor.RemoveLevelCommand.Execute(viewModel.Buckets[1]);
        Assert.Null(viewModel.IssueText);
        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(
            ["Written 60", "Oral 40", "Speaking 40 archived", "Poem 25 in Speaking archived"], await LoadStoredTreeAsync(env));
    });

    [Fact]
    public Task SaveCommand_ShowsTheIssueAndKeepsInput_WhenAGroupDoesNotAddUp() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        var viewModel = Create(env, out var navigation);
        await viewModel.OpenAsync(seeded.SubjectInstanceId);
        viewModel.Editor.AddSubcategoryCommand.Execute(viewModel.Buckets[1]);
        viewModel.Buckets[2].Name = "Poem";
        viewModel.Buckets[2].WeightText = "80";

        await viewModel.SaveCommand.ExecuteAsync(null);

        var expected = BucketTemplateIssueText.Format(
            new BucketTemplateIssue(BucketTemplateIssueKind.WeightTotalNotHundred, 1, 80m), TextResources.UiCulture, TextResources.FormatCulture);
        Assert.Equal(expected, Assert.Single(env.FakeSnackbar.Messages));
        Assert.Equal(0, navigation.BackCalls);
        Assert.Equal(("Poem", "80", 2), (viewModel.Buckets[2].Name, viewModel.Buckets[2].WeightText, viewModel.Buckets[2].Depth));
        Assert.Equal(["Written 60", "Oral 40"], await LoadStoredTreeAsync(env));
    });

    [Fact]
    public Task CanLeaveAsync_Asks_WhenASubcategoryWasAdded() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        var (dialogs, fake) = FakeContentDialogService.Create(ContentDialogResult.None);
        var viewModel = Create(env, out _, dialogs: dialogs);
        await viewModel.OpenAsync(seeded.SubjectInstanceId);

        viewModel.Editor.AddSubcategoryCommand.Execute(viewModel.Buckets[0]);

        Assert.False(await viewModel.CanLeaveAsync());
        Assert.Equal(1, fake.Shown);
        Assert.Equal(3, viewModel.Buckets.Count);
    });

    [Fact]
    public Task WritabilityChange_KeepsTheTypedSubcategories_WhenTheYearIsLockedAgain() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env, SchoolYearStatus.Closed, unlockedUntil: Now.AddHours(1));
        var viewModel = Create(env, out _);
        await viewModel.OpenAsync(seeded.SubjectInstanceId);
        viewModel.Editor.AddSubcategoryCommand.Execute(viewModel.Buckets[1]);
        viewModel.Buckets[2].Name = "Poem";
        viewModel.Buckets[2].WeightText = "100";

        await env.SetUnlockedUntilAsync(seeded.YearId, null);
        await viewModel.YearLock.RefreshAsync();

        Assert.True(viewModel.Editor.IsReadOnly);
        Assert.False(viewModel.Editor.AddSubcategoryCommand.CanExecute(viewModel.Buckets[1]));
        Assert.Equal(["Written", "Oral", "Oral > Poem"], viewModel.Buckets.Select(b => b.Path));
        Assert.Equal("100", viewModel.Buckets[2].WeightText);

        await env.Monitor.UnlockAsync(seeded.YearId, Now.AddHours(1), "Test unlock");
        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(["Written 60", "Oral 40", "Poem 100 in Oral"], await LoadStoredTreeAsync(env));
    });
}
