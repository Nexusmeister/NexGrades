// Writes the fixture of ReleasedBetaUpgradeTests with the services of a released build; see README.md.
//   seed <output folder>             creates a school and writes school.sql and school.answers.txt
//   open <database> <answers file>   starts this build on a database and writes what it computes
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Data.Services;
using NexGrades.Domain.Auditing;
using NexGrades.Domain.Classes;
using NexGrades.Domain.Grades;
using NexGrades.Domain.Grading;
using NexGrades.Domain.Maintenance;
using NexGrades.Domain.Notes;
using NexGrades.Domain.SchoolYears;
using NexGrades.Domain.Students;
using NexGrades.Domain.Subjects;
using NexGrades.Tests.TestSupport;

var mode = args[0];
var work = Directory.CreateTempSubdirectory("released-beta-").FullName;
var path = mode == "open" ? args[1] : Path.Combine(work, "school.db");
var clock = new Clock { Now = new DateTime(2024, 9, 2, 8, 0, 0) };
var options = new DbContextOptionsBuilder<AppDbContext>()
    .UseSqlite($"Data Source={path};Pooling=False")
    .AddInterceptors(new ClosedYearAuditInterceptor(clock))
    .Options;
var factory = new Factory(options);

// The day the answers are computed for; ReleasedBetaUpgradeTests uses the same one.
var AnswersAt = new DateTime(2026, 10, 1);

if (mode == "open")
{
    // What the start of this old app does with the database, then what it would show.
    var applied = 0;
    try
    {
        await new DatabaseMigrationService(factory, NullLogger<DatabaseMigrationService>.Instance)
            .RunAsync(_ => { applied++; return Task.CompletedTask; });
        Console.WriteLine($"start: accepted (pre-migration step ran {applied} times)");
        var answers = await ReleasedBetaAnswers.ReadAsync(factory, AnswersAt);
        File.WriteAllText(args[2], answers);
        Console.WriteLine($"read: {answers.Split('\n').Length - 1} lines of averages");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"start: refused with {ex.GetType().Name}: {ex.Message}");
    }

    return;
}

await using (var context = factory.CreateDbContext())
{
    await context.Database.MigrateAsync();
}

var years = new SchoolYearService(factory, clock, NullLogger<SchoolYearService>.Instance);
var classes = new ClassService(factory);
var students = new StudentService(factory, clock);
var enrollments = new EnrollmentService(factory);
var subjects = new SubjectService(factory, clock);
var assignments = new SubjectAssignmentService(factory, clock);
var buckets = new GradeBucketService(factory, clock);
var grades = new GradeService(factory, clock);
var assessments = new AssessmentService(factory, clock);
var notes = new NoteService(factory, clock);
var rollover = new RolloverService(factory, clock);
var close = new YearCloseService(factory, clock, NullLogger<YearCloseService>.Instance);
var unlock = new UnlockService(factory, clock, NullLogger<UnlockService>.Instance);
var random = new Random(4711);
var tokens = new[] { "1+", "1", "1-", "2+", "2", "2-", "3+", "3", "3-", "4+", "4", "4-", "5+", "5", "5-", "6" };
decimal Grade() => GradingScale.ValueForToken(tokens[random.Next(tokens.Length)]);
static BucketTemplateDraft T(string name, decimal weight) => new(null, name, weight, false);
var studentNumber = 0;

async Task<List<int>> EnrollAsync(int classId, int count)
{
    var ids = new List<int>();
    for (var i = 0; i < count; i++)
    {
        studentNumber++;
        ids.Add((await students.CreateStudentAsync($"Vorname{studentNumber:00}", $"Testperson{studentNumber:00}", classId)).Id);
    }

    return ids;
}

// Assessments and single grades for every class subject of one school year; some voided, restored and changed.
async Task GradeYearAsync(int yearId, DateOnly firstDay, int assessmentsPerBucket)
{
    List<(int Id, int ClassId)> instances;
    await using (var context = factory.CreateDbContext())
    {
        instances = (await context.SubjectInstances.Where(s => s.ClassInstance.SchoolYearId == yearId && s.UnassignedOn == null)
            .OrderBy(s => s.Id).Select(s => new { s.Id, s.ClassInstanceId }).ToListAsync()).Select(s => (s.Id, s.ClassInstanceId)).ToList();
    }

    foreach (var (instanceId, classId) in instances)
    {
        List<int> bucketIds, studentIds;
        await using (var context = factory.CreateDbContext())
        {
            bucketIds = await context.GradeBuckets.Where(b => b.SubjectInstanceId == instanceId && b.ArchivedOn == null).OrderBy(b => b.SortOrder).Select(b => b.Id).ToListAsync();
            studentIds = await context.Enrollments.Where(e => e.ClassInstanceId == classId && e.LeftOn == null).OrderBy(e => e.StudentId).Select(e => e.StudentId).ToListAsync();
            var exempt = await context.SubjectParticipations.Where(p => p.SubjectInstanceId == instanceId && p.Mode == ParticipationMode.Exempt).Select(p => p.StudentId).ToListAsync();
            studentIds = [.. studentIds.Except(exempt)];
        }

        // Nothing is recorded for a day before a student joined.
        Dictionary<int, DateOnly> joined;
        await using (var context = factory.CreateDbContext())
        {
            joined = (await context.Enrollments.Where(e => e.ClassInstanceId == classId).ToListAsync()).ToDictionary(e => e.StudentId, e => DateOnly.FromDateTime(e.JoinedOn));
        }

        foreach (var bucketId in bucketIds)
        {
            for (var a = 0; a < assessmentsPerBucket; a++)
            {
                var date = firstDay.AddDays(30 + random.Next(200));
                var assessment = await assessments.CreateAssessmentAsync(bucketId, $"Test {a + 1}", date);
                var recorded = new List<int>();
                foreach (var studentId in studentIds)
                {
                    if (random.Next(10) == 0 || joined[studentId] > date)
                    {
                        continue;
                    }

                    recorded.Add((await grades.RecordAssessmentGradeAsync(assessment.Id, studentId, Grade(), random.Next(6) == 0 ? "Synthetic comment" : null)).Id);
                }

                if (recorded.Count > 2 && random.Next(3) == 0)
                {
                    await grades.VoidGradeAsync(recorded[0]);
                    await grades.VoidGradeAsync(recorded[1]);
                    await grades.RestoreGradeAsync(recorded[1]);
                    await grades.UpdateGradeAsync(recorded[2], Grade(), date, "Corrected", "Synthetic correction");
                }

                if (random.Next(7) == 0)
                {
                    await assessments.VoidAssessmentAsync(assessment.Id);
                    if (random.Next(2) == 0)
                    {
                        await assessments.RestoreAssessmentAsync(assessment.Id);
                    }
                }
            }

            foreach (var studentId in studentIds.Where(_ => random.Next(4) == 0))
            {
                _ = await grades.RecordGradeAsync(bucketId, studentId, Grade(), firstDay.AddDays(70 + random.Next(100)), "Oral", "Synthetic");
            }
        }

        foreach (var studentId in studentIds.Where(_ => random.Next(8) == 0))
        {
            _ = await grades.SetFinalGradeOverrideAsync(instanceId, studentId, random.Next(1, 7));
        }

        foreach (var studentId in studentIds.Take(1))
        {
            _ = await grades.SetFinalGradeOverrideAsync(instanceId, studentId, 2m);
            await grades.ClearFinalGradeOverrideAsync(instanceId, studentId);
        }
    }
}

// ---- School year 2024/25 (closed at the end) ----
await years.EnsureActiveYearAsync();
var first = (await years.GetActiveYearAsync())!;
var firstDay = DateOnly.FromDateTime(first.StartDate);
var c5a = (await classes.CreateClassAsync("5a")).Id;
var c5b = (await classes.CreateClassAsync("5b")).Id;
var c7c = (await classes.CreateClassAsync("7c")).Id;
var igel = (await classes.CreateClassAsync("Igel")).Id;
var s5a = await EnrollAsync(c5a, 12);
var s5b = await EnrollAsync(c5b, 10);
var s7c = await EnrollAsync(c7c, 8);
var sIgel = await EnrollAsync(igel, 6);
await enrollments.UpdateJoinedOnAsync(c5a, s5a[^1], first.StartDate.AddDays(60));

var math = (await subjects.CreateSubjectAsync("Mathematik", "Ma", [T("Written", 60m), T("Oral", 40m)])).Id;
var german = (await subjects.CreateSubjectAsync("Deutsch", "De", [T("Written", 50m), T("Oral", 30m), T("Homework", 20m)])).Id;
var sport = (await subjects.CreateSubjectAsync("Sport", "Sp", [T("Grades", 100m)])).Id;
var music = (await subjects.CreateSubjectAsync("Musik", "Mu", [T("Theory", 33m), T("Practice", 33m), T("Other", 34m)])).Id;
var details = (await subjects.GetSubjectForEditAsync(german, "Grades"))!;
await subjects.UpdateSubjectAsync(german, "Deutsch", "De",
    [.. details.Templates.Select((t, i) => new BucketTemplateDraft(t.Id, t.Name, i == 0 ? 70m : i == 1 ? 30m : t.Weight, i == 2))]);

_ = await assignments.AssignSubjectsAsync(c5a, [math, german, sport, music], "Grades");
_ = await assignments.AssignSubjectsAsync(c5b, [math, german], "Grades");
_ = await assignments.AssignSubjectsAsync(c7c, [math, music], "Grades");
var igelSubjects = await assignments.AssignSubjectsAsync(igel, [german, sport], "Grades");
await assignments.UnassignSubjectAsync(igelSubjects[1].Id);

// Exemptions and a student who left; no page can record them, so they are written directly, as a database may hold them.
await using (var context = factory.CreateDbContext())
{
    var sport5a = await context.SubjectInstances.SingleAsync(s => s.ClassInstanceId == c5a && s.SubjectId == sport);
    context.SubjectParticipations.Add(new SubjectParticipation { SubjectInstanceId = sport5a.Id, StudentId = s5a[0], Mode = ParticipationMode.Exempt });
    var music5a = await context.SubjectInstances.SingleAsync(s => s.ClassInstanceId == c5a && s.SubjectId == music);
    context.SubjectParticipations.Add(new SubjectParticipation { SubjectInstanceId = music5a.Id, StudentId = s5a[1], Mode = ParticipationMode.Exempt });
    await context.SaveChangesAsync();
}

clock.Now = first.StartDate.AddDays(250);
await GradeYearAsync(first.Id, firstDay, 3);

// An average of exactly 2.495: (5 * 5.3 + 95 * 7.6) / 300. Before the exact arithmetic it could be shown as 2.49.
var boundary = (await subjects.CreateSubjectAsync("Physik", "Ph", [T("Written", 5m), T("Oral", 95m)])).Id;
var physics = (await assignments.AssignSubjectsAsync(c5a, [boundary], "Grades"))[0].Id;
await using (var context = factory.CreateDbContext())
{
    var ids = await context.GradeBuckets.Where(b => b.SubjectInstanceId == physics).OrderBy(b => b.SortOrder).Select(b => b.Id).ToListAsync();
    foreach (var (bucket, list) in new[] { (ids[0], new[] { "1+", "1-", "3-" }), (ids[1], ["1", "1-", "5-"]) })
    {
        foreach (var token in list)
        {
            _ = await grades.RecordGradeAsync(bucket, s5a[2], GradingScale.ValueForToken(token), firstDay.AddDays(50));
        }
    }
}

// One class changes its own categories: new weights, and an added one that is archived again.
await using (var context = factory.CreateDbContext())
{
    var math5b = await context.SubjectInstances.Where(s => s.ClassInstanceId == c5b && s.SubjectId == math).Select(s => s.Id).SingleAsync();
    var stored = await context.GradeBuckets.Where(b => b.SubjectInstanceId == math5b).OrderBy(b => b.SortOrder).ToListAsync();
    await buckets.UpdateBucketsAsync(math5b, [new(stored[0].Id, "Written", 55m, false), new(stored[1].Id, "Oral", 35m, false), new(null, "Project", 10m, false)]);
    var project = await context.GradeBuckets.AsNoTracking().Where(b => b.SubjectInstanceId == math5b && b.Name == "Project").Select(b => b.Id).SingleAsync();
    await buckets.UpdateBucketsAsync(math5b, [new(stored[0].Id, "Written", 60m, false), new(stored[1].Id, "Oral", 40m, false), new(project, "Project", 10m, true)]);
}

foreach (var studentId in s5a.Take(4).Concat(sIgel.Take(2)))
{
    var note = await notes.AddNoteAsync(studentId, first.Id, "Synthetic note about the term.", "Behaviour");
    _ = await notes.EditNoteAsync(note.Id, "Synthetic note, edited.", "Behaviour");
    var second = await notes.AddNoteAsync(studentId, first.Id, "Synthetic note to archive.");
    await notes.ArchiveNoteAsync(second.Id);
}

await classes.RenameClassAsync(c5b, "5b-neu");
await students.RenameStudentAsync(s5b[0], "Vorname-Neu", "Testperson-Neu");
await using (var context = factory.CreateDbContext())
{
    var leaverId = s5b[^1];
    var enrollment = await context.Enrollments.SingleAsync(e => e.ClassInstanceId == c5b && e.StudentId == leaverId);
    enrollment.LeftOn = first.StartDate.AddDays(220);
    await context.SaveChangesAsync();
}

// ---- Year change ----
clock.Now = first.EndDate.AddDays(-20);
var second2 = await years.CreateNextYearAsync(first.Id, await years.ProposeNextYearAsync(first.Id));
var c6a = (await rollover.RollClassInstanceForwardAsync(c5a, second2.Id, "6a", "Grades")).ToString();
_ = await rollover.RollClassInstanceForwardAsync(c5b, second2.Id, "6b", "Grades");
await rollover.ArchiveClassInstanceAsync(c7c, endClassGroup: true);
_ = await rollover.RollClassInstanceForwardAsync(igel, second2.Id, "Igel", "Grades");
clock.Now = first.EndDate;
await close.CloseAndActivateNextYearAsync(first.Id, second2.Id);

// ---- A correction in the closed year ----
clock.Now = second2.StartDate.AddDays(20);
await unlock.UnlockAsync(first.Id, clock.Now.AddHours(2), "Synthetic correction of a recorded grade");
await using (var context = factory.CreateDbContext())
{
    var old = await context.Grades.Where(g => g.VoidedOn == null && g.AssessmentId == null && g.GradeBucket.SubjectInstance.ClassInstance.SchoolYearId == first.Id)
        .OrderBy(g => g.Id).Take(2).ToListAsync();
    await grades.UpdateGradeAsync(old[0].Id, 2.0m, old[0].RecordedOn, "Corrected", "Synthetic");
    await grades.VoidGradeAsync(old[1].Id);
}

await unlock.RelockAsync(first.Id);

// ---- School year 2025/26 (Active) ----
var secondDay = DateOnly.FromDateTime(second2.StartDate);
var c5new = (await classes.CreateClassAsync("5a")).Id;
_ = await EnrollAsync(c5new, 11);
_ = await assignments.AssignSubjectsAsync(c5new, [math, german, sport], "Grades");
clock.Now = second2.StartDate.AddDays(240);
await GradeYearAsync(second2.Id, secondDay, 2);

// ---- The planned year, with one class rolled forward already ----
var third = await years.CreateNextYearAsync(second2.Id, await years.ProposeNextYearAsync(second2.Id));
_ = await rollover.RollClassInstanceForwardAsync(c5new, third.Id, "6a", "Grades");

var output = Directory.CreateDirectory(args[1]).FullName;
File.WriteAllText(Path.Combine(output, "school.sql"), await Dump.ScriptAsync(path));
File.WriteAllText(Path.Combine(output, "school.answers.txt"), await ReleasedBetaAnswers.ReadAsync(factory, AnswersAt));
await using (var context = factory.CreateDbContext())
{
    Console.WriteLine($"years {await context.SchoolYears.CountAsync()}, classes {await context.ClassInstances.CountAsync()}, students {await context.Students.CountAsync()}, enrollments {await context.Enrollments.CountAsync()}, subject instances {await context.SubjectInstances.CountAsync()}");
    Console.WriteLine($"buckets {await context.GradeBuckets.CountAsync()}, assessments {await context.Assessments.CountAsync()}, grades {await context.Grades.CountAsync()} (voided {await context.Grades.CountAsync(g => g.VoidedOn != null)}), final grades {await context.FinalGrades.CountAsync()}, notes {await context.Notes.CountAsync()}, audit entries {await context.AuditEntries.CountAsync()}, participations {await context.SubjectParticipations.CountAsync()}");
}

Directory.Delete(work, recursive: true);

internal sealed class Clock : NexGrades.Domain.Time.IClock
{
    public DateTime Now { get; set; }
}

internal sealed class Factory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext() => new(options);
}
