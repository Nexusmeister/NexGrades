using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using NexGrades.Data;
using NexGrades.Domain.Export;
using NexGrades.Domain.Grades;

namespace NexGrades.Tests.TestSupport;

/// <summary>
/// Every average, proposal, final grade and export cell of a database as text, one line per student and subject. The
/// same code, compiled against the released beta by <c>tools/released-beta-fixture</c>, wrote <c>school.answers.txt</c>,
/// so its wording must not change, and it may only use what that beta has.
/// </summary>
internal static class ReleasedBetaAnswers
{
    public static async Task<string> ReadAsync(IDbContextFactory<AppDbContext> factory, DateTime now)
    {
        var text = new StringBuilder();
        var sheets = new GradeSheetService(factory, new FixedClock(now));
        var export = new SubjectOverviewExportService(factory);
        List<int> instances;
        List<(int StudentId, int YearId)> enrollments;
        await using (var context = await factory.CreateDbContextAsync())
        {
            instances = await context.SubjectInstances.Where(s => s.UnassignedOn == null).OrderBy(s => s.Id).Select(s => s.Id).ToListAsync();
            var rows = await context.Enrollments.OrderBy(e => e.Id)
                .Select(e => new { e.StudentId, e.ClassInstance.SchoolYearId }).ToListAsync();
            enrollments = [.. rows.Select(e => (e.StudentId, e.SchoolYearId))];
        }

        foreach (var id in instances)
        {
            await AppendSheetAsync(text, sheets, id);
            await AppendExportAsync(text, export, id);
        }

        foreach (var (studentId, yearId) in enrollments)
        {
            await AppendStudentAsync(text, sheets, studentId, yearId);
        }

        return text.ToString();
    }

    private static async Task AppendSheetAsync(StringBuilder text, GradeSheetService sheets, int id)
    {
        var sheet = await sheets.GetGradeSheetAsync(id);
        foreach (var s in sheet.Students.OrderBy(s => s.StudentId))
        {
            text.Append(CultureInfo.InvariantCulture, $"sheet|{id}|{s.StudentId}|exempt={s.IsExempt}|{Buckets(s.BucketAverages.Select(b => (b.Key, b.Value)))}")
                .Append(CultureInfo.InvariantCulture, $"|avg={Number(s.SubjectAverage)}|proposal={Number(s.ProposedFinalGrade)}")
                .Append(CultureInfo.InvariantCulture, $"|override={Number(s.FinalGradeOverride)}|final={Number(s.FinalGrade)}\n");
        }
    }

    private static async Task AppendExportAsync(StringBuilder text, SubjectOverviewExportService export, int id)
    {
        var table = await export.BuildAsync(id);

        // Sorted, because the order of the rows follows the culture of the machine, not the data.
        foreach (var row in table.Rows.OrderBy(r => r.Cells[0].Text, StringComparer.Ordinal))
        {
            var cells = string.Join(';', row.Cells.Select(c => c.Text ?? Number(c.Number)));
            text.Append(CultureInfo.InvariantCulture, $"export|{id}|{cells}\n");
        }
    }

    private static async Task AppendStudentAsync(StringBuilder text, GradeSheetService sheets, int studentId, int yearId)
    {
        var overview = await sheets.GetStudentGradesAsync(studentId, yearId);
        foreach (var subject in overview.Subjects.OrderBy(s => s.SubjectInstanceId))
        {
            text.Append(CultureInfo.InvariantCulture, $"student|{studentId}|{yearId}|{subject.SubjectInstanceId}|exempt={subject.IsExempt}")
                .Append(CultureInfo.InvariantCulture, $"|{Buckets(subject.Buckets.Select(b => (b.BucketId, b.Average)))}")
                .Append(CultureInfo.InvariantCulture, $"|avg={Number(subject.SubjectAverage)}|proposal={Number(subject.ProposedFinalGrade)}")
                .Append(CultureInfo.InvariantCulture, $"|final={Number(subject.FinalGrade)}\n");
        }
    }

    private static string Buckets(IEnumerable<(int Id, decimal? Average)> buckets) =>
        string.Join(',', buckets.OrderBy(b => b.Id).Select(b => string.Create(CultureInfo.InvariantCulture, $"{b.Id}={Number(b.Average)}")));

    private static string Number(decimal? value) => value?.ToString("G29", CultureInfo.InvariantCulture) ?? "-";
}
