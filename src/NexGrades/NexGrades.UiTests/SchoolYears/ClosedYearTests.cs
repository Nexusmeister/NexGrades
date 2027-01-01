using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Pages;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.SchoolYears;

/// <summary>A closed school year: reading it, unlocking it for a correction and locking it again.</summary>
public class ClosedYearTests
{
    private const string NextName = "8x-Test";
    private const string Reason = "Corrected a typing mistake";

    private static readonly SheetStudent Anna = new("Anna", "2 4- 3");

    private static SheetPlan Plan => new(60, ["Test A", "Test B"], ["Talk A"], Anna)
    {
        LastDay = DateOnly.FromDateTime(DateTime.Today).AddDays(-30),
        ClosedAndRolledForwardAs = NextName,
    };

    [UiFact]
    public Task ClosedYear_CanBeReadButNotChangedAsync()
    {
        var variant = AppVariant.Default;
        var plan = Plan;
        return GradeSheetSteps.RunAsync("closed-year-read", variant, plan, (app, sheet) =>
        {
            var bar = new YearLockSteps(app);
            new ClassSteps(app).OpenInYear(plan.YearLabel, SheetPlan.ClassName);
            bar.WaitUntilLocked();
            app.WaitForRow("Class.ActiveGrid", Anna.RowName);
            Assert.False(app.OffersInEntry(null, Anna.RowName, EditJoinedOn(variant)), "The joined date can be changed in a closed year.");
            Assert.False(app.IsEnabled("Class.Save"), "The class can be saved in a closed year.");
            app.Screenshot("closed-year-class");

            app.ClickInEntry(null, SheetPlan.SubjectName, variant.Text("Classes_ClassPage_Buckets"));
            bar.WaitUntilLocked();
            Assert.True(app.IsReadOnlyInEntry(ClassSteps.Categories, SheetPlan.OralCategory, variant.Format(ClassSteps.WeightKey, 2)), "A weight can be typed in a closed year.");
            Assert.False(app.IsEnabled("Class.Buckets.Add"), "A category can be added in a closed year.");
            Assert.False(app.IsEnabled("Class.Buckets.Save"), "The categories can be saved in a closed year.");

            app.Click("Class.Buckets.Cancel");
            sheet.OpenFromClass();
            bar.WaitUntilLocked();
            sheet.ExpectResult(Anna, 3.15m, 3.00m, 3.09m, 3);
            sheet.Enter(Anna, sheet.Assessment("Test B"), "1");
            sheet.Enter(Anna, sheet.FinalGrade, "1");
            sheet.Reopen();
            sheet.Expect(Anna, sheet.Assessment("Test B"), "4-");
            sheet.Expect(Anna, sheet.FinalGrade, string.Empty);
            Assert.False(app.IsEnabled("GradeSheet.AddAssessment.Title"), "An assessment can be typed in a closed year.");

            var student = new StudentGradesSteps(app);
            student.Open(Anna);
            student.ShowYear(plan.YearLabel);
            bar.WaitUntilLocked();
            student.ExpectAverage(3.09m);
            Assert.False(student.OffersToAdd(SheetPlan.OralCategory), "A grade can be added in a closed year.");
            app.SelectTab("Student.Tab.Notes");
            app.WaitForText(variant.Text("Students_StudentPage_Notes_Empty_ReadOnly"));
            Assert.False(app.Exists("Student.Note.Text"), "A note can be written in a closed year.");
            Assert.Equal(0, app.Read(db => db.AuditEntries.Count() + db.FinalGrades.Count()));
        });
    }

    [UiFact]
    public Task Unlock_NeedsAReasonAndAnEnd_AndLastsOverARestartAsync()
    {
        var variant = AppVariant.Default;
        var plan = Plan;
        return GradeSheetSteps.RunAsync("closed-year-unlock", variant, plan, (app, _) =>
        {
            var flow = new YearEndSteps(app);
            var bar = new YearLockSteps(app);
            flow.Open();
            app.WaitForTextInEntry(YearEndSteps.ClosedYears, plan.YearLabel, variant.Text("SchoolYears_Closed_Locked"));
            app.ClickInEntry(YearEndSteps.ClosedYears, plan.YearLabel, variant.Text("SchoolYears_Closed_Unlock_A11y"));

            app.Type(YearLockSteps.Reason, "   ");
            bar.Confirm();
            app.WaitForText(variant.Text("Core_UnlockDialog_Reason_Required"));
            app.Type(YearLockSteps.Reason, $" {Reason} ");
            app.Choose(YearLockSteps.Duration, variant.Text("Core_UnlockDialog_Duration_CustomDate"));
            bar.Confirm();
            app.WaitForText(variant.Text("Core_UnlockDialog_EndDate_NotFuture"));
            app.Screenshot("unlock-dialog");
            Assert.Null(Stored(app, plan).UnlockedUntil);

            app.Choose(YearLockSteps.Duration, variant.Text("Core_UnlockDialog_Duration_OneWeek"));
            var before = DateTime.Now;
            bar.Confirm();
            app.WaitUntilGone(YearLockSteps.Reason);
            app.WaitForStored("the unlock", db => db.SchoolYears.Single(y => y.Label == plan.YearLabel).UnlockedUntil != null);
            var (until, reason) = Stored(app, plan);
            Assert.InRange(until!.Value, before.AddDays(7), DateTime.Now.AddDays(7));
            Assert.Equal(Reason, reason);

            app.Restart();
            flow.Open();
            app.ClickInEntry(YearEndSteps.ClosedYears, plan.YearLabel, variant.Text("SchoolYears_Closed_Relock_A11y"));
            app.WaitForTextInEntry(YearEndSteps.ClosedYears, plan.YearLabel, variant.Text("SchoolYears_Closed_Locked"));
            Assert.Equal((null, null), Stored(app, plan));
        });
    }

    /// <summary>
    /// Weights 60 and 40. With a 2 instead of the 4- the written average is 2.00 and the subject has
    /// 0.6 * 2 + 0.4 * 3 = 2.40, which proposes a 2.
    /// </summary>
    [UiFact]
    public Task Correction_IsStoredWithItsReason_AndStaysAfterLockingAsync()
    {
        var plan = Plan;
        return GradeSheetSteps.RunAsync("closed-year-correct", AppVariant.Default, plan, (app, sheet) =>
        {
            var bar = new YearLockSteps(app);
            sheet.OpenInYear();
            bar.WaitUntilLocked();
            bar.Unlock(Reason);
            app.Screenshot("unlocked-year-grade-sheet");
            sheet.Enter(Anna, sheet.Assessment("Test B"), "2");
            sheet.ExpectResult(Anna, 2.00m, 3.00m, 2.40m, 2);

            var audit = app.Read(db => db.AuditEntries.ToList());
            Assert.All(audit, entry => Assert.Equal(Reason, entry.Reason));
            var change = Assert.Single(audit, entry => entry is { EntityType: "Grade", Field: "Value" });
            Assert.Equal((4.3m, 2m), (Number(change.OldValue), Number(change.NewValue)));

            bar.Relock();
            sheet.Enter(Anna, sheet.Assessment("Test B"), "6");
            sheet.Reopen();
            sheet.ExpectResult(Anna, 2.00m, 3.00m, 2.40m, 2);
            Assert.Equal((null, null), Stored(app, plan));
            Assert.Equal(audit.Count, app.Read(db => db.AuditEntries.Count(entry => entry.Reason == Reason)));
        });
    }

    /// <summary>
    /// No test can wait for an unlock to run out, because the shortest one lasts an hour. So the end that the database
    /// holds is moved close before the page reads it.
    /// </summary>
    [UiFact]
    public Task Expiry_LocksTheOpenPage_AndKeepsWhatIsTypedAsync()
    {
        var variant = AppVariant.Default;
        var plan = Plan;
        return GradeSheetSteps.RunAsync("closed-year-expiry", variant, plan, (app, sheet) =>
        {
            var bar = new YearLockSteps(app);
            sheet.OpenInYear();
            bar.Unlock(Reason);
            app.Write(db => db.SchoolYears.Single(y => y.Label == plan.YearLabel).UnlockedUntil = DateTime.Now.AddSeconds(15));
            sheet.Reopen();
            app.Type("GradeSheet.AddAssessment.Title", "Typed before the end");
            bar.WaitUntilUnlocked();

            bar.WaitUntilLocked();
            app.WaitForText(variant.Text("Core_YearLock_UnlockEnded_Message"));
            app.WaitForValue("GradeSheet.AddAssessment.Title", "Typed before the end");
            Assert.False(app.IsEnabled("GradeSheet.AddAssessment.Title"), "An assessment can be typed after the unlock has ended.");
        });
    }

    /// <summary>Students of a class that was rolled forward after the new year had begun are in it from its first day.</summary>
    [UiFact]
    public Task NewYear_TakesGradesFromItsFirstDay_AfterALateRolloverAsync()
    {
        var plan = Plan;
        return GradeSheetSteps.RunAsync("new-year-late-rollover", AppVariant.Default, plan, (app, sheet) =>
        {
            new ClassSteps(app).Open(NextName, cohort: SheetPlan.ClassName);
            app.Screenshot("class-after-late-rollover");
            sheet.OpenFromClass();
            var firstDay = plan.LastDay!.Value.AddDays(1);
            sheet.AddAssessment(SheetPlan.WrittenCategory, "First test", firstDay);
            sheet.Enter(Anna, sheet.Assessment("First test", firstDay), "2");
            sheet.ExpectResult(Anna, 2.00m, null, 2.00m, 2);
        });
    }

    internal static string EditJoinedOn(AppVariant variant) =>
        variant.Format("Classes_ClassPage_JoinedOn_Edit_Row_A11y_Format", Anna.RowName);

    private static decimal Number(string? value) => decimal.Parse(value!, System.Globalization.CultureInfo.InvariantCulture);

    private static (DateTime? UnlockedUntil, string? Reason) Stored(AppSession app, SheetPlan plan)
    {
        var year = app.Read(db => db.SchoolYears.Single(y => y.Label == plan.YearLabel));
        return (year.UnlockedUntil, year.UnlockReason);
    }
}
