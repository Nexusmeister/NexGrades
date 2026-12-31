using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Pages;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.Grades;

/// <summary>Temporary: probes for suspected defects. Each fails to report what it saw.</summary>
public class ExploratoryTests
{
    private static readonly AppVariant Variant = AppVariant.Default;
    private static readonly SheetStudent Anna = new("Anna", "2 4- .");
    private static readonly SheetStudent Ben = new("Ben", "1 3 .");
    private static readonly SheetPlan Plan = new(60, ["Test A", "Test B"], ["Talk A"], Anna, Ben);

    private static Task ProbeAsync(string name, Func<AppSession, GradeSheetSteps, string> steps) =>
        GradeSheetSteps.RunAsync("probe-" + name, Variant, Plan, (app, sheet) =>
        {
            sheet.Open();
            Assert.Fail($"PROBE {name}: {steps(app, sheet)}");
        });

    private static bool Seen(Func<bool> condition)
    {
        try
        {
            Wait.Until("probe", condition, TimeSpan.FromSeconds(4));
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or System.Windows.Automation.ElementNotAvailableException)
        {
            return false;
        }
    }

    private static string Shown(AppSession app) =>
        string.Join(" | ", app.CellNames("GradeSheet.Grid", Anna.RowName)) + " || " + string.Join(" | ", app.CellNames("GradeSheet.Grid", Ben.RowName));

    [UiFact]
    public Task ClearByLeavingTheCellAsync() => ProbeAsync("clear-voided-shown-click", (app, sheet) =>
    {
        app.Toggle("GradeSheet.ShowVoided", on: true);
        sheet.Pick(Anna, sheet.Assessment("Test A"));
        app.Press(VirtualKey.F2);
        app.Press(VirtualKey.Delete);
        app.Screenshot("probe-before");
        sheet.Pick(Ben, sheet.Assessment("Test B"));
        _ = Seen(() => false);
        return Shown(app);
    });

    [UiFact]
    public Task ClearByEnterAsync() => ProbeAsync("clear-voided-shown-enter", (app, sheet) =>
    {
        app.Toggle("GradeSheet.ShowVoided", on: true);
        _ = Seen(() => false);
        sheet.Clear(Ben, sheet.Assessment("Test B"));
        _ = Seen(() => false);
        return Shown(app);
    });

    [UiFact]
    public Task SaveEditAfterVoidAsync() => ProbeAsync("save-edit-after-void", (app, sheet) =>
    {
        var column = sheet.Assessment("Test B");
        sheet.BeginEditAssessment(column);
        app.Type("GradeSheet.EditAssessment.Title", "typed");
        sheet.VoidAssessment(column);
        sheet.WaitForColumn(column, exists: false);
        app.Click("GradeSheet.EditAssessment.Save");
        return $"saving fails: {Seen(() => app.HasText(Variant.Text("Grades_Assessment_Change_Failed")))}";
    });

    [UiFact]
    public Task TwoAssessmentsAsync() => ProbeAsync("two-assessments", (app, sheet) =>
    {
        var date = Plan.FirstDay.AddDays(60);
        sheet.AddAssessment(SheetPlan.OralCategory, "Quiz 1", date);
        app.Type("GradeSheet.AddAssessment.Title", "Quiz 2");
        app.Click("GradeSheet.AddAssessment.Add");
        sheet.WaitForColumn(sheet.Assessment("Quiz 2", date), exists: true);
        app.Screenshot("probe-two-assessments");
        return Shown(app);
    });

    [UiFact]
    public Task TypeDownTheColumnAsync() => ProbeAsync("type-down", (app, sheet) =>
    {
        sheet.Pick(Anna, sheet.Assessment("Talk A"));
        app.TypeKeys("1");
        app.Press(VirtualKey.Enter);
        app.TypeKeys("2");
        app.Press(VirtualKey.Enter);

        _ = Seen(() => false);
        return Shown(app);
    });
}
