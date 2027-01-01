using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Pages;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.SchoolYears;

/// <summary>What the flow finds unfinished before a year is closed.</summary>
public class CloseReadinessTests
{
    private const string OtherSubject = "Werken";

    private static readonly SheetStudent Anna = new("Anna", "2 3");
    private static readonly SheetStudent Ben = new("Ben", ". .");

    /// <summary>
    /// The written and the oral category have 60 and 30 percent. Ben has no grade; Cara is exempt and Dora left, so their
    /// missing grades are no finding. Nobody has a grade in the second subject, where Cara is not exempt.
    /// </summary>
    [UiFact]
    public Task Readiness_ListsWhatIsUnfinished_UntilItIsFixedAsync()
    {
        var variant = AppVariant.Default;
        var plan = new SheetPlan(
            60, ["Test A"], ["Talk A"], Anna, Ben, new SheetStudent("Cara", IsExempt: true), new SheetStudent("Dora", LeftWith: "Talk A"))
        {
            LastDay = DateOnly.FromDateTime(DateTime.Today).AddDays(7),
            More = async (book, classId, subjectId) =>
            {
                await book.SetWeightAsync(subjectId, SheetPlan.OralCategory, 30);
                _ = await book.AddSubjectAsync(classId, OtherSubject, "WK", ("Work", 100));
                await book.UnassignAsync(await book.AddSubjectAsync(classId, "Altfach", "AF", ("Work", 100)));
            },
        };

        return GradeSheetSteps.RunAsync("close-readiness", variant, plan, (app, _) =>
        {
            var flow = new YearEndSteps(app);
            flow.Start();
            flow.CreateNextYear();
            flow.ChooseRollForward(SheetPlan.ClassName, "8x-Test");
            flow.Apply();

            var weights = flow.WeightsNotHundred(SheetPlan.ClassName, SheetPlan.SubjectName, 90);
            var ben = flow.StudentWithoutGrade(SheetPlan.ClassName, SheetPlan.SubjectName, SheetPlan.LastName, Ben.FirstName);
            string[] otherSubject =
            [
                flow.SubjectWithoutGrades(SheetPlan.ClassName, OtherSubject),
                flow.StudentWithoutGrade(SheetPlan.ClassName, OtherSubject, SheetPlan.LastName, "Anna"),
                flow.StudentWithoutGrade(SheetPlan.ClassName, OtherSubject, SheetPlan.LastName, "Ben"),
                flow.StudentWithoutGrade(SheetPlan.ClassName, OtherSubject, SheetPlan.LastName, "Cara"),
            ];
            app.WaitForEntries(YearEndSteps.Warnings, [weights, ben, .. otherSubject]);
            app.WaitForEntries(YearEndSteps.Blocking);
            app.Screenshot("year-end-findings");

            // A finding leads to where it can be fixed.
            flow.OpenFinding(YearEndSteps.Warnings, ben);
            GradeBen(app, plan);
            app.Navigate("Nav.SchoolYear");
            app.WaitForEntries(YearEndSteps.Warnings, [weights, .. otherSubject]);

            // Not through the finding: after coming back, UI Automation no longer shows what is in the entries (#419).
            new ClassSteps(app).OpenInYear(plan.YearLabel, SheetPlan.ClassName);
            CorrectWeights(app);
            app.Navigate("Nav.SchoolYear");
            app.WaitForEntries(YearEndSteps.Warnings, otherSubject);

            // Warnings do not block: they only have to be read.
            flow.AcceptWarnings();
        });
    }

    /// <summary>On the page of the student, which shows the year that is ending and not the next one.</summary>
    private static void GradeBen(AppSession app, SheetPlan plan)
    {
        app.WaitForValue("Student.FirstName", Ben.FirstName);
        app.WaitForSelection("Student.SchoolYear", plan.YearLabel);
        app.SelectTab("Student.Tab.Grades");
        var student = new StudentGradesSteps(app);
        student.BeginAdd(SheetPlan.OralCategory);
        app.Type("Student.Grade.Value", "4");
        app.SetDate("Student.Grade.Date", plan.FirstDay.AddDays(60));
        app.Click("Student.Grade.Save");
        student.ExpectAverage(4.00m);
    }

    /// <summary>From the page of the class, whose categories are one step further.</summary>
    private static void CorrectWeights(AppSession app)
    {
        app.WaitForValue("Class.Name", SheetPlan.ClassName);
        app.ClickInEntry(null, SheetPlan.SubjectName, app.Variant.Text("Classes_ClassPage_Buckets"));
        app.TypeInEntry(ClassSteps.Categories, SheetPlan.OralCategory, app.Variant.Format(ClassSteps.WeightKey, 2), "40");
        app.Click("Class.Buckets.Save");

        // The class of the next year has the weights of the subject, 60 and 40, already.
        app.WaitForStored("the new weight", db => db.GradeBuckets.Count(b => b.Weight == 40m) == 2);
    }
}
