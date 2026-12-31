namespace NexGrades.UiTests.Seeding;

/// <summary>A student of a <see cref="SheetPlan"/>.</summary>
/// <param name="FirstName">The first name; the last name is <see cref="SheetPlan.LastName"/>.</param>
/// <param name="Grades">
/// One grade per assessment, separated by spaces, first the written and then the oral ones, with <c>.</c> for none.
/// </param>
/// <param name="IsExempt">Whether the student is exempt from the subject. The grades were given before that.</param>
internal sealed record SheetStudent(string FirstName, string Grades = "", bool IsExempt = false)
{
    /// <summary>The name of the student's row on the grade sheet.</summary>
    public string RowName => $"{SheetPlan.LastName}, {FirstName}";
}
