namespace NexGrades.App.Features.Grades;

/// <summary>Grade details the user typed that are not saved yet.</summary>
/// <param name="Date">The date, or null when the field is empty.</param>
/// <param name="Label">The label as typed.</param>
/// <param name="Comment">The comment as typed.</param>
internal sealed record UnsavedGradeDetails(DateTime? Date, string Label, string Comment);
