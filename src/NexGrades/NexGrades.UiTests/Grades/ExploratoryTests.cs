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

        string Asks()
        {
            var asked = Seen(() => app.HasText(Variant.Text("Grades_GradeSheet_Leave_Message")));
            if (asked)
            {
                app.ClickDialogButton(Variant.Text("Common_Discard"));
                Wait.Until("the sheet to close", () => !app.Exists("GradeSheet.Grid"));
            }

            return asked ? "asks" : $"does not ask; sheet still open: {app.Exists("GradeSheet.Grid")}";
        }

        string Shown() => string.Join(" | ", app.CellNames("GradeSheet.Grid", Anna.RowName));

        Probe("point", () =>
        {
            sheet.Pick(Anna, sheet.Assessment("Talk A"));
            var bounds = app.FindCell("GradeSheet.Grid", Anna.RowName, Anna.RowName + ", Talk A")!.Current.BoundingRectangle;
            return AppSession.DescribePoint(new System.Windows.Point(bounds.Left + (bounds.Width / 2), bounds.Top + (bounds.Height / 2)));
        });
        Probe("edit-form", () =>
        {
            sheet.BeginEditAssessment(sheet.Assessment("Test A"));
            app.Type("GradeSheet.EditAssessment.Title", "Changed title");
            app.ClickWithMouse("Nav.Students");
            return Asks();
        });
        Probe("new-form", () =>
        {
            app.Type("GradeSheet.AddAssessment.Title", "New title");
            app.ClickWithMouse("Nav.Students");
            return Asks();
        });
        Probe("back-invalid-in-editor", () =>
        {
            sheet.Pick(Anna, sheet.Assessment("Talk A"));
            app.TypeKeys("7");
            app.ClickWithMouse("GradeSheet.Back");
            return Asks();
        });
        Probe("sidebar-invalid-in-editor", () =>
        {
            sheet.Pick(Anna, sheet.Assessment("Talk A"));
            app.TypeKeys("7");
            app.ClickWithMouse("Nav.Students");
            return Asks();
        });
        Probe("toggle-with-editor", () =>
        {
            sheet.Pick(Anna, sheet.Assessment("Talk A"));
            app.TypeKeys("2");
            app.ClickWithMouse("GradeSheet.ShowVoided");
            var kept = Seen(() => Shown().Contains("Talk A", StringComparison.Ordinal) && Shown().Contains(", 2 |", StringComparison.Ordinal) && !Shown().Contains("empty", StringComparison.Ordinal));
            return $"kept: {kept}; {Shown()}";
        });
        Probe("category", () =>
        {
            sheet.AddAssessment(SheetPlan.OralCategory, "Quiz", Plan.FirstDay.AddDays(60));
            _ = Seen(() => false);
            return $"category after adding to Oral: {app.ValueOf("GradeSheet.AddAssessment.Category")}";
        });
        Probe("edit-then-void", () =>
        {
            var column = sheet.Assessment("Test B");
            sheet.BeginEditAssessment(column);
            _ = app.Element("GradeSheet.EditAssessment.Title");
            sheet.VoidAssessment(column);
            sheet.WaitForColumn(column, exists: false);
            _ = Seen(() => false);
            return $"edit form still open: {app.Exists("GradeSheet.EditAssessment.Title")}";
        });

        Assert.Fail(string.Join('\n', results));
    });
}
