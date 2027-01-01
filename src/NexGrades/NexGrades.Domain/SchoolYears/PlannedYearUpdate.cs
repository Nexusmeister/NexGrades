namespace NexGrades.Domain.SchoolYears;

/// <summary>The result of editing the Planned school year.</summary>
/// <param name="Year">The saved year.</param>
/// <param name="MovedJoinedDates">How many joined dates moved with the year's start date.</param>
public sealed record PlannedYearUpdate(SchoolYearSummary Year, int MovedJoinedDates);
