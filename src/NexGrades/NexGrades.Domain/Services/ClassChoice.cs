namespace NexGrades.Domain.Services;

/// <summary>
/// One class instance that a subject can be assigned to, as listed in <see cref="SubjectClassChoices.Classes"/>.
/// </summary>
/// <param name="ClassInstanceId">The Active class instance of the Active school year.</param>
/// <param name="Name">The class's name in the Active year.</param>
/// <param name="IsAssigned">
/// True when the subject is currently assigned to the class. An unassigned row counts as not assigned; assigning the
/// subject again restores that row.
/// </param>
public sealed record ClassChoice(int ClassInstanceId, string Name, bool IsAssigned);
