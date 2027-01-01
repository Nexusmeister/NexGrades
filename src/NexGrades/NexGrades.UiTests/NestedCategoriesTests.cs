using NexGrades.UiTests.Harness;

namespace NexGrades.UiTests;

/// <summary>Divides a grade category that has grades into subcategories and checks what the averages become.</summary>
public class NestedCategoriesTests
{
    private const string ClassName = "7x-Test";
    private const string SubjectName = "Testkunde";
    private const string FirstName = "Testvorname";
    private const string LastName = "Testnachname";

    private const string Categories = "Class.Buckets.List";
    private const string StudentGrades = "Student.Grades.List";

    [UiTheory]
    [UiVariants]
    public void Subcategories_KeepExistingGrades_AndWeighTheAverage(string theme, string language)
    {
        var variant = new AppVariant(theme, language);
        AppSession.Run("nested-categories", variant, onboarding: false, app =>
        {
            CreateClassSubjectAndStudent(app);

            // The only category of a new subject gets two grades: (2 + 3) / 2 = 2.50.
            var original = variant.Text("Subjects_DetailPage_Templates_DefaultName");
            OpenStudentGrades(app);
            AddGrade(app, original, "2");
            ExpectAverage(app, 2.00m);
            AddGrade(app, original, "3");
            ExpectAverage(app, 2.50m);

            OpenCategories(app);
            DivideCategory(app, original);

            // The saved layout comes back with its levels.
            OpenCategories(app);
            app.WaitForEntry(Categories, Entry(variant, "Oral > Poem > Recital", 3));
            app.WaitForEntry(Categories, Entry(variant, "Written", 1));
            app.Click("Class.Buckets.Cancel");
            app.WaitUntilGone(Categories);

            // Oral = 2.50 * 80 % + 4 * 20 % = 2.80; subject = 2.80 * 40 % + 3 * 60 % = 2.92.
            OpenStudentGrades(app);
            AddGrade(app, "Oral > Poem > Recital", "4");
            ExpectAverage(app, 2.80m);
            AddGrade(app, "Written", "3");
            ExpectAverage(app, 2.50m);
            ExpectAverage(app, 2.92m);
            app.Screenshot("student-nested-categories");

            OpenClass(app);
            app.ClickInEntry(null, SubjectName, variant.Text("Classes_ClassPage_Grades"));
            _ = app.Element("GradeSheet.Grid");
            app.WaitForText(variant.Format(
                "Grades_Cell_AutomationName_Format",
                variant.Format("Grades_Row_StudentName_Format", LastName, FirstName),
                variant.Text("Grades_Column_Average"),
                Number(variant, 2.92m)));
            app.Screenshot("sheet-nested-categories");
        });
    }

    /// <summary>
    /// Turns the only category into Oral 40 (Lessons 80, which is the old category with its grades, and Poem 20 with
    /// Recital 100) and Written 60, and saves.
    /// </summary>
    private static void DivideCategory(AppSession app, string original)
    {
        var variant = app.Variant;
        app.WaitForEntry(Categories, original);
        app.Screenshot("categories-flat");
        app.ClickInEntry(Categories, original, variant.Format("Subjects_DetailPage_Templates_Row_AddSubcategory_A11y_Format", 1));
        app.WaitForText(variant.Text("Subjects_DetailPage_Templates_Divided_Hint"));
        app.Screenshot("categories-divided");

        Fill(app, 1, original, 1, parent: null, "Oral", "40");
        Fill(app, 2, original, 2, "Oral", "Lessons", "80");
        Fill(app, 3, Unnamed(variant, 3), 2, "Oral", "Poem", "20");
        app.ClickInEntry(Categories, Entry(variant, "Oral > Poem", 2), variant.Format("Subjects_DetailPage_Templates_Nested_AddSubcategory_A11y_Format", 3, "Oral > Poem", 2));
        Fill(app, 4, Unnamed(variant, 4), 3, "Oral > Poem", "Recital", "100");
        app.Click("Class.Buckets.Add");
        Fill(app, 5, Unnamed(variant, 5), 1, parent: null, "Written", "60");
        app.Screenshot("categories-nested");
        app.Click("Class.Buckets.Save");
        app.WaitUntilGone(Categories);
    }

    private static void CreateClassSubjectAndStudent(AppSession app)
    {
        app.ClickWithMouse("Nav.Classes");
        app.Click("Classes.Add");
        app.Type("Class.Name", ClassName);
        app.Click("Class.Save");
        app.WaitForRow("Classes.Grid", ClassName);

        app.ClickWithMouse("Nav.Subjects");
        app.Click("Subjects.Add");
        app.Type("Subject.Name", SubjectName);
        app.Type("Subject.ShortCode", "TK");
        app.Click("Subject.Save");
        app.CheckEntry("Dialog.SelectItems.List", ClassName);
        app.ClickDialogButton(app.Variant.Text("Subjects_AssignClasses_Dialog_Primary"));
        app.WaitForRow("Subjects.Grid", SubjectName);

        app.ClickWithMouse("Nav.Students");
        app.Click("Students.Add");
        app.Type("Student.FirstName", FirstName);
        app.Type("Student.LastName", LastName);
        app.Choose("Student.Class", ClassName);
        app.Click("Student.Save");
        app.WaitForRow("Students.Grid", FirstName, LastName, ClassName);
    }

    private static void OpenClass(AppSession app)
    {
        app.ClickWithMouse("Nav.Classes");
        app.SelectRow("Classes.Grid", ClassName);
        app.Click("Classes.Edit");
        app.WaitForEntry(null, SubjectName);
    }

    private static void OpenCategories(AppSession app)
    {
        OpenClass(app);
        app.ClickInEntry(null, SubjectName, app.Variant.Text("Classes_ClassPage_Buckets"));
        _ = app.Element(Categories);
    }

    private static void OpenStudentGrades(AppSession app)
    {
        app.ClickWithMouse("Nav.Students");
        app.SelectRow("Students.Grid", LastName, FirstName);
        app.Click("Students.Edit");
        app.SelectTab("Student.Tab.Grades");
        app.WaitForEntry(StudentGrades, SubjectName);
    }

    /// <summary>Adds a grade with the date the form proposes.</summary>
    private static void AddGrade(AppSession app, string categoryPath, string token)
    {
        app.ClickInEntry(StudentGrades, categoryPath, app.Variant.Text("Students_StudentPage_AddGrade"));
        app.Type("Student.Grade.Value", token);
        app.Click("Student.Grade.Save");
        app.WaitUntilGone("Student.Grade.Save");
    }

    /// <summary>Waits until an average is shown somewhere on the Grades tab.</summary>
    private static void ExpectAverage(AppSession app, decimal average) =>
        app.WaitForText(app.Variant.Format("Students_StudentPage_Average_Format", Number(app.Variant, average)));

    private static string Number(AppVariant variant, decimal value) => value.ToString("0.00", variant.FormatCulture);

    /// <summary>Names a category and sets its weight. The row is found by what it is called before.</summary>
    private static void Fill(AppSession app, int number, string oldName, int level, string? parent, string name, string weight)
    {
        var oldPath = parent is null ? oldName : $"{parent} > {oldName}";
        var path = parent is null ? name : $"{parent} > {name}";
        var nameBox = app.Variant.Format("Subjects_DetailPage_Templates_Nested_Name_A11y_Format", number, level);
        var weightBox = app.Variant.Format("Subjects_DetailPage_Templates_Nested_Weight_A11y_Format", number, path, level);
        app.TypeInEntry(Categories, Entry(app.Variant, oldPath, level), nameBox, name);
        app.TypeInEntry(Categories, Entry(app.Variant, path, level), weightBox, weight);
    }

    private static string Unnamed(AppVariant variant, int number) =>
        variant.Format("Subjects_DetailPage_Templates_Row_A11y_Format", number);

    private static string Entry(AppVariant variant, string path, int level) =>
        variant.Format("Subjects_DetailPage_Templates_Nested_Row_A11y_Format", path, level);
}
