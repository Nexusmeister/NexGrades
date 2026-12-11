using NexGrades.Data.Entities;

namespace NexGrades.Domain.Classes;

/// <summary>What the class page needs to explain why a class can or cannot be renamed.</summary>
/// <param name="Status">The status of the class instance; only an Active class can be renamed.</param>
/// <param name="SuccessorName">
/// For a rolled-forward class, the name of its successor in a later school year of the same cohort; otherwise, or when
/// no successor is found, <see langword="null"/>.
/// </param>
public sealed record ClassRenameState(ClassInstanceStatus Status, string? SuccessorName);
