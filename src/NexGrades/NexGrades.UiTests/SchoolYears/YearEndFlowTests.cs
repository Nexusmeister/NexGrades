using NexGrades.Data.Entities;
using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Pages;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.SchoolYears;

/// <summary>The guided flow that ends a school year, from the reminder on the Home page to the new classes.</summary>
public class YearEndFlowTests
{
    private const string OtherClass = "10x-Test";
    private const string OtherSubject = "Werken";

    private static readonly SheetStudent Anna = new("Anna", "2 4- 3");
    private static readonly SheetStudent Ben = new("Ben", "1 . .");

    /// <summary>
    /// Weights 60 and 40. Anna has 0.6 * 3.15 + 0.4 * 3 = 3.09 and a final grade typed over the proposal; Ben has only the
    /// written 1. Both must be the same once the year is closed.
    /// </summary>
    [UiFact]
    public Task Close_ActivatesTheNextYear_AndKeepsTheOldGradesAsync()
    {
        var variant = AppVariant.Default;
        var plan = new SheetPlan(60, ["Test A", "Test B"], ["Talk A"], Anna, Ben)
        {
            LastDay = DateOnly.FromDateTime(DateTime.Today).AddDays(7),
            More = AddOtherClassAsync,
        };

        return GradeSheetSteps.RunAsync("year-end", variant, plan, (app, sheet) =>
        {
            var flow = new YearEndSteps(app);
            var lastDay = plan.LastDay!.Value;
            var nextLabel = GradeBook.LabelFor(plan.FirstDay.Year + 1);
            sheet.Open();
            sheet.Enter(Anna, sheet.FinalGrade, "2");
            ExpectOldResults(sheet);

            app.Navigate("Nav.Home");
            app.WaitForText(variant.Format("Home_YearEnd_Upcoming_Format", plan.YearLabel, lastDay));
            app.Screenshot("home-year-end");
            app.Click("Home.YearEnd.Open");
            flow.ExpectNextYear(nextLabel, plan.FirstDay.AddYears(1), lastDay.AddYears(1));
            flow.CreateNextYear();
            DecideAboutClasses(app, flow);
            string[] warnings =
            [
                flow.SubjectWithoutGrades(OtherClass, OtherSubject),
                flow.StudentWithoutGrade(OtherClass, OtherSubject, SheetPlan.LastName, "Dora"),
            ];
            app.WaitForEntries(YearEndSteps.Warnings, warnings);

            // Nothing of the flow is kept but what it has done, so the app goes on at the readiness check.
            app.Restart();
            _ = app.Element("Home.YearEnd.Open");
            flow.Start();
            app.WaitForEntries(YearEndSteps.Warnings, warnings);
            app.Click("SchoolYear.Readiness.Back");
            flow.ExpectRolledForward(SheetPlan.ClassName, "8y-Test");
            flow.ExpectArchived(OtherClass);
            app.Click("SchoolYear.Classes.Continue");
            flow.AcceptWarnings();
            app.WaitForText(variant.Format("SchoolYears_Confirm_Summary_Format", plan.YearLabel, nextLabel, 1, 1));
            Assert.Equal(SchoolYearStatus.Active, StatusOf(app, plan.YearLabel));
            flow.Close(plan.YearLabel, nextLabel);
            app.Screenshot("year-end-done");
            ExpectClosed(app, plan.YearLabel, nextLabel);

            app.Navigate("Nav.Home");
            _ = app.Element("Home.Welcome");
            app.WaitUntilGone("Home.YearEnd.Open");
            new ClassSteps(app).Open("8y-Test", cohort: SheetPlan.ClassName);
            sheet.OpenInYear();
            new YearLockSteps(app).WaitUntilLocked();
            ExpectOldResults(sheet);
            app.Screenshot("closed-year-grade-sheet");
        });
    }

    /// <summary>The Classes page was opened before, so it still knows the year that is closed now.</summary>
    [UiFact]
    public Task GoToClasses_ShowsTheNewYearAsync()
    {
        var plan = new SheetPlan(60, ["Test A"], [], new SheetStudent("Anna", "2")) { LastDay = DateOnly.FromDateTime(DateTime.Today).AddDays(7) };
        return GradeSheetSteps.RunAsync("year-end-go-to-classes", AppVariant.Default, plan, (app, _) =>
        {
            var flow = new YearEndSteps(app);
            app.Navigate("Nav.Classes");
            app.WaitForRow("Classes.Grid", SheetPlan.ClassName);
            flow.Start();
            flow.CreateNextYear();
            flow.ChooseRollForward(SheetPlan.ClassName, "8x-Test");
            flow.Apply();
            flow.ExpectNothingBlocks();
            app.Click("SchoolYear.Readiness.Continue");
            flow.Close(plan.YearLabel, GradeBook.LabelFor(plan.FirstDay.Year + 1));
            app.Click("SchoolYear.Result.GoToClasses");
            app.WaitForRow("Classes.Grid", "8x-Test");
        });
    }

    /// <summary>
    /// The old year ended about three weeks ago and is closed only now. The students are in the new class from its first
    /// day, so an assessment of that day can be graded.
    /// </summary>
    [UiFact]
    public Task CloseLate_TakesGradesFromTheFirstDayOfTheNewYearAsync()
    {
        var plan = new SheetPlan(60, ["Test A"], [], new SheetStudent("Anna", "2"), new SheetStudent("Ben", "3"))
        {
            LastDay = DateOnly.FromDateTime(DateTime.Today).AddDays(-20),
        };
        return GradeSheetSteps.RunAsync("year-end-late", AppVariant.Default, plan, (app, sheet) =>
        {
            var flow = new YearEndSteps(app);
            var firstDay = plan.FirstDay.AddYears(1);
            flow.Start();
            flow.CreateNextYear();
            flow.ChooseRollForward(SheetPlan.ClassName, "8x-Test");
            flow.Apply();
            flow.ExpectNothingBlocks();
            app.Click("SchoolYear.Readiness.Continue");
            flow.Close(plan.YearLabel, GradeBook.LabelFor(firstDay.Year));

            var classes = new ClassSteps(app);
            classes.Open("8x-Test", cohort: SheetPlan.ClassName);
            app.WaitForRow("Class.ActiveGrid", classes.StudentRow(Anna, firstDay));
            app.WaitForRow("Class.ActiveGrid", classes.StudentRow(Ben, firstDay));
            sheet.OpenFromClass();
            sheet.AddAssessment(SheetPlan.WrittenCategory, "First test", firstDay);
            var column = sheet.Assessment("First test", firstDay);
            sheet.Enter(Anna, column, "2");
            sheet.ExpectResult(Anna, 2.00m, null, 2.00m, 2);
            sheet.Reopen();
            sheet.Expect(Anna, column, "2");
            sheet.Expect(Ben, column, string.Empty);
            app.Screenshot("late-year-first-grade");
            Assert.Equal([2.00m], app.Read(db => db.Grades.Where(g => g.Assessment!.Title == "First test").Select(g => g.Value).ToList()));
        });
    }

    private static void DecideAboutClasses(AppSession app, YearEndSteps flow)
    {
        flow.ChooseRollForward(SheetPlan.ClassName, "8x-Test");
        flow.TypeNextName(SheetPlan.ClassName, "8y-Test");
        Assert.False(app.IsEnabled("SchoolYear.Classes.Apply"), "The choices can be applied while a class has none.");
        flow.ChooseArchive(OtherClass, endCohort: true);
        app.Screenshot("year-end-classes");
        flow.Apply();
    }

    private static void ExpectOldResults(GradeSheetSteps sheet)
    {
        sheet.ExpectResult(Anna, 3.15m, 3.00m, 3.09m, 3);
        sheet.Expect(Anna, sheet.FinalGrade, "2");
        sheet.ExpectResult(Ben, 1.00m, null, 1.00m, 1);
    }

    private static void ExpectClosed(AppSession app, string label, string nextLabel)
    {
        Assert.Equal(SchoolYearStatus.Closed, StatusOf(app, label));
        Assert.Equal(DateTime.Today, app.Read(db => db.SchoolYears.Single(y => y.Label == label).ClosedOn?.Date));
        Assert.Equal(nextLabel, app.Read(db => db.SchoolYears.Single(y => y.Status == SchoolYearStatus.Active).Label));

        // One class went on under its new name, the other one ended with its cohort; no grade was touched.
        Assert.Equal(ClassInstanceStatus.RolledForward, app.Read(db => db.ClassInstances.Single(c => c.Name == SheetPlan.ClassName).Status));
        Assert.Equal(ClassInstanceStatus.Archived, app.Read(db => db.ClassInstances.Single(c => c.Name == OtherClass).Status));
        Assert.Equal(ClassGroupStatus.Ended, app.Read(db => db.ClassGroups.Single(g => g.CohortLabel == OtherClass).Status));
        Assert.Equal(["8y-Test"], app.Read(db => db.ClassInstances.Where(c => c.SchoolYear.Label == nextLabel).Select(c => c.Name).ToList()));
        Assert.Equal(4, app.Read(db => db.Grades.Count(g => g.VoidedOn == null)));
    }

    private static SchoolYearStatus StatusOf(AppSession app, string label) =>
        app.Read(db => db.SchoolYears.Single(y => y.Label == label).Status);

    private static async Task AddOtherClassAsync(GradeBook book, int classId, int subjectId)
    {
        var otherId = await book.AddClassAsync(OtherClass);
        _ = await book.AddSubjectAsync(otherId, OtherSubject, "WK", ("Work", 100));
        _ = await book.AddStudentAsync(otherId, "Dora", SheetPlan.LastName, book.FirstDay);
    }
}
