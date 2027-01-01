using System.Globalization;
using NexGrades.Domain.Grading;

namespace NexGrades.Domain.Subjects;

/// <summary>
/// The rules for the grade buckets of one subject instance, which can be nested. They are the shared rules of
/// <see cref="BucketLayoutRules"/> (a name, whole percent weights of 1 to 100 on the active buckets, a total of exactly
/// 100 in each group of siblings, at most <see cref="BucketTree.MaxDepth"/> levels, nothing active in an archived
/// bucket), plus one more: the names of the active siblings are unique, compared trimmed and ignoring case, so the grade
/// sheet columns can be told apart. Archived buckets are ignored by that rule. <see cref="GradeBucketService"/> enforces
/// these rules when it saves; the edit page uses <see cref="Validate"/> to show the same findings first.
/// </summary>
public static class GradeBucketLayout
{
    private const int TopLevel = -1;

    /// <summary>
    /// Checks a layout and returns every finding: those per row from top to bottom, the total of the top level, the
    /// totals of the groups, and then a <see cref="BucketTemplateIssueKind.NameDuplicate"/> finding for each active
    /// bucket whose name equals that of an earlier active sibling. An empty list means the layout can be saved.
    /// </summary>
    /// <param name="buckets">The top-level buckets of the whole layout in display order, archived buckets included.</param>
    public static IReadOnlyList<BucketTemplateIssue> Validate(IReadOnlyList<GradeBucketDraft> buckets)
    {
        ArgumentNullException.ThrowIfNull(buckets);

        var issues = BucketLayoutRules.Validate([.. buckets.Select(ToNode)]);

        var rows = Flatten(buckets);
        var namesByGroup = rows.Select(row => row.ParentPosition ?? TopLevel).Distinct()
            .ToDictionary(group => group, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        for (var position = 0; position < rows.Count; position++)
        {
            var (bucket, group, _) = rows[position];
            if (bucket.IsArchived)
            {
                continue;
            }

            var name = bucket.Name?.Trim() ?? string.Empty;
            if (name.Length > 0 && !namesByGroup[group ?? TopLevel].Add(name))
            {
                issues.Add(new BucketTemplateIssue(BucketTemplateIssueKind.NameDuplicate, position));
            }
        }

        return issues;
    }

    /// <summary>Lists the drafts from top to bottom, a bucket before its children; the index is a finding's position.</summary>
    /// <param name="buckets">The top-level drafts.</param>
    internal static List<BucketLayoutRow<GradeBucketDraft>> Flatten(IReadOnlyList<GradeBucketDraft> buckets) =>
        BucketLayoutRules.Flatten(buckets, draft => draft.Children);

    private static BucketLayoutNode ToNode(GradeBucketDraft draft) =>
        new(draft.Name, draft.Weight, draft.IsArchived, [.. (draft.Children ?? []).Select(ToNode)]);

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
            BucketTemplateIssueKind.WeightTotalNotHundred when issue.Position is { } group => string.Create(CultureInfo.InvariantCulture,
                $"The active subcategories of the grade bucket at index {group} of {subject} have a weight total of {issue.Value}; it must be {BucketTemplateLayout.RequiredWeightTotal}."),
            BucketTemplateIssueKind.WeightTotalNotHundred => string.Create(CultureInfo.InvariantCulture,
                $"The active grade buckets of {subject} have a weight total of {issue.Value}; it must be {BucketTemplateLayout.RequiredWeightTotal}."),
            BucketTemplateIssueKind.TooDeep => string.Create(CultureInfo.InvariantCulture,
                $"The active grade bucket at index {issue.Position} of {subject} is deeper than level {BucketTree.MaxDepth}."),
            BucketTemplateIssueKind.ActiveUnderArchived => string.Create(CultureInfo.InvariantCulture,
                $"The grade bucket at index {issue.Position} of {subject} is active, but the one it is in is archived."),
            _ => string.Create(CultureInfo.InvariantCulture, $"The grade buckets of {subject} are invalid ({issue.Kind})."),
        };
    }
}
