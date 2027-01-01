using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests;

/// <summary>Gives a subject a layout for a grade level and checks which classes get it.</summary>
public class GradeLevelTests
{
    private const string NamedClass = "5a-Test";
    private const string UnnamedClass = "Igel-Test";
    private const string SubjectName = "Testkunde";
    private const string Category = "Overall";
    private const string LevelCategory = "Five";
    private const string Form = "Subject.Buckets.List";
    private const string Rows = "SchoolYear.Classes.List";

    [UiTheory]
    [UiVariants]
    public Task LevelLayout_IsUsedByTheClassesOfThatGradeLevelAsync(string theme, string language)
    {
        var variant = new AppVariant(theme, language);
        return AppSession.RunSeededAsync("grade-level", variant, SeedAsync, app =>
        {
            AddTheLayoutOfLevelFive(app);
            RemoveAndAddItAgain(app);
            AssignToTheClasses(app);
            EndTheYear(app);
        });
    }

    private static async Task SeedAsync(string databasePath)
    {
        var book = await GradeBook.CreateAsync(databasePath);
        _ = await book.AddClassAsync(NamedClass);
        _ = await book.AddClassAsync(UnnamedClass);
        await book.AddCatalogueSubjectAsync(SubjectName, "TK", (Category, 100m));
    }

    private static void AddTheLayoutOfLevelFive(AppSession app)
    {
        var variant = app.Variant;
        EditTheSubject(app);
        app.Choose("Subject.Layout.NewLevel", LevelLabel(variant));
        app.Click("Subject.Layout.Add");
        app.WaitForSelection("Subject.Layout", LevelLabel(variant));
        app.TypeInEntry(Form, Category, variant.Format("Subjects_DetailPage_Templates_Row_Name_Automation_Format", 1), LevelCategory);
        app.Screenshot("subject-level-layout");
        app.Click("Subject.Save");
        app.WaitForRow("Subjects.Grid", SubjectName);
    }

    /// <summary>A saved layout is removed and added again; removing changed rows asks first.</summary>
    private static void RemoveAndAddItAgain(AppSession app)
    {
        var variant = app.Variant;
        EditTheSubject(app);
        app.Choose("Subject.Layout", LevelLabel(variant));
        app.WaitForEntry(Form, LevelCategory);
        app.Click("Subject.Layout.Remove");
        app.WaitForSelection("Subject.Layout", variant.Text("Subjects_DetailPage_Layouts_Default"));
        app.Choose("Subject.Layout.NewLevel", LevelLabel(variant));
        app.Click("Subject.Layout.Add");
        app.WaitForEntry(Form, LevelCategory);

        app.TypeInEntry(Form, LevelCategory, variant.Format("Subjects_DetailPage_Templates_Row_Name_Automation_Format", 1), "Changed");
        app.Click("Subject.Layout.Remove");
        app.WaitForText(variant.Format("Subjects_DetailPage_Layouts_Remove_Message_Format", 5));
        app.Screenshot("subject-level-remove");
        app.ClickDialogButton(variant.Text("Common_Cancel"));
        app.WaitForEntry(Form, "Changed");
        app.Click("Subject.Cancel");
        app.ClickDialogButton(variant.Text("Common_Discard"));
        app.WaitForRow("Subjects.Grid", SubjectName);
    }

    private static void AssignToTheClasses(AppSession app)
    {
        var variant = app.Variant;
        OpenClass(app, UnnamedClass);
        app.WaitForSelection("Class.GradeLevel", variant.Text("Classes_GradeLevel_Automatic_None"));
        Assign(app);
        app.Screenshot("class-assign-default-layout");

        // The level is chosen for the next school year; the subject keeps the categories it got.
        app.Choose("Class.GradeLevel", "5");
        app.Click("Class.Save");
        app.WaitForRow("Classes.Grid", UnnamedClass);
        OpenClass(app, UnnamedClass);
        app.WaitForSelection("Class.GradeLevel", "5");
        app.Screenshot("class-grade-level-chosen");

        OpenClass(app, NamedClass);
        app.WaitForSelection("Class.GradeLevel", variant.Format("Classes_GradeLevel_Automatic_Format", 5));
        Assign(app);
        app.ClickInEntry(null, SubjectName, variant.Text("Classes_ClassPage_Buckets"));
        app.WaitForEntry("Class.Buckets.List", LevelCategory);
    }

    private static void EndTheYear(AppSession app)
    {
        var variant = app.Variant;
        app.Navigate("Nav.SchoolYear");
        app.Click("SchoolYear.Start");
        app.Click("SchoolYear.NextYear.Create");
        var rollForward = variant.Text("SchoolYears_Class_RollForward_A11y");
        var gradeLevel = variant.Text("SchoolYears_Class_GradeLevel_Header");
        app.SelectInEntry(Rows, UnnamedClass, rollForward);
        app.WaitForSelectionInEntry(Rows, UnnamedClass, gradeLevel, "6");
        app.SelectInEntry(Rows, NamedClass, rollForward);
        app.WaitForSelectionInEntry(Rows, NamedClass, gradeLevel, variant.Format("Classes_GradeLevel_Automatic_Format", 6));
        app.Screenshot("school-year-grade-levels");
    }

    private static void EditTheSubject(AppSession app)
    {
        app.Navigate("Nav.Subjects");
        app.ClickInEntry("Subjects.Grid", SubjectName, app.Variant.Text("Subjects_Overview_Edit_Tooltip"));
        app.WaitForEntry(Form, Category);
    }

    private static void OpenClass(AppSession app, string name)
    {
        app.Navigate("Nav.Classes");
        app.SelectRow("Classes.Grid", name);
        app.Click("Classes.Edit");
    }

    private static void Assign(AppSession app)
    {
        app.Click("Class.AssignSubjects");
        app.CheckEntry("Dialog.SelectItems.List", SubjectName);
        app.ClickDialogButton(app.Variant.Text("Classes_ClassPage_AssignDialog_Primary"));
        app.WaitForEntry(null, SubjectName);
    }

    private static string LevelLabel(AppVariant variant) => variant.Format("Subjects_DetailPage_Layouts_Level_Format", 5);
}
