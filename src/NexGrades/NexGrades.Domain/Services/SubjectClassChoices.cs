namespace NexGrades.Domain.Services;

/// <summary>
/// The classes a subject can be assigned to in bulk, as read by
/// <see cref="SubjectAssignmentService.GetClassesForSubjectAsync"/>.
/// </summary>
/// <param name="HasActiveYear">False when there is no Active school year, so no class can be assigned to.</param>
/// <param name="Classes">
/// The Active class instances of the Active year, in name order; empty without an Active year.
/// </param>
public sealed record SubjectClassChoices(bool HasActiveYear, IReadOnlyList<ClassChoice> Classes);
