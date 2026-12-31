namespace NexGrades.UiTests.Seeding;

/// <summary>A student of a <see cref="SheetPlan"/>.</summary>
/// <param name="FirstName">The first name; the last name is <see cref="SheetPlan.LastName"/>.</param>
/// <param name="Grades">
/// One grade per assessment, separated by spaces, first the written and then the oral ones, with <c>.</c> for none.
/// </param>
/// <param name="IsExempt">Whether the student is exempt from the subject. The grades were given before that.</param>
/// <param name="JoinedWith">The assessment on whose day the student joined; the first day of the year when omitted.</param>
/// <param name="LeftWith">The assessment on whose day the student left, if so.</param>
internal sealed record SheetStudent(
    string FirstName, string Grades = "", bool IsExempt = false, string? JoinedWith = null, string? LeftWith = null)
{
    /// <summary>The name of the student's row on the grade sheet.</summary>
    public string RowName => $"{SheetPlan.LastName}, {FirstName}";
}
