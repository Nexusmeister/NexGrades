using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data.Common;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NexGrades.App.Core;
using NexGrades.App.Core.YearLock;
using NexGrades.App.Features.Subjects;
using NexGrades.App.Localization;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Services;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace NexGrades.App.Features.Classes;

/// <summary>
/// Edit page for the grade categories (buckets) of one subject in one class: they can be renamed, reweighted,
/// reordered, added, archived and restored, with the same form rules as a subject's categories plus unique names
/// (<see cref="GradeBucketLayout"/>, checked live). The changes apply to this class in this school year only and never
/// reach the subject's categories. A category that has grades or assessments cannot be archived. Saving is a write, so
/// it follows the year lock of the class's school year; a closed year shows the categories read-only.
/// </summary>
/// <remarks>
/// A change of writability never touches the typed rows. The page is a detail page: it is opened with the subject
/// instance id as navigation parameter and goes back after saving.
/// </remarks>
/// <param name="navigation">Navigates back after a save, a cancel or a failed load.</param>
/// <param name="snackbar">Reports the outcome of a load or a save.</param>
/// <param name="bucketService">Loads, validates and saves the buckets.</param>
/// <param name="contentDialogService">Asks before unsaved input is discarded.</param>
/// <param name="yearLockFactory">Creates the lock view model that tracks whether the class's school year can be written.</param>
/// <param name="logger">Records failed loads and saves, without record content.</param>
public partial class ClassSubjectBucketsViewModel(
    INavigationService navigation,
    ISnackbarService snackbar,
    GradeBucketService bucketService,
    IContentDialogService contentDialogService,
    YearLockViewModelFactory yearLockFactory,
    ILogger<ClassSubjectBucketsViewModel> logger) : ViewModel
{
    private readonly INavigationService _navigation = navigation;
    private readonly ISnackbarService _snackbar = snackbar;
    private readonly GradeBucketService _bucketService = bucketService;
    private readonly LeaveGuard _leaveGuard = new(contentDialogService);
    private readonly ILogger<ClassSubjectBucketsViewModel> _logger = logger;
    private int _loadVersion;
    private bool _loadFailed = true;
    private bool _isSaving;
    private int? _subjectInstanceId;
    private List<(int? Id, string Name, string Weight, bool IsArchived)> _loadedBuckets = [];

    [ObservableProperty] private string _title = TextResources.Text("Classes_BucketsPage_Title");

    /// <summary>The school year of the class, worded for display; empty until the subject has been read.</summary>
    [ObservableProperty] private string _schoolYearLabel = string.Empty;

    /// <summary>The sum of the active categories' weights that can be read, worded for display.</summary>
    [ObservableProperty] private string _weightTotalText = string.Empty;

    /// <summary>The first problem with the categories, worded for display; <see langword="null"/> when they can be saved.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIssue))]
    private string? _issueText;

    /// <summary>
    /// The lock of the class's school year; every write command is available only while it is writable. The page shows
    /// it with a <c>YearLockBar</c>.
    /// </summary>
    public YearLockViewModel YearLock { get; } = yearLockFactory.Create();

    /// <summary>True when the year lock does not allow writing, so the page shows the categories read-only.</summary>
    public bool IsReadOnly => !YearLock.IsWritable;

    /// <summary>Longest category name the form accepts; for the text box's <c>MaxLength</c>.</summary>
    public int MaxNameLength { get; } = BucketTemplateLayout.MaxNameLength;

    /// <summary>The active categories in display order; their weights must add up to 100.</summary>
    public ObservableCollection<BucketTemplateRow> Buckets { get; } = [];

    /// <summary>The archived categories. They are read-only and can only be restored.</summary>
    public ObservableCollection<BucketTemplateRow> ArchivedBuckets { get; } = [];

    /// <summary>True when there are archived categories to show.</summary>
    public bool HasArchivedBuckets => ArchivedBuckets.Count > 0;

    /// <summary>True when <see cref="IssueText"/> holds a problem to show.</summary>
    public bool HasIssue => IssueText is not null;

    /// <summary>
    /// True while the subject's categories are being read. The page shows no categories then, so saving is disabled
    /// until the load has finished.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _isLoading;

    /// <summary>True when the categories differ from what was loaded: names, weights, order, archived state or new rows.</summary>
    private bool HasUnsavedChanges => !SnapshotBuckets().SequenceEqual(_loadedBuckets);

    /// <summary>
    /// Loads the categories of the subject instance given as <paramref name="parameter"/>. Without a usable id, or when
    /// the subject is not found, the page stays empty and cannot be saved.
    /// </summary>
    protected override async Task OnNavigatedToAsync(object? parameter)
    {
        var version = ++_loadVersion;
        ResetState();

        if (parameter is not int id)
        {
            ShowNotFound();
            return;
        }

        IsLoading = true;
        try
        {
            var subject = await _bucketService.GetBucketsForEditAsync(id);
            if (version != _loadVersion)
            {
                return;
            }

            if (subject is null)
            {
                ShowNotFound();
                return;
            }

            await YearLock.ShowAsync(subject.SchoolYearId);
            if (version != _loadVersion)
            {
                return;
            }

            _subjectInstanceId = subject.SubjectInstanceId;
            _loadFailed = false;
            Title = TextResources.Format("Classes_BucketsPage_Header_Format", subject.SubjectName, subject.ClassName);
            SchoolYearLabel = TextResources.Format("Classes_BucketsPage_SchoolYear_Format", subject.SchoolYearLabel);
            ReplaceBuckets(subject.Buckets);
            _loadedBuckets = SnapshotBuckets();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogLoadFailed(ex);
            if (version == _loadVersion)
            {
                ShowError(TextResources.Text("Classes_BucketsPage_LoadFailed"));
                _leaveGuard.LeaveWithoutPrompt(_navigation.GoBack);
            }
        }
        finally
        {
            if (version == _loadVersion)
            {
                IsLoading = false;
            }
        }
    }

    /// <summary>Returns the page to its empty, not-loaded state and starts listening to the year lock.</summary>
    private void ResetState()
    {
        _leaveGuard.Reset();
        _subjectInstanceId = null;
        _loadFailed = true;
        _isSaving = false;
        IsLoading = false;
        Title = TextResources.Text("Classes_BucketsPage_Title");
        SchoolYearLabel = string.Empty;
        ReplaceBuckets([]);
        _loadedBuckets = SnapshotBuckets();

        // Subscribed here rather than in a constructor; removing first keeps repeated visits from stacking handlers.
        YearLock.WritabilityChanged -= OnYearLockWritabilityChanged;
        YearLock.WritabilityChanged += OnYearLockWritabilityChanged;
        NotifyWritabilityChanged();
    }

    private void ShowNotFound() =>
        _snackbar.Show(TextResources.Text("Common_Error"), TextResources.Text("Classes_BucketsPage_NotFound"), ControlAppearance.Caution, new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(5));

    /// <summary>Replaces both category lists with rows for <paramref name="buckets"/>, active and archived apart.</summary>
    private void ReplaceBuckets(IReadOnlyList<GradeBucketDetails> buckets)
    {
        foreach (var row in Buckets.Concat(ArchivedBuckets))
        {
            row.PropertyChanged -= OnBucketRowPropertyChanged;
        }

        Buckets.Clear();
        ArchivedBuckets.Clear();

        var culture = CultureInfo.CurrentCulture;
        foreach (var bucket in buckets)
        {
            var row = BucketTemplateRow.FromBucket(bucket, culture);
            row.PropertyChanged += OnBucketRowPropertyChanged;
            (row.IsArchived ? ArchivedBuckets : Buckets).Add(row);
        }

        OnBucketsChanged();
    }

    /// <summary>The categories as compared by the leave guard: active ones in order, then archived ones.</summary>
    private List<(int? Id, string Name, string Weight, bool IsArchived)> SnapshotBuckets() =>
        [.. Buckets.Concat(ArchivedBuckets)
            .Select(row => (row.Id, (row.Name ?? string.Empty).Trim(), (row.WeightText ?? string.Empty).Trim(), row.IsArchived))];

    private bool CanEdit() => YearLock.IsWritable;

    /// <summary>Appends a new, empty category at the end of the active list.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void AddBucket()
    {
        if (!CanEdit())
        {
            return;
        }

        var row = new BucketTemplateRow();
        row.PropertyChanged += OnBucketRowPropertyChanged;
        Buckets.Add(row);
        OnBucketsChanged();
    }

    private bool CanMoveBucketUp(BucketTemplateRow? row) => CanEdit() && row is not null && Buckets.IndexOf(row) > 0;

    /// <summary>Moves a category one place up.</summary>
    [RelayCommand(CanExecute = nameof(CanMoveBucketUp))]
    private void MoveBucketUp(BucketTemplateRow? row)
    {
        if (!CanMoveBucketUp(row))
        {
            return;
        }

        var index = Buckets.IndexOf(row!);
        Buckets.Move(index, index - 1);
        OnBucketsChanged();
    }

    private bool CanMoveBucketDown(BucketTemplateRow? row) =>
        CanEdit() && row is not null && Buckets.IndexOf(row) is var index && index >= 0 && index < Buckets.Count - 1;

    /// <summary>Moves a category one place down.</summary>
    [RelayCommand(CanExecute = nameof(CanMoveBucketDown))]
    private void MoveBucketDown(BucketTemplateRow? row)
    {
        if (!CanMoveBucketDown(row))
        {
            return;
        }

        var index = Buckets.IndexOf(row!);
        Buckets.Move(index, index + 1);
        OnBucketsChanged();
    }

    // A category with grades or assessments cannot be archived. A saved category with a blank or too long name cannot
    // be archived either: the archived row is read-only, so the user could no longer fix the name that the save then
    // rejects.
    private bool CanArchiveBucket(BucketTemplateRow? row) =>
        CanEdit()
        && row is not null
        && Buckets.Contains(row)
        && Buckets.Count > 1
        && !row.HasGradeRecords
        && (row.Id is null || IsValidName(row.Name));

    private static bool IsValidName(string? name)
    {
        var length = (name ?? string.Empty).Trim().Length;
        return length > 0 && length <= BucketTemplateLayout.MaxNameLength;
    }

    /// <summary>
    /// Archives a saved category (it moves to the archived list and is stored as archived on save), or simply removes
    /// a category added in this edit. At least one active category always remains.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanArchiveBucket))]
    private void ArchiveBucket(BucketTemplateRow? row)
    {
        if (!CanArchiveBucket(row))
        {
            return;
        }

        Buckets.Remove(row!);
        if (row!.Id is null)
        {
            row.PropertyChanged -= OnBucketRowPropertyChanged;
        }
        else
        {
            // The archived row is read-only and keeps its stored weight, so show that weight rather than unreadable text.
            if (row.LoadedWeight is not null && !row.TryGetWeight(CultureInfo.CurrentCulture, out _))
            {
                row.ResetWeightText(CultureInfo.CurrentCulture);
            }

            row.IsArchived = true;
            ArchivedBuckets.Add(row);
        }

        OnBucketsChanged();
    }

    private bool CanRestoreBucket(BucketTemplateRow? row) => CanEdit() && row is not null && ArchivedBuckets.Contains(row);

    /// <summary>Restores an archived category to the end of the active list.</summary>
    [RelayCommand(CanExecute = nameof(CanRestoreBucket))]
    private void RestoreBucket(BucketTemplateRow? row)
    {
        if (!CanRestoreBucket(row))
        {
            return;
        }

        ArchivedBuckets.Remove(row!);
        row!.IsArchived = false;
        Buckets.Add(row);
        OnBucketsChanged();
    }

    private void OnBucketRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BucketTemplateRow.Name))
        {
            ArchiveBucketCommand.NotifyCanExecuteChanged();
        }

        UpdateSummary();
    }

    /// <summary>Re-evaluates the commands and raises <see cref="IsReadOnly"/> when the lock state of the class's year changes. It never touches the rows.</summary>
    private void OnYearLockWritabilityChanged(object? sender, EventArgs e) => NotifyWritabilityChanged();

    private void NotifyWritabilityChanged()
    {
        OnPropertyChanged(nameof(IsReadOnly));
        AddBucketCommand.NotifyCanExecuteChanged();
        MoveBucketUpCommand.NotifyCanExecuteChanged();
        MoveBucketDownCommand.NotifyCanExecuteChanged();
        ArchiveBucketCommand.NotifyCanExecuteChanged();
        RestoreBucketCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Refreshes everything that depends on the lists themselves: the numbering, the command states and the summary.</summary>
    private void OnBucketsChanged()
    {
        for (var index = 0; index < Buckets.Count; index++)
        {
            Buckets[index].Number = index + 1;
        }

        OnPropertyChanged(nameof(HasArchivedBuckets));
        MoveBucketUpCommand.NotifyCanExecuteChanged();
        MoveBucketDownCommand.NotifyCanExecuteChanged();
        ArchiveBucketCommand.NotifyCanExecuteChanged();
        RestoreBucketCommand.NotifyCanExecuteChanged();
        UpdateSummary();
    }

    /// <summary>Recomputes the weight total and the first problem with the categories.</summary>
    private void UpdateSummary()
    {
        var formatCulture = CultureInfo.CurrentCulture;
        var total = 0m;
        foreach (var row in Buckets)
        {
            if (row.TryGetWeight(formatCulture, out var weight))
            {
                total += weight;
            }
        }

        WeightTotalText = TextResources.Format("Subjects_DetailPage_Templates_Total_Format", total);
        IssueText = FindIssue();
    }

    /// <summary>
    /// Words the first problem with the categories: an active weight that is not a number, otherwise the first
    /// finding of <see cref="GradeBucketLayout.Validate"/>. <see langword="null"/> when the categories can be saved.
    /// </summary>
    private string? FindIssue()
    {
        var textCulture = CultureInfo.CurrentUICulture;
        var formatCulture = CultureInfo.CurrentCulture;
        var drafts = TryBuildDrafts(out var invalidWeightPosition);
        if (drafts is null)
        {
            return BucketTemplateIssueText.InvalidWeight(invalidWeightPosition, textCulture, formatCulture);
        }

        var issues = GradeBucketLayout.Validate(drafts);
        return issues.Count == 0 ? null : BucketTemplateIssueText.Format(issues[0], textCulture, formatCulture);
    }

    /// <summary>
    /// Builds the layout for the Domain: the active categories first, then the archived ones, so a finding's position
    /// plus one is the row number the page shows. <see langword="null"/> when an active weight is not a number, with
    /// that row's index in <paramref name="invalidWeightPosition"/>.
    /// </summary>
    private List<GradeBucketDraft>? TryBuildDrafts(out int invalidWeightPosition)
    {
        var culture = CultureInfo.CurrentCulture;
        var drafts = new List<GradeBucketDraft>(Buckets.Count + ArchivedBuckets.Count);
        for (var index = 0; index < Buckets.Count; index++)
        {
            var row = Buckets[index];
            if (!row.TryGetWeight(culture, out var weight))
            {
                invalidWeightPosition = index;
                return null;
            }

            drafts.Add(row.ToBucketDraft(weight));
        }

        // An archived row is read-only; if its weight text cannot be read, the weight it was loaded with is kept.
        foreach (var row in ArchivedBuckets)
        {
            drafts.Add(row.ToBucketDraft(row.TryGetWeight(culture, out var weight) ? weight : row.LoadedWeight ?? 0m));
        }

        invalidWeightPosition = -1;
        return drafts;
    }

    /// <summary>Goes back without saving, asking first when something has been changed.</summary>
    [RelayCommand]
    private Task CancelAsync(CancellationToken cancellationToken = default) =>
        _leaveGuard.CancelAsync(HasUnsavedChanges, _navigation.GoBack, cancellationToken);

    /// <summary>Asks before sidebar navigation or the back button leaves the page with changed input.</summary>
    public override Task<bool> CanLeaveAsync(CancellationToken cancellationToken = default) =>
        _leaveGuard.CanLeaveAsync(HasUnsavedChanges, cancellationToken);

    /// <summary>Saving is allowed once the subject has loaded, the year is writable and no save is running.</summary>
    private bool CanSave() => !IsLoading && !_loadFailed && YearLock.IsWritable && !_isSaving;

    /// <summary>Saves the categories and goes back; a refused or failed save reports why and keeps the typed input.</summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        if (!CanSave() || _subjectInstanceId is not { } subjectInstanceId)
        {
            return;
        }

        if (IssueText is { } issue)
        {
            ShowError(issue);
            return;
        }

        // Not null here: an active weight that is not a number sets IssueText.
        if (TryBuildDrafts(out _) is not { } drafts)
        {
            return;
        }

        _isSaving = true;
        SaveCommand.NotifyCanExecuteChanged();
        try
        {
            await _bucketService.UpdateBucketsAsync(subjectInstanceId, drafts, cancellationToken);
        }
        catch (ClosedYearException)
        {
            ShowError(TextResources.Text("Classes_BucketsPage_Save_ClosedYear"));
            await YearLock.RefreshAsync(cancellationToken);
            return;
        }
        catch (InvariantViolationException ex)
        {
            // A rule the page could not check itself, such as a category that gained a grade meanwhile.
            LogSaveRejected(ex);
            ShowError(TextResources.Text("Classes_BucketsPage_Save_Rejected"));
            return;
        }
        catch (Exception ex) when (ex is DbUpdateException or DbException or InvalidOperationException)
        {
            LogSaveFailed(ex);
            ShowError(TextResources.Text("Classes_BucketsPage_Save_Failed_Generic"));
            return;
        }
        finally
        {
            _isSaving = false;
            SaveCommand.NotifyCanExecuteChanged();
        }

        _snackbar.Show(TextResources.Text("Common_Success"), TextResources.Text("Classes_BucketsPage_Saved"), ControlAppearance.Success, new SymbolIcon(SymbolRegular.CheckmarkCircle32), TimeSpan.FromSeconds(5));
        _leaveGuard.LeaveWithoutPrompt(_navigation.GoBack);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Loading the grade categories of a class subject failed.")]
    private partial void LogLoadFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Saving the grade categories of a class subject was rejected by a business rule.")]
    private partial void LogSaveRejected(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Saving the grade categories of a class subject failed.")]
    private partial void LogSaveFailed(Exception exception);

    private void ShowError(string message) =>
        _snackbar.Show(TextResources.Text("Common_Error"), message, ControlAppearance.Caution, new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(5));
}
