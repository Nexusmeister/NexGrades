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

            app.Type(Label, "Not to be kept");
            app.Click("GradeSheet.Detail.Discard");
            Assert.Equal("Second try", app.ValueOf(Label));

            sheet.Reopen();
            sheet.Pick(anna, column);
            Assert.Equal("Second try", app.ValueOf(Label));
            Assert.Equal("Synthetic comment", app.ValueOf(Comment));

            sheet.BeginEditAssessment(column);
            app.SetDate("GradeSheet.EditAssessment.Date", assessmentDate.AddDays(2));
            app.Click("GradeSheet.EditAssessment.Save");
            sheet.WaitForColumn(sheet.Assessment("Test B", assessmentDate.AddDays(2)), exists: true);

            var student = new StudentGradesSteps(app);
            student.Open(anna);
            student.ExpectGrade(student.Grade("4-", gradeDate, "Test B"));
        });
    }
}
