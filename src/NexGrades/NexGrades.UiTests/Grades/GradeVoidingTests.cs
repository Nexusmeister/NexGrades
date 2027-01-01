using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Pages;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.Grades;

public class GradeVoidingTests
{
    /// <summary>
    /// Weights 60 and 40. With 2, 4- and 3 the average is 0.6 * 3.15 + 0.4 * 3 = 3.09, without the 4- it is
    /// 0.6 * 2 + 0.4 * 3 = 2.40, and without the 3 as well only the written 2 is left.
    /// </summary>
    [UiFact]
    public Task Void_TakesTheGradeOutOfTheAverages_AndRestoreBringsItBackAsync()
    {
        var anna = new SheetStudent("Anna", "2 4- 3");
        var plan = new SheetPlan(60, ["Test A", "Test B"], ["Talk A"], anna);
        var variant = AppVariant.Default;

        return GradeSheetSteps.RunAsync("grade-void", variant, plan, (app, sheet) =>
        {
            var test = sheet.Assessment("Test B");
            var talk = sheet.Assessment("Talk A");
            sheet.Open();
            sheet.ExpectResult(anna, 3.15m, 3.00m, 3.09m, 3);

            // Emptying a cell voids its grade.
            sheet.Clear(anna, test);
            app.WaitForText(variant.Text("Grades_Grade_Void_Success"));
            sheet.Expect(anna, test, string.Empty);
            sheet.ExpectResult(anna, 2.00m, 3.00m, 2.40m, 2);

            sheet.Pick(anna, talk);
            app.Click("GradeSheet.Detail.Void");
            sheet.Expect(anna, talk, string.Empty);
            sheet.ExpectResult(anna, 2.00m, null, 2.00m, 2);

            app.Toggle("GradeSheet.ShowVoided", on: true);
            sheet.ExpectVoided(anna, test, "4-");
            sheet.ExpectVoided(anna, talk, "3");
            sheet.ExpectResult(anna, 2.00m, null, 2.00m, 2);
            app.Screenshot("grade-sheet-voided");

            // A voided grade is not editable: it has to be restored first.
            sheet.Enter(anna, test, "1");
            sheet.ExpectVoided(anna, test, "4-");

            sheet.Pick(anna, test);
            app.Click("GradeSheet.Voided.Restore");
            sheet.Expect(anna, test, "4-");
            sheet.ExpectResult(anna, 3.15m, null, 3.15m, 3);

            sheet.Pick(anna, talk);
            app.Click("GradeSheet.Voided.Restore");
            sheet.ExpectResult(anna, 3.15m, 3.00m, 3.09m, 3);

            sheet.Reopen();
            sheet.Expect(anna, talk, "3");
            sheet.ExpectResult(anna, 3.15m, 3.00m, 3.09m, 3);
        });
    }

    /// <summary>
    /// The same numbers as above. An emptied cell shows its voided grade at once while the toggle is on, whether the edit
    /// ends with Enter or with a click on another cell.
    /// </summary>
    [UiFact]
    public Task Clear_KeepsTheVoidedGradeInItsCell_WhileVoidedGradesAreShownAsync()
    {
        var anna = new SheetStudent("Anna", "2 4- 3");
        var ben = new SheetStudent("Ben", "1 1 1");
        var plan = new SheetPlan(60, ["Test A", "Test B"], ["Talk A"], anna, ben);

        return GradeSheetSteps.RunAsync("grade-void-shown", AppVariant.Default, plan, (app, sheet) =>
        {
            var test = sheet.Assessment("Test B");
            var talk = sheet.Assessment("Talk A");
            sheet.Open();
            app.Toggle("GradeSheet.ShowVoided", on: true);
            sheet.ExpectResult(anna, 3.15m, 3.00m, 3.09m, 3);

            sheet.Clear(anna, test);
            sheet.ExpectVoided(anna, test, "4-");
            sheet.ExpectResult(anna, 2.00m, 3.00m, 2.40m, 2);

            sheet.Pick(anna, talk);
            app.Press(VirtualKey.F2);
            app.Press(VirtualKey.Delete);
            sheet.Pick(ben, talk);
            sheet.ExpectVoided(anna, talk, "3");
            sheet.ExpectResult(anna, 2.00m, null, 2.00m, 2);
            app.Screenshot("grade-sheet-cleared");

            sheet.Reopen();
            sheet.Expect(anna, test, string.Empty);
            sheet.ExpectResult(anna, 2.00m, null, 2.00m, 2);
            sheet.ExpectResult(ben, 1.00m, 1.00m, 1.00m, 1);
            Assert.Equal(["Talk A", "Test B"], app.Read(db => db.Grades
                .Where(g => g.VoidedOn != null)
                .Select(g => g.Assessment!.Title)
                .OrderBy(title => title)
                .ToList()));
        });
    }
}
