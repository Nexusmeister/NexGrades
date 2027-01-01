using System.Collections.ObjectModel;
using System.Data.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NexGrades.App.Core;
using NexGrades.App.Core.YearLock;
using NexGrades.App.Features.Subjects;
using NexGrades.App.Localization;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Subjects;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace NexGrades.App.Features.Classes;

/// <summary>
/// Edit page for the grade categories (buckets) of one subject in one class: they can be renamed, reweighted,
/// reordered, added, divided into subcategories, archived and restored, with the same form rules as a subject's
/// categories plus unique names (<see cref="GradeBucketLayout"/>, checked live). The rows and the commands that change
/// them are in <see cref="Editor"/>; this class loads, saves and guards them. The changes apply to this class in this
/// school year only and never reach the subject's categories. A category that has grades or assessments cannot be
/// archived. Saving is a write, so it follows the year lock of the class's school year; a closed year shows the
/// categories read-only.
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
    private IReadOnlyList<BucketRowState> _loadedBuckets = [];

    [ObservableProperty] private string _title = TextResources.Text("Classes_BucketsPage_Title");

    /// <summary>The school year of the class, worded for display; empty until the subject has been read.</summary>
    [ObservableProperty] private string _schoolYearLabel = string.Empty;

    /// <summary>
    /// The lock of the class's school year; every write command is available only while it is writable. The page shows
    /// it with a <c>YearLockBar</c>.
    /// </summary>
    public YearLockViewModel YearLock { get; } = yearLockFactory.Create();

    /// <summary>True when the year lock does not allow writing, so the page shows the categories read-only.</summary>
    public bool IsReadOnly => !YearLock.IsWritable;

    /// <summary>Longest category name the form accepts; for the text box's <c>MaxLength</c>.</summary>
    public int MaxNameLength { get; } = BucketTemplateLayout.MaxNameLength;

    /// <summary>The rows, their commands and the live check; the page binds to it.</summary>
    public BucketTreeEditor Editor { get; } = new();

    /// <summary>The active categories from top to bottom, see <see cref="BucketTreeEditor.Rows"/>.</summary>
    public ObservableCollection<BucketTemplateRow> Buckets => Editor.Rows;

    /// <summary>The archived categories, see <see cref="BucketTreeEditor.ArchivedRows"/>.</summary>
    public ObservableCollection<BucketTemplateRow> ArchivedBuckets => Editor.ArchivedRows;

    /// <summary>True when there are archived categories.</summary>
    public bool HasArchivedBuckets => Editor.HasArchivedRows;

    /// <summary>The first problem with the categories, or <see langword="null"/>, see <see cref="BucketTreeEditor.IssueText"/>.</summary>
    public string? IssueText => Editor.IssueText;

    /// <summary>True when the categories cannot be saved as they are.</summary>
    public bool HasIssue => Editor.HasIssue;

    /// <summary>Appends a category, see <see cref="BucketTreeEditor"/>.</summary>
    public IRelayCommand AddBucketCommand => Editor.AddCommand;

    /// <summary>Archives a category, see <see cref="BucketTreeEditor"/>.</summary>
    public IRelayCommand<BucketTemplateRow?> ArchiveBucketCommand => Editor.ArchiveCommand;

    /// <summary>
    /// True while the subject's categories are being read. The page shows no categories then, so saving is disabled
    /// until the load has finished.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _isLoading;

    /// <summary>True when the categories differ from what was loaded: names, weights, order, levels, archived state or new rows.</summary>
    private bool HasUnsavedChanges => !Editor.Snapshot().SequenceEqual(_loadedBuckets);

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
            Editor.Load(subject.Buckets);
            _loadedBuckets = Editor.Snapshot();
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
        Editor.Load([]);
        _loadedBuckets = Editor.Snapshot();

        // Subscribed here rather than in a constructor; removing first keeps repeated visits from stacking handlers.
        YearLock.WritabilityChanged -= OnYearLockWritabilityChanged;
        YearLock.WritabilityChanged += OnYearLockWritabilityChanged;
        NotifyWritabilityChanged();
    }

    private void ShowNotFound() =>
        _snackbar.Show(TextResources.Text("Common_Error"), TextResources.Text("Classes_BucketsPage_NotFound"), ControlAppearance.Caution, new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(5));

    /// <summary>Re-evaluates the commands and raises <see cref="IsReadOnly"/> when the lock state of the class's year changes. It never touches the rows.</summary>
    private void OnYearLockWritabilityChanged(object? sender, EventArgs e) => NotifyWritabilityChanged();

    private void NotifyWritabilityChanged()
    {
        OnPropertyChanged(nameof(IsReadOnly));
        Editor.IsWritable = YearLock.IsWritable;
        SaveCommand.NotifyCanExecuteChanged();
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
        if (Editor.TryBuildDrafts() is not { } drafts)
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

        _snackbar.Show(TextResources.Text("Common_Success"), TextResources.Text("Classes_BucketsPage_Saved"), ControlAppearance.Success, new SymbolIcon(SymbolRegular.CheckmarkCircle24), TimeSpan.FromSeconds(5));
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
