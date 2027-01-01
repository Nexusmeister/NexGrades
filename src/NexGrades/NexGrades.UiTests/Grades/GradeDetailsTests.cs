using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Pages;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.Grades;

public class GradeDetailsTests
{
    private const string Label = "GradeSheet.Detail.Label";
    private const string Comment = "GradeSheet.Detail.Comment";

    [UiFact]
    public Task Save_KeepsDateLabelAndComment_AndAnEditedDateDoesNotFollowTheAssessmentAsync()
    {
        var anna = new SheetStudent("Anna", "2 4- 3");
        var plan = new SheetPlan(60, ["Test A", "Test B"], ["Talk A"], anna);
        var variant = AppVariant.Default;

        return GradeSheetSteps.RunAsync("grade-details", variant, plan, (app, sheet) =>
        {
            sheet.Open();
            var column = sheet.Assessment("Test B");
            var assessmentDate = plan.DateOf("Test B");
            var gradeDate = assessmentDate.AddDays(1);
            sheet.Pick(anna, column);
            app.SetDate("GradeSheet.Detail.Date", gradeDate);
            app.Type(Label, "Second try");
            app.Type(Comment, "Synthetic comment");
            app.Click("GradeSheet.Detail.Save");
            app.WaitForText(variant.Text("Grades_Detail_Save_Success"));

            // Save is enabled only while there is something to save.
            app.WaitForEnabled("GradeSheet.Detail.Save", enabled: false);
            app.Type(Label, "Not to be kept");
            app.WaitForEnabled("GradeSheet.Detail.Save", enabled: true);
            app.Click("GradeSheet.Detail.Discard");
            app.WaitForValue(Label, "Second try");
            app.WaitForEnabled("GradeSheet.Detail.Save", enabled: false);

            sheet.Reopen();
            sheet.Pick(anna, column);
            app.WaitForValue(Label, "Second try");
            app.WaitForValue(Comment, "Synthetic comment");

            sheet.BeginEditAssessment(column);
            app.SetDate("GradeSheet.EditAssessment.Date", assessmentDate.AddDays(2));
            app.Click("GradeSheet.EditAssessment.Save");
            sheet.WaitForColumn(sheet.Assessment("Test B", assessmentDate.AddDays(2)), exists: true);

            var student = new StudentGradesSteps(app);
            student.Open(anna);
            student.ExpectGrade(student.Grade("4-", gradeDate, "Test B"));
        });
    }

    /// <summary>Weights 60 and 40. A 5 instead of the 3 gives 0.6 * 3.15 + 0.4 * 5 = 3.89.</summary>
    [UiFact]
    public Task Enter_SavesTypedDetailsWithTheGradeOfTheSameCellAsync()
    {
        var anna = new SheetStudent("Anna", "2 4- 3");
        var plan = new SheetPlan(60, ["Test A", "Test B"], ["Talk A"], anna);

        return GradeSheetSteps.RunAsync("grade-details-enter", AppVariant.Default, plan, (app, sheet) =>
        {
            sheet.Open();
            var column = sheet.Assessment("Talk A");
            sheet.Pick(anna, column);
            app.Type(Label, "Typed label");
            sheet.Enter(anna, column, "5");
            sheet.ExpectResult(anna, 3.15m, 5.00m, 3.89m, 4);

            sheet.Reopen();
            sheet.Pick(anna, column);
            app.WaitForValue(Label, "Typed label");
            Assert.Equal(new { Value = 5m, Label = (string?)"Typed label" }, app.Read(db => db.Grades
                .Where(g => g.Assessment!.Title == "Talk A")
                .Select(g => new { g.Value, g.Label })
                .Single()));
        });
    }
}
