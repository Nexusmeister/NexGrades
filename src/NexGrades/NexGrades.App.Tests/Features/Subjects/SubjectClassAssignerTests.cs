using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Features.Subjects;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Subjects;

namespace NexGrades.App.Tests.Features.Subjects;

/// <summary>Tests the shared "assign a subject to classes" flow: what it offers, what it assigns and how it fails.</summary>
public class SubjectClassAssignerTests
{
    private static readonly DateTime Now = new(2025, 10, 1);

    private static SubjectClassAssigner Create(
        LockTestEnvironment env, FakeSelectItemsDialog dialog, IDbContextFactory<AppDbContext>? factory = null) =>
        new(new SubjectAssignmentService(factory ?? env.Factory, env.Clock), dialog, env.Snackbar, NullLogger<SubjectClassAssigner>.Instance);

    [Fact]
    public Task OfferAsync_NamesTheClassesWithoutAGradeLevel_WhenTheSubjectHasLevelLayouts() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (_, classIds) = await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A", "Test class");
        var subject = await new SubjectService(env.Factory, env.Clock).CreateSubjectAsync(
            "Maths", "Ma", [new BucketTemplateDraft(null, "Main", 100m, IsArchived: false)],
            [new(5, [new BucketTemplateDraft(null, "Five", 100m, IsArchived: false)])]);
        var dialog = new FakeSelectItemsDialog(classIds);

        await Create(env, dialog).OfferAsync(subject.Id, "Maths");

        var message = Assert.Single(env.FakeSnackbar.Messages);
        Assert.Contains("get the default layout: Test class.", message, StringComparison.Ordinal);
    });

    [Fact]
    public Task OfferAsync_ShowsInfoAndOpensNoDialog_WhenThereIsNoActiveYear() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Planned, "5A");
        var subjectId = await SubjectClassSeed.SeedSubjectAsync(env);
        var dialog = new FakeSelectItemsDialog([1]);

        await Create(env, dialog).OfferAsync(subjectId, "Maths");

        Assert.Empty(dialog.Requests);
        Assert.Equal(["Info"], env.FakeSnackbar.Titles);
        Assert.Contains("no active school year", env.FakeSnackbar.Messages[0], StringComparison.Ordinal);
        Assert.Empty(await SubjectClassSeed.AssignedClassIdsAsync(env, subjectId));
    });

    [Fact]
    public Task OfferAsync_ShowsInfoAndOpensNoDialog_WhenTheActiveYearHasNoClasses() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active);
        var subjectId = await SubjectClassSeed.SeedSubjectAsync(env);
        var dialog = new FakeSelectItemsDialog([1]);

        await Create(env, dialog).OfferAsync(subjectId, "Maths");

        Assert.Empty(dialog.Requests);
        Assert.Equal(["Info"], env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task OfferAsync_ShowsInfoAndOpensNoDialog_WhenEveryClassAlreadyHasTheSubject() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (_, classIds) = await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A", "5B");
        var subjectId = await SubjectClassSeed.SeedSubjectAsync(env);
        foreach (var classId in classIds)
        {
            await SubjectClassSeed.AddInstanceAsync(env, classId, subjectId);
        }

        var dialog = new FakeSelectItemsDialog(classIds);

        await Create(env, dialog).OfferAsync(subjectId, "Maths");

        Assert.Empty(dialog.Requests);
        Assert.Equal(["Info"], env.FakeSnackbar.Titles);
        Assert.Equal(classIds, await SubjectClassSeed.AssignedClassIdsAsync(env, subjectId));
    });

    [Fact]
    public Task OfferAsync_OffersAssignedClassesAsDisabledRows_AndTheOthersAsChoices() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (_, classIds) = await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A", "5B", "5C");
        var subjectId = await SubjectClassSeed.SeedSubjectAsync(env);
        await SubjectClassSeed.AddInstanceAsync(env, classIds[0], subjectId);
        await SubjectClassSeed.AddInstanceAsync(env, classIds[2], subjectId, unassignedOn: Now);
        var dialog = new FakeSelectItemsDialog(null);

        await Create(env, dialog).OfferAsync(subjectId, "Maths");

        var items = Assert.Single(dialog.Requests).Items;
        Assert.Equal(classIds, items.Select(i => i.Id));
        Assert.Equal([true, false, false], items.Select(i => i.IsDisabled));
        Assert.Contains("already assigned", items[0].Label, StringComparison.Ordinal);
        Assert.Equal("5B", items[1].Label);
        Assert.Equal("5C", items[2].Label);
    });

    [Fact]
    public Task OfferAsync_AssignsNothing_WhenTheDialogIsSkipped() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A");
        var subjectId = await SubjectClassSeed.SeedSubjectAsync(env);
        var dialog = new FakeSelectItemsDialog(null);

        await Create(env, dialog).OfferAsync(subjectId, "Maths");

        Assert.Single(dialog.Requests);
        Assert.Empty(await SubjectClassSeed.AssignedClassIdsAsync(env, subjectId));
        Assert.Empty(env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task OfferAsync_AssignsNothing_WhenTheDialogReturnsNoIds() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A");
        var subjectId = await SubjectClassSeed.SeedSubjectAsync(env);
        var dialog = new FakeSelectItemsDialog([]);

        await Create(env, dialog).OfferAsync(subjectId, "Maths");

        Assert.Empty(await SubjectClassSeed.AssignedClassIdsAsync(env, subjectId));
        Assert.Empty(env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task OfferAsync_AssignsTheSubjectToTheTickedClasses_WhenConfirmed() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (_, classIds) = await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A", "5B", "5C");
        var subjectId = await SubjectClassSeed.SeedSubjectAsync(env);
        var dialog = new FakeSelectItemsDialog([classIds[0], classIds[2]]);

        await Create(env, dialog).OfferAsync(subjectId, "Maths");

        Assert.Equal([classIds[0], classIds[2]], await SubjectClassSeed.AssignedClassIdsAsync(env, subjectId));
        Assert.Equal(["Success"], env.FakeSnackbar.Titles);
        Assert.Contains("2 classes", env.FakeSnackbar.Messages[0], StringComparison.Ordinal);
    });

    [Fact]
    public Task OfferAsync_NamesTheClassInTheMessage_WhenOneClassIsTicked() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (_, classIds) = await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A", "5B");
        var subjectId = await SubjectClassSeed.SeedSubjectAsync(env);

        await Create(env, new FakeSelectItemsDialog([classIds[1]])).OfferAsync(subjectId, "Maths");

        Assert.Equal([classIds[1]], await SubjectClassSeed.AssignedClassIdsAsync(env, subjectId));
        Assert.Contains("5B", env.FakeSnackbar.Messages[0], StringComparison.Ordinal);
    });

    [Fact]
    public Task OfferAsync_RestoresTheSubject_WhenAClassWasUnassignedBefore() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (_, classIds) = await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A");
        var subjectId = await SubjectClassSeed.SeedSubjectAsync(env);
        await SubjectClassSeed.AddInstanceAsync(env, classIds[0], subjectId, unassignedOn: Now);

        await Create(env, new FakeSelectItemsDialog([classIds[0]])).OfferAsync(subjectId, "Maths");

        Assert.Equal(classIds, await SubjectClassSeed.AssignedClassIdsAsync(env, subjectId));
        Assert.Equal(["Success"], env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task OfferAsync_ShowsFailureAndOpensNoDialog_ForAnUnknownSubject() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A");
        var dialog = new FakeSelectItemsDialog([1]);

        await Create(env, dialog).OfferAsync(9999, "Ghost");

        Assert.Empty(dialog.Requests);
        Assert.Equal(["Error"], env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task OfferAsync_ShowsFailureAndOpensNoDialog_WhenTheReadFails() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A");
        var subjectId = await SubjectClassSeed.SeedSubjectAsync(env);
        var dialog = new FakeSelectItemsDialog([1]);

        await Create(env, dialog, new FlakyContextFactory(env.Factory, 0)).OfferAsync(subjectId, "Maths");

        Assert.Empty(dialog.Requests);
        Assert.Equal(["Error"], env.FakeSnackbar.Titles);
    });

    [Fact]
    public Task OfferAsync_ShowsFailureAndAssignsNothing_WhenTheSaveFails() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (_, classIds) = await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A");
        var subjectId = await SubjectClassSeed.SeedSubjectAsync(env);

        // The read takes the one context that is allowed; the save then cannot open one.
        await Create(env, new FakeSelectItemsDialog(classIds), new FlakyContextFactory(env.Factory, 1)).OfferAsync(subjectId, "Maths");

        Assert.Equal(["Error"], env.FakeSnackbar.Titles);
        Assert.Empty(await SubjectClassSeed.AssignedClassIdsAsync(env, subjectId));
    });

    [Fact]
    public Task OfferAsync_ShowsFailureAndAssignsNothing_WhenTheYearIsNoLongerActiveAfterTheDialog() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (yearId, classIds) = await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A");
        var subjectId = await SubjectClassSeed.SeedSubjectAsync(env);
        var dialog = new FakeSelectItemsDialog(classIds)
        {
            OnAsk = () => SubjectClassSeed.SetYearStatusAsync(env, yearId, SchoolYearStatus.Closed),
        };

        await Create(env, dialog).OfferAsync(subjectId, "Maths");

        Assert.Equal(["Error"], env.FakeSnackbar.Titles);
        Assert.Empty(await SubjectClassSeed.AssignedClassIdsAsync(env, subjectId));
    });

    [Fact]
    public Task OfferAsync_IgnoresASecondCall_WhileTheDialogIsOpen() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (_, classIds) = await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A");
        var subjectId = await SubjectClassSeed.SeedSubjectAsync(env);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
#pragma warning disable VSTHRD003 // The test deliberately waits for a gate it controls.
        var dialog = new FakeSelectItemsDialog(classIds) { OnAsk = async () => await release.Task };
#pragma warning restore VSTHRD003
        var assigner = Create(env, dialog);

        var first = assigner.OfferAsync(subjectId, "Maths");
        await assigner.OfferAsync(subjectId, "Maths");
        release.SetResult();
        await first;

        Assert.Single(dialog.Requests);
        Assert.Equal(classIds, await SubjectClassSeed.AssignedClassIdsAsync(env, subjectId));
    });

    [Fact]
    public Task OfferAsync_Propagates_WhenTheOfferIsCancelled() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var (_, classIds) = await SubjectClassSeed.SeedYearWithClassesAsync(env, SchoolYearStatus.Active, "5A");
        var subjectId = await SubjectClassSeed.SeedSubjectAsync(env);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Create(env, new FakeSelectItemsDialog(classIds)).OfferAsync(subjectId, "Maths", cts.Token));

        Assert.Empty(env.FakeSnackbar.Titles);
        Assert.Empty(await SubjectClassSeed.AssignedClassIdsAsync(env, subjectId));
    });
}
