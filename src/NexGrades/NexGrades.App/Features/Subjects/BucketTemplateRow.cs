using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using NexGrades.Domain.Services;

namespace NexGrades.App.Features.Subjects;

/// <summary>
/// One grade category (bucket template) in the subject form. The weight is kept as the typed text, so the form can
/// show what the user entered and word a parse failure itself; <see cref="TryGetWeight"/> reads it.
/// </summary>
public sealed partial class BucketTemplateRow : ObservableObject
{
    /// <summary>The stored template, or <see langword="null"/> for a category added in this edit and not saved yet.</summary>
    public int? Id { get; init; }

    /// <summary>The category name, as typed.</summary>
    [ObservableProperty] private string _name = string.Empty;

    /// <summary>The weight in percent, as typed in the format culture.</summary>
    [ObservableProperty] private string _weightText = string.Empty;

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

    /// <summary>Creates a row for a loaded or default template.</summary>
    /// <param name="draft">The template as the Domain returned it.</param>
    /// <param name="culture">The format culture of the weight text.</param>
    public static BucketTemplateRow FromDraft(BucketTemplateDraft draft, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(draft);

        // A whole weight is shown without decimals; a non-whole one (stored before the whole-percent rule) is shown
        // exactly, never rounded, so the user sees what the validation complains about.
        var whole = decimal.Truncate(draft.Weight);
        return new BucketTemplateRow
        {
            Id = draft.Id,
            Name = draft.Name,
            WeightText = (draft.Weight == whole ? whole : draft.Weight).ToString(culture),
            IsArchived = draft.IsArchived,
            LoadedWeight = draft.Weight,
        };
    }

    /// <summary>Reads <see cref="WeightText"/> as a number in <paramref name="culture"/>.</summary>
    /// <param name="culture">The format culture the text was typed in.</param>
    /// <param name="weight">The weight, when the text is a number.</param>
    /// <returns><see langword="true"/> when the text is a number; whether it is a valid weight is the Domain's rule.</returns>
    public bool TryGetWeight(CultureInfo culture, out decimal weight) =>
        decimal.TryParse(WeightText?.Trim(), NumberStyles.Number, culture, out weight);

    /// <summary>The row as the Domain takes it, with <paramref name="weight"/> as the parsed weight.</summary>
    /// <param name="weight">The weight to send.</param>
    public BucketTemplateDraft ToDraft(decimal weight) => new(Id, Name ?? string.Empty, weight, IsArchived);
}
