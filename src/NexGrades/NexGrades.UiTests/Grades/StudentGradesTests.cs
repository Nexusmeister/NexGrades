using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Pages;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.Grades;

public class StudentGradesTests
{
    private const int SingleGradeDay = 60;

    private static readonly SheetStudent Anna = new("Anna", "2 4- 3");

    /// <summary>
    /// Weights 60 and 40, with 2 and 4- written and 3 oral: 3.09. A single oral 1 gives 0.6 * 3.15 + 0.4 * 2 = 2.69,
    /// and a 5+ instead of it 0.6 * 3.15 + 0.4 * 3.85 = 3.43.
    /// </summary>
    [UiFact]
    public Task SingleGrade_CountsOnTheStudentPageAndOnTheGradeSheetAsync()
    {
        var plan = new SheetPlan(60, ["Test A", "Test B"], ["Talk A"], Anna);
        var variant = AppVariant.Default;

        return GradeSheetSteps.RunAsync("student-single-grade", variant, plan, (app, sheet) =>
        {
            var student = new StudentGradesSteps(app);
            student.Open(Anna);
            student.ExpectAverage(3.09m);

            var date = plan.FirstDay.AddDays(SingleGradeDay);
            student.BeginAdd(SheetPlan.OralCategory);
            app.Type("Student.Grade.Value", "7");
            app.WaitForText(variant.Text("Students_Grades_Grade_Invalid"));
            Assert.False(app.IsEnabled("Student.Grade.Save"), "An invalid grade can be saved.");
            app.Type("Student.Grade.Value", "1");
            app.SetDate("Student.Grade.Date", date);
            app.Type("Student.Grade.Label", "Homework");
            app.Click("Student.Grade.Save");
            student.ExpectGrade(student.Grade("1", date));
            student.ExpectAverage(2.69m);

            student.BeginEdit(student.Grade("1", date));
            app.Type("Student.Grade.Value", "5+");
            app.Click("Student.Grade.Save");
            var single = student.Grade("5+", date);
            student.ExpectGrade(single);
            student.ExpectAverage(3.43m);
            app.Screenshot("student-grades-filled");

            sheet.Open();
            sheet.Expect(Anna, sheet.OtherGrades(SheetPlan.OralCategory), "5+");
            sheet.ExpectResult(Anna, 3.15m, 3.85m, 3.43m, 3);
        });
    }

    /// <summary>
    /// Weights 60 and 40. Without the 4- the average is 0.6 * 2 + 0.4 * 3 = 2.40. A 1 for the same test instead gives
    /// 0.6 * 1.5 + 0.4 * 3 = 2.10.
    /// </summary>
    [UiFact]
    public Task Restore_IsRefused_WhenTheAssessmentWasGradedAgainAsync()
    {
        var plan = new SheetPlan(60, ["Test A", "Test B"], ["Talk A"], Anna);
        var variant = AppVariant.Default;

        return GradeSheetSteps.RunAsync("student-restore", variant, plan, (app, _) =>
        {
            var student = new StudentGradesSteps(app);
            student.Open(Anna);
            var date = plan.DateOf("Test B");
            var first = student.Grade("4-", date, "Test B");
            student.Void(first);
            student.ExpectNoGrade(first);
            student.ExpectAverage(2.40m);

            app.Toggle("Student.ShowVoided", on: true);
            student.Restore(student.Voided(first));
            student.ExpectGrade(first);
            student.ExpectAverage(3.09m);

            student.Void(first);
            student.ExpectGrade(student.Voided(first));
            student.BeginAdd(SheetPlan.WrittenCategory);
            app.Choose("Student.Grade.Assessment", $"Test B ({date.ToString("d", variant.FormatCulture)})");
            app.Type("Student.Grade.Value", "1");
            app.Click("Student.Grade.Save");
            student.ExpectGrade(student.Grade("1", date, "Test B"));
            student.ExpectAverage(2.10m);

            // An assessment has at most one active grade per student, so the voided one cannot come back.
            app.ExpectWarning("A student grade change was rejected.");
            student.Restore(student.Voided(first));
            app.WaitForText(variant.Text("Students_Grades_Restore_Failed"));
            student.ExpectGrade(student.Voided(first));
            student.ExpectAverage(2.10m);
        });
    }
}
