using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Pages;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.Grades;

/// <summary>The app offers no way to exempt a student (issue #387), so the exemption comes from the database.</summary>
public class ExemptStudentTests
{
    [UiFact]
    public Task Exempt_HasNoAveragesAndNoFinalGrade_AndTakesNoInputAsync()
    {
        var anna = new SheetStudent("Anna", "2 4- 3");
        var ben = new SheetStudent("Ben", "2 4- 3", IsExempt: true);
        var plan = new SheetPlan(60, ["Test A", "Test B"], ["Talk A"], anna, ben);
        var variant = AppVariant.Default;

        return GradeSheetSteps.RunAsync("exempt", variant, plan, (app, sheet) =>
        {
            sheet.Open();
            sheet.ExpectResult(anna, 3.15m, 3.00m, 3.09m, 3);
            sheet.ExpectResult(ben, null, null, null, null);
            foreach (var column in new[] { sheet.Assessment("Test A"), sheet.FinalGrade })
            {
                sheet.ExpectExplanation(ben, column, variant.Text("Grades_Cell_Exempt_Description"));
                sheet.Enter(ben, column, "1");
                sheet.ExpectExplanation(ben, column, variant.Text("Grades_Cell_Exempt_Description"));
            }

            app.Screenshot("grade-sheet-exempt");
            sheet.Reopen();
            sheet.Expect(ben, sheet.FinalGrade, string.Empty);
            sheet.ExpectResult(ben, null, null, null, null);
            Assert.Equal(0, app.Read(db => db.FinalGrades.Count()));
            Assert.Equal(6, app.Read(db => db.Grades.Count()));

            // The student page lists the grades from before the exemption, but without averages and a final grade.
            var student = new StudentGradesSteps(app);
            student.Open(ben);
            app.WaitForText(variant.Text("Students_StudentPage_Exempt"));
            student.ExpectGrade(student.Grade("2", plan.DateOf("Test A"), "Test A"));
            student.ExpectAverage(null);
            Assert.False(app.HasText(variant.Format("Students_StudentPage_FinalGrade_Format", "3")), "An exempt student has a final grade.");
            app.Screenshot("student-grades-exempt");
        });
    }
}
