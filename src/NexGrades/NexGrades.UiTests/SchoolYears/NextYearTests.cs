using NexGrades.Data.Entities;
using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Pages;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.SchoolYears;

/// <summary>Creating and changing the planned next school year.</summary>
public class NextYearTests
{
    private const string Label = "SchoolYear.NextYear.Label";
    private const string First = "SchoolYear.NextYear.First";

    [UiFact]
    public Task Create_RefusesAnOverlapAndAUsedLabelAsync()
    {
        var variant = AppVariant.Default;
        var plan = new SheetPlan(60, [], [], new SheetStudent("Anna")) { LastDay = DateOnly.FromDateTime(DateTime.Today).AddDays(7) };
        return GradeSheetSteps.RunAsync("next-year-create", variant, plan, (app, _) =>
        {
            var flow = new YearEndSteps(app);
            var nextLabel = GradeBook.LabelFor(plan.FirstDay.Year + 1);
            var (first, last) = (plan.FirstDay.AddYears(1), plan.LastDay!.Value.AddYears(1));
            flow.Start();
            flow.ExpectNextYear(nextLabel, first, last);

            app.Type(Label, string.Empty);
            app.WaitForText(variant.Text("SchoolYears_NextYear_Validation_LabelRequired"));
            Assert.False(app.IsEnabled("SchoolYear.NextYear.Create"), "A year without a label can be created.");
            app.Type(Label, plan.YearLabel);
            app.Click("SchoolYear.NextYear.Create");
            app.WaitForText(variant.Text("SchoolYears_NextYear_CreateFailed"));
            app.Type(Label, nextLabel);
            app.SetDate(First, last);
            app.WaitForText(variant.Text("SchoolYears_NextYear_Validation_DateOrder"));
            Assert.False(app.IsEnabled("SchoolYear.NextYear.Create"), "A year that ends on its first day can be created.");
            Assert.Equal(1, app.Read(db => db.SchoolYears.Count()));

            // The last day of the running year belongs to that year. Had it been accepted, the form would be gone.
            app.SetDate(First, plan.LastDay.Value);
            app.Click("SchoolYear.NextYear.Create");
            app.WaitForValue(Label, nextLabel);

            app.SetDate(First, first);
            flow.CreateNextYear();
            var planned = app.Read(db => db.SchoolYears.Single(y => y.Status == SchoolYearStatus.Planned));
            Assert.Equal((nextLabel, first, last), (planned.Label, DateOnly.FromDateTime(planned.StartDate), DateOnly.FromDateTime(planned.EndDate)));
        });
    }

    [UiFact]
    public Task Edit_AsksBeforeChangesAreLost_AndSavesThemAsync()
    {
        var variant = AppVariant.Default;
        var plan = new SheetPlan(60, [], [], new SheetStudent("Anna")) { LastDay = DateOnly.FromDateTime(DateTime.Today).AddDays(7) };
        return GradeSheetSteps.RunAsync("next-year-edit", variant, plan, (app, _) =>
        {
            var flow = new YearEndSteps(app);
            var nextLabel = GradeBook.LabelFor(plan.FirstDay.Year + 1);
            var (first, last) = (plan.FirstDay.AddYears(1), plan.LastDay!.Value.AddYears(1));
            flow.Start();
            flow.ExpectNextYear(nextLabel, first, last);
            flow.CreateNextYear();
            app.Click("SchoolYear.Classes.Back");
            flow.ExpectNextYear(nextLabel, first, last);
            app.WaitUntilGone("SchoolYear.NextYear.Create");
            app.WaitForEnabled("SchoolYear.NextYear.Save", enabled: false);

            app.Type(Label, "Testjahr");
            app.KeepEditing("Core_DiscardChanges_Message", () => app.Click("SchoolYear.NextYear.Continue"));
            app.KeepEditing("Core_DiscardChanges_Message", () => app.Navigate("Nav.Students"));
            app.WaitForValue(Label, "Testjahr");
            app.Discard(() => app.Click("SchoolYear.NextYear.Back"));
            app.Click("SchoolYear.EditNextYear");
            flow.ExpectNextYear(nextLabel, first, last);

            app.Type(Label, "Testjahr");
            app.SetDate(First, first.AddDays(3));
            app.Click("SchoolYear.NextYear.Save");
            app.WaitForText(variant.Text("SchoolYears_NextYear_Saved"));
            app.Click("SchoolYear.NextYear.Back");
            app.WaitForText("Testjahr");
            app.Screenshot("year-planned");
            var planned = app.Read(db => db.SchoolYears.Single(y => y.Status == SchoolYearStatus.Planned));
            Assert.Equal(("Testjahr", first.AddDays(3)), (planned.Label, DateOnly.FromDateTime(planned.StartDate)));
        });
    }
}
