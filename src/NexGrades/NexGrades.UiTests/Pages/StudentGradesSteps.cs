using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.Pages;

/// <summary>What a teacher does and sees on the Grades tab of a student.</summary>
internal sealed class StudentGradesSteps(AppSession app)
{
    private const string List = "Student.Grades.List";

    private AppVariant Variant => app.Variant;

    /// <summary>Goes to the student's grades: students, the student, the Grades tab.</summary>
    public void Open(SheetStudent student, string subject = SheetPlan.SubjectName)
    {
        app.Navigate("Nav.Students");
        app.SelectRow("Students.Grid", SheetPlan.LastName, student.FirstName);
        app.Click("Students.Edit");
        app.SelectTab("Student.Tab.Grades");
        app.WaitForEntry(List, subject);
    }

    /// <summary>Whether the tab offers to add a grade to a category right now.</summary>
    public bool OffersToAdd(string category) => app.OffersInEntry(List, category, Variant.Text("Students_StudentPage_AddGrade"));

    /// <summary>Shows the grades and notes of this school year instead of the Active one.</summary>
    public void ShowYear(string yearLabel)
    {
        app.Choose("Student.SchoolYear", yearLabel);
        app.WaitForSelection("Student.SchoolYear", yearLabel);
    }

    /// <summary>The name of the row of a grade that belongs to no assessment.</summary>
    public string Grade(string token, DateOnly date) =>
        Variant.Format("Students_Grades_Row_A11y_Format", token, date.ToString("d", Variant.FormatCulture));

    /// <summary>The name of the row of a grade of an assessment.</summary>
    public string Grade(string token, DateOnly date, string assessment) =>
        Variant.Format("Students_Grades_Row_Assessment_A11y_Format", token, date.ToString("d", Variant.FormatCulture), assessment);

    /// <summary>The name of a grade's row once the grade is voided.</summary>
    public string Voided(string grade) => Variant.Format("Students_Grades_Row_Voided_A11y_Format", grade);

    /// <summary>Opens the form for a new grade in a category.</summary>
    public void BeginAdd(string category) => app.ClickInEntry(List, category, Variant.Text("Students_StudentPage_AddGrade"));

    /// <summary>Opens the form that changes a grade.</summary>
    public void BeginEdit(string grade) => app.ClickInEntry(List, grade, Variant.Text("Students_StudentPage_EditGrade_Tooltip"));

    public void Void(string grade) => app.ClickInEntry(List, grade, Variant.Text("Students_StudentPage_VoidGrade_Tooltip"));

    public void Restore(string grade) => app.ClickInEntry(List, grade, Variant.Text("Students_StudentPage_RestoreGrade_Tooltip"));

    public void ExpectGrade(string grade) => app.WaitForEntry(List, grade);

    public void ExpectNoGrade(string grade) =>
        Wait.Until($"the grade {grade} to disappear", () => app.Exists(List) && !app.HasEntry(List, grade));

    /// <summary>Waits until an average is shown somewhere on the tab; <see langword="null"/> stands for none.</summary>
    public void ExpectAverage(decimal? average) => app.WaitForText(Variant.Format(
        "Students_StudentPage_Average_Format", average?.ToString("0.00", Variant.FormatCulture) ?? "–"));
}
