using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Pages;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.SchoolYears;

/// <summary>Typed input on each page with the data of one school year, while the year is locked and unlocked again.</summary>
public class YearLockInputTests
{
    private const string Reason = "Corrected a typing mistake";

    private static readonly SheetStudent Anna = new("Anna", "2 4- 3");

    private static SheetPlan Plan => new(60, ["Test A", "Test B"], ["Talk A"], Anna)
    {
        LastDay = DateOnly.FromDateTime(DateTime.Today).AddDays(-30),
        ClosedAndRolledForwardAs = "8x-Test",
    };

    [UiFact]
    public Task Relock_KeepsTypedInput_OnThePagesOfAClassAsync()
    {
        var variant = AppVariant.Default;
        var plan = Plan;
        return GradeSheetSteps.RunAsync("lock-input-class", variant, plan, (app, _) =>
        {
            var classes = new ClassSteps(app);
            classes.OpenInYear(plan.YearLabel, SheetPlan.ClassName);
            new YearLockSteps(app).Unlock(Reason);
            var joinedOn = plan.FirstDay.AddDays(3);
            app.ClickInEntry("Class.ActiveGrid", classes.StudentRow(Anna, plan.FirstDay), classes.EditJoinedOn(Anna));
            app.SetDate("Class.JoinedOn.Date", joinedOn);
            LockAndUnlock(app, "Class.JoinedOn.Save", () =>
                Assert.StartsWith(joinedOn.ToString("d", variant.FormatCulture), app.ValueOf("Class.JoinedOn.Date"), StringComparison.Ordinal));
            app.Click("Class.JoinedOn.Save");
            app.WaitUntilGone("Class.JoinedOn.Save");
            Assert.Equal(joinedOn, DateOnly.FromDateTime(app.Read(db => db.Enrollments.Single(e => e.ClassInstance.Name == SheetPlan.ClassName).JoinedOn)));

            var weight = variant.Format(ClassSteps.WeightKey, 1);
            app.ClickInEntry(null, SheetPlan.SubjectName, variant.Text("Classes_ClassPage_Buckets"));
            app.TypeInEntry(ClassSteps.Categories, SheetPlan.WrittenCategory, weight, "70");
            app.TypeInEntry(ClassSteps.Categories, SheetPlan.OralCategory, variant.Format(ClassSteps.WeightKey, 2), "30");
            LockAndUnlock(app, "Class.Buckets.Save", () =>
                Assert.Equal("70", app.ValueInEntry(ClassSteps.Categories, SheetPlan.WrittenCategory, weight)));
            app.Click("Class.Buckets.Save");
            app.WaitForStored("the new weights", db => db.GradeBuckets.Any(b => b.Weight == 70m));
            Assert.Equal(3, app.Read(db => db.AuditEntries.Count(entry => entry.Reason == Reason)));
        });
    }

    [UiFact]
    public Task Relock_KeepsTypedInput_OnTheGradeSheetAsync()
    {
        var plan = Plan;
        return GradeSheetSteps.RunAsync("lock-input-sheet", AppVariant.Default, plan, (app, sheet) =>
        {
            const string Title = "GradeSheet.AddAssessment.Title";
            const string Comment = "GradeSheet.Detail.Comment";
            var date = plan.FirstDay.AddDays(60);
            sheet.OpenInYear();
            new YearLockSteps(app).Unlock(Reason);
            sheet.Pick(Anna, sheet.Assessment("Test A"));
            app.WaitForEnabled(Comment, enabled: true);
            app.Type(Comment, "Typed comment");
            sheet.FillNewAssessment(SheetPlan.OralCategory, "Typed title", date);
            LockAndUnlock(app, "GradeSheet.AddAssessment.Add", () =>
            {
                app.WaitForValue(Title, "Typed title");
                app.WaitForValue(Comment, "Typed comment");
            }, otherSaveButton: "GradeSheet.Detail.Save");
            app.Click("GradeSheet.Detail.Save");
            app.WaitForStored("the comment", db => db.Grades.Any(g => g.Comment == "Typed comment"));
            app.WaitForValue(Title, "Typed title");
            app.Click("GradeSheet.AddAssessment.Add");
            sheet.WaitForColumn(sheet.Assessment("Typed title", date), exists: true);
        });
    }

    [UiFact]
    public Task Relock_KeepsTypedInput_OnTheStudentPageAsync()
    {
        var plan = Plan;
        return GradeSheetSteps.RunAsync("lock-input-student", AppVariant.Default, plan, (app, _) =>
        {
            const string Note = "Student.Note.Text";
            var student = new StudentGradesSteps(app);
            student.Open(Anna);
            student.ShowYear(plan.YearLabel);
            new YearLockSteps(app).Unlock(Reason);
            app.SelectTab("Student.Tab.Notes");
            app.Type(Note, "Typed note");
            LockAndUnlock(app, "Student.Note.Add", () => app.WaitForValue(Note, "Typed note"));

            app.SelectTab("Student.Tab.Grades");
            student.BeginAdd(SheetPlan.OralCategory);
            app.Type("Student.Grade.Value", "1");
            app.Type("Student.Grade.Comment", "Typed comment");
            LockAndUnlock(app, "Student.Grade.Save", () =>
            {
                app.WaitForValue("Student.Grade.Value", "1");
                app.WaitForValue("Student.Grade.Comment", "Typed comment");
            });
            app.Click("Student.Grade.Save");
            app.WaitForStored("the grade", db => db.Grades.Any(g => g.Comment == "Typed comment"));

            app.SelectTab("Student.Tab.Notes");
            app.WaitForValue(Note, "Typed note");
            app.Click("Student.Note.Add");
            app.WaitForStored("the note", db => db.Notes.Any(n => n.Text == "Typed note" && n.SchoolYear.Label == plan.YearLabel));
        });
    }

    /// <summary>
    /// Locks the year while something is typed: it cannot be saved then, but it is still there. Unlocks the year again, and
    /// the same input can be saved.
    /// </summary>
    private static void LockAndUnlock(AppSession app, string saveButton, Action expectInput, string? otherSaveButton = null)
    {
        var bar = new YearLockSteps(app);
        app.WaitForEnabled(saveButton, enabled: true);
        bar.Relock();
        app.WaitForEnabled(saveButton, enabled: false);
        if (otherSaveButton is not null)
        {
            app.WaitForEnabled(otherSaveButton, enabled: false);
        }

        expectInput();
        bar.Unlock(Reason);
        app.WaitForEnabled(saveButton, enabled: true);
        expectInput();
    }
}
