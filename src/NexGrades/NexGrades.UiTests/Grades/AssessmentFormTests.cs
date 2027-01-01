using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Pages;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.Grades;

/// <summary>The forms below the grade sheet that add and change an assessment.</summary>
public class AssessmentFormTests
{
    private const string NewTitle = "GradeSheet.AddAssessment.Title";
    private const string EditTitle = "GradeSheet.EditAssessment.Title";

    private static readonly SheetStudent Anna = new("Anna", "2 4- 3");

    private static SheetPlan Plan => new(60, ["Test A", "Test B"], ["Talk A"], Anna);

    [UiFact]
    public Task Leave_Asks_WhileATitleIsTypedAsync()
    {
        var variant = AppVariant.Default;
        return GradeSheetSteps.RunAsync("assessment-leave", variant, Plan, (app, sheet) =>
        {
            sheet.Open();
            app.Type(NewTitle, "New title");
            KeepEditing(app, "Grades_GradeSheet_Leave_Message", () => app.Navigate("Nav.Students"));
            app.WaitForValue(NewTitle, "New title");
            app.Type(NewTitle, string.Empty);

            sheet.BeginEditAssessment(sheet.Assessment("Test B"));
            app.WaitForValue(EditTitle, "Test B");
            app.Type(EditTitle, "Changed title");
            KeepEditing(app, "Grades_GradeSheet_Leave_Message", () => app.Click("GradeSheet.Back"));
            app.WaitForValue(EditTitle, "Changed title");

            // Another assessment would replace the typed title, so that asks as well.
            KeepEditing(app, "Grades_EditAssessment_Replace_Message", () => sheet.BeginEditAssessment(sheet.Assessment("Test A")));
            app.WaitForValue(EditTitle, "Changed title");
            sheet.BeginEditAssessment(sheet.Assessment("Test A"));
            app.ClickDialogButton(variant.Text("Common_Discard"));
            app.WaitForValue(EditTitle, "Test A");

            app.Type(EditTitle, "Also changed");
            app.Navigate("Nav.Students");
            app.ClickDialogButton(variant.Text("Common_Discard"));
            app.WaitForRow("Students.Grid", Anna.FirstName);
            Assert.Equal(["Talk A", "Test A", "Test B"], app.Read(db => db.Assessments.Select(a => a.Title).OrderBy(title => title).ToList()));
        });
    }

    /// <summary>
    /// Weights 60 and 40. A 5 and a 1 in the two new oral assessments and the 3 before give an oral average of 3.00; had
    /// the second one become a written assessment, it would be 4.00.
    /// </summary>
    [UiFact]
    public Task Add_KeepsTheCategory_ForTheNextAssessmentAsync()
    {
        var plan = Plan;
        return GradeSheetSteps.RunAsync("assessment-two", AppVariant.Default, plan, (app, sheet) =>
        {
            sheet.Open();
            var date = plan.FirstDay.AddDays(60);
            sheet.AddAssessment(SheetPlan.OralCategory, "Quiz 1", date);
            app.WaitForSelection("GradeSheet.AddAssessment.Category", SheetPlan.OralCategory);
            app.Type(NewTitle, "Quiz 2");
            app.Click("GradeSheet.AddAssessment.Add");

            var second = sheet.Assessment("Quiz 2", date);
            sheet.WaitForColumn(second, exists: true);
            sheet.Enter(Anna, sheet.Assessment("Quiz 1", date), "5");
            sheet.Enter(Anna, second, "1");
            sheet.ExpectResult(Anna, 3.15m, 3.00m, 3.09m, 3);
            Assert.Equal([SheetPlan.OralCategory, SheetPlan.OralCategory], app.Read(db => db.Assessments
                .Where(a => a.Title.StartsWith("Quiz"))
                .Select(a => a.GradeBucket.Name)
                .ToList()));
        });
    }

    [UiFact]
    public Task Void_ClosesTheFormOfTheAssessmentAsync() =>
        GradeSheetSteps.RunAsync("assessment-void-form", AppVariant.Default, Plan, (app, sheet) =>
        {
            sheet.Open();
            var column = sheet.Assessment("Test B");
            sheet.BeginEditAssessment(column);
            app.WaitForValue(EditTitle, "Test B");

            sheet.VoidAssessment(column);

            app.WaitUntilGone("GradeSheet.EditAssessment.Save");
            sheet.WaitForColumn(column, exists: false);
            Assert.Equal("Test B", app.Read(db => db.Assessments.Single(a => a.VoidedOn != null).Title));
        });

    /// <summary>Does something that loses typed input, expects this question and chooses to keep the input.</summary>
    private static void KeepEditing(AppSession app, string messageKey, Action action)
    {
        var keepEditing = app.Variant.Text("Common_KeepEditing");
        action();
        app.WaitForText(app.Variant.Text(messageKey));
        app.ClickDialogButton(keepEditing);
        Wait.Until("the dialog to close", () => !app.HasText(keepEditing));
    }
}
