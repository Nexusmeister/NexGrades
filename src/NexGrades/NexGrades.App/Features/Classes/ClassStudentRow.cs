using NexGrades.App.Localization;

namespace NexGrades.App.Features.Classes;

/// <summary>A student on a class roster; <paramref name="Period"/> is pre-formatted for the current UI culture.</summary>
/// <param name="StudentId">The student's id.</param>
/// <param name="FullName">The name as shown in the roster, e.g. "Last, First".</param>
/// <param name="Period">The enrollment period as text, for example a join date or a join and leave date.</param>
/// <param name="JoinedOn">The raw first day of the enrollment, to start editing it.</param>
/// <param name="LatestJoinedOn">
/// The last date the joined date can be moved to: the day before the student left, or the end of the school year
/// for a student who is still enrolled.
/// </param>
public sealed record ClassStudentRow(
    int StudentId, string FullName, string Period, DateTime JoinedOn, DateTime LatestJoinedOn)
{
    /// <summary>Screen reader name of the row: the student's name and the enrollment period.</summary>
    public string AutomationName => TextResources.Format("Classes_ClassPage_Student_A11y_Format", FullName, Period);

    /// <summary>Screen reader name of the row's edit-joined-date button, which names the student.</summary>
    public string EditJoinedOnAutomationName => TextResources.Format("Classes_ClassPage_JoinedOn_Edit_Row_A11y_Format", FullName);
}
