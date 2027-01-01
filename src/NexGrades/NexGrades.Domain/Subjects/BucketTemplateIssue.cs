namespace NexGrades.Domain.Subjects;

/// <summary>
/// One finding of <see cref="BucketTemplateLayout.Validate"/> or <see cref="GradeBucketLayout.Validate"/>. It is structured so the UI can word it itself, and it
/// never carries a template name.
/// </summary>
/// <param name="Kind">What was found.</param>
/// <param name="Position">
/// The 0-based index of the offending row in the validated layout, read from top to bottom with a category before its
/// subcategories. It is <see langword="null"/> for a finding about the whole top level
/// (<see cref="BucketTemplateIssueKind.NoActiveTemplate"/>, <see cref="BucketTemplateIssueKind.WeightTotalNotHundred"/>).
/// For the total of a group's subcategories it is the position of the group.
/// </param>
/// <param name="Value">
/// The offending weight for a weight finding on one row, or the active weight total for
/// <see cref="BucketTemplateIssueKind.WeightTotalNotHundred"/>; otherwise <see langword="null"/>.
/// </param>
public sealed record BucketTemplateIssue(BucketTemplateIssueKind Kind, int? Position = null, decimal? Value = null);
