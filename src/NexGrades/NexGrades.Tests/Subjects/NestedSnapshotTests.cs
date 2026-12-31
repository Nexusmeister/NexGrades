using Microsoft.EntityFrameworkCore;
using NexGrades.Data.Entities;
using NexGrades.Domain.Classes;
using NexGrades.Domain.Grading;
using NexGrades.Domain.Subjects;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Subjects;

/// <summary>A new assignment and a rollover copy the active template tree, and the copy is independent of it.</summary>
public class NestedSnapshotTests
{
    private const string DefaultName = "Overall";

    private static readonly FixedClock Clock = new(new DateTime(2026, 7, 15));

    private sealed record Seeded(int ClassId, int TargetYearId, int SubjectId);

    /// <summary>
    /// "Oral" (30) with "Poem" (40) and "Lessons" (60, divided again), "Written" (70), and an archived "Old" subtree.
    /// </summary>
    private static async Task<Seeded> SeedAsync(SqliteTestDatabase db)
    {
        await using var context = db.CreateContext();
        var year = new SchoolYear
        {
            Label = "2025/26",
            StartDate = new DateTime(2025, 8, 1),
            EndDate = new DateTime(2026, 7, 31),
            Status = SchoolYearStatus.Active,
        };
        var target = new SchoolYear { Label = "2026/27", StartDate = new DateTime(2026, 8, 1), EndDate = new DateTime(2027, 7, 31) };
        var group = new ClassGroup { CohortLabel = "Test cohort", FoundedInSchoolYear = year };
        var classInstance = new ClassInstance { ClassGroup = group, SchoolYear = year, Name = "5A" };
        var subject = new Subject { Name = "Subject A", ShortCode = "SA" };
        context.AddRange(year, target, group, classInstance, subject);

        var archivedOn = new DateTime(2025, 1, 1);
        var oral = Template(subject, "Oral", 30m, 1);
        var lessons = Template(subject, "Lessons", 60m, 3, oral);
        var old = Template(subject, "Old", 10m, 7, archivedOn: archivedOn);
        context.AddRange(
            oral,
            Template(subject, "Poem", 40m, 2, oral),
            lessons,
            Template(subject, "Tasks", 50m, 4, lessons),
            Template(subject, "Talk", 50m, 5, lessons),
            Template(subject, "Written", 70m, 6),
            old,
            Template(subject, "Old part", 100m, 8, old, archivedOn));
        await context.SaveChangesAsync();
        return new Seeded(classInstance.Id, target.Id, subject.Id);
    }

    private static BucketTemplate Template(
        Subject subject, string name, decimal weight, int sortOrder, BucketTemplate? parent = null, DateTime? archivedOn = null) =>
        new() { Subject = subject, Name = name, Weight = weight, SortOrder = sortOrder, Parent = parent, ArchivedOn = archivedOn };

    private static async Task<List<string>> ReadBucketsAsync(SqliteTestDatabase db, int classInstanceId)
    {
        await using var context = db.CreateContext();
        var buckets = await context.GradeBuckets.AsNoTracking()
            .Where(b => b.SubjectInstance.ClassInstanceId == classInstanceId)
            .ToListAsync();
        return [.. BucketTree.Flatten(BucketTree.Build(buckets, b => b.Id, b => b.ParentId, b => b.SortOrder, b => b.Name))
            .Select(n => $"{n.Path} {n.Item.Weight:0} {n.Item.SortOrder}")];
    }

    private static readonly string[] Copied =
    [
        "Oral 30 1", "Oral > Poem 40 2", "Oral > Lessons 60 3", "Oral > Lessons > Tasks 50 4",
        "Oral > Lessons > Talk 50 5", "Written 70 6",
    ];

    private static async Task ChangeTemplatesAsync(SqliteTestDatabase db)
    {
        await using var context = db.CreateContext();
        foreach (var template in await context.BucketTemplates.ToListAsync())
        {
            template.Name += " changed";
            template.ParentId = null;
        }

        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task AssignSubjectsAsync_CopiesTheActiveTemplateTree_IndependentOfLaterChanges()
    {
        using var db = new SqliteTestDatabase();
        var seed = await SeedAsync(db);

        await new SubjectAssignmentService(db.CreateContextFactory(), new FixedClock(new DateTime(2025, 10, 1)))
            .AssignSubjectsAsync(seed.ClassId, [seed.SubjectId], DefaultName);
        await ChangeTemplatesAsync(db);

        Assert.Equal(Copied, await ReadBucketsAsync(db, seed.ClassId));
    }

    [Fact]
    public async Task RollClassInstanceForwardAsync_CopiesTheActiveTemplateTree_IndependentOfLaterChanges()
    {
        using var db = new SqliteTestDatabase();
        var seed = await SeedAsync(db);
        await using (var context = db.CreateContext())
        {
            context.Add(new SubjectInstance { ClassInstanceId = seed.ClassId, SubjectId = seed.SubjectId });
            await context.SaveChangesAsync();
        }

        var rolled = await new RolloverService(db.CreateContextFactory(), Clock)
            .RollClassInstanceForwardAsync(seed.ClassId, seed.TargetYearId, "6A", DefaultName);
        await ChangeTemplatesAsync(db);

        Assert.Equal(Copied, await ReadBucketsAsync(db, rolled.Id));
    }
}
