using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NexGrades.App.Core;
using NexGrades.App.Core.YearLock;
using NexGrades.App.Localization;
using NexGrades.Data.Entities;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Grades;
using NexGrades.Domain.Grading;
using Wpf.Ui;
using Wpf.Ui.Controls;
using Wpf.Ui.Extensions;

namespace NexGrades.App.Features.Grades;

/// <summary>
/// The grade sheet of one subject instance: students as rows, assessments as columns grouped by bucket, live
/// bucket and subject averages. Grades are typed as tokens and each cell saves by itself when its edit ends. A
/// closed year is read-only. The business rules live in the Domain services; this view model only maps what the
/// user does to them and reports the outcome with fixed, translatable text.
/// </summary>
/// <param name="navigation">Navigates back from the empty state.</param>
/// <param name="snackbar">Reports the outcome of each action.</param>
/// <param name="gradeSheetService">Loads the sheet.</param>
/// <param name="gradeService">Records, updates, voids and restores grades.</param>
/// <param name="assessmentService">Creates, edits, voids and restores assessments.</param>
/// <param name="contentDialogService">Shows the confirmations for discarding input and for voiding an assessment.</param>
/// <param name="yearLockFactory">Creates the lock state of the sheet's school year, which gates every write.</param>
/// <param name="logger">Logs failures without any pupil data.</param>
public sealed partial class GradeSheetViewModel(
    INavigationService navigation,
    ISnackbarService snackbar,
    GradeSheetService gradeSheetService,
    GradeService gradeService,
    AssessmentService assessmentService,
    IContentDialogService contentDialogService,
    YearLockViewModelFactory yearLockFactory,
    ILogger<GradeSheetViewModel> logger) : ViewModel
{
    private readonly ILogger<GradeSheetViewModel> _logger = logger;

    private int? _subjectInstanceId;
    private int _loadVersion;
    private int _busyCount;
    private bool _suppressVoidedReload;
    private bool _isRefreshingDetail;
    private IReadOnlyList<GradeSheetBucket> _sheetBuckets = [];

    // Set just before the page leaves by itself, so the leave guard does not ask a second time.
    private bool _allowLeave;

    /// <summary>
    /// The lock state of the sheet's school year. Every write needs <see cref="YearLock"/>'s
    /// <see cref="YearLockViewModel.IsWritable"/>; the page shows its unlock and lock-again controls.
    /// </summary>
    public YearLockViewModel YearLock { get; } = yearLockFactory.Create();

    /// <summary>The rows, one per student; active students first, then students who left.</summary>
    [ObservableProperty]
    private ObservableCollection<GradeSheetRow> _rows = [];

    /// <summary>The grid columns; bind them to <see cref="DataGridColumnsBehavior"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AssessmentColumns))]
    private ObservableCollection<GradeSheetColumn> _columns = [];

    /// <summary>The sheet's buckets that take grades (those without subcategories), for choosing where a new assessment goes.</summary>
    [ObservableProperty]
    private IReadOnlyList<GradeSheetBucket> _buckets = [];

    /// <summary>True when a sheet is loaded; false shows the empty state with a Back action.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmptyState))]
    [NotifyPropertyChangedFor(nameof(IsWritable))]
    private bool _hasSheet;

    /// <summary>True while the sheet is loading.</summary>
    [ObservableProperty]
    private bool _isLoading;

    /// <summary>The whole-sentence explanation shown in the empty state.</summary>
    [ObservableProperty]
    private string _emptyStateMessage = string.Empty;

    /// <summary>The subject's name.</summary>
    [ObservableProperty]
    private string _subjectName = string.Empty;

    /// <summary>The class's name.</summary>
    [ObservableProperty]
    private string _className = string.Empty;

    /// <summary>The school year's label, for example "2025/26".</summary>
    [ObservableProperty]
    private string _schoolYearLabel = string.Empty;

    /// <summary>The page title: subject and class.</summary>
    [ObservableProperty]
    private string _title = string.Empty;

    /// <summary>True while any write (command or cell save) runs; several can overlap, so it is counted.</summary>
    [ObservableProperty]
    private bool _isBusy;

    /// <summary>When on, the sheet also shows voided grades and assessments, which can then be restored.</summary>
    [ObservableProperty]
    private bool _showVoidedGrades;

    /// <summary>
    /// The grade cell the grid is on; set it from <see cref="DataGridColumnsBehavior.SelectedCellProperty"/>. The
    /// detail panel edits its grade. Selecting another cell discards unsaved detail edits, unless the cell itself could
    /// not be saved.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    private GradeCellViewModel? _selectedCell;

    /// <summary>The detail panel's date field, the date the grade was recorded for.</summary>
    [ObservableProperty]
    private DateTime? _detailDate;

    /// <summary>The detail panel's label field (at most <see cref="GradeService.MaxLabelLength"/> characters).</summary>
    [ObservableProperty]
    private string _detailLabel = string.Empty;

    /// <summary>The detail panel's comment field (at most <see cref="GradeService.MaxCommentLength"/> characters).</summary>
    [ObservableProperty]
    private string _detailComment = string.Empty;

    /// <summary>The bucket the new assessment goes into.</summary>
    [ObservableProperty]
    private GradeSheetBucket? _newAssessmentBucket;

    /// <summary>The new assessment's title (at most <see cref="AssessmentService.MaxTitleLength"/> characters).</summary>
    [ObservableProperty]
    private string _newAssessmentTitle = string.Empty;

    /// <summary>The new assessment's date; it must lie in the school year.</summary>
    [ObservableProperty]
    private DateTime? _newAssessmentDate = DateTime.Today;

    /// <summary>The assessment column being edited, or null when no edit is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingAssessment))]
    private GradeSheetColumn? _editingAssessment;

    /// <summary>The edit form's title.</summary>
    [ObservableProperty]
    private string _editAssessmentTitle = string.Empty;

    /// <summary>The edit form's date.</summary>
    [ObservableProperty]
    private DateTime? _editAssessmentDate;

    /// <summary>The columns that are assessments, for the list of assessments below the sheet.</summary>
    public IReadOnlyList<GradeSheetColumn> AssessmentColumns => [.. Columns.Where(c => c.Kind == GradeSheetColumnKind.Assessment)];

    /// <summary>True when no sheet is shown: the page was opened without a known subject instance.</summary>
    public bool IsEmptyState => !HasSheet;

    /// <summary>True when the sheet accepts writes right now: it is loaded and its year is writable.</summary>
    public bool IsWritable => HasSheet && YearLock.IsWritable;

    /// <summary>True when the detail panel has an active grade to show.</summary>
    public bool HasDetail => SelectedCell is { HasActiveGrade: true };

    /// <summary>True when the detail panel differs from the saved grade.</summary>
    public bool IsDetailDirty =>
        SelectedCell is { HasActiveGrade: true, Grade: { } grade }
        && (DetailDate?.Date != grade.RecordedOn.ToDateTime(TimeOnly.MinValue)
            || DetailLabel.Trim() != (grade.Label ?? string.Empty)
            || DetailComment.Trim() != (grade.Comment ?? string.Empty));

    /// <summary>True when the assessment edit form is open.</summary>
    public bool IsEditingAssessment => EditingAssessment is not null;

    /// <summary>True when the edit form differs from the assessment it was opened for.</summary>
    public bool IsEditAssessmentDirty =>
        EditingAssessment is { } column
        && (EditAssessmentTitle.Trim() != column.AssessmentTitle
            || EditAssessmentDate?.Date != column.AssessmentDate?.ToDateTime(TimeOnly.MinValue));

    /// <summary>
    /// True when leaving the page would lose input: in the sheet, in the edit form of an assessment, or a title typed
    /// for a new assessment. The category and date of a new assessment alone are no input; they keep their last value.
    /// </summary>
    public bool HasUnsavedInput =>
        HasUnsavedSheetInput || IsEditAssessmentDirty || !string.IsNullOrWhiteSpace(NewAssessmentTitle);

    /// <summary>
    /// True when a reload of the sheet would lose input: a cell holds text that is not saved, or the detail panel has
    /// unsaved edits. The assessment forms survive a reload.
    /// </summary>
    private bool HasUnsavedSheetInput => UnsavedSheetInput().Any();

    /// <summary>The cells a reload would take input from, each with that input, so two moments can be compared.</summary>
    private IEnumerable<(IGradeSheetEditableCell Cell, string Text, UnsavedGradeDetails? Details)> UnsavedSheetInput()
    {
        foreach (var row in Rows)
        {
            foreach (var cell in row.Cells.Where(c => c.HasError || c.HasUnsavedText || c.UnsavedDetails is not null))
            {
                yield return (cell, cell.Text, cell.UnsavedDetails);
            }

            if (row.FinalGrade.HasError || row.FinalGrade.HasUnsavedText)
            {
                yield return (row.FinalGrade, row.FinalGrade.Text, null);
            }
        }
    }

    /// <summary>
    /// Loads the sheet for the subject instance id passed as <paramref name="parameter"/>. Without a known id the
    /// page shows its empty state.
    /// </summary>
    protected override async Task OnNavigatedToAsync(object? parameter)
    {
        _allowLeave = false;
        _subjectInstanceId = parameter as int?;

        // Subscribed here rather than in a constructor; removing first keeps repeated visits from stacking handlers.
        YearLock.WritabilityChanged -= OnYearLockWritabilityChanged;
        YearLock.WritabilityChanged += OnYearLockWritabilityChanged;

        _suppressVoidedReload = true;
        ShowVoidedGrades = false;
        _suppressVoidedReload = false;

        ResetForms();

        if (_subjectInstanceId is null)
        {
            ClearSheet(TextResources.Text("Grades_GradeSheet_NotFound"));
            return;
        }

        await LoadAsync();
    }

    /// <summary>Asks before sidebar navigation or the back button leaves the page with unsaved input.</summary>
    public override async Task<bool> CanLeaveAsync(CancellationToken cancellationToken = default)
    {
        if (_allowLeave || !HasUnsavedInput)
        {
            return true;
        }

        return await ConfirmDiscardAsync(TextResources.Text("Grades_GradeSheet_Leave_Message"), cancellationToken);
    }

    /// <summary>Goes back, asking first when there is unsaved input.</summary>
    [RelayCommand]
    private async Task BackAsync(CancellationToken cancellationToken = default)
    {
        if (!await CanLeaveAsync(cancellationToken))
        {
            return;
        }

        _allowLeave = true;
        if (!navigation.GoBack())
        {
            _allowLeave = false;
        }
    }

    /// <summary>Saves the detail panel (date, label, comment) of the selected cell's grade.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveDetail))]
    private async Task SaveDetailAsync(CancellationToken cancellationToken = default)
    {
        if (SelectedCell is not { Grade: { } grade } cell || DetailDate is not { } date)
        {
            return;
        }

        var saved = await RunAsync(
            async () =>
            {
                var updated = await gradeService.UpdateGradeAsync(
                    grade.Id, grade.Value, DateOnly.FromDateTime(date), DetailLabel, DetailComment, cancellationToken);
                cell.ApplyGrade(ToSheetGrade(updated));
            },
            TextResources.Text("Grades_Detail_Save_Failed"),
            TextResources.Text("Grades_Detail_Save_ClosedYear"));

        if (saved)
        {
            RefreshDetail();
            ShowSuccess(TextResources.Text("Grades_Detail_Save_Success"));
        }
    }

    /// <summary>Throws away unsaved detail edits and shows the saved values again.</summary>
    [RelayCommand]
    private void DiscardDetail()
    {
        if (SelectedCell is { } cell)
        {
            cell.UnsavedDetails = null;
            cell.IsDetailDateRefused = false;

            // Only the details kept this cell from being saved, so nothing is left to correct.
            if (ShowsSavedGrade(cell))
            {
                cell.HasError = false;
            }
        }

        RefreshDetail();
    }

    /// <summary>Voids the grade of the selected cell, so the detail panel can offer it next to the cell's own "clear to void".</summary>
    [RelayCommand(CanExecute = nameof(CanVoidGrade))]
    private async Task VoidGradeAsync(CancellationToken cancellationToken = default)
    {
        // A cell editor that is still open is saved first, so the grade is read only then.
        if (CommitPendingInput?.Invoke() == false)
        {
            return;
        }

        // With "show voided" on the sheet reloads afterwards, which would discard typed input, so ask first.
        DiscardedInput? discarded = null;
        if (ShowVoidedGrades && (discarded = await ConfirmDiscardForReloadAsync(null, cancellationToken)) is null)
        {
            return;
        }

        if (SelectedCell is not { HasActiveGrade: true, Grade: { } grade } cell)
        {
            return;
        }

        var voided = await RunAsync(
            async () =>
            {
                await gradeService.VoidGradeAsync(grade.Id, cancellationToken);
                if (!ShowVoidedGrades)
                {
                    cell.ApplyGrade(null);
                    FindRow(cell)?.RecomputeAverages();
                }
            },
            TextResources.Text("Grades_Grade_Void_Failed"),
            TextResources.Text("Grades_Grade_Void_ClosedYear"));

        if (voided)
        {
            RefreshDetail();
            ShowSuccess(TextResources.Text("Grades_Grade_Void_Success"));

            // With "show voided" on, the voided grade stays in its cell, so the sheet reloads to show it.
            if (ShowVoidedGrades)
            {
                await ReloadAfterWriteAsync(discarded, cancellationToken);
            }
        }
    }

    /// <summary>
    /// Restores a voided grade. Without a parameter it acts on the selected cell, so the detail panel can offer it.
    /// </summary>
    /// <param name="cell">The cell with the voided grade, or null for the selected cell.</param>
    /// <param name="cancellationToken">Cancels the restore.</param>
    [RelayCommand(CanExecute = nameof(CanRestoreGrade))]
    private async Task RestoreGradeAsync(GradeCellViewModel? cell, CancellationToken cancellationToken = default)
    {
        cell ??= SelectedCell;
        if (cell is not { IsVoidedGrade: true, Grade: { } grade })
        {
            return;
        }

        var restored = await RunAsync(
            async () =>
            {
                await gradeService.RestoreGradeAsync(grade.Id, cancellationToken);
                cell.ApplyGrade(grade with { VoidedOn = null });
                FindRow(cell)?.RecomputeAverages();
            },
            TextResources.Text("Grades_Grade_Restore_Failed"),
            TextResources.Text("Grades_Grade_Restore_ClosedYear"));

        if (restored)
        {
            RefreshDetail();
            ShowSuccess(TextResources.Text("Grades_Grade_Restore_Success"));
        }
    }

    /// <summary>Adds an assessment to the chosen bucket and reloads the sheet to show its column.</summary>
    [RelayCommand(CanExecute = nameof(CanAddAssessment))]
    private async Task AddAssessmentAsync(CancellationToken cancellationToken = default)
    {
        if (NewAssessmentBucket is not { } bucket || NewAssessmentDate is not { } date)
        {
            return;
        }

        if (await ConfirmDiscardForReloadAsync(null, cancellationToken) is not { } discarded)
        {
            return;
        }

        var added = await RunAsync(
            () => assessmentService.CreateAssessmentAsync(bucket.Id, NewAssessmentTitle, DateOnly.FromDateTime(date), cancellationToken),
            TextResources.Text("Grades_Assessment_Add_Failed"),
            TextResources.Text("Grades_Assessment_Add_ClosedYear"));

        if (added)
        {
            NewAssessmentTitle = string.Empty;
            ShowSuccess(TextResources.Text("Grades_Assessment_Add_Success"));
            await ReloadAfterWriteAsync(discarded, cancellationToken);
        }
    }

    /// <summary>
    /// Opens the edit form for an assessment column, prefilled with its title and date. Asks first when the form holds
    /// unsaved changes of another assessment; changes of the same one just stay.
    /// </summary>
    /// <param name="column">The assessment column.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    [RelayCommand(CanExecute = nameof(CanBeginEditAssessment))]
    private async Task BeginEditAssessmentAsync(GradeSheetColumn? column, CancellationToken cancellationToken = default)
    {
        if (column is not { AssessmentId: not null, IsVoided: false })
        {
            return;
        }

        if (IsEditAssessmentDirty
            && (EditingAssessment?.AssessmentId == column.AssessmentId
                || !await ConfirmDiscardAsync(TextResources.Text("Grades_EditAssessment_Replace_Message"), cancellationToken)))
        {
            return;
        }

        EditingAssessment = column;
        EditAssessmentTitle = column.AssessmentTitle;
        EditAssessmentDate = column.AssessmentDate?.ToDateTime(TimeOnly.MinValue);
    }

    /// <summary>Closes the edit form without saving.</summary>
    [RelayCommand]
    private void CancelEditAssessment() => EditingAssessment = null;

    /// <summary>Saves the edit form's title and date; grades still on the old date move with it.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveAssessmentEdit))]
    private async Task SaveAssessmentEditAsync(CancellationToken cancellationToken = default)
    {
        if (EditingAssessment is not { AssessmentId: { } id } || EditAssessmentDate is not { } date)
        {
            return;
        }

        if (await ConfirmDiscardForReloadAsync(null, cancellationToken) is not { } discarded)
        {
            return;
        }

        var saved = await RunAsync(
            () => assessmentService.EditAssessmentAsync(id, EditAssessmentTitle, DateOnly.FromDateTime(date), cancellationToken),
            TextResources.Text("Grades_Assessment_Change_Failed"),
            TextResources.Text("Grades_Assessment_Change_ClosedYear"));

        if (saved)
        {
            EditingAssessment = null;
            ShowSuccess(TextResources.Text("Grades_Assessment_Change_Success"));
            await ReloadAfterWriteAsync(discarded, cancellationToken);
        }
    }

    /// <summary>Voids an assessment after confirmation; its grades stay and come back with it when restored.</summary>
    /// <param name="column">The assessment column.</param>
    /// <param name="cancellationToken">Cancels the void.</param>
    [RelayCommand(CanExecute = nameof(CanVoidAssessment))]
    private async Task VoidAssessmentAsync(GradeSheetColumn? column, CancellationToken cancellationToken = default)
    {
        if (column is not { AssessmentId: { } id })
        {
            return;
        }

        // A cell editor that is still open is committed first, as before every reload.
        if (CommitPendingInput?.Invoke() == false)
        {
            return;
        }

        // One dialog: voiding reloads the sheet, so unsaved input is part of the same question instead of a second one.
        var confirmed = await ConfirmAsync(
            TextResources.Text("Grades_Assessment_Void"),
            HasUnsavedSheetInput || (IsEditAssessmentDirty && EditingAssessment?.AssessmentId == id)
                ? TextResources.Text("Grades_Assessment_Void_Confirm_MessageUnsaved")
                : TextResources.Text("Grades_Assessment_Void_Confirm_Message"),
            TextResources.Text("Grades_Assessment_Void_Confirm_Primary"),
            TextResources.Text("Common_Cancel"),
            cancellationToken);
        if (!confirmed)
        {
            return;
        }

        var voided = await RunAsync(
            () => assessmentService.VoidAssessmentAsync(id, cancellationToken),
            TextResources.Text("Grades_Assessment_Void_Failed"),
            TextResources.Text("Grades_Assessment_Void_ClosedYear"));

        if (voided)
        {
            // A voided assessment cannot be edited, so its open form could only fail.
            if (EditingAssessment?.AssessmentId == id)
            {
                EditingAssessment = null;
            }

            ShowSuccess(TextResources.Text("Grades_Assessment_Void_Success"));

            // The void dialog already warned about unsaved input, so reload without asking a second time.
            await LoadAsync();
        }
    }

    /// <summary>Restores a voided assessment together with its grades.</summary>
    /// <param name="column">The voided assessment column.</param>
    /// <param name="cancellationToken">Cancels the restore.</param>
    [RelayCommand(CanExecute = nameof(CanRestoreAssessment))]
    private async Task RestoreAssessmentAsync(GradeSheetColumn? column, CancellationToken cancellationToken = default)
    {
        if (column is not { AssessmentId: { } id })
        {
            return;
        }

        if (await ConfirmDiscardForReloadAsync(null, cancellationToken) is not { } discarded)
        {
            return;
        }

        var restored = await RunAsync(
            () => assessmentService.RestoreAssessmentAsync(id, cancellationToken),
            TextResources.Text("Grades_Assessment_Restore_Failed"),
            TextResources.Text("Grades_Assessment_Restore_ClosedYear"));

        if (restored)
        {
            ShowSuccess(TextResources.Text("Grades_Assessment_Restore_Success"));
            await ReloadAfterWriteAsync(discarded, cancellationToken);
        }
    }

    private bool CanSaveDetail() =>
        IsWritable && !IsBusy && IsDetailDirty && DetailDate is not null
        && SelectedCell is { } cell && (!cell.HasError || ShowsSavedGrade(cell));

    /// <summary>True when the cell's text is its saved grade, so at most its details are not saved.</summary>
    private static bool ShowsSavedGrade(GradeCellViewModel cell) =>
        cell.HasActiveGrade && string.Equals(cell.Text.Trim(), cell.SavedToken, StringComparison.Ordinal);

    private bool CanBeginEditAssessment(GradeSheetColumn? column) =>
        IsWritable && column is { AssessmentId: not null, IsVoided: false };

    private bool CanVoidGrade() => IsWritable && !IsBusy && SelectedCell is { HasActiveGrade: true };

    private bool CanRestoreGrade(GradeCellViewModel? cell) =>
        IsWritable && !IsBusy && (cell ?? SelectedCell) is { IsVoidedGrade: true };

    private bool CanAddAssessment() =>
        IsWritable && !IsBusy && NewAssessmentBucket is not null && NewAssessmentDate is not null
        && !string.IsNullOrWhiteSpace(NewAssessmentTitle);

    private bool CanSaveAssessmentEdit() =>
        IsWritable && !IsBusy && EditingAssessment is not null && EditAssessmentDate is not null
        && !string.IsNullOrWhiteSpace(EditAssessmentTitle);

    private bool CanVoidAssessment(GradeSheetColumn? column) =>
        IsWritable && !IsBusy && column is { AssessmentId: not null, IsVoided: false };

    private bool CanRestoreAssessment(GradeSheetColumn? column) =>
        IsWritable && !IsBusy && column is { AssessmentId: not null, IsVoided: true };

    partial void OnIsBusyChanged(bool value) => NotifyWriteCommands();

    /// <summary>
    /// Saves a cell editor that is still open while the toggle has its old value. An emptied cell shows its voided grade
    /// only when the toggle is on, and the toggle goes back when the user declines the reload.
    /// </summary>
    partial void OnShowVoidedGradesChanging(bool value)
    {
        if (!_suppressVoidedReload && _subjectInstanceId is not null)
        {
            CommitPendingInput?.Invoke();
        }
    }

    partial void OnShowVoidedGradesChanged(bool value)
    {
        if (!_suppressVoidedReload && _subjectInstanceId is not null)
        {
            _ = ReloadForVoidedToggleAsync(value);
        }
    }

    /// <summary>
    /// Reloads the sheet after the user switched "Show voided grades" to <paramref name="shown"/>. The reload replaces
    /// every row, so with unsaved input the user is asked first; declining keeps the sheet and puts the toggle back
    /// without reloading.
    /// </summary>
    /// <param name="shown">The value the toggle was just switched to.</param>
    internal async Task ReloadForVoidedToggleAsync(bool shown)
    {
        try
        {
            if (await ConfirmDiscardForReloadAsync(null) is not null)
            {
                await LoadAsync();
                return;
            }

            // A newer toggle already changed the value again; then there is nothing to revert.
            if (ShowVoidedGrades == shown)
            {
                _suppressVoidedReload = true;
                try
                {
                    ShowVoidedGrades = !shown;
                }
                finally
                {
                    _suppressVoidedReload = false;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fire-and-forget caller: nothing above can observe this, so report it here.
            LogVoidedToggleReloadFailed(ex);
            ShowError(TextResources.Text("Grades_GradeSheet_ReloadFailed"));
        }
    }

    /// <summary>
    /// Asks whether a reload may discard unsaved input; there is no question when there is none, or only input the user
    /// already agreed to discard. A cell editor that is still open is committed first: a reload started without moving
    /// the focus, as a screen reader does, would take the editor away together with the typed grade.
    /// </summary>
    /// <param name="alreadyDiscarded">The input an earlier question of the same action was about, or null.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    /// <returns>The input that may be discarded, or null when the user keeps it.</returns>
    private async Task<DiscardedInput?> ConfirmDiscardForReloadAsync(
        DiscardedInput? alreadyDiscarded, CancellationToken cancellationToken = default)
    {
        if (CommitPendingInput?.Invoke() == false)
        {
            return null;
        }

        var unsaved = new DiscardedInput([.. UnsavedSheetInput()]);
        return unsaved.Items.All(i => alreadyDiscarded?.Items.Contains(i) == true)
            || await ConfirmDiscardAsync(TextResources.Text("Grades_GradeSheet_Reload_Message"), cancellationToken)
                ? unsaved
                : null;
    }

    /// <summary>
    /// Reloads after a write succeeded. Only input that is newer than <paramref name="discarded"/>, the input the user
    /// agreed to discard before the write, is asked about; declining skips the reload, so that input is never cleared.
    /// </summary>
    private async Task ReloadAfterWriteAsync(DiscardedInput? discarded, CancellationToken cancellationToken)
    {
        if (await ConfirmDiscardForReloadAsync(discarded, cancellationToken) is not null)
        {
            await LoadAsync();
            return;
        }

        ShowError(TextResources.Text("Grades_GradeSheet_MaybeOutdated"));
    }

    partial void OnSelectedCellChanged(GradeCellViewModel? oldValue, GradeCellViewModel? newValue)
    {
        // A cell that could not be saved keeps its details until it is corrected; one that is being saved still needs them.
        if (oldValue is { HasError: false, IsSaving: false })
        {
            oldValue.UnsavedDetails = null;
        }

        RefreshDetail();
    }

    partial void OnDetailDateChanged(DateTime? value) => OnDetailEdited();

    partial void OnDetailLabelChanged(string value) => OnDetailEdited();

    partial void OnDetailCommentChanged(string value) => OnDetailEdited();

    partial void OnNewAssessmentBucketChanged(GradeSheetBucket? value) => AddAssessmentCommand.NotifyCanExecuteChanged();

    partial void OnNewAssessmentTitleChanged(string value) => AddAssessmentCommand.NotifyCanExecuteChanged();

    partial void OnNewAssessmentDateChanged(DateTime? value) => AddAssessmentCommand.NotifyCanExecuteChanged();

    partial void OnEditingAssessmentChanged(GradeSheetColumn? value) => SaveAssessmentEditCommand.NotifyCanExecuteChanged();

    partial void OnEditAssessmentTitleChanged(string value) => SaveAssessmentEditCommand.NotifyCanExecuteChanged();

    partial void OnEditAssessmentDateChanged(DateTime? value) => SaveAssessmentEditCommand.NotifyCanExecuteChanged();

    private void OnDetailEdited()
    {
        if (_isRefreshingDetail)
        {
            return;
        }

        if (SelectedCell is { } cell)
        {
            cell.UnsavedDetails = IsDetailDirty ? new UnsavedGradeDetails(DetailDate, DetailLabel, DetailComment) : null;
        }

        OnPropertyChanged(nameof(IsDetailDirty));
        SaveDetailCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Shows the grade details of the selected cell in the detail fields: the saved ones, or those it kept because it
    /// could not be saved.
    /// </summary>
    private void RefreshDetail()
    {
        var grade = SelectedCell is { HasActiveGrade: true } ? SelectedCell.Grade : null;
        var unsaved = grade is null ? null : SelectedCell?.UnsavedDetails;
        _isRefreshingDetail = true;
        DetailDate = unsaved is null ? grade?.RecordedOn.ToDateTime(TimeOnly.MinValue) : unsaved.Date;
        DetailLabel = unsaved?.Label ?? grade?.Label ?? string.Empty;
        DetailComment = unsaved?.Comment ?? grade?.Comment ?? string.Empty;
        _isRefreshingDetail = false;
        OnPropertyChanged(nameof(HasDetail));
        OnDetailEdited();
        RestoreGradeCommand.NotifyCanExecuteChanged();
        VoidGradeCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Re-evaluates everything that depends on whether the sheet's year is writable; typed text stays.</summary>
    private void OnYearLockWritabilityChanged(object? sender, EventArgs e) => ApplyWritability();

    private void ApplyWritability()
    {
        foreach (var row in Rows)
        {
            row.SetWritable(YearLock.IsWritable);
        }

        OnPropertyChanged(nameof(IsWritable));
        NotifyWriteCommands();
    }

    private void NotifyWriteCommands()
    {
        SaveDetailCommand.NotifyCanExecuteChanged();
        RestoreGradeCommand.NotifyCanExecuteChanged();
        VoidGradeCommand.NotifyCanExecuteChanged();
        BeginEditAssessmentCommand.NotifyCanExecuteChanged();
        AddAssessmentCommand.NotifyCanExecuteChanged();
        SaveAssessmentEditCommand.NotifyCanExecuteChanged();
        VoidAssessmentCommand.NotifyCanExecuteChanged();
        RestoreAssessmentCommand.NotifyCanExecuteChanged();
    }

    private void ResetForms()
    {
        SelectedCell = null;
        EditingAssessment = null;
        NewAssessmentBucket = null;
        NewAssessmentTitle = string.Empty;
        NewAssessmentDate = DateTime.Today;
    }

    private void ClearSheet(string emptyStateMessage)
    {
        Rows = [];
        Columns = [];
        Buckets = [];
        _sheetBuckets = [];
        SelectedCell = null;
        SubjectName = string.Empty;
        ClassName = string.Empty;
        SchoolYearLabel = string.Empty;
        Title = string.Empty;
        EmptyStateMessage = emptyStateMessage;
        HasSheet = false;
        NotifyWriteCommands();
    }

    /// <summary>
    /// Loads the sheet and replaces rows and columns. Loads can overlap (toggling "show voided" quickly), so only
    /// the newest may write its result. A failure is reported rather than thrown, because this also runs
    /// fire-and-forget from property-change handlers. Never call it from the save of a cell, which runs inside the
    /// grid's commit (see <see cref="SaveCellChangeAsync"/>).
    /// </summary>
    private async Task LoadAsync()
    {
        if (_subjectInstanceId is not { } id)
        {
            return;
        }

        var version = ++_loadVersion;
        IsLoading = true;
        try
        {
            GradeSheet sheet;
            try
            {
                sheet = await gradeSheetService.GetGradeSheetAsync(id, ShowVoidedGrades);
            }
            catch (InvariantViolationException)
            {
                if (version == _loadVersion)
                {
                    ClearSheet(TextResources.Text("Grades_GradeSheet_NotFound"));
                }

                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogLoadFailed(ex);
                if (version == _loadVersion)
                {
                    ClearSheet(TextResources.Text("Grades_GradeSheet_LoadFailed"));
                    ShowError(TextResources.Text("Grades_GradeSheet_LoadFailed"));
                }

                return;
            }

            if (version != _loadVersion)
            {
                return;
            }

            ApplySheet(sheet);

            await YearLock.ShowAsync(sheet.SchoolYearId);
            ApplyWritability();
        }
        finally
        {
            if (version == _loadVersion)
            {
                IsLoading = false;
            }
        }
    }

    /// <summary>Shows a loaded sheet: header, columns and rows.</summary>
    private void ApplySheet(GradeSheet sheet)
    {
        // Read first: replacing the buckets makes the combo box drop its selection, and its binding then clears this.
        var chosenBucket = NewAssessmentBucket;
        _sheetBuckets = sheet.Buckets;
        Buckets = [.. sheet.Buckets.Where(b => b.IsLeaf)];
        SubjectName = sheet.SubjectName;
        ClassName = sheet.ClassName;
        SchoolYearLabel = sheet.SchoolYearLabel;
        Title = TextResources.Format("Grades_GradeSheet_PageTitle_Format", sheet.SubjectName, sheet.ClassName);
        EmptyStateMessage = string.Empty;

        // Rows first, so no column ever points at cells that are gone.
        SelectedCell = null;
        Rows = [];
        Columns = [.. GradeSheetColumnBuilder.Build(sheet)];
        Rows = [.. sheet.Students.Select(s => new GradeSheetRow(s, _sheetBuckets, sheet.IsWritable, OnCellTextCommitted, OnFinalCellTextCommitted))];
        HasSheet = true;

        NewAssessmentBucket = Buckets.FirstOrDefault(b => chosenBucket is null || b.Id == chosenBucket.Id);
    }

    private void OnCellTextCommitted(GradeCellViewModel cell) => _ = SaveSerializedAsync(
        cell, () => SaveCellAsync(cell), TextResources.Text("Grades_Cell_Save_Unexpected"));

    private void OnFinalCellTextCommitted(FinalGradeCellViewModel cell) => _ = SaveSerializedAsync(
        cell, () => SaveFinalCellAsync(cell), TextResources.Text("Grades_FinalGrade_Save_Unexpected"));

    /// <summary>
    /// Saves one cell (assessment or final grade) at a time. A commit that arrives while a save of the same cell runs is queued, and the
    /// latest text is saved after the running call completes, so quick re-entry never records a grade twice. A
    /// finished save leaves newer text in the cell alone (see <see cref="GradeCellViewModel.ApplyGrade(GradeSheetGrade?, string?)"/>),
    /// so the queued pass compares it with the freshly saved grade. Runs fire-and-forget, so nothing escapes it: an unexpected failure is logged, reported
    /// with <paramref name="unexpectedFailureMessage"/> and marked on the cell.
    /// </summary>
    /// <param name="cell">The cell to save.</param>
    /// <param name="save">Saves the cell's current text.</param>
    /// <param name="unexpectedFailureMessage">The snackbar text for an unexpected failure; it names what kind of grade failed.</param>
    private async Task SaveSerializedAsync(IGradeSheetEditableCell cell, Func<Task> save, string unexpectedFailureMessage)
    {
        if (cell.IsSaving)
        {
            cell.SaveQueued = true;
            return;
        }

        cell.IsSaving = true;
        try
        {
            do
            {
                cell.SaveQueued = false;
                try
                {
                    await save();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogCellSaveFailed(ex);
                    cell.HasError = true;
                    ShowError(unexpectedFailureMessage);
                }
            }
            while (cell.SaveQueued);
        }
        finally
        {
            cell.IsSaving = false;

            // Whether the details can be saved on their own depends on the cell's error mark.
            SaveDetailCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>
    /// Saves one cell after its edit ended. Empty to empty records nothing; a new token records a grade, a
    /// changed one updates it keeping date, label and comment, and an emptied cell voids it. Details typed for the same
    /// grade but not saved yet are saved with it, even when the grade itself is unchanged, because committing a cell
    /// usually selects the next one, which would drop them. A token that is not on the scale is never sent; the cell keeps
    /// its text, the error mark and the typed details.
    /// </summary>
    private async Task SaveCellAsync(GradeCellViewModel cell)
    {
        var text = cell.Text.Trim();
        cell.IsDetailDateRefused = false;

        if (text.Length == 0)
        {
            if (cell.Grade is not { VoidedOn: null } voidable || cell.IsAssessmentVoided)
            {
                cell.SetTextWithoutCommit(string.Empty);
                cell.HasError = false;
                return;
            }

            await VoidCellAsync(cell, voidable);
            return;
        }

        if (!GradingScale.TryParseToken(text, out var value))
        {
            cell.HasError = true;
            return;
        }

        var token = GradingScale.TokenForValue(value);
        var existing = cell.HasActiveGrade ? cell.Grade : null;
        var details = existing is null ? null : cell.UnsavedDetails;
        var isSameGrade = existing?.Token == token;
        if (isSameGrade && details is null)
        {
            cell.SetTextWithoutCommit(token);
            cell.HasError = false;
            return;
        }

        var isDateTyped = details?.Date is { } date && DateOnly.FromDateTime(date) != existing!.RecordedOn;

        await SaveCellChangeAsync(
            cell,
            async () =>
            {
                try
                {
                    var saved = existing is null
                        ? await gradeService.RecordAssessmentGradeAsync(cell.AssessmentId, cell.StudentId, value)
                        : await UpdateCellGradeAsync(existing, isSameGrade ? existing.Value : value, details);
                    cell.ApplyGrade(ToSheetGrade(saved), text);
                }
                catch (InvariantViolationException ex) when (isDateTyped && ex is not ClosedYearException)
                {
                    cell.IsDetailDateRefused = true;
                    throw;
                }
            },
            TextResources.Text(
                isSameGrade ? "Grades_Detail_Save_Failed"
                : isDateTyped ? "Grades_Cell_Save_DetailDateFailed"
                : "Grades_Cell_Save_Failed"),
            TextResources.Text(isSameGrade ? "Grades_Detail_Save_ClosedYear" : "Grades_Cell_Save_ClosedYear"),
            successMessage: null);
    }

    private Task<Grade> UpdateCellGradeAsync(GradeSheetGrade existing, decimal value, UnsavedGradeDetails? details) =>
        gradeService.UpdateGradeAsync(
            existing.Id,
            value,
            details?.Date is { } date ? DateOnly.FromDateTime(date) : existing.RecordedOn,
            details is null ? existing.Label : details.Label,
            details is null ? existing.Comment : details.Comment);

    /// <summary>
    /// Saves the final grade cell after its edit ended. Empty clears a stored override (and only normalises when
    /// there is none); a legal whole grade sets the override unless it equals the stored one; anything else is never
    /// sent, and the cell keeps its text and the error mark. A closed year keeps the text and marks the error.
    /// </summary>
    private async Task SaveFinalCellAsync(FinalGradeCellViewModel cell)
    {
        if (_subjectInstanceId is not { } subjectInstanceId)
        {
            return;
        }

        var text = cell.Text.Trim();

        if (text.Length == 0)
        {
            await ClearFinalCellAsync(subjectInstanceId, cell, text);
            return;
        }

        if (!GradingScale.TryParseFinalGradeToken(text, out var value))
        {
            cell.HasError = true;
            return;
        }

        if (cell.Override == value)
        {
            cell.SetTextWithoutCommit(FinalGradeCellViewModel.FormatGrade(value));
            cell.HasError = false;
            return;
        }

        var saved = await RunAsync(
            async () =>
            {
                await gradeService.SetFinalGradeOverrideAsync(subjectInstanceId, cell.StudentId, value);
                cell.ApplyOverride(value, text);
            },
            FinalGradeFailureMessage,
            FinalGradeClosedYearMessage);
        if (!saved)
        {
            cell.HasError = true;
        }
    }

    private async Task ClearFinalCellAsync(int subjectInstanceId, FinalGradeCellViewModel cell, string text)
    {
        if (cell.Override is null)
        {
            cell.SetTextWithoutCommit(string.Empty);
            cell.HasError = false;
            return;
        }

        var cleared = await RunAsync(
            async () =>
            {
                await gradeService.ClearFinalGradeOverrideAsync(subjectInstanceId, cell.StudentId);
                cell.ApplyOverride(null, text);
            },
            FinalGradeFailureMessage,
            FinalGradeClosedYearMessage);
        if (cleared)
        {
            ShowSuccess(TextResources.Text("Grades_FinalGrade_Override_Removed"));
        }
        else
        {
            cell.HasError = true;
        }
    }

    private static string FinalGradeFailureMessage => TextResources.Text("Grades_FinalGrade_Save_Failed");

    private static string FinalGradeClosedYearMessage => TextResources.Text("Grades_FinalGrade_Save_ClosedYear");

    /// <summary>
    /// Voids the grade of a cell the user emptied. With "show voided" on, the cell shows the voided grade, which can
    /// then be restored. If the user typed a new value meanwhile, the cell drops the voided grade and the queued save
    /// records the new value.
    /// </summary>
    private async Task VoidCellAsync(GradeCellViewModel cell, GradeSheetGrade grade)
    {
        var text = cell.Text.Trim();
        await SaveCellChangeAsync(
            cell,
            async () =>
            {
                var voided = await gradeService.VoidGradeAsync(grade.Id);

                // A queued save counts as typed meanwhile even when its text equals the emptied one: the queued pass
                // must see the cell without the voided grade, or it would void the same grade a second time.
                var typedMeanwhile = cell.SaveQueued || cell.Text.Trim() != text;
                cell.ApplyGrade(ShowVoidedGrades && !typedMeanwhile ? grade with { VoidedOn = voided.VoidedOn } : null, text);
            },
            TextResources.Text("Grades_Grade_Void_Failed"),
            TextResources.Text("Grades_Grade_Void_ClosedYear"),
            TextResources.Text("Grades_Grade_Void_Success"));
    }

    /// <summary>
    /// Runs one cell's write and, on success, recomputes that row's averages; on failure marks the cell. It must not
    /// reload the sheet: it runs while the grid commits the row, and replacing the rows or columns then ends the app.
    /// </summary>
    private async Task SaveCellChangeAsync(
        GradeCellViewModel cell,
        Func<Task> write,
        string failureMessage,
        string closedYearMessage,
        string? successMessage)
    {
        var saved = await RunAsync(write, failureMessage, closedYearMessage);
        if (!saved)
        {
            cell.HasError = true;
            return;
        }

        FindRow(cell)?.RecomputeAverages();
        if (SelectedCell == cell)
        {
            RefreshDetail();
        }

        if (successMessage is not null)
        {
            ShowSuccess(successMessage);
        }
    }

    /// <summary>
    /// Runs one write and reports a failure with fixed, translatable text; exception messages are diagnostic and
    /// never shown. A refusal because the year is closed only refreshes the lock state, so the page turns read-only
    /// instead of offering edits that fail again; the typed text stays and nothing is reloaded.
    /// <see cref="ClosedYearException"/> derives from <see cref="InvariantViolationException"/>, so it is caught
    /// first.
    /// </summary>
    private async Task<bool> RunAsync(Func<Task> operation, string failureMessage, string closedYearMessage)
    {
        _busyCount++;
        IsBusy = true;
        try
        {
            await operation();
            return true;
        }
        catch (ClosedYearException ex)
        {
            LogWriteRefused(ex);
            ShowError(closedYearMessage);
            await YearLock.RefreshAsync();
            return false;
        }
        catch (Exception ex) when (ex is InvariantViolationException or DbUpdateException)
        {
            LogWriteFailed(ex);
            ShowError(failureMessage);
            return false;
        }
        finally
        {
            _busyCount--;
            IsBusy = _busyCount > 0;
        }
    }

    /// <summary>The unsaved input of the sheet a question to the user was about.</summary>
    private sealed record DiscardedInput(IReadOnlyList<(IGradeSheetEditableCell Cell, string Text, UnsavedGradeDetails? Details)> Items);

    private GradeSheetRow? FindRow(GradeCellViewModel cell) => Rows.FirstOrDefault(r => r.StudentId == cell.StudentId);

    private static GradeSheetGrade ToSheetGrade(Grade grade) =>
        new(
            grade.Id,
            grade.GradeBucketId,
            grade.Value,
            GradingScale.TokenForValue(grade.Value),
            grade.RecordedOn,
            grade.Label,
            grade.Comment,
            grade.VoidedOn);

    private Task<bool> ConfirmDiscardAsync(string message, CancellationToken cancellationToken) =>
        ConfirmAsync(
            TextResources.Text("Core_DiscardChanges_Title"),
            message,
            TextResources.Text("Common_Discard"),
            TextResources.Text("Common_KeepEditing"),
            cancellationToken);

    private async Task<bool> ConfirmAsync(
        string title, string content, string primary, string close, CancellationToken cancellationToken)
    {
        var confirmation = await contentDialogService.ShowSimpleDialogAsync(
            new SimpleContentDialogCreateOptions
            {
                Title = title,
                Content = content,
                PrimaryButtonText = primary,
                CloseButtonText = close,
            },
            cancellationToken);

        return confirmation == ContentDialogResult.Primary;
    }

    private void ShowSuccess(string message) =>
        snackbar.Show(TextResources.Text("Common_Success"), message, ControlAppearance.Success, new SymbolIcon(SymbolRegular.CheckmarkCircle24), TimeSpan.FromSeconds(5));

    private void ShowError(string message) =>
        snackbar.Show(TextResources.Text("Common_Error"), message, ControlAppearance.Caution, new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(5));

    [LoggerMessage(Level = LogLevel.Error, Message = "Loading the grade sheet failed.")]
    private partial void LogLoadFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Saving a grade cell failed unexpectedly.")]
    private partial void LogCellSaveFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Reloading the grade sheet after the voided-grades toggle failed.")]
    private partial void LogVoidedToggleReloadFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A grade sheet change was refused because the school year is closed.")]
    private partial void LogWriteRefused(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A grade sheet change was rejected.")]
    private partial void LogWriteFailed(Exception exception);
}
