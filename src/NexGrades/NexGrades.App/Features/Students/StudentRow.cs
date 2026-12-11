using NexGrades.App.Localization;

namespace NexGrades.App.Features.Students;

/// <summary>One student of the students overview.</summary>
/// <param name="Id">The student id.</param>
/// <param name="FirstName">The first name.</param>
/// <param name="LastName">The last name.</param>
/// <param name="ClassName">The name of the student's class in the active school year, or empty when the student is not placed in one.</param>
public sealed record StudentRow(int Id, string FirstName, string LastName, string ClassName)
{
    /// <summary>Screen reader name of the row: "Last, First", followed by the class when the student has one.</summary>
    public string AutomationName
    {
        get
        {
            var name = TextResources.Format("Grades_Row_StudentName_Format", LastName, FirstName);
            return ClassName.Length == 0 ? name : TextResources.Format("Students_Overview_Row_Class_A11y_Format", name, ClassName);
        }
    }
}
