using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NexGrades.App.Localization;
using NexGrades.Domain.Grading;
using NexGrades.Domain.Subjects;

namespace NexGrades.App.Features.Subjects;

/// <summary>
/// The rows of a nested layout of grade categories while it is edited: their order, their levels, the commands that
/// change them, and the live check. It knows nothing about loading, saving or the year lock; the view model of the page
/// does, and sets <see cref="IsWritable"/>. It edits a class's grade buckets or a subject's bucket templates; the two
/// differ in what they check (<see cref="GradeBucketLayout"/> or <see cref="BucketTemplateLayout"/>).
/// </summary>
/// <remarks>
/// The active rows are one list from top to bottom, a category before its subcategories, and each row knows the one it
/// is in (<see cref="BucketTemplateRow.Parent"/>). The archived rows are a second list, shown below. A change of
/// <see cref="IsWritable"/> never touches a row.
/// </remarks>
/// <param name="editsTemplates">
/// True for the templates of a subject: their names need not be unique, and an archived template keeps a typed weight.
/// </param>
public sealed partial class BucketTreeEditor(bool editsTemplates = false) : ObservableObject
{
    private readonly bool _editsTemplates = editsTemplates;

    /// <summary>Longest category name; for the text box's <c>MaxLength</c>.</summary>
    public int MaxNameLength { get; } = BucketTemplateLayout.MaxNameLength;

    /// <summary>The active categories from top to bottom, a category before its subcategories.</summary>
    public ObservableCollection<BucketTemplateRow> Rows { get; } = [];

    /// <summary>The archived categories. They are read-only and can only be restored.</summary>
    public ObservableCollection<BucketTemplateRow> ArchivedRows { get; } = [];

    /// <summary>True when there are archived categories to show.</summary>
    public bool HasArchivedRows => ArchivedRows.Count > 0;

    /// <summary>True when an active category is in another one.</summary>
    [ObservableProperty] private bool _isNested;

    /// <summary>Whether the rows may be changed; every command is disabled otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReadOnly))]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddSubcategoryCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveLevelCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveDownCommand))]
    [NotifyCanExecuteChangedFor(nameof(ArchiveCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    private bool _isWritable;

    /// <summary>The sum of the top-level weights that can be read, worded for display.</summary>
    [ObservableProperty] private string _weightTotalText = string.Empty;

    /// <summary>The first problem with the categories, worded for display; <see langword="null"/> when they can be saved.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIssue))]
    private string? _issueText;

    /// <summary>True while the rows cannot be changed, for the text boxes.</summary>
    public bool IsReadOnly => !IsWritable;

    /// <summary>True when <see cref="IssueText"/> holds a problem to show.</summary>
    public bool HasIssue => IssueText is not null;

    // Loading and building

    /// <summary>Replaces all rows with those of <paramref name="buckets"/>.</summary>
    /// <param name="buckets">The top-level categories as the Domain returned them, archived ones included.</param>
    public void Load(IReadOnlyList<GradeBucketDetails> buckets)
    {
        ArgumentNullException.ThrowIfNull(buckets);

        Clear();
        AddLoaded(buckets, parent: null);
        OnRowsChanged();
    }

    /// <summary>Replaces all rows with those of <paramref name="templates"/>.</summary>
    /// <param name="templates">The top-level templates as the Domain returned them, archived ones included.</param>
    public void LoadTemplates(IReadOnlyList<BucketTemplateDetails> templates)
    {
        ArgumentNullException.ThrowIfNull(templates);

        Clear();
        AddLoaded(templates, parent: null);
        OnRowsChanged();
    }

    /// <summary>
    /// Replaces all rows with a copy of the active rows of <paramref name="source"/>, as typed there. The copies are new
    /// categories, so the layout that is copied from does not change with them.
    /// </summary>
    /// <param name="source">The layout to copy.</param>
    public void LoadCopy(BucketTreeEditor source)
    {
        ArgumentNullException.ThrowIfNull(source);

        Clear();
        var copies = new Dictionary<BucketTemplateRow, BucketTemplateRow>();
        foreach (var row in source.Rows)
        {
            var copy = InsertNew(Rows.Count, row.Parent is null ? null : copies[row.Parent]);
            copy.Name = row.Name;
            copy.WeightText = row.WeightText;
            copies[row] = copy;
        }

        OnRowsChanged();
    }

    private void Clear()
    {
        foreach (var row in AllRows())
        {
            row.PropertyChanged -= OnRowPropertyChanged;
        }

        Rows.Clear();
        ArchivedRows.Clear();
    }

    private void AddLoaded(IReadOnlyList<BucketTemplateDetails> templates, BucketTemplateRow? parent)
    {
        foreach (var template in templates)
        {
            var row = BucketTemplateRow.FromTemplate(template, TextResources.FormatCulture, parent);
            row.PropertyChanged += OnRowPropertyChanged;
            (row.IsArchived ? ArchivedRows : Rows).Add(row);
            AddLoaded(template.Children ?? [], row);
        }
    }

    private void AddLoaded(IReadOnlyList<GradeBucketDetails> buckets, BucketTemplateRow? parent)
    {
        foreach (var bucket in buckets)
        {
            var row = BucketTemplateRow.FromBucket(bucket, TextResources.FormatCulture, parent);
            row.PropertyChanged += OnRowPropertyChanged;
            (row.IsArchived ? ArchivedRows : Rows).Add(row);
            AddLoaded(bucket.Children ?? [], row);
        }
    }

    /// <summary>What a leave guard compares to find unsaved changes: every row with its place in the tree.</summary>
    /// <returns>One entry per row, the active ones first.</returns>
    public IReadOnlyList<BucketRowState> Snapshot()
    {
        var rows = AllRows().ToList();
        return [.. rows.Select(row => new BucketRowState(
            row.Id,
            row.Parent is null ? null : rows.IndexOf(row.Parent),
            (row.Name ?? string.Empty).Trim(),
            (row.WeightText ?? string.Empty).Trim(),
            row.IsArchived))];
    }

    /// <summary>
    /// Builds the layout for the Domain: in every group the active categories first, then the archived ones.
    /// <see langword="null"/> when an active weight is not a number; <see cref="IssueText"/> then says so.
    /// </summary>
    /// <returns>The top-level drafts.</returns>
    public IReadOnlyList<GradeBucketDraft>? TryBuildDrafts() =>
        FindUnreadableWeight() is null ? BuildDrafts(parent: null, []) : null;

    /// <summary><see cref="TryBuildDrafts"/> as the drafts of a subject's templates.</summary>
    /// <returns>The top-level drafts, or <see langword="null"/> when an active weight is not a number.</returns>
    public IReadOnlyList<BucketTemplateDraft>? TryBuildTemplateDrafts() =>
        TryBuildDrafts() is { } drafts ? ToTemplateDrafts(drafts) : null;

    private static List<BucketTemplateDraft> ToTemplateDrafts(IReadOnlyList<GradeBucketDraft> drafts) =>
        [.. drafts.Select(d => new BucketTemplateDraft(d.Id, d.Name, d.Weight, d.IsArchived, ToTemplateDrafts(d.Children ?? [])))];

    /// <summary>Builds the drafts below <paramref name="parent"/> and lists their rows in <paramref name="order"/>, as a finding counts them.</summary>
    private List<GradeBucketDraft> BuildDrafts(BucketTemplateRow? parent, List<BucketTemplateRow> order)
    {
        var drafts = new List<GradeBucketDraft>();
        foreach (var row in AllRows().Where(r => r.Parent == parent))
        {
            order.Add(row);

            // An archived row is read-only; if its weight text cannot be read, the weight it was loaded with is kept.
            var weight = row.TryGetWeight(TextResources.FormatCulture, out var typed) ? typed : row.LoadedWeight ?? 0m;
            drafts.Add(row.ToBucketDraft(weight, BuildDrafts(row, order)));
        }

        return drafts;
    }

    private IEnumerable<BucketTemplateRow> AllRows() => Rows.Concat(ArchivedRows);

    private BucketTemplateRow? FindUnreadableWeight() =>
        Rows.FirstOrDefault(row => !row.TryGetWeight(TextResources.FormatCulture, out _));

    // Adding

    private bool CanAdd() => IsWritable;

    /// <summary>Appends a new, empty top-level category at the end of the active list.</summary>
    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void Add()
    {
        if (!CanAdd())
        {
            return;
        }

        InsertNew(Rows.Count, parent: null);
        OnRowsChanged();
    }

    private bool CanAddSubcategory(BucketTemplateRow? row) =>
        IsWritable && IsActiveRow(row) && row.Depth < BucketTree.MaxDepth;

    /// <summary>
    /// Adds an empty subcategory to a category. Grades are recorded in categories without subcategories only, so a
    /// category that has grades is divided instead: a new one takes its place, name and weight, and it becomes the first
    /// subcategory with the whole weight, next to an empty second one. No grade moves.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanAddSubcategory))]
    private void AddSubcategory(BucketTemplateRow? row)
    {
        if (!CanAddSubcategory(row))
        {
            return;
        }

        var group = row!;
        if (group.HasGradeRecords && !HasActiveChild(group))
        {
            var place = InsertNew(Rows.IndexOf(group), group.Parent);
            place.Name = group.Name;
            place.WeightText = group.WeightText;
            group.Parent = place;
            group.WeightText = BucketTemplateLayout.RequiredWeightTotal.ToString(TextResources.FormatCulture);
            group.IsDivided = true;
            group = place;
        }

        InsertNew(EndOfSubtree(group), group);
        OnRowsChanged();
    }

    private BucketTemplateRow InsertNew(int index, BucketTemplateRow? parent)
    {
        var row = new BucketTemplateRow { Parent = parent };
        row.PropertyChanged += OnRowPropertyChanged;
        Rows.Insert(index, row);
        return row;
    }

    // Removing a level

    private bool CanRemoveLevel(BucketTemplateRow? row) =>
        IsWritable
        && IsActiveRow(row)
        && ActiveChildren(row).Count() == 1
        && !row.HasGradeRecords
        && CanBecomeReadOnly(row);

    /// <summary>
    /// Undoes a division: the only active subcategory of a group takes the group's place and weight. A saved group is
    /// archived, a new one is dropped. A group with grades of its own can never be archived, so its level stays.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRemoveLevel))]
    private void RemoveLevel(BucketTemplateRow? row)
    {
        if (!CanRemoveLevel(row))
        {
            return;
        }

        var child = ActiveChildren(row!).Single();
        child.Parent = row!.Parent;
        child.WeightText = row.WeightText;
        child.IsDivided = false;
        TakeOut(row);
        OnRowsChanged();
    }

    // Moving

    private bool CanMoveUp(BucketTemplateRow? row) => IsWritable && row is not null && SiblingBefore(row) is not null;

    /// <summary>Moves a category with its subcategories before the previous one of its group.</summary>
    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp(BucketTemplateRow? row)
    {
        if (CanMoveUp(row))
        {
            MoveBehind(SiblingBefore(row!)!, row!);
        }
    }

    private bool CanMoveDown(BucketTemplateRow? row) => IsWritable && row is not null && SiblingAfter(row) is not null;

    /// <summary>Moves a category with its subcategories behind the next one of its group.</summary>
    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown(BucketTemplateRow? row)
    {
        if (!CanMoveDown(row))
        {
            return;
        }

        // The other category moves, so the row with the pressed button stays in place and keeps the keyboard focus.
        var next = SiblingAfter(row!)!;
        var target = Rows.IndexOf(row!);
        var start = Rows.IndexOf(next);
        var count = EndOfSubtree(next) - start;
        for (var offset = 0; offset < count; offset++)
        {
            Rows.Move(start + offset, target + offset);
        }

        OnRowsChanged();
    }

    /// <summary>Moves <paramref name="upper"/> with its subcategories behind <paramref name="lower"/>, its next sibling.</summary>
    private void MoveBehind(BucketTemplateRow upper, BucketTemplateRow lower)
    {
        var start = Rows.IndexOf(upper);
        var count = EndOfSubtree(upper) - start;
        var last = EndOfSubtree(lower) - 1;
        for (var moved = 0; moved < count; moved++)
        {
            Rows.Move(start, last);
        }

        OnRowsChanged();
    }

    // Archiving and restoring

    // A category with grades or assessments, of its own or in a subcategory, cannot be archived. Neither can a saved one
    // with a blank or too long name, see CanBecomeReadOnly. The top level keeps one active category.
    private bool CanArchive(BucketTemplateRow? row) =>
        IsWritable
        && IsActiveRow(row)
        && (row.Parent is not null || ActiveChildren(parent: null).Skip(1).Any())
        && !Subtree(row).Any(r => r.HasGradeRecords)
        && Subtree(row).All(CanBecomeReadOnly);

    /// <summary>
    /// Archives a saved category with everything below it (the rows move to the archived list and are stored as archived
    /// on save). Categories added in this edit are simply removed.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanArchive))]
    private void Archive(BucketTemplateRow? row)
    {
        if (!CanArchive(row))
        {
            return;
        }

        foreach (var member in Subtree(row!).Where(r => !r.IsArchived).ToList())
        {
            TakeOut(member);
        }

        OnRowsChanged();
    }

    /// <summary>Takes one active row out of the list: a saved one is archived, a new one is dropped.</summary>
    private void TakeOut(BucketTemplateRow row)
    {
        Rows.Remove(row);
        if (row.Id is null)
        {
            // No row that stays is below it: a saved one gets a new parent only by dividing a category with grades, which
            // can never be archived, and a removed level has handed it over already.
            row.PropertyChanged -= OnRowPropertyChanged;
            return;
        }

        // The save of a class's bucket keeps the stored weight and ignores a typed one, so show the stored weight. A
        // template takes a typed weight along; only one that cannot be read is replaced by the stored one.
        if (!_editsTemplates || !row.TryGetWeight(TextResources.FormatCulture, out _))
        {
            row.ResetWeightText(TextResources.FormatCulture);
        }
        row.IsArchived = true;
        ArchivedRows.Add(row);
    }

    /// <summary>An archived row is read-only, so a name that the save would reject could no longer be fixed.</summary>
    private static bool CanBecomeReadOnly(BucketTemplateRow row)
    {
        var length = (row.Name ?? string.Empty).Trim().Length;
        return row.Id is null || row.IsArchived || (length > 0 && length <= BucketTemplateLayout.MaxNameLength);
    }

    private bool CanRestore(BucketTemplateRow? row) =>
        IsWritable && row is not null && ArchivedRows.Contains(row) && RestoreObstacle(row) is null;

    /// <summary>
    /// Restores an archived category to the end of its group, together with the subcategories that were archived with it.
    /// Those that were archived earlier stay archived.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRestore))]
    private void Restore(BucketTemplateRow? row)
    {
        if (!CanRestore(row))
        {
            return;
        }

        foreach (var member in RestoredWith(row!))
        {
            ArchivedRows.Remove(member);
            member.IsArchived = false;
            Rows.Insert(member.Parent is null ? Rows.Count : EndOfSubtree(member.Parent), member);
        }

        OnRowsChanged();
    }

    /// <summary>The key of the text that says why an archived row cannot be restored, or <see langword="null"/>.</summary>
    private string? RestoreObstacle(BucketTemplateRow row)
    {
        if (row.Parent is { IsArchived: true })
        {
            return "Subjects_DetailPage_Templates_Restore_ParentArchived_Tooltip";
        }

        // A stored group with grades of its own keeps its right to subcategories until the save, so archiving the last one
        // can be undone.
        if (row.Parent is { HasGradeRecords: true, WasLoadedAsGroup: false } parent && !HasActiveChild(parent))
        {
            return "Subjects_DetailPage_Templates_Restore_ParentHasRecords_Tooltip";
        }

        return RestoredWith(row).Any(r => r.Depth > BucketTree.MaxDepth)
            ? "Subjects_DetailPage_Templates_Restore_TooDeep_Tooltip"
            : null;
    }

    /// <summary><paramref name="row"/> and the rows below it that were archived together with it, from top to bottom.</summary>
    private List<BucketTemplateRow> RestoredWith(BucketTemplateRow row) =>
        [row, .. ArchivedRows.Where(r => r.Parent == row && WasArchivedWithParent(r)).SelectMany(RestoredWith)];

    /// <summary>
    /// Whether the save gives an archived row and its parent the same archive date. A row that was loaded as archived
    /// keeps its date, and was loaded with the answer. All others get the date of the save, as their parent does.
    /// </summary>
    private static bool WasArchivedWithParent(BucketTemplateRow row) =>
        row.Parent is { IsArchived: true } && (!row.WasLoadedArchived || row.WasLoadedArchivedWithParent);

    // The tree

    private bool IsActiveRow([NotNullWhen(true)] BucketTemplateRow? row) => row is not null && Rows.Contains(row);

    private IEnumerable<BucketTemplateRow> ActiveChildren(BucketTemplateRow? parent) => Rows.Where(r => r.Parent == parent);

    private bool HasActiveChild(BucketTemplateRow row) => ActiveChildren(row).Any();

    /// <summary><paramref name="row"/> and everything below it, archived rows included, a parent before its children.</summary>
    private IEnumerable<BucketTemplateRow> Subtree(BucketTemplateRow row) =>
        AllRows().Where(r => r.Parent == row).SelectMany(Subtree).Prepend(row);

    /// <summary>The index behind an active row and its active subcategories.</summary>
    private int EndOfSubtree(BucketTemplateRow row)
    {
        var index = Rows.IndexOf(row) + 1;
        while (index < Rows.Count && Rows[index].Depth > row.Depth)
        {
            index++;
        }

        return index;
    }

    private BucketTemplateRow? SiblingBefore(BucketTemplateRow row) =>
        Rows.Contains(row) ? Rows.Take(Rows.IndexOf(row)).LastOrDefault(r => r.Parent == row.Parent) : null;

    private BucketTemplateRow? SiblingAfter(BucketTemplateRow row) =>
        Rows.Contains(row) ? Rows.Skip(Rows.IndexOf(row) + 1).FirstOrDefault(r => r.Parent == row.Parent) : null;

    // What depends on the rows

    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(BucketTemplateRow.Name):
                ArchiveCommand.NotifyCanExecuteChanged();
                RemoveLevelCommand.NotifyCanExecuteChanged();

                // The path of every row below contains the name.
                foreach (var row in Subtree((BucketTemplateRow)sender!))
                {
                    row.NotifyPlaceChanged();
                }

                UpdateSummary();
                break;
            case nameof(BucketTemplateRow.WeightText):
                UpdateSummary();
                break;
            default:
                // Derived from the rows by this class.
                break;
        }
    }

    /// <summary>Refreshes everything that depends on the rows and their order: numbers, levels, tooltips, commands and the summary.</summary>
    private void OnRowsChanged()
    {
        IsNested = Rows.Any(row => row.Parent is not null);
        var number = 0;
        foreach (var row in AllRows())
        {
            row.Number = ++number;
            row.IsInNestedLayout = IsNested;
        }

        // Only now every number is right, which the path of a row without a name contains.
        foreach (var row in AllRows())
        {
            row.HasSingleSubcategory = ActiveChildren(row).Count() == 1;
            row.Hint = FindHint(row);
            UpdateToolTips(row);
            row.NotifyPlaceChanged();
        }

        OnPropertyChanged(nameof(HasArchivedRows));
        AddSubcategoryCommand.NotifyCanExecuteChanged();
        RemoveLevelCommand.NotifyCanExecuteChanged();
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
        ArchiveCommand.NotifyCanExecuteChanged();
        RestoreCommand.NotifyCanExecuteChanged();
        UpdateSummary();
    }

    /// <summary>
    /// What to say about the grades of a category. The grades of a group do not count; only a version without
    /// subcategories could record them there. When the last subcategory goes, they count again, which changes averages.
    /// </summary>
    private string? FindHint(BucketTemplateRow row)
    {
        if (row is { HasGradeRecords: true, WasLoadedAsGroup: true } && !HasActiveChild(row))
        {
            return TextResources.Text("Subjects_DetailPage_Templates_GradesCountAgain_Hint");
        }

        return row.IsDivided ? TextResources.Text("Subjects_DetailPage_Templates_Divided_Hint") : null;
    }

    private void UpdateToolTips(BucketTemplateRow row)
    {
        row.AddSubcategoryToolTip = row.Depth < BucketTree.MaxDepth
            ? TextResources.Text("Subjects_DetailPage_Templates_AddSubcategory_Tooltip")
            : TextResources.Format("Subjects_DetailPage_Templates_AddSubcategory_TooDeep_Tooltip_Format", BucketTree.MaxDepth);
        row.RemoveLevelToolTip = TextResources.Text(row.HasGradeRecords
            ? "Subjects_DetailPage_Templates_RemoveLevel_HasRecords_Tooltip"
            : "Subjects_DetailPage_Templates_RemoveLevel_Tooltip");
        row.ArchiveToolTip = TextResources.Text(
            row.HasGradeRecords ? "Classes_BucketsPage_Archive_HasRecords_Tooltip"
            : Subtree(row).Any(r => r.HasGradeRecords) ? "Subjects_DetailPage_Templates_Archive_SubcategoryHasRecords_Tooltip"
            : "Subjects_DetailPage_Templates_Archive_Tooltip");
        row.RestoreToolTip = TextResources.Text(
            (row.IsArchived ? RestoreObstacle(row) : null) ?? "Subjects_DetailPage_Templates_Restore_Tooltip");
    }

    /// <summary>Recomputes the totals and the first problem with the categories.</summary>
    private void UpdateSummary()
    {
        WeightTotalText = TextResources.Format("Subjects_DetailPage_Templates_Total_Format", ActiveTotal(parent: null));
        foreach (var row in AllRows())
        {
            row.GroupTotalText = HasActiveChild(row)
                ? TextResources.Format("Subjects_DetailPage_Templates_GroupTotal_Format", ActiveTotal(row))
                : null;
        }

        IssueText = FindIssue();
    }

    private decimal ActiveTotal(BucketTemplateRow? parent) =>
        ActiveChildren(parent).Sum(row => row.TryGetWeight(TextResources.FormatCulture, out var weight) ? weight : 0m);

    /// <summary>
    /// Words the first problem with the categories: an active weight that is not a number, otherwise the first
    /// finding of <see cref="GradeBucketLayout.Validate"/>, or of <see cref="BucketTemplateLayout.Validate"/> for
    /// templates. <see langword="null"/> when the categories can be saved.
    /// </summary>
    private string? FindIssue()
    {
        var textCulture = TextResources.UiCulture;
        var formatCulture = TextResources.FormatCulture;
        if (FindUnreadableWeight() is { } unreadable)
        {
            return BucketTemplateIssueText.InvalidWeight(Rows.IndexOf(unreadable), textCulture, formatCulture);
        }

        var order = new List<BucketTemplateRow>();
        var drafts = BuildDrafts(parent: null, order);
        var issues = _editsTemplates ? BucketTemplateLayout.Validate(ToTemplateDrafts(drafts)) : GradeBucketLayout.Validate(drafts);
        if (issues.Count == 0)
        {
            return null;
        }

        var rowNumber = issues[0].Position is { } position ? order[position].Number : (int?)null;
        return BucketTemplateIssueText.Format(issues[0], textCulture, formatCulture, rowNumber);
    }
}
