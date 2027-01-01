using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Pages;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.Grades;

public class GradeEntryTests
{
    /// <summary>
    /// The expected values are calculated by hand from the weights 5 and 95. With 1+, 1-, 3- (0.7, 1.3, 3.3) and 1, 1-,
    /// 5- (1.0, 1.3, 5.3) the average is (5 * 5.3 + 95 * 7.6) / 300 = 2.495 exactly. It is shown as 2.50, which proposes
    /// a 3. With a 3 instead of the 3- it is (5 * 5.0 + 95 * 7.6) / 300 = 2.49, which proposes a 2.
    /// </summary>
    [UiTheory]
    [InlineData("Light", "English")]
    [InlineData("Dark", "German")]
    public Task Enter_ShowsTheExactAverageAndProposal_OnARoundingBoundaryAsync(string theme, string language)
    {
        var anna = new SheetStudent("Anna");
        var ben = new SheetStudent("Ben", "1+ 1- 3 1 1- 5-");
        var cleo = new SheetStudent("Cleo");
        var plan = new SheetPlan(5, ["Test A", "Test B", "Test C"], ["Talk A", "Talk B", "Talk C"], anna, ben, cleo);

        return GradeSheetSteps.RunAsync("grade-boundary", new AppVariant(theme, language), plan, (app, sheet) =>
        {
            sheet.Open();
            sheet.HideDetails();
            sheet.ExpectResult(anna, null, null, null, null);
            sheet.ExpectResult(ben, 1.67m, 2.53m, 2.49m, 2);

            // A category without a grade takes no part, so the written average is the subject average.
            sheet.Enter(anna, sheet.Assessment("Test A"), "1+");
            sheet.Enter(anna, sheet.Assessment("Test B"), "1-");
            sheet.Enter(anna, sheet.Assessment("Test C"), "3-");
            sheet.ExpectResult(anna, 1.77m, null, 1.77m, 2);

            sheet.Enter(anna, sheet.Assessment("Talk A"), "1");
            sheet.Enter(anna, sheet.Assessment("Talk B"), "1-");
            sheet.Enter(anna, sheet.Assessment("Talk C"), "5-");
            sheet.ExpectResult(anna, 1.77m, 2.53m, 2.50m, 3);
            app.Screenshot("grade-sheet-boundary");

            sheet.Enter(anna, sheet.Assessment("Test C"), "3");
            sheet.ExpectResult(anna, 1.67m, 2.53m, 2.49m, 2);

            // Spaces around and inside a grade are accepted; the cell shows the grade itself.
            sheet.Enter(anna, sheet.Assessment("Test C"), " 3 -");
            sheet.Expect(anna, sheet.Assessment("Test C"), "3-");
            sheet.ExpectResult(anna, 1.77m, 2.53m, 2.50m, 3);

            sheet.Reopen();
            sheet.Expect(anna, sheet.Assessment("Test C"), "3-");
            sheet.ExpectResult(anna, 1.77m, 2.53m, 2.50m, 3);
            sheet.ExpectResult(cleo, null, null, null, null);
        });
    }

    /// <summary>With the weights 60 and 40 and the grades 2, 4- and 3 the average is 0.6 * 3.15 + 0.4 * 3 = 3.09.</summary>
    [UiFact]
    public Task Enter_MarksAnInvalidGrade_AndAsksBeforeItIsLostAsync()
    {
        var anna = new SheetStudent("Anna", "2 4- 3");
        var plan = new SheetPlan(60, ["Test A", "Test B"], ["Talk A"], anna);
        var variant = AppVariant.Default;

        return GradeSheetSteps.RunAsync("grade-invalid", variant, plan, (app, sheet) =>
        {
            sheet.Open();
            var column = sheet.Assessment("Test B");
            sheet.TypeAndCancel(anna, column, "5");
            sheet.Expect(anna, column, "4-");

            sheet.Enter(anna, column, "7");
            sheet.ExpectExplanation(anna, column, variant.Text("Grades_Cell_Error_Description"));
            sheet.ExpectResult(anna, 3.15m, 3.00m, 3.09m, 3);
            app.Screenshot("grade-sheet-invalid");

            app.ClickWithMouse("Nav.Students");
            app.ClickDialogButton(variant.Text("Common_KeepEditing"));
            sheet.Expect(anna, column, "7");

            app.Click("GradeSheet.Back");
            app.ClickDialogButton(variant.Text("Common_Discard"));
            app.WaitUntilGone("GradeSheet.Grid");
            sheet.OpenFromClass();
            sheet.Expect(anna, column, "4-");
            sheet.ExpectResult(anna, 3.15m, 3.00m, 3.09m, 3);
        });
    }

    /// <summary>Weights 60 and 40. The saved grades 2, 4- and 3 give 3.09; a 6 for the 3 gives 0.6 * 3.15 + 0.4 * 6 = 4.29.</summary>
    [UiFact]
    public Task Leave_SavesOrAsks_WhileACellIsBeingEditedAsync()
    {
        var anna = new SheetStudent("Anna", "2 4- 3");
        var plan = new SheetPlan(60, ["Test A", "Test B"], ["Talk A"], anna);
        var variant = AppVariant.Default;

        return GradeSheetSteps.RunAsync("grade-editing", variant, plan, (app, sheet) =>
        {
            sheet.Open();
            var column = sheet.Assessment("Talk A");
            sheet.Pick(anna, column);
            app.TypeKeys("7");
            app.ClickWithMouse("GradeSheet.Back");
            app.ClickDialogButton(variant.Text("Common_Discard"));
            app.WaitUntilGone("GradeSheet.Grid");
            sheet.OpenFromClass();
            sheet.Expect(anna, column, "3");

            sheet.Pick(anna, column);
            app.TypeKeys("6");
            app.ClickWithMouse("Nav.Students");
            app.WaitForRow("Students.Grid", anna.FirstName);
            sheet.Open();
            sheet.Expect(anna, column, "6");
            sheet.ExpectResult(anna, 3.15m, 6.00m, 4.29m, 4);
        });
    }

    /// <summary>
    /// The day a student joins counts, the day a student leaves does not. Weights 60 and 40, so Ben's 1 for Test B and 3
    /// give 0.6 * 1 + 0.4 * 3 = 1.80.
    /// </summary>
    [UiFact]
    public Task Enter_IsPossibleOnlyOnDaysOfTheEnrollmentAsync()
    {
        var ben = new SheetStudent("Ben", ". . 3", JoinedWith: "Test B");
        var cleo = new SheetStudent("Cleo", LeftWith: "Test B");
        var plan = new SheetPlan(60, ["Test A", "Test B"], ["Talk A"], ben, cleo);
        var variant = AppVariant.Default;

        return GradeSheetSteps.RunAsync("grade-enrollment", variant, plan, (app, sheet) =>
        {
            sheet.Open();
            var before = sheet.Assessment("Test A");
            var boundary = sheet.Assessment("Test B");
            sheet.ExpectExplanation(ben, before, variant.Text("Grades_Cell_NotEnrolled_Description"));
            sheet.Enter(ben, before, "5");
            sheet.Expect(ben, before, string.Empty);
            sheet.Enter(ben, boundary, "1");
            sheet.ExpectResult(ben, 1.00m, 3.00m, 1.80m, 2);

            sheet.ExpectExplanation(cleo, boundary, variant.Text("Grades_Cell_NotEnrolled_Description"));
            sheet.Enter(cleo, boundary, "1");
            sheet.Expect(cleo, boundary, string.Empty);
            sheet.Enter(cleo, before, "2");
            sheet.ExpectResult(cleo, 2.00m, null, 2.00m, 2);

            // A final grade covers the whole year, so a student who left can still get one.
            sheet.Enter(cleo, sheet.FinalGrade, "3");
            sheet.ExpectExplanation(cleo, sheet.FinalGrade, variant.Format("Grades_FinalCell_Override_Description_Format", "2"));
            app.Screenshot("grade-sheet-enrollment");
        });
    }
}
