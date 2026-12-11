namespace NexGrades.App.Features.Classes;

/// <summary>A subject taught to the class, as listed on the class page with its grade, export and unassign actions.</summary>
/// <param name="SubjectInstanceId">The subject instance's id.</param>
/// <param name="SubjectName">The subject's name.</param>
/// <param name="CanUnassign">
/// Whether the subject can be unassigned from the class: the class and its year are Active and the subject has no
/// grades, assessments or final grades. The Unassign action is shown only while this is true.
/// </param>
public sealed record SubjectInstanceRow(int SubjectInstanceId, string SubjectName, bool CanUnassign)
{
    /// <summary>Screen reader name of the row: the subject name, never the record's text.</summary>
    public string AutomationName => SubjectName;
}
