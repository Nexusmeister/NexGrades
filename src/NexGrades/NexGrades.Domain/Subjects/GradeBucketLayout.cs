using System.Globalization;

namespace NexGrades.Domain.Subjects;

/// <summary>
/// The rules for the grade buckets of one subject instance. They are those of <see cref="BucketTemplateLayout"/>
/// (a name, whole percent weights of 1 to 100 on the active buckets, a total of exactly 100), plus one more: the
/// names of the active buckets are unique within the subject instance, compared trimmed and ignoring case, so the
/// grade sheet columns can be told apart. Archived buckets are ignored by that rule. <see cref="GradeBucketService"/>
/// enforces these rules when it saves; the edit page uses <see cref="Validate"/> to show the same findings first.
/// </summary>
public static class GradeBucketLayout
{
    /// <summary>
    /// Checks a layout and returns every finding: those of <see cref="BucketTemplateLayout.Validate"/>, followed by a
    /// <see cref="BucketTemplateIssueKind.NameDuplicate"/> finding for each active bucket whose name equals that of an
    /// earlier active bucket. An empty list means the layout can be saved.
    /// </summary>
    /// <param name="buckets">The whole layout in display order, archived buckets included.</param>
    public static IReadOnlyList<BucketTemplateIssue> Validate(IReadOnlyList<GradeBucketDraft> buckets)
    {
        ArgumentNullException.ThrowIfNull(buckets);

        var issues = new List<BucketTemplateIssue>(BucketTemplateLayout.Validate(
            [.. buckets.Select(b => new BucketTemplateDraft(b.Id, b.Name, b.Weight, b.IsArchived))]));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var position = 0; position < buckets.Count; position++)
        {
            var bucket = buckets[position];
            if (bucket.IsArchived)
            {
                continue;
            }

            var name = bucket.Name?.Trim() ?? string.Empty;
            if (name.Length > 0 && !seen.Add(name))
            {
                issues.Add(new BucketTemplateIssue(BucketTemplateIssueKind.NameDuplicate, position));
            }
        }

        return issues;
    }

    /// <summary>
    /// Words <paramref name="issue"/> as English diagnostic text for an exception message. It names positions,
    /// weights and the subject instance id only, never a bucket name.
    /// </summary>
    /// <param name="issue">The finding.</param>
    /// <param name="subjectInstanceId">The subject instance being edited.</param>
    internal static string Describe(BucketTemplateIssue issue, int subjectInstanceId)
    {
        var subject = string.Create(CultureInfo.InvariantCulture, $"subject instance {subjectInstanceId}");

        return issue.Kind switch
        {
            BucketTemplateIssueKind.NoActiveTemplate => string.Create(CultureInfo.InvariantCulture,
                $"The grade buckets of {subject} must keep at least one active bucket."),
            BucketTemplateIssueKind.NameEmpty => string.Create(CultureInfo.InvariantCulture,
                $"The name of the grade bucket at index {issue.Position} of {subject} must not be empty."),
            BucketTemplateIssueKind.NameTooLong => string.Create(CultureInfo.InvariantCulture,
                $"The name of the grade bucket at index {issue.Position} of {subject} must not exceed {BucketTemplateLayout.MaxNameLength} characters."),
            BucketTemplateIssueKind.NameDuplicate => string.Create(CultureInfo.InvariantCulture,
                $"The name of the grade bucket at index {issue.Position} of {subject} is already used by another active bucket."),
            BucketTemplateIssueKind.WeightOutOfRange => string.Create(CultureInfo.InvariantCulture,
                $"The weight {issue.Value} of the grade bucket at index {issue.Position} of {subject} must be from {BucketTemplateLayout.MinWeight} to {BucketTemplateLayout.MaxWeight}."),
            BucketTemplateIssueKind.WeightNotWhole => string.Create(CultureInfo.InvariantCulture,
                $"The weight {issue.Value} of the grade bucket at index {issue.Position} of {subject} must be a whole number."),
            BucketTemplateIssueKind.WeightTotalNotHundred => string.Create(CultureInfo.InvariantCulture,
                $"The active grade buckets of {subject} have a weight total of {issue.Value}; it must be {BucketTemplateLayout.RequiredWeightTotal}."),
            _ => string.Create(CultureInfo.InvariantCulture, $"The grade buckets of {subject} are invalid ({issue.Kind})."),
        };
    }
}
