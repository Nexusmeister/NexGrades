namespace NexGrades.Domain.SchoolYears;

/// <summary>
/// Result of <see cref="YearCloseService.GetCloseReadinessAsync(int, CancellationToken)"/>: blocking issues that must be resolved
/// before the year can close, and advisory warnings that are surfaced to the teacher but never block the
/// close.
/// </summary>
/// <param name="BlockingIssues">Problems that must be fixed before the year can close.</param>
/// <param name="Warnings">Advisory findings. They never block the close.</param>
public sealed record CloseReadiness(IReadOnlyList<CloseReadinessIssue> BlockingIssues, IReadOnlyList<CloseReadinessIssue> Warnings)
{
    /// <summary>Whether no blocking issue remains, so <see cref="YearCloseService.CloseAndActivateNextYearAsync"/> may close the year.</summary>
    public bool CanClose => BlockingIssues.Count == 0;
}
