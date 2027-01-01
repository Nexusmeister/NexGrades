using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Pages;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.Grades;

public class FinalGradeTests
{
    /// <summary>
    /// Weights 60 and 40. Anna's 2, 4- and 3 give 3.09 and propose a 3; with a 6 instead of the 3 the average is
    /// 0.6 * 3.15 + 0.4 * 6 = 4.29 and proposes a 4. Ben has no grade, so there is nothing to propose.
    /// </summary>
    [UiFact]
    public Task Override_ReplacesTheProposalUntilItIsClearedAsync()
    {
        var anna = new SheetStudent("Anna", "2 4- 3");
        var ben = new SheetStudent("Ben");
        var plan = new SheetPlan(60, ["Test A", "Test B"], ["Talk A"], anna, ben);
        var variant = AppVariant.Default;

        return GradeSheetSteps.RunAsync("final-grade", variant, plan, (app, sheet) =>
        {
            sheet.Open();
            sheet.HideDetails();
            sheet.ExpectExplanation(anna, sheet.FinalGrade, variant.Text("Grades_FinalCell_NoOverride_Description"));

            // A final grade has no tendency.
            sheet.Enter(anna, sheet.FinalGrade, "2-");
            sheet.ExpectExplanation(anna, sheet.FinalGrade, variant.Text("Grades_FinalCell_Error_Description"));

            sheet.Enter(anna, sheet.FinalGrade, "2");
            sheet.ExpectExplanation(anna, sheet.FinalGrade, variant.Format("Grades_FinalCell_Override_Description_Format", "3"));
            sheet.ExpectResult(anna, 3.15m, 3.00m, 3.09m, 3);

            sheet.Enter(ben, sheet.FinalGrade, "5");
            sheet.ExpectExplanation(ben, sheet.FinalGrade, variant.Text("Grades_FinalCell_OverrideNoProposal_Description"));
            sheet.ExpectResult(ben, null, null, null, null);

            // The proposal follows the grades; the override stays.
            sheet.Enter(anna, sheet.Assessment("Talk A"), "6");
            sheet.ExpectResult(anna, 3.15m, 6.00m, 4.29m, 4);
            sheet.Expect(anna, sheet.FinalGrade, "2");
            sheet.ExpectExplanation(anna, sheet.FinalGrade, variant.Format("Grades_FinalCell_Override_Description_Format", "4"));
            app.Screenshot("grade-sheet-final");

            var student = new StudentGradesSteps(app);
            student.Open(anna);
            app.WaitForText(variant.Format("Students_Grades_FinalGrade_Override_Format", "2", "4"));
            student.Open(ben);
            app.WaitForText(variant.Format("Students_Grades_FinalGrade_OverrideNoProposal_Format", "5"));

            sheet.Open();
            sheet.Expect(anna, sheet.FinalGrade, "2");
            sheet.Clear(anna, sheet.FinalGrade);
            app.WaitForText(variant.Text("Grades_FinalGrade_Override_Removed"));
            sheet.Expect(anna, sheet.FinalGrade, string.Empty);
            sheet.ExpectResult(anna, 3.15m, 6.00m, 4.29m, 4);

            student.Open(anna);
            app.WaitForText(variant.Format("Students_StudentPage_FinalGrade_Format", "4"));
        });
    }
}
