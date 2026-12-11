using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Core.SelectItems;
using NexGrades.App.Core.YearLock;
using NexGrades.App.Features.Classes;
using NexGrades.App.Tests.Core;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Auditing;
using NexGrades.Domain.Classes;
using NexGrades.Domain.Students;
using NexGrades.Domain.Subjects;

namespace NexGrades.App.Tests.Features.Classes;

/// <summary>
/// Tests that saving a joined date reloads only the roster: the subjects list keeps its collection and rows, because
/// rebuilding it would invalidate the accessibility tree of the page.
/// </summary>
[Collection(NavigationParametersState.Name)]
public class ClassViewModelRosterReloadTests
{
    private static readonly DateTime Now = new(2025, 10, 1);
    private static readonly DateTime OriginalJoinedOn = new(2025, 9, 1);

    private sealed class FakeSelectItemsDialog(IReadOnlyList<int>? answer) : ISelectItemsDialogService
    {
        public Task<IReadOnlyList<int>?> AskAsync(SelectItemsRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(answer);
    }

    private sealed class OpenableClassViewModel(LockTestEnvironment env, IDbContextFactory<AppDbContext>? enrollmentFactory = null, IReadOnlyList<int>? assignAnswer = null)
        : ClassViewModel(
            FormLeaveGuardTests.CountingNavigation.Create(out _), env.Snackbar, env.Factory, new ClassService(env.Factory), null!, null!, null!,
            FakeContentDialogService.Create(Wpf.Ui.Controls.ContentDialogResult.None).Service,
            new YearLockViewModelFactory(env.Monitor, new FakeUnlockDialog(), env.Snackbar, env.Clock, NullLogger<YearLockViewModel>.Instance),
            new SubjectAssignmentService(env.Factory, env.Clock), new FakeSelectItemsDialog(assignAnswer),
            new EnrollmentService(enrollmentFactory ?? env.Factory), NullLogger<ClassViewModel>.Instance)
    {
        public Task OpenAsync(int classInstanceId) => OnNavigatedToAsync((object?)classInstanceId);
    }

    private sealed record Seeded(int YearId, int ClassId, int FreeSubjectId);

    private static async Task<Seeded> SeedAsync(LockTestEnvironment env, SchoolYearStatus status = SchoolYearStatus.Active)
    {
        await using var context = new AppDbContext(env.Options);
        var year = new SchoolYear
        {
            Label = "2025/26",
            StartDate = new DateTime(2025, 8, 1),
            EndDate = new DateTime(2026, 7, 31),
            Status = status,
            ClosedOn = status == SchoolYearStatus.Closed ? new DateTime(2026, 7, 31) : null,
        };
        var group = new ClassGroup { CohortLabel = "Test cohort", FoundedInSchoolYear = year };
        var instance = new ClassInstance { ClassGroup = group, SchoolYear = year, Name = "5A" };
        var anna = new Student { FirstName = "Anna", LastName = "Schmidt" };
        var ben = new Student { FirstName = "Ben", LastName = "Weber" };
        context.AddRange(
            year, group, instance, anna, ben,
            new Enrollment { Student = anna, ClassInstance = instance, JoinedOn = OriginalJoinedOn },
            new Enrollment { Student = ben, ClassInstance = instance, JoinedOn = OriginalJoinedOn });
        var math = NewSubject("Mathematics");
        var art = NewSubject("Art");
        var music = NewSubject("Music");
        context.AddRange(math, art, music);
        foreach (var subject in new[] { math, art })
        {
            var subjectInstance = new SubjectInstance { ClassInstance = instance, Subject = subject };
            subjectInstance.GradeBuckets.Add(new GradeBucket { Name = "Written", Weight = 100m, SortOrder = 1 });
            context.Add(subjectInstance);
        }

        await context.SaveChangesAsync();
        return new Seeded(year.Id, instance.Id, music.Id);
    }

    private static Subject NewSubject(string name)
    {
        var subject = new Subject { Name = name, ShortCode = name[..2].ToUpperInvariant() };
        subject.BucketTemplates.Add(new BucketTemplate { Name = "Written", Weight = 100m, SortOrder = 1 });
        return subject;
    }

    private static async Task<DateTime> StoredJoinedOnAsync(LockTestEnvironment env, string firstName)
    {
        await using var context = new AppDbContext(env.Options);
        return (await context.Enrollments.AsNoTracking().SingleAsync(e => e.Student.FirstName == firstName)).JoinedOn;
    }

    [Fact]
    public Task OnNavigatedToAsync_LoadsStudentsAndSubjects_ForAClass() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        var viewModel = new OpenableClassViewModel(env);

        await viewModel.OpenAsync(seeded.ClassId);

        Assert.Equal(["Schmidt", "Weber"], viewModel.ActiveStudents.Select(r => r.FullName.Contains("Schmidt", StringComparison.Ordinal) ? "Schmidt" : "Weber"));
        Assert.Empty(viewModel.LeftStudents);
        Assert.Equal(new DateTime(2025, 8, 1), viewModel.EarliestJoinedOn);
        Assert.Equal(["Art", "Mathematics"], viewModel.Subjects.Select(s => s.SubjectName).Order(StringComparer.Ordinal));
        Assert.True(viewModel.CanChangeSubjects);
    });

    [Fact]
    public Task SaveJoinedOnCommand_KeepsTheSubjectsCollectionAndRows_AfterASuccessfulSave() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        var viewModel = new OpenableClassViewModel(env);
        await viewModel.OpenAsync(seeded.ClassId);
        var subjects = viewModel.Subjects;
        var rows = subjects.ToList();
        viewModel.BeginEditJoinedOnCommand.Execute(viewModel.ActiveStudents[0]);
        viewModel.JoinedOnInput = new DateTime(2025, 9, 20);

        await viewModel.SaveJoinedOnCommand.ExecuteAsync(null);

        Assert.Same(subjects, viewModel.Subjects);
        Assert.Equal(rows.Count, viewModel.Subjects.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            Assert.Same(rows[i], viewModel.Subjects[i]);
        }
    });

    [Fact]
    public Task SaveJoinedOnCommand_ShowsTheNewDateInTheRoster_AndKeepsTheOtherRowAndTheCollection() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        var viewModel = new OpenableClassViewModel(env);
        await viewModel.OpenAsync(seeded.ClassId);
        var roster = viewModel.ActiveStudents;
        var ben = roster[1];
        viewModel.BeginEditJoinedOnCommand.Execute(roster[0]);
        viewModel.JoinedOnInput = new DateTime(2025, 9, 20);

        await viewModel.SaveJoinedOnCommand.ExecuteAsync(null);

        Assert.Same(roster, viewModel.ActiveStudents);
        Assert.Equal(new DateTime(2025, 9, 20), roster[0].JoinedOn);
        Assert.Same(ben, roster[1]);
        Assert.Equal(new DateTime(2025, 9, 20), await StoredJoinedOnAsync(env, "Anna"));
        Assert.Equal(OriginalJoinedOn, await StoredJoinedOnAsync(env, "Ben"));
    });

    [Fact]
    public Task SaveJoinedOnCommand_LeavesTheListsUnchanged_ForADateOutsideTheYear() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        var viewModel = new OpenableClassViewModel(env);
        await viewModel.OpenAsync(seeded.ClassId);
        var subjects = viewModel.Subjects;
        var subjectRows = subjects.ToList();
        var roster = viewModel.ActiveStudents;
        var rosterRows = roster.ToList();
        viewModel.BeginEditJoinedOnCommand.Execute(roster[0]);
        viewModel.JoinedOnInput = new DateTime(2025, 7, 31);

        await viewModel.SaveJoinedOnCommand.ExecuteAsync(null);

        Assert.Same(subjects, viewModel.Subjects);
        Assert.Equal(subjectRows, viewModel.Subjects);
        Assert.Same(roster, viewModel.ActiveStudents);
        Assert.Equal(rosterRows, viewModel.ActiveStudents);
        Assert.Equal(OriginalJoinedOn, await StoredJoinedOnAsync(env, "Anna"));
    });

    [Fact]
    public Task SaveJoinedOnCommand_LeavesTheListsUnchanged_WhenTheYearWasLockedBehindTheBack() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env, SchoolYearStatus.Closed);
        await env.SetUnlockedUntilAsync(seeded.YearId, Now.AddHours(1));
        var enforcing = new QueryGatedContextFactory(
            new DbContextOptionsBuilder<AppDbContext>(env.Options).AddInterceptors(new ClosedYearAuditInterceptor(env.Clock)).Options);
        var viewModel = new OpenableClassViewModel(env, enforcing);
        await viewModel.OpenAsync(seeded.ClassId);
        var subjects = viewModel.Subjects;
        var subjectRows = subjects.ToList();
        var roster = viewModel.ActiveStudents;
        var rosterRows = roster.ToList();
        viewModel.BeginEditJoinedOnCommand.Execute(roster[0]);
        viewModel.JoinedOnInput = new DateTime(2025, 9, 20);

        await env.SetUnlockedUntilAsync(seeded.YearId, null);
        await viewModel.SaveJoinedOnCommand.ExecuteAsync(null);

        Assert.Same(subjects, viewModel.Subjects);
        Assert.Equal(subjectRows, viewModel.Subjects);
        Assert.Same(roster, viewModel.ActiveStudents);
        Assert.Equal(rosterRows, viewModel.ActiveStudents);
        Assert.Equal(OriginalJoinedOn, await StoredJoinedOnAsync(env, "Anna"));
    });

    [Fact]
    public Task AssignSubjectsCommand_ReplacesTheSubjectsList_AfterAssigning() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        var viewModel = new OpenableClassViewModel(env, assignAnswer: [seeded.FreeSubjectId]);
        await viewModel.OpenAsync(seeded.ClassId);
        var before = viewModel.Subjects;

        await viewModel.AssignSubjectsCommand.ExecuteAsync(null);

        Assert.NotSame(before, viewModel.Subjects);
        Assert.Equal(["Art", "Mathematics", "Music"], viewModel.Subjects.Select(s => s.SubjectName).Order(StringComparer.Ordinal));
    });

    [Fact]
    public Task UnassignSubjectCommand_ReplacesTheSubjectsList_AfterUnassigning() => StaTestRunner.RunAsync(async () =>
    {
        using var env = new LockTestEnvironment(Now);
        var seeded = await SeedAsync(env);
        var viewModel = new OpenableClassViewModel(env);
        await viewModel.OpenAsync(seeded.ClassId);
        var before = viewModel.Subjects;
        var row = before.Single(s => s.SubjectName == "Art");

        await viewModel.UnassignSubjectCommand.ExecuteAsync(row);

        Assert.NotSame(before, viewModel.Subjects);
        Assert.Equal("Mathematics", Assert.Single(viewModel.Subjects).SubjectName);
    });
}
