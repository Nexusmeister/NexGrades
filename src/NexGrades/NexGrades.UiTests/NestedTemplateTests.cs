using NexGrades.UiTests.Harness;

namespace NexGrades.UiTests;

/// <summary>Gives a new subject nested grade categories and checks that a class gets them.</summary>
public class NestedTemplateTests
{
    private const string ClassName = "7x-Test";
    private const string SubjectName = "Testkunde";
    private const string Form = "Subject.Buckets.List";

    [UiTheory]
    [UiVariants]
    public void SubjectSubcategories_AreSaved_AndCopiedToTheClass(string theme, string language)
    {
        var variant = new AppVariant(theme, language);
        AppSession.Run("nested-template", variant, onboarding: false, app =>
        {
            CreateClass(app);

            app.Navigate("Nav.Subjects");
            app.Click("Subjects.Add");
            app.Type("Subject.Name", SubjectName);
            app.Type("Subject.ShortCode", "TK");
            DivideTheDefaultCategory(app);

            // Typed categories are not dropped without asking.
            app.Click("Subject.Cancel");
            app.ClickDialogButton(variant.Text("Common_KeepEditing"));
            app.WaitForEntry(Form, Entry(variant, "Oral > Talk", 2));

            app.Click("Subject.Save");
            app.CheckEntry("Dialog.SelectItems.List", ClassName);
            app.ClickDialogButton(variant.Text("Subjects_AssignClasses_Dialog_Primary"));
            app.WaitForRow("Subjects.Grid", SubjectName);

            // The saved template comes back with its levels, and an archived group takes its subcategories along.
            app.ClickInEntry("Subjects.Grid", SubjectName, variant.Text("Subjects_Overview_Edit_Tooltip"));
            ExpectTree(app, Form);
            app.Screenshot("subject-categories-saved");
            app.ClickInEntry(Form, Entry(variant, "Oral", 1), variant.Format("Subjects_DetailPage_Templates_Nested_Archive_A11y_Format", 1, "Oral", 1));
            app.WaitForEntry("Subject.Buckets.ArchivedList", "Oral > Poem");
            app.Screenshot("subject-categories-archived");
            app.Click("Subject.Cancel");
            app.ClickDialogButton(variant.Text("Common_Discard"));
            app.WaitForRow("Subjects.Grid", SubjectName);

            app.Navigate("Nav.Classes");
            app.SelectRow("Classes.Grid", ClassName);
            app.Click("Classes.Edit");
            app.ClickInEntry(null, SubjectName, variant.Text("Classes_ClassPage_Buckets"));
            ExpectTree(app, "Class.Buckets.List");
            app.Screenshot("class-categories-from-template");
        });
    }

    /// <summary>Turns the default category into Oral 40 with Poem 25 and Talk 75, and adds Written 60.</summary>
    private static void DivideTheDefaultCategory(AppSession app)
    {
        var variant = app.Variant;
        var original = variant.Text("Subjects_DetailPage_Templates_DefaultName");
        app.WaitForEntry(Form, original);
        app.Screenshot("subject-categories-flat");
        app.ClickInEntry(Form, original, variant.Format("Subjects_DetailPage_Templates_Row_AddSubcategory_A11y_Format", 1));

        Fill(app, 1, original, 1, parent: null, "Oral", "40");
        Fill(app, 2, Unnamed(variant, 2), 2, "Oral", "Poem", "25");
        app.ClickInEntry(Form, Entry(variant, "Oral", 1), variant.Format("Subjects_DetailPage_Templates_Nested_AddSubcategory_A11y_Format", 1, "Oral", 1));
        Fill(app, 3, Unnamed(variant, 3), 2, "Oral", "Talk", "75");
        app.Click("Subject.Buckets.Add");
        Fill(app, 4, Unnamed(variant, 4), 1, parent: null, "Written", "60");
        app.Screenshot("subject-categories-nested");
    }

    private static void CreateClass(AppSession app)
    {
        app.Navigate("Nav.Classes");
        app.Click("Classes.Add");
        app.Type("Class.Name", ClassName);
        app.Click("Class.Save");
        app.WaitForRow("Classes.Grid", ClassName);
    }

    private static void ExpectTree(AppSession app, string list)
    {
        app.WaitForEntry(list, Entry(app.Variant, "Oral", 1));
        app.WaitForEntry(list, Entry(app.Variant, "Oral > Poem", 2));
        app.WaitForEntry(list, Entry(app.Variant, "Oral > Talk", 2));
        app.WaitForEntry(list, Entry(app.Variant, "Written", 1));
    }

    /// <summary>Names a category and sets its weight. The row is found by what it is called before.</summary>
    private static void Fill(AppSession app, int number, string oldName, int level, string? parent, string name, string weight)
    {
        var oldPath = parent is null ? oldName : $"{parent} > {oldName}";
        var path = parent is null ? name : $"{parent} > {name}";
        var nameBox = app.Variant.Format("Subjects_DetailPage_Templates_Nested_Name_A11y_Format", number, level);
        var weightBox = app.Variant.Format("Subjects_DetailPage_Templates_Nested_Weight_A11y_Format", number, path, level);
        app.TypeInEntry(Form, Entry(app.Variant, oldPath, level), nameBox, name);
        app.TypeInEntry(Form, Entry(app.Variant, path, level), weightBox, weight);
    }

    private static string Unnamed(AppVariant variant, int number) =>
        variant.Format("Subjects_DetailPage_Templates_Row_A11y_Format", number);

    private static string Entry(AppVariant variant, string path, int level) =>
        variant.Format("Subjects_DetailPage_Templates_Nested_Row_A11y_Format", path, level);
}
