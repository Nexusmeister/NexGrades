using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using NexGrades.App.Localization;
using NexGrades.Domain.Subjects;

namespace NexGrades.App.Features.Subjects;

/// <summary>
/// One grade category in the subject form (a bucket template) or in a class's category page (a grade bucket). The
/// weight is kept as the typed text, so the form can show what the user entered and word a parse failure itself;
/// <see cref="TryGetWeight"/> reads it.
/// </summary>
public sealed partial class BucketTemplateRow : ObservableObject
{
    /// <summary>The stored template, or <see langword="null"/> for a category added in this edit and not saved yet.</summary>
    public int? Id { get; init; }

    /// <summary>The category name, as typed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RestoreAutomationName))]
    [NotifyPropertyChangedFor(nameof(AutomationName))]
    private string _name = string.Empty;

    /// <summary>The weight in percent, as typed in the format culture.</summary>
    [ObservableProperty] private string _weightText = string.Empty;

    /// <summary>The 1-based position in the active list, kept up to date by the view model; 0 until the row is listed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutomationName))]
    [NotifyPropertyChangedFor(nameof(NameAutomationName))]
    [NotifyPropertyChangedFor(nameof(WeightAutomationName))]
    [NotifyPropertyChangedFor(nameof(MoveUpAutomationName))]
    [NotifyPropertyChangedFor(nameof(MoveDownAutomationName))]
    [NotifyPropertyChangedFor(nameof(ArchiveAutomationName))]
    private int _number;

    /// <summary>
    /// Screen reader name of the row: the category <see cref="Name"/>, or, while it is still blank, the row
    /// <see cref="Number"/>, so a row just added is not nameless.
    /// </summary>
    public string AutomationName => string.IsNullOrWhiteSpace(Name)
        ? TextResources.Format("Subjects_DetailPage_Templates_Row_A11y_Format", Number)
        : Name;

    /// <summary>Screen reader name of the name box, with the row <see cref="Number"/>.</summary>
    public string NameAutomationName => TextResources.Format("Subjects_DetailPage_Templates_Row_Name_Automation_Format", Number);

    /// <summary>Screen reader name of the weight box, with the row <see cref="Number"/>.</summary>
    public string WeightAutomationName => TextResources.Format("Subjects_DetailPage_Templates_Row_Weight_Automation_Format", Number);

    /// <summary>Screen reader name of the move-up button, with the row <see cref="Number"/>.</summary>
    public string MoveUpAutomationName => TextResources.Format("Subjects_DetailPage_Templates_Row_MoveUp_Automation_Format", Number);

    /// <summary>Screen reader name of the move-down button, with the row <see cref="Number"/>.</summary>
    public string MoveDownAutomationName => TextResources.Format("Subjects_DetailPage_Templates_Row_MoveDown_Automation_Format", Number);

    /// <summary>Screen reader name of the archive button, with the row <see cref="Number"/>.</summary>
    public string ArchiveAutomationName => TextResources.Format("Subjects_DetailPage_Templates_Row_Archive_Automation_Format", Number);

    /// <summary>Screen reader name of the restore button of an archived row, with the category <see cref="Name"/>.</summary>
    public string RestoreAutomationName => TextResources.Format("Subjects_DetailPage_Templates_Archived_Restore_Automation_Format", Name);

    /// <summary>
    /// True while the category is in the archived list. An archived category is read-only in the form and can only be
    /// restored.
    /// </summary>
    public bool IsArchived { get; set; }

    /// <summary>
    /// The weight the row was created from (loaded, or the default layout), or <see langword="null"/> for a row added
    /// in the form. An archived row is read-only, so when its typed weight cannot be read this weight is saved instead.
    /// </summary>
    public decimal? LoadedWeight { get; init; }

    /// <summary>
    /// True when the category is a grade bucket that already has grades or assessments, so it cannot be archived.
    /// Always false for a template or a category added in the form.
    /// </summary>
    public bool HasGradeRecords { get; init; }

    /// <summary>Creates a row for a loaded grade bucket of a class.</summary>
    /// <param name="bucket">The bucket as the Domain returned it.</param>
    /// <param name="culture">The format culture of the weight text.</param>
    public static BucketTemplateRow FromBucket(GradeBucketDetails bucket, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(bucket);

        return new BucketTemplateRow
        {
            Id = bucket.Id,
            Name = bucket.Name,
            WeightText = FormatWeight(bucket.Weight, culture),
            IsArchived = bucket.IsArchived,
            LoadedWeight = bucket.Weight,
            HasGradeRecords = bucket.HasGradeRecords,
        };
    }

    /// <summary>Creates a row for a loaded or default template.</summary>
    /// <param name="draft">The template as the Domain returned it.</param>
    /// <param name="culture">The format culture of the weight text.</param>
    public static BucketTemplateRow FromDraft(BucketTemplateDraft draft, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(draft);

        // A whole weight is shown without decimals; a non-whole one (stored before the whole-percent rule) is shown
        // exactly, never rounded, so the user sees what the validation complains about.
        return new BucketTemplateRow
        {
            Id = draft.Id,
            Name = draft.Name,
            WeightText = FormatWeight(draft.Weight, culture),
            IsArchived = draft.IsArchived,
            LoadedWeight = draft.Weight,
        };
    }

    /// <summary>Resets <see cref="WeightText"/> to <see cref="LoadedWeight"/>, shown as when the row was loaded.</summary>
    /// <param name="culture">The format culture of the weight text.</param>
    public void ResetWeightText(CultureInfo culture)
    {
        if (LoadedWeight is { } weight)
        {
            WeightText = FormatWeight(weight, culture);
        }
    }

    private static string FormatWeight(decimal weight, CultureInfo culture)
    {
        var whole = decimal.Truncate(weight);
        return (weight == whole ? whole : weight).ToString(culture);
    }

    /// <summary>Reads <see cref="WeightText"/> as a number in <paramref name="culture"/>.</summary>
    /// <param name="culture">The format culture the text was typed in.</param>
    /// <param name="weight">The weight, when the text is a number.</param>
    /// <returns><see langword="true"/> when the text is a number; whether it is a valid weight is the Domain's rule.</returns>
    public bool TryGetWeight(CultureInfo culture, out decimal weight) =>
        decimal.TryParse(WeightText?.Trim(), NumberStyles.Number & ~NumberStyles.AllowThousands, culture, out weight);

    /// <summary>The row as the Domain takes it, with <paramref name="weight"/> as the parsed weight.</summary>
    /// <param name="weight">The weight to send.</param>
    public BucketTemplateDraft ToDraft(decimal weight) => new(Id, Name ?? string.Empty, weight, IsArchived);

    /// <summary>The row as the Domain takes it for a class's grade buckets, with <paramref name="weight"/> as the parsed weight.</summary>
    /// <param name="weight">The weight to send.</param>
    public GradeBucketDraft ToBucketDraft(decimal weight) => new(Id, Name ?? string.Empty, weight, IsArchived);
}
