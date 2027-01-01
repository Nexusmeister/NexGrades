using System.Globalization;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using NexGrades.App.Localization;
using NexGrades.Domain.Grading;
using NexGrades.Domain.Subjects;

namespace NexGrades.App.Features.Subjects;

/// <summary>
/// One grade category in the subject form (a bucket template) or in a class's category page (a grade bucket). The
/// weight is kept as the typed text, so the form can show what the user entered and word a parse failure itself;
/// <see cref="TryGetWeight"/> reads it. A row can be a subcategory of another one
/// (<see cref="Parent"/>); <see cref="BucketTreeEditor"/> keeps the rows in order and sets what depends on the others.
/// </summary>
public sealed partial class BucketTemplateRow : ObservableObject
{
    private const int IndentPerLevel = 24;

    /// <summary>The stored template, or <see langword="null"/> for a category added in this edit and not saved yet.</summary>
    public int? Id { get; init; }

    /// <summary>The row this one is a subcategory of, or <see langword="null"/> for a top-level category.</summary>
    public BucketTemplateRow? Parent { get; internal set; }

    /// <summary>The level of the category; 1 for a top-level one.</summary>
    public int Depth => Parent is null ? 1 : Parent.Depth + 1;

    /// <summary>The names from the top level down to this category; a category without a name is given by its number.</summary>
    public string Path => Parent is null ? NameOrNumber : Parent.Path + BucketTree.PathSeparator + NameOrNumber;

    /// <summary>The left inset that shows the level of the category; none for a top-level one.</summary>
    public Thickness Indent => new((Depth - 1) * IndentPerLevel, 0, 0, 0);

    /// <summary>The category name, as typed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RestoreAutomationName))]
    [NotifyPropertyChangedFor(nameof(AutomationName))]
    private string _name = string.Empty;

    /// <summary>The weight in percent, as typed in the format culture.</summary>
    [ObservableProperty] private string _weightText = string.Empty;

    /// <summary>
    /// The 1-based position among the listed rows, the active ones first, kept up to date by the view model; 0 until
    /// the row is listed.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutomationName))]
    [NotifyPropertyChangedFor(nameof(NameAutomationName))]
    [NotifyPropertyChangedFor(nameof(WeightAutomationName))]
    [NotifyPropertyChangedFor(nameof(AddSubcategoryAutomationName))]
    [NotifyPropertyChangedFor(nameof(RemoveLevelAutomationName))]
    [NotifyPropertyChangedFor(nameof(MoveUpAutomationName))]
    [NotifyPropertyChangedFor(nameof(MoveDownAutomationName))]
    [NotifyPropertyChangedFor(nameof(ArchiveAutomationName))]
    private int _number;

    /// <summary>
    /// True while the layout has subcategories. The row then shows its number, and its screen reader names say the path
    /// and the level; a flat layout keeps the short names.
    /// </summary>
    [ObservableProperty] private bool _isInNestedLayout;

    /// <summary>
    /// The total of the active subcategories, worded for display; <see langword="null"/> when there are none, so the
    /// category is not a group.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGroup))]
    private string? _groupTotalText;

    /// <summary>True when the level of this group can be removed if nothing forbids it: it has exactly one active subcategory.</summary>
    [ObservableProperty] private bool _hasSingleSubcategory;

    /// <summary>
    /// What the teacher should know about the grades of this category before saving, worded for display: they stay here
    /// after a division, or they count again. <see langword="null"/> when there is nothing to say.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHint))]
    private string? _hint;

    /// <summary>The tooltip of the add-subcategory button; it says why the button is disabled.</summary>
    [ObservableProperty] private string _addSubcategoryToolTip = string.Empty;

    /// <summary>The tooltip of the remove-level button; it says why the button is disabled.</summary>
    [ObservableProperty] private string _removeLevelToolTip = string.Empty;

    /// <summary>The tooltip of the archive button; it says why the button is disabled.</summary>
    [ObservableProperty] private string _archiveToolTip = string.Empty;

    /// <summary>The tooltip of the restore button of an archived row; it says why the button is disabled.</summary>
    [ObservableProperty] private string _restoreToolTip = string.Empty;

    /// <summary>True when the category has active subcategories.</summary>
    public bool IsGroup => GroupTotalText is not null;

    /// <summary>True when <see cref="Hint"/> holds a text to show.</summary>
    public bool HasHint => Hint is not null;

    /// <summary>True when the category was divided in this edit and is a subcategory of the new one since.</summary>
    internal bool IsDivided { get; set; }

    private string NameOrNumber => string.IsNullOrWhiteSpace(Name)
        ? TextResources.Format("Subjects_DetailPage_Templates_Row_A11y_Format", Number)
        : Name;

    /// <summary>
    /// Screen reader name of the row: the category <see cref="Name"/>, or, while it is still blank, the row
    /// <see cref="Number"/>, so a row just added is not nameless. In a nested layout it is the <see cref="Path"/> and the
    /// level.
    /// </summary>
    public string AutomationName => IsInNestedLayout
        ? TextResources.Format("Subjects_DetailPage_Templates_Nested_Row_A11y_Format", Path, Depth)
        : Path;

    /// <summary>
    /// Screen reader name of the name box, with the row <see cref="Number"/>, and with the level in a nested layout. It
    /// leaves the path out, because the box reads its own text anyway and the name would change with every key.
    /// </summary>
    public string NameAutomationName => IsInNestedLayout
        ? TextResources.Format("Subjects_DetailPage_Templates_Nested_Name_A11y_Format", Number, Depth)
        : TextResources.Format("Subjects_DetailPage_Templates_Row_Name_Automation_Format", Number);

    /// <summary>Screen reader name of the weight box, with the row <see cref="Number"/>.</summary>
    public string WeightAutomationName => IsInNestedLayout
        ? TextResources.Format("Subjects_DetailPage_Templates_Nested_Weight_A11y_Format", Number, Path, Depth)
        : TextResources.Format("Subjects_DetailPage_Templates_Row_Weight_Automation_Format", Number);

    /// <summary>Screen reader name of the add-subcategory button, with the row <see cref="Number"/>.</summary>
    public string AddSubcategoryAutomationName => IsInNestedLayout
        ? TextResources.Format("Subjects_DetailPage_Templates_Nested_AddSubcategory_A11y_Format", Number, Path, Depth)
        : TextResources.Format("Subjects_DetailPage_Templates_Row_AddSubcategory_A11y_Format", Number);

    /// <summary>Screen reader name of the remove-level button, which only a row with a subcategory has.</summary>
    public string RemoveLevelAutomationName =>
        TextResources.Format("Subjects_DetailPage_Templates_Nested_RemoveLevel_A11y_Format", Number, Path, Depth);

    /// <summary>Screen reader name of the move-up button, with the row <see cref="Number"/>.</summary>
    public string MoveUpAutomationName => IsInNestedLayout
        ? TextResources.Format("Subjects_DetailPage_Templates_Nested_MoveUp_A11y_Format", Number, Path, Depth)
        : TextResources.Format("Subjects_DetailPage_Templates_Row_MoveUp_Automation_Format", Number);

    /// <summary>Screen reader name of the move-down button, with the row <see cref="Number"/>.</summary>
    public string MoveDownAutomationName => IsInNestedLayout
        ? TextResources.Format("Subjects_DetailPage_Templates_Nested_MoveDown_A11y_Format", Number, Path, Depth)
        : TextResources.Format("Subjects_DetailPage_Templates_Row_MoveDown_Automation_Format", Number);

    /// <summary>Screen reader name of the archive button, with the row <see cref="Number"/>.</summary>
    public string ArchiveAutomationName => IsInNestedLayout
        ? TextResources.Format("Subjects_DetailPage_Templates_Nested_Archive_A11y_Format", Number, Path, Depth)
        : TextResources.Format("Subjects_DetailPage_Templates_Row_Archive_Automation_Format", Number);

    /// <summary>Screen reader name of the restore button of an archived row, with the category <see cref="Path"/>.</summary>
    public string RestoreAutomationName => TextResources.Format("Subjects_DetailPage_Templates_Archived_Restore_Automation_Format", Path);

    /// <summary>
    /// Raises every property that depends on the place of the row in the tree or on the names above it. The editor
    /// calls it after a change of the tree or of a name.
    /// </summary>
    internal void NotifyPlaceChanged()
    {
        OnPropertyChanged(nameof(Depth));
        OnPropertyChanged(nameof(Path));
        OnPropertyChanged(nameof(Indent));
        OnPropertyChanged(nameof(AutomationName));
        OnPropertyChanged(nameof(NameAutomationName));
        OnPropertyChanged(nameof(WeightAutomationName));
        OnPropertyChanged(nameof(AddSubcategoryAutomationName));
        OnPropertyChanged(nameof(RemoveLevelAutomationName));
        OnPropertyChanged(nameof(MoveUpAutomationName));
        OnPropertyChanged(nameof(MoveDownAutomationName));
        OnPropertyChanged(nameof(ArchiveAutomationName));
        OnPropertyChanged(nameof(RestoreAutomationName));
    }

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

    /// <summary>True when the category was already archived when it was loaded; it keeps its archive date on save.</summary>
    public bool WasLoadedArchived { get; init; }

    /// <summary>True when the category had an active subcategory when it was loaded.</summary>
    public bool WasLoadedAsGroup { get; init; }

    /// <summary>True when the category was loaded as archived together with the one it is in.</summary>
    public bool WasLoadedArchivedWithParent { get; init; }

    /// <summary>Creates a row for a loaded grade bucket of a class.</summary>
    /// <param name="bucket">The bucket as the Domain returned it.</param>
    /// <param name="culture">The format culture of the weight text.</param>
    /// <param name="parent">The row of the bucket it is in, or <see langword="null"/> for a top-level one.</param>
    public static BucketTemplateRow FromBucket(GradeBucketDetails bucket, CultureInfo culture, BucketTemplateRow? parent = null)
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
            Parent = parent,
            WasLoadedArchived = bucket.IsArchived,
            WasLoadedAsGroup = bucket.Children?.Any(child => !child.IsArchived) == true,
            WasLoadedArchivedWithParent = bucket.ArchivedWithParent,
        };
    }

    /// <summary>Creates a row for a loaded template of a subject, with its place in the tree.</summary>
    /// <param name="template">The template as the Domain returned it.</param>
    /// <param name="culture">The format culture of the weight text.</param>
    /// <param name="parent">The row of the template it is in, or <see langword="null"/> for a top-level one.</param>
    public static BucketTemplateRow FromTemplate(BucketTemplateDetails template, CultureInfo culture, BucketTemplateRow? parent = null)
    {
        ArgumentNullException.ThrowIfNull(template);

        return new BucketTemplateRow
        {
            Id = template.Id,
            Name = template.Name,
            WeightText = FormatWeight(template.Weight, culture),
            IsArchived = template.IsArchived,
            LoadedWeight = template.Weight,
            Parent = parent,
            WasLoadedArchived = template.IsArchived,
            WasLoadedAsGroup = template.Children?.Any(child => !child.IsArchived) == true,
            WasLoadedArchivedWithParent = template.ArchivedWithParent,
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
    /// <param name="children">The drafts of its subcategories in display order.</param>
    public GradeBucketDraft ToBucketDraft(decimal weight, IReadOnlyList<GradeBucketDraft> children) =>
        new(Id, Name ?? string.Empty, weight, IsArchived, children);
}
