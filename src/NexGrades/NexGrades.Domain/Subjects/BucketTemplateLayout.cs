using System.Globalization;

namespace NexGrades.Domain.Subjects;

/// <summary>
/// The rules for a subject's bucket template layout: every template has a name, and the active templates have whole
/// percent weights from 1 to 100 that add up to exactly 100. Archived templates keep their name and weight but count
/// for nothing. <see cref="SubjectService"/> enforces these rules when it saves; the edit form uses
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

    /// <summary>Adds up the weights of the active templates; archived templates are left out.</summary>
    public static decimal ActiveWeightTotal(IEnumerable<BucketTemplateDraft> templates)
    {
        ArgumentNullException.ThrowIfNull(templates);
        return templates.Where(t => !t.IsArchived).Sum(t => t.Weight);
    }

    /// <summary>
    /// Checks a layout and returns every finding: first the findings for each row in list order (its name, then the
    /// weight of an active row), then the finding for the layout as a whole. An empty list means the layout can be
    /// saved.
    /// </summary>
    /// <param name="templates">The whole layout in display order, archived templates included.</param>
    public static IReadOnlyList<BucketTemplateIssue> Validate(IReadOnlyList<BucketTemplateDraft> templates)
    {
        ArgumentNullException.ThrowIfNull(templates);

        var issues = new List<BucketTemplateIssue>();
        for (var position = 0; position < templates.Count; position++)
        {
            var template = templates[position];
            var nameLength = template.Name?.Trim().Length ?? 0;
            if (nameLength == 0)
            {
                issues.Add(new BucketTemplateIssue(BucketTemplateIssueKind.NameEmpty, position));
            }
            else if (nameLength > MaxNameLength)
            {
                issues.Add(new BucketTemplateIssue(BucketTemplateIssueKind.NameTooLong, position));
            }

            if (template.IsArchived)
            {
                continue;
            }

            if (template.Weight != decimal.Truncate(template.Weight))
            {
                issues.Add(new BucketTemplateIssue(BucketTemplateIssueKind.WeightNotWhole, position, template.Weight));
            }
            else if (template.Weight is < MinWeight or > MaxWeight)
            {
                issues.Add(new BucketTemplateIssue(BucketTemplateIssueKind.WeightOutOfRange, position, template.Weight));
            }
        }

        if (!templates.Any(t => !t.IsArchived))
        {
            issues.Add(new BucketTemplateIssue(BucketTemplateIssueKind.NoActiveTemplate));
            return issues;
        }

        var total = ActiveWeightTotal(templates);
        if (total != RequiredWeightTotal)
        {
            issues.Add(new BucketTemplateIssue(BucketTemplateIssueKind.WeightTotalNotHundred, Value: total));
        }

        return issues;
    }

    /// <summary>
    /// Words <paramref name="issue"/> as English diagnostic text for an exception message. It names positions,
    /// weights and the subject id only, never a template name.
    /// </summary>
    /// <param name="issue">The finding.</param>
    /// <param name="subjectId">The subject being edited, or <see langword="null"/> for a new subject.</param>
    internal static string Describe(BucketTemplateIssue issue, int? subjectId)
    {
        var subject = subjectId is { } id
            ? string.Create(CultureInfo.InvariantCulture, $"subject {id}")
            : "the new subject";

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
            BucketTemplateIssueKind.WeightTotalNotHundred => string.Create(CultureInfo.InvariantCulture,
                $"The active bucket templates of {subject} have a weight total of {issue.Value}; it must be {RequiredWeightTotal}."),
            _ => string.Create(CultureInfo.InvariantCulture, $"The bucket templates of {subject} are invalid ({issue.Kind})."),
        };
    }
}
