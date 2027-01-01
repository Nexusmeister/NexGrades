using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.Pages;

/// <summary>Finding and opening the classes of a school year.</summary>
internal sealed class ClassSteps(AppSession app)
{
    /// <summary>The grade categories of a class's subject, on the page of their own.</summary>
    public const string Categories = "Class.Buckets.List";

    /// <summary>The resource key of the name of a category's weight, with the number of the category.</summary>
    public const string WeightKey = "Subjects_DetailPage_Templates_Row_Weight_Automation_Format";

    private const string Grid = "Classes.Grid";

    private AppVariant Variant => app.Variant;

    /// <summary>The accessible name of a class's row. The cohort keeps the first name of the class.</summary>
    public string Row(string className, string? cohort = null) =>
        Variant.Format("Classes_Overview_Row_A11y_Format", className, cohort ?? className);

    /// <summary>The accessible name of an enrolled student's row on the page of the class.</summary>
    public string StudentRow(SheetStudent student, DateOnly joinedOn) =>
        Variant.Format("Classes_ClassPage_Student_A11y_Format", student.RowName, joinedOn.ToString("d", Variant.FormatCulture));

    /// <summary>The accessible name of the button that changes a student's joined date.</summary>
    public string EditJoinedOn(SheetStudent student) =>
        Variant.Format("Classes_ClassPage_JoinedOn_Edit_Row_A11y_Format", student.RowName);

    /// <summary>Opens an Active class of the year the page shows, which is the Active one at first.</summary>
    public void Open(string className, string? cohort = null)
    {
        app.Navigate("Nav.Classes");
        OpenRow(className, cohort);
    }

    /// <summary>Shows all classes of a school year, also the rolled-forward and archived ones.</summary>
    public void ShowYear(string yearLabel)
    {
        app.Navigate("Nav.Classes");
        app.Choose("Classes.SchoolYear", yearLabel);
        app.WaitForSelection("Classes.SchoolYear", yearLabel);
        app.Toggle("Classes.ShowInactive", on: true);
    }

    /// <summary>Opens a class of a school year, whatever became of the class.</summary>
    public void OpenInYear(string yearLabel, string className, string? cohort = null)
    {
        ShowYear(yearLabel);
        OpenRow(className, cohort);
    }

    private void OpenRow(string className, string? cohort)
    {
        app.SelectRow(Grid, Row(className, cohort));
        app.Click("Classes.Edit");
        app.WaitForValue("Class.Name", className);
    }
}
