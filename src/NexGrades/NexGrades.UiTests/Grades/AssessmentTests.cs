using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Pages;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.Grades;

public class AssessmentTests
{
    private const int NewAssessmentDay = 60;

    /// <summary>
    /// Weights 60 and 40. Anna's 2, 4- and 3 with a 5 in the new oral assessment give 0.6 * 3.15 + 0.4 * 4 = 3.49.
    /// </summary>
    [UiFact]
    public Task Add_CountsItsGrades_AndAnEditKeepsThemAsync()
    {
        var anna = new SheetStudent("Anna", "2 4- 3");
        var plan = new SheetPlan(60, ["Test A", "Test B"], ["Talk A"], anna);

        return GradeSheetSteps.RunAsync("assessment-add", AppVariant.Default, plan, (app, sheet) =>
        {
            sheet.Open();

            // An assessment has to lie in the school year.
            app.ExpectWarning("A grade sheet change was rejected.");
            sheet.FillNewAssessment(SheetPlan.OralCategory, "Quiz", plan.FirstDay.AddDays(-1));
            app.Click("GradeSheet.AddAssessment.Add");
            app.WaitForText(AppVariant.Default.Text("Grades_Assessment_Add_Failed"));

            var date = plan.FirstDay.AddDays(NewAssessmentDay);
            sheet.AddAssessment(SheetPlan.OralCategory, "Quiz", date);
            var column = sheet.Assessment("Quiz", date);
            sheet.Expect(anna, column, string.Empty);
            sheet.Enter(anna, column, "5");
            sheet.ExpectResult(anna, 3.15m, 4.00m, 3.49m, 3);

            sheet.BeginEditAssessment(column);
            app.Type("GradeSheet.EditAssessment.Title", "Long quiz");
            app.SetDate("GradeSheet.EditAssessment.Date", date.AddDays(1));
            app.Click("GradeSheet.EditAssessment.Save");
            var changed = sheet.Assessment("Long quiz", date.AddDays(1));
            sheet.WaitForColumn(changed, exists: true);
            sheet.Expect(anna, changed, "5");
            sheet.ExpectResult(anna, 3.15m, 4.00m, 3.49m, 3);
            app.Screenshot("grade-sheet-assessment");

            // The grade had the old date of the assessment, so it moved to the new one.
            var student = new StudentGradesSteps(app);
            student.Open(anna);
            student.ExpectGrade(student.Grade("5", date.AddDays(1), "Long quiz"));
        });
    }

    /// <summary>
    /// Weights 60 and 40. Anna: 2, 4-, 3 give 3.09; without Test B 0.6 * 2 + 0.4 * 3 = 2.40. Ben: his 2 in Test B is
    /// voided, so 1- and 2+ give 0.6 * 1.3 + 0.4 * 1.7 = 1.46 with and without Test B.
    /// </summary>
    [UiFact]
    public Task Void_HidesTheAssessment_AndRestoreBringsBackOnlyGradesNotVoidedThemselvesAsync()
    {
        var anna = new SheetStudent("Anna", "2 4- 3");
        var ben = new SheetStudent("Ben", "1- 2 2+");
        var plan = new SheetPlan(60, ["Test A", "Test B"], ["Talk A"], anna, ben);
        var variant = AppVariant.Default;

        return GradeSheetSteps.RunAsync("assessment-void", variant, plan, (app, sheet) =>
        {
            sheet.Open();
            var column = sheet.Assessment("Test B");
            sheet.Clear(ben, column);
            sheet.ExpectResult(ben, 1.30m, 1.70m, 1.46m, 1);

            sheet.BeginVoidAssessment(column);
            app.WaitForText(variant.Text("Grades_Assessment_Void_Confirm_Message"));
            app.ClickDialogButton(variant.Text("Common_Cancel"));
            sheet.ExpectResult(anna, 3.15m, 3.00m, 3.09m, 3);

            sheet.VoidAssessment(column);
            sheet.WaitForColumn(column, exists: false);
            sheet.ExpectResult(anna, 2.00m, 3.00m, 2.40m, 2);
            sheet.ExpectResult(ben, 1.30m, 1.70m, 1.46m, 1);

            app.Toggle("GradeSheet.ShowVoided", on: true);
            sheet.ExpectVoided(anna, column, "4-");
            sheet.ExpectExplanation(anna, column, variant.Text("Grades_Cell_AssessmentVoided_Description"));
            sheet.ExpectResult(anna, 2.00m, 3.00m, 2.40m, 2);
            app.Screenshot("grade-sheet-assessment-voided");

            sheet.RestoreAssessment(column);
            sheet.Expect(anna, column, "4-");
            sheet.ExpectVoided(ben, column, "2");
            sheet.ExpectResult(anna, 3.15m, 3.00m, 3.09m, 3);
            sheet.ExpectResult(ben, 1.30m, 1.70m, 1.46m, 1);
        });
    }
}
