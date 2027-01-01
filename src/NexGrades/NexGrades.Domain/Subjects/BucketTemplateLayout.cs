using System.Globalization;

namespace NexGrades.Domain.Subjects;

/// <summary>
/// The rules for a subject's bucket template layout, which can be nested: every template has a name, and the active
/// templates have whole percent weights from 1 to 100 that add up to exactly 100 in every group of siblings. The layout
/// has at most <see cref="Grading.BucketTree.MaxDepth"/> levels, and nothing active is in an archived template.
/// Archived templates keep their name and weight but count for nothing. Unlike a class's buckets
/// (<see cref="GradeBucketLayout"/>), template names need not be unique. <see cref="SubjectService"/> enforces these rules when it saves; the edit form uses
/// <see cref="Validate"/> to show the same findings before saving.
/// </summary>
public static class BucketTemplateLayout
{
    /// <summary>Maximum length of a template's name, after trimming.</summary>
    public const int MaxNameLength = 50;

    /// <summary>Smallest weight, in percent, of an active template.</summary>
    public const decimal MinWeight = 1m;

    /// <summary>Largest weight, in percent, of an active template.</summary>
    public const decimal MaxWeight = 100m;

    /// <summary>The total, in percent, that the weights of the active templates must add up to.</summary>
    public const decimal RequiredWeightTotal = 100m;

    /// <summary>
    /// The layout of a new subject, and of an existing subject that has no templates yet: one active template with
    /// the whole weight.
    /// </summary>
    /// <param name="name">The template's name, in the user's language (e.g. "Noten"); the caller words it.</param>
    public static IReadOnlyList<BucketTemplateDraft> CreateDefault(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return [new BucketTemplateDraft(null, name.Trim(), RequiredWeightTotal, IsArchived: false)];
    }

    /// <summary>Adds up the weights of the active top-level templates; archived templates are left out.</summary>
    public static decimal ActiveWeightTotal(IEnumerable<BucketTemplateDraft> templates)
    {
        ArgumentNullException.ThrowIfNull(templates);
        return templates.Where(t => !t.IsArchived).Sum(t => t.Weight);
    }

    /// <summary>
    /// Checks a layout and returns every finding: first the findings for each row from top to bottom (its name, then
    /// the weight, depth and parent of an active row), then the total of the top level, then the totals of the groups.
    /// A finding's position counts the rows from top to bottom, a template before its children. An empty list means the
    /// layout can be saved.
    /// </summary>
    /// <param name="templates">The top-level templates of the whole layout in display order, archived templates included.</param>
    public static IReadOnlyList<BucketTemplateIssue> Validate(IReadOnlyList<BucketTemplateDraft> templates)
    {
        ArgumentNullException.ThrowIfNull(templates);

        return BucketLayoutRules.Validate([.. templates.Select(ToNode)]);
    }

    /// <summary>Lists the drafts from top to bottom, a template before its children; the index is a finding's position.</summary>
    /// <param name="templates">The top-level drafts.</param>
    internal static List<BucketLayoutRow<BucketTemplateDraft>> Flatten(IReadOnlyList<BucketTemplateDraft> templates) =>
        BucketLayoutRules.Flatten(templates, draft => draft.Children);

    private static BucketLayoutNode ToNode(BucketTemplateDraft draft) =>
        new(draft.Name, draft.Weight, draft.IsArchived, [.. (draft.Children ?? []).Select(ToNode)]);

    /// <summary>Names a layout in an exception message: the subject, after the grade level unless it is the default layout.</summary>
    /// <param name="subjectId">The subject being edited, or <see langword="null"/> for a new subject.</param>
    /// <param name="gradeLevel">The grade level of the layout, or <see langword="null"/> for the default layout.</param>
    internal static string DescribeOwner(int? subjectId, int? gradeLevel)
    {
        var subject = subjectId is { } id
            ? string.Create(CultureInfo.InvariantCulture, $"subject {id}")
            : "the new subject";

        return gradeLevel is { } level
            ? string.Create(CultureInfo.InvariantCulture, $"grade level {level} of {subject}")
            : subject;
    }

    /// <summary>
    /// Words <paramref name="issue"/> as English diagnostic text for an exception message. It names positions,
    /// weights and the subject id only, never a template name.
    /// </summary>
    /// <param name="issue">The finding.</param>
    /// <param name="subjectId">The subject being edited, or <see langword="null"/> for a new subject.</param>
    /// <param name="gradeLevel">The grade level of the layout, or <see langword="null"/> for the default layout.</param>
    internal static string Describe(BucketTemplateIssue issue, int? subjectId, int? gradeLevel = null)
    {
        var subject = DescribeOwner(subjectId, gradeLevel);

        return issue.Kind switch
        {
            BucketTemplateIssueKind.NoActiveTemplate => string.Create(CultureInfo.InvariantCulture,
                $"The bucket templates of {subject} must keep at least one active template."),
            BucketTemplateIssueKind.NameEmpty => string.Create(CultureInfo.InvariantCulture,
                $"The name of the bucket template at index {issue.Position} of {subject} must not be empty."),
            BucketTemplateIssueKind.NameTooLong => string.Create(CultureInfo.InvariantCulture,
                $"The name of the bucket template at index {issue.Position} of {subject} must not exceed {MaxNameLength} characters."),
            BucketTemplateIssueKind.WeightOutOfRange => string.Create(CultureInfo.InvariantCulture,
                $"The weight {issue.Value} of the bucket template at index {issue.Position} of {subject} must be from {MinWeight} to {MaxWeight}."),
            BucketTemplateIssueKind.WeightNotWhole => string.Create(CultureInfo.InvariantCulture,
                $"The weight {issue.Value} of the bucket template at index {issue.Position} of {subject} must be a whole number."),
            BucketTemplateIssueKind.WeightTotalNotHundred when issue.Position is { } group => string.Create(CultureInfo.InvariantCulture,
                $"The active subcategories of the bucket template at index {group} of {subject} have a weight total of {issue.Value}; it must be {RequiredWeightTotal}."),
            BucketTemplateIssueKind.TooDeep => string.Create(CultureInfo.InvariantCulture,
                $"The active bucket template at index {issue.Position} of {subject} is deeper than level {Grading.BucketTree.MaxDepth}."),
            BucketTemplateIssueKind.ActiveUnderArchived => string.Create(CultureInfo.InvariantCulture,
                $"The bucket template at index {issue.Position} of {subject} is active, but the one it is in is archived."),
            BucketTemplateIssueKind.WeightTotalNotHundred => string.Create(CultureInfo.InvariantCulture,
                $"The active bucket templates of {subject} have a weight total of {issue.Value}; it must be {RequiredWeightTotal}."),
            _ => string.Create(CultureInfo.InvariantCulture, $"The bucket templates of {subject} are invalid ({issue.Kind})."),
        };
    }
}
