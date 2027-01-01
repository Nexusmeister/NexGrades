using System.Globalization;
using NexGrades.App.Localization;
using NexGrades.Domain.Grading;
using NexGrades.Domain.Subjects;

namespace NexGrades.App.Features.Subjects;

/// <summary>
/// Words a <see cref="BucketTemplateIssue"/> for the subject form. Each kind has one whole format string, so a
/// translation can reorder the parts. A row is named by its number in the form (the issue's position plus one), never
/// by its name.
/// </summary>
public static class BucketTemplateIssueText
{
    /// <summary>Formats <paramref name="issue"/> for display.</summary>
    /// <param name="issue">The finding from <see cref="BucketTemplateLayout.Validate"/>.</param>
    /// <param name="textCulture">The culture for the wording; normally the current UI culture.</param>
    /// <param name="formatCulture">The culture for the numbers; normally the current (regional format) culture.</param>
    /// <param name="rowNumber">
    /// The number the row shows, when it differs from the issue's position plus one: a nested layout lists its archived
    /// rows apart.
    /// </param>
    public static string Format(BucketTemplateIssue issue, CultureInfo textCulture, CultureInfo formatCulture, int? rowNumber = null)
    {
        ArgumentNullException.ThrowIfNull(issue);

        rowNumber ??= issue.Position + 1;
        return issue.Kind switch
        {
            BucketTemplateIssueKind.NoActiveTemplate =>
                TextResources.Get("Subjects_DetailPage_Templates_NoActive", textCulture),
            BucketTemplateIssueKind.NameEmpty =>
                string.Format(formatCulture, TextResources.Get("Subjects_DetailPage_Templates_NameEmpty_Format", textCulture), rowNumber),
            BucketTemplateIssueKind.NameTooLong =>
                string.Format(formatCulture, TextResources.Get("Subjects_DetailPage_Templates_NameTooLong_Format", textCulture), rowNumber, BucketTemplateLayout.MaxNameLength),
            BucketTemplateIssueKind.NameDuplicate =>
                string.Format(formatCulture, TextResources.Get("Subjects_DetailPage_Templates_NameDuplicate_Format", textCulture), rowNumber),
            BucketTemplateIssueKind.WeightOutOfRange or BucketTemplateIssueKind.WeightNotWhole =>
                string.Format(formatCulture, TextResources.Get("Subjects_DetailPage_Templates_WeightInvalid_Format", textCulture), rowNumber, BucketTemplateLayout.MinWeight, BucketTemplateLayout.MaxWeight),
            BucketTemplateIssueKind.WeightTotalNotHundred when issue.Position is not null =>
                string.Format(formatCulture, TextResources.Get("Subjects_DetailPage_Templates_GroupTotalNotHundred_Format", textCulture), rowNumber, issue.Value, BucketTemplateLayout.RequiredWeightTotal),
            BucketTemplateIssueKind.WeightTotalNotHundred =>
                string.Format(formatCulture, TextResources.Get("Subjects_DetailPage_Templates_TotalNotHundred_Format", textCulture), issue.Value, BucketTemplateLayout.RequiredWeightTotal),
            BucketTemplateIssueKind.TooDeep =>
                string.Format(formatCulture, TextResources.Get("Subjects_DetailPage_Templates_TooDeep_Format", textCulture), rowNumber, BucketTree.MaxDepth),
            BucketTemplateIssueKind.ActiveUnderArchived =>
                string.Format(formatCulture, TextResources.Get("Subjects_DetailPage_Templates_ActiveUnderArchived_Format", textCulture), rowNumber),
            _ => throw new ArgumentOutOfRangeException(nameof(issue)),
        };
    }

    /// <summary>Words a weight that is not a number at all, with the same text as an invalid weight.</summary>
    /// <param name="position">The 0-based index of the row among the form's rows.</param>
    /// <param name="textCulture">The culture for the wording; normally the current UI culture.</param>
    /// <param name="formatCulture">The culture for the numbers; normally the current (regional format) culture.</param>
    public static string InvalidWeight(int position, CultureInfo textCulture, CultureInfo formatCulture) =>
        string.Format(formatCulture, TextResources.Get("Subjects_DetailPage_Templates_WeightInvalid_Format", textCulture), position + 1, BucketTemplateLayout.MinWeight, BucketTemplateLayout.MaxWeight);
}
