using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Pages;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.Grades;

/// <summary>Temporary: probes for suspected defects. Always fails, to report what it saw.</summary>
public class ExploratoryTests
{
    private static readonly AppVariant Variant = AppVariant.Default;
    private static readonly SheetStudent Anna = new("Anna", "2 4- .");
    private static readonly SheetPlan Plan = new(60, ["Test A", "Test B"], ["Talk A"], Anna);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "MA0051", Justification = "Temporary.")]
    [UiFact]
    public Task ProbeAsync() => GradeSheetSteps.RunAsync("probe", Variant, Plan, (app, sheet) =>
    {
        var results = new List<string>();

        void Probe(string name, Func<string> steps)
        {
            string result;
            try
            {
                sheet.Open();
                result = steps();
            }
            catch (Exception ex)
            {
                result = "FAILED " + ex.Message;
            }

            results.Add($"PROBE {name}: {result}");
        }

        bool Seen(Func<bool> condition)
        {
            try
            {
                Wait.Until("probe", condition, TimeSpan.FromSeconds(5));
                return true;
            }
            catch (TimeoutException)
            {
                return false;
            }
        }

        string Shown() => string.Join(" | ", app.CellNames("GradeSheet.Grid", Anna.RowName));

        var testB = sheet.Assessment("Test B");
        Probe("detail-other-cell", () =>
        {
            sheet.Pick(Anna, testB);
            app.Type("GradeSheet.Detail.Label", "typed");
            sheet.Pick(Anna, sheet.Assessment("Test A"));
            var asked = Seen(() => app.HasText(Variant.Text("Grades_GradeSheet_Reload_Message")));
            sheet.Pick(Anna, testB);
            return $"asked: {asked}; label after coming back: '{app.ValueOf("GradeSheet.Detail.Label")}'";
        });
        Probe("detail-same-cell", () =>
        {
            sheet.Pick(Anna, testB);
            app.Type("GradeSheet.Detail.Label", "typed");
            sheet.Enter(Anna, testB, "4");
            sheet.Expect(Anna, testB, "4");
            sheet.Pick(Anna, testB);
            return $"label after changing the grade: '{app.ValueOf("GradeSheet.Detail.Label")}'";
        });
        Probe("edit-other-assessment", () =>
        {
            sheet.BeginEditAssessment(testB);
            app.Type("GradeSheet.EditAssessment.Title", "typed");
            sheet.BeginEditAssessment(sheet.Assessment("Test A"));
            var asked = Seen(() => app.HasText(Variant.Text("Grades_GradeSheet_Reload_Message")));
            return $"asked: {asked}; title: {app.ValueOf("GradeSheet.EditAssessment.Title")}";
        });
        Probe("regrade-then-show-voided", () =>
        {
            sheet.Clear(Anna, testB);
            sheet.Expect(Anna, testB, string.Empty);
            sheet.Enter(Anna, testB, "1");
            sheet.Expect(Anna, testB, "1");
            app.Toggle("GradeSheet.ShowVoided", on: true);
            _ = Seen(() => false);
            return Shown();
        });
        Probe("clear-while-voided-shown", () =>
        {
            app.Toggle("GradeSheet.ShowVoided", on: true);
            sheet.Clear(Anna, sheet.Assessment("Test A"));
            _ = Seen(() => false);
            return Shown();
        });
        Probe("save-edit-after-void", () =>
        {
            sheet.BeginEditAssessment(testB);
            app.Type("GradeSheet.EditAssessment.Title", "typed");
            sheet.VoidAssessment(testB);
            sheet.WaitForColumn(testB, exists: false);
            app.Click("GradeSheet.EditAssessment.Save");
            var failed = Seen(() => app.HasText(Variant.Text("Grades_Assessment_Change_Failed")));
            return $"saving fails: {failed}";
        });
        Probe("two-assessments", () =>
        {
            var date = Plan.FirstDay.AddDays(60);
            sheet.AddAssessment(SheetPlan.OralCategory, "Quiz 1", date);
            _ = Seen(() => false);
            app.Type("GradeSheet.AddAssessment.Title", "Quiz 2");
            app.SetDate("GradeSheet.AddAssessment.Date", date);
            app.Click("GradeSheet.AddAssessment.Add");
            sheet.WaitForColumn(sheet.Assessment("Quiz 2", date), exists: true);
            return Shown();
        });

        Assert.Fail(string.Join('\n', results));
    });
}
