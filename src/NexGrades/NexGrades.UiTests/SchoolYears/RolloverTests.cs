using NexGrades.Data.Entities;
using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Pages;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.SchoolYears;

/// <summary>What becomes of the classes when a school year ends.</summary>
public class RolloverTests
{
    private const string NextName = "8x-Test";
    private const string OwnName = "8y-Test";
    private const string LateClass = "9x-Test";

    private static readonly SheetStudent Anna = new("Anna", "2 4- 3");
    private static readonly SheetStudent Ben = new("Ben", "3 . .", LeftWith: "Test B");
    private static readonly SheetStudent Cara = new("Cara", IsExempt: true);

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    /// <summary>
    /// The class had weights of its own, 50 and 50, while the subject has 60 and 40. Ben left, Cara is exempt and a second
    /// subject was unassigned again.
    /// </summary>
    [UiFact]
    public Task RollForward_TakesEnrolledStudentsAndCurrentCategories_ButNoGradesAsync()
    {
        var variant = AppVariant.Default;
        var plan = new SheetPlan(60, ["Test A", "Test B"], ["Talk A"], Anna, Ben, Cara)
        {
            LastDay = Today.AddDays(-5),
            More = async (book, classId, subjectId) =>
            {
                await book.SetWeightAsync(subjectId, SheetPlan.WrittenCategory, 50);
                await book.SetWeightAsync(subjectId, SheetPlan.OralCategory, 50);
                await book.UnassignAsync(await book.AddSubjectAsync(classId, "Altfach", "AF", ("Work", 100)));
            },
        };

        return GradeSheetSteps.RunAsync("roll-forward", variant, plan, (app, _) =>
        {
            var flow = new YearEndSteps(app);
            var nextLabel = GradeBook.LabelFor(plan.FirstDay.Year + 1);
            app.WaitForText(variant.Format("Home_YearEnd_Ended_Format", plan.YearLabel, plan.LastDay!.Value));
            flow.Start();
            flow.CreateNextYear();
            app.WaitForTextInEntry(YearEndSteps.Classes, SheetPlan.ClassName, variant.Format("SchoolYears_Class_CarryOver_Many_Format", 2));
            flow.ChooseRollForward(SheetPlan.ClassName, "8x-Test");

            // A choice and a name that are not applied yet survive a visit to another page. That they are applied then
            // shows it, because UI Automation no longer shows what is in the entry (#419).
            flow.TypeNextName(SheetPlan.ClassName, OwnName);
            app.Navigate("Nav.Home");
            app.Navigate("Nav.SchoolYear");
            app.WaitForEntries(YearEndSteps.Classes, SheetPlan.ClassName);
            flow.Apply();

            var classes = new ClassSteps(app);
            classes.OpenInYear(nextLabel, OwnName, cohort: SheetPlan.ClassName);
            app.WaitForRow("Class.ActiveGrid", Anna.RowName);
            app.WaitForRow("Class.ActiveGrid", Cara.RowName);
            app.WaitForEntry(null, SheetPlan.SubjectName);
            Assert.Equal(2, app.EntryNames("Class.ActiveGrid").Count(name => name.StartsWith(SheetPlan.LastName, StringComparison.Ordinal)));
            Assert.False(app.HasText("Altfach"), "A subject that was unassigned is taught in the next year.");
            app.Screenshot("class-rolled-forward");
            ExpectStored(app);

            // The old class keeps its name, its students and its own weights.
            classes.OpenInYear(plan.YearLabel, SheetPlan.ClassName);
            app.WaitForText(variant.Format("Classes_ClassPage_Name_ReadOnly_RolledForward_Format", OwnName));
            app.WaitForRow("Class.LeftGrid", Ben.RowName);
            Assert.False(app.IsEnabled("Class.Save"), "The name of a rolled-forward class can be changed.");
        });
    }

    /// <summary>Weights 60 and 40, so Anna has 0.6 * 3.15 + 0.4 * 3 = 3.09 before and after.</summary>
    [UiFact]
    public Task Archive_KeepsStudentsAndGrades_AndMakesNoClassInTheNextYearAsync()
    {
        var plan = new SheetPlan(60, ["Test A", "Test B"], ["Talk A"], Anna) { LastDay = Today.AddDays(7) };
        return GradeSheetSteps.RunAsync("archive-class", AppVariant.Default, plan, (app, sheet) =>
        {
            var enrollment = app.Read(db => db.Enrollments.Single());
            var grades = app.Read(db => db.Grades.OrderBy(g => g.Id).Select(g => g.Value).ToList());
            Assert.Equal(3, grades.Count);
            var flow = new YearEndSteps(app);
            flow.Start();
            flow.CreateNextYear();
            flow.ChooseArchive(SheetPlan.ClassName, endCohort: true);
            flow.Apply();

            Assert.Equal(ClassInstanceStatus.Archived, app.Read(db => db.ClassInstances.Single()).Status);
            var kept = app.Read(db => db.Enrollments.Single());
            Assert.Equal((enrollment.Id, enrollment.JoinedOn, null), (kept.Id, kept.JoinedOn, kept.LeftOn));
            Assert.Equal(grades, app.Read(db => db.Grades.Where(g => g.VoidedOn == null).OrderBy(g => g.Id).Select(g => g.Value).ToList()));

            var classes = new ClassSteps(app);
            classes.OpenInYear(plan.YearLabel, SheetPlan.ClassName);
            app.WaitForRow("Class.ActiveGrid", classes.StudentRow(Anna, plan.FirstDay));
            sheet.OpenFromClass();
            sheet.ExpectResult(Anna, 3.15m, 3.00m, 3.09m, 3);
            app.Screenshot("archived-class-grade-sheet");
        });
    }

    private static void ExpectStored(AppSession app)
    {
        Assert.Equal([60m, 40m], Weights(app, OwnName));
        Assert.Equal([50m, 50m], Weights(app, SheetPlan.ClassName));
        Assert.Equal(["Anna", "Cara"], app.Read(db => db.Enrollments
            .Where(e => e.ClassInstance.Name == OwnName).Select(e => e.Student.FirstName).OrderBy(name => name).ToList()));
        Assert.Equal(["Cara"], app.Read(db => db.SubjectParticipations
            .Where(p => p.SubjectInstance.ClassInstance.Name == OwnName && p.Mode == ParticipationMode.Exempt)
            .Select(p => p.Student.FirstName).ToList()));
        Assert.Equal(0, app.Read(db => db.Grades.Count(g => g.GradeBucket.SubjectInstance.ClassInstance.Name == OwnName)));
        Assert.Equal(0, app.Read(db => db.Assessments.Count(a => a.GradeBucket.SubjectInstance.ClassInstance.Name == OwnName)));
        Assert.Equal(4, app.Read(db => db.Grades.Count()));
        Assert.Single(app.Read(db => db.ClassGroups.ToList()));
    }

    private static List<decimal> Weights(AppSession app, string className) => app.Read(db => db.GradeBuckets
        .Where(b => b.SubjectInstance.ClassInstance.Name == className && b.SubjectInstance.Subject.Name == SheetPlan.SubjectName)
        .OrderBy(b => b.SortOrder).Select(b => b.Weight).ToList());

    /// <summary>A class added after the others were processed is the one case in which the flow stops halfway.</summary>
    [UiFact]
    public Task Rollover_GoesOnAfterARestart_WhenOneClassIsUndecidedAsync()
    {
        var variant = AppVariant.Default;
        var plan = new SheetPlan(60, ["Test A"], [], new SheetStudent("Anna", "2")) { LastDay = Today.AddDays(7) };
        return GradeSheetSteps.RunAsync("rollover-resume", variant, plan, (app, _) =>
        {
            var flow = new YearEndSteps(app);
            flow.Start();
            flow.CreateNextYear();
            flow.ChooseRollForward(SheetPlan.ClassName, NextName);
            flow.Apply();

            app.Navigate("Nav.Classes");
            app.Click("Classes.Add");
            app.Type("Class.Name", LateClass);
            app.Click("Class.Save");
            app.WaitForRow("Classes.Grid", LateClass);

            // An undecided class blocks the close, and its finding leads to the class.
            app.Navigate("Nav.SchoolYear");
            app.WaitForEntries(YearEndSteps.Blocking, flow.ClassStillActive(LateClass));
            app.Screenshot("year-end-blocked");
            Assert.False(app.IsEnabled("SchoolYear.Readiness.Continue"), "The year can be closed with an undecided class.");
            flow.OpenFinding(YearEndSteps.Blocking, flow.ClassStillActive(LateClass));
            app.WaitForValue("Class.Name", LateClass);

            app.Restart();
            flow.Start();
            flow.ExpectRolledForward(SheetPlan.ClassName, NextName);
            Assert.False(app.IsEnabled("SchoolYear.Classes.Continue"), "The flow goes on with an undecided class.");
            flow.ChooseArchive(LateClass, endCohort: false);
            flow.Apply();
            flow.ExpectNothingBlocks();
            app.WaitForEntries(YearEndSteps.Blocking);

            // Nothing was done twice, and the cohort of the archived class goes on.
            Assert.Equal([SheetPlan.ClassName, NextName, LateClass], app.Read(db => db.ClassInstances.Select(c => c.Name).OrderBy(name => name).ToList()));
            Assert.Equal(ClassInstanceStatus.Archived, app.Read(db => db.ClassInstances.Single(c => c.Name == LateClass).Status));
            Assert.Equal(ClassGroupStatus.Active, app.Read(db => db.ClassGroups.Single(g => g.CohortLabel == LateClass).Status));
        });
    }
}
