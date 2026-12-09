namespace NexGrades.Domain.Maintenance;

/// <summary>The outcome of a startup reset together with the reason when it was abandoned.</summary>
/// <param name="Outcome">What the reset did.</param>
/// <param name="AbandonReason">Why it was abandoned; <see langword="null"/> unless <paramref name="Outcome"/> is <see cref="DatabaseResetOutcome.Abandoned"/>.</param>
public sealed record DatabaseResetResult(DatabaseResetOutcome Outcome, DatabaseResetAbandonReason? AbandonReason = null);
