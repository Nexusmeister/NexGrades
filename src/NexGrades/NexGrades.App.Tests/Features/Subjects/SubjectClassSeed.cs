using Microsoft.EntityFrameworkCore;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Data;
using NexGrades.Data.Entities;

namespace NexGrades.App.Tests.Features.Subjects;

/// <summary>Seeds the school year, classes and subject that the subject-to-class assignment tests need.</summary>
internal static class SubjectClassSeed
{
    /// <summary>Adds a school year with the given status and one Active class per name; returns the year and class ids.</summary>
    public static async Task<(int YearId, List<int> ClassIds)> SeedYearWithClassesAsync(
        LockTestEnvironment env, SchoolYearStatus status, params string[] classNames)
    {
        await using var context = new AppDbContext(env.Options);
        var year = new SchoolYear
        {
            Label = "2025/26",
            StartDate = new DateTime(2025, 8, 1),
            EndDate = new DateTime(2026, 7, 31),
            Status = status,
        };
        context.Add(year);
        var classes = new List<ClassInstance>();
        foreach (var name in classNames)
        {
            var group = new ClassGroup { CohortLabel = $"Cohort {name}", FoundedInSchoolYear = year };
            var classInstance = new ClassInstance { ClassGroup = group, SchoolYear = year, Name = name, Status = ClassInstanceStatus.Active };
            classes.Add(classInstance);
            context.AddRange(group, classInstance);
        }

        await context.SaveChangesAsync();
        return (year.Id, [.. classes.Select(c => c.Id)]);
    }

    /// <summary>Adds a catalogue subject with one template, so assigning it creates a bucket.</summary>
    public static async Task<int> SeedSubjectAsync(LockTestEnvironment env, string name = "Maths")
    {
        await using var context = new AppDbContext(env.Options);
        var subject = new Subject { Name = name, ShortCode = name[..2] };
        subject.BucketTemplates.Add(new BucketTemplate { Name = "Grades", Weight = 100m, SortOrder = 0 });
        context.Add(subject);
        await context.SaveChangesAsync();
        return subject.Id;
    }

    /// <summary>Adds a subject instance for the pair, optionally already unassigned.</summary>
    public static async Task AddInstanceAsync(LockTestEnvironment env, int classInstanceId, int subjectId, DateTime? unassignedOn = null)
    {
        await using var context = new AppDbContext(env.Options);
        context.Add(new SubjectInstance { ClassInstanceId = classInstanceId, SubjectId = subjectId, UnassignedOn = unassignedOn });
        await context.SaveChangesAsync();
    }

    /// <summary>The class instance ids of the subject's current (not unassigned) instances, sorted.</summary>
    public static async Task<List<int>> AssignedClassIdsAsync(LockTestEnvironment env, int subjectId)
    {
        await using var context = new AppDbContext(env.Options);
        return await context.SubjectInstances.AsNoTracking()
            .Where(si => si.SubjectId == subjectId && si.UnassignedOn == null)
            .Select(si => si.ClassInstanceId)
            .OrderBy(id => id)
            .ToListAsync();
    }

    /// <summary>Sets the school year's status directly, as another instance of the app could.</summary>
    public static async Task SetYearStatusAsync(LockTestEnvironment env, int yearId, SchoolYearStatus status)
    {
        await using var context = new AppDbContext(env.Options);
        var year = await context.SchoolYears.SingleAsync(y => y.Id == yearId);
        year.Status = status;
        await context.SaveChangesAsync();
    }
}
