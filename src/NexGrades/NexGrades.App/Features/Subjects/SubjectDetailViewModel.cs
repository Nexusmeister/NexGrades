using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NexGrades.App.Core;
using NexGrades.App.Localization;
using NexGrades.Data.Entities;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Services;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace NexGrades.App.Features.Subjects;

/// <summary>
/// Add and edit form for a subject: its name, short code and grade categories (bucket templates). The categories can
/// be added, renamed, reweighted, reordered, archived and restored; the layout rules are the Domain's
/// (<see cref="BucketTemplateLayout"/>), checked live so the form shows the first problem before saving. Template
/// edits apply only to subject instances created afterwards. The subject is not year-scoped, so the page has no
/// year lock.
/// </summary>
/// <remarks>
/// A new subject starts with the default category; so does an existing subject that has none yet, and the default is
/// stored only when the subject is saved. A freshly constructed view model is already in the add state.
/// </remarks>
public partial class SubjectDetailViewModel : ViewModel
{
    private readonly INavigationService _navigation;
    private readonly ISnackbarService _snackbar;
    private readonly SubjectService _subjectService;
    private readonly SubjectClassAssigner _classAssigner;
    private readonly LeaveGuard _leaveGuard;
    private readonly ILogger<SubjectDetailViewModel> _logger;
    private int _loadVersion;
    private bool _loadFailed;
    private int? _editingSubjectId;
    private string _loadedName = string.Empty;
    private string _loadedShortCode = string.Empty;
    private List<(int? Id, string Name, string Weight, bool IsArchived)> _loadedTemplates = [];

    [ObservableProperty] private string _title = TextResources.Text("Subjects_DetailPage_Add_Title");
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _shortCode = string.Empty;

    /// <summary>The sum of the active categories' weights that can be read, worded for display.</summary>
    [ObservableProperty] private string _weightTotalText = string.Empty;

    /// <summary>The first problem with the categories, worded for display; <see langword="null"/> when they can be saved.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTemplateIssue))]
    private string? _templateIssueText;

    /// <summary>Creates the form in the add state, with the default category.</summary>
    /// <param name="navigation">Navigates back after a save or a cancel.</param>
    /// <param name="snackbar">Reports the outcome of a save.</param>
    /// <param name="subjectService">Loads, validates and saves the subject.</param>
    /// <param name="contentDialogService">Asks before unsaved input is discarded.</param>
    /// <param name="classAssigner">Offers to assign a newly saved subject to classes.</param>
    /// <param name="logger">Records failed loads and saves, without record content.</param>
    public SubjectDetailViewModel(INavigationService navigation, ISnackbarService snackbar, SubjectService subjectService, IContentDialogService contentDialogService, SubjectClassAssigner classAssigner, ILogger<SubjectDetailViewModel> logger)
    {
        _logger = logger;
        _navigation = navigation;
        _snackbar = snackbar;
        _subjectService = subjectService;
        _classAssigner = classAssigner;
        _leaveGuard = new LeaveGuard(contentDialogService);
        SetFormState(null, string.Empty, string.Empty, BucketTemplateLayout.CreateDefault(DefaultTemplateName));
    }

    /// <summary>Longest subject name the form accepts; for the text box's <c>MaxLength</c> and a counter.</summary>
    public int MaxNameLength { get; } = SubjectService.MaxNameLength;

    /// <summary>Longest short code the form accepts; for the text box's <c>MaxLength</c> and a counter.</summary>
    public int MaxShortCodeLength { get; } = SubjectService.MaxShortCodeLength;

    /// <summary>Longest category name the form accepts; for the text box's <c>MaxLength</c>.</summary>
    public int MaxTemplateNameLength { get; } = BucketTemplateLayout.MaxNameLength;

    /// <summary>True when the form edits an existing subject rather than adding a new one.</summary>
    public bool IsEditing => _editingSubjectId is not null;

    /// <summary>The active categories in display order; their weights must add up to 100.</summary>
    public ObservableCollection<BucketTemplateRow> Templates { get; } = [];

    /// <summary>The archived categories. They are read-only and can only be restored.</summary>
    public ObservableCollection<BucketTemplateRow> ArchivedTemplates { get; } = [];

    /// <summary>True when there are archived categories to show.</summary>
    public bool HasArchivedTemplates => ArchivedTemplates.Count > 0;

    /// <summary>True when <see cref="TemplateIssueText"/> holds a problem to show.</summary>
    public bool HasTemplateIssue => TemplateIssueText is not null;

    private static string DefaultTemplateName => TextResources.Text("Subjects_DetailPage_Templates_DefaultName");

    /// <summary>
    /// True when the name, the short code or the categories differ from what was loaded (the add state for a new
    /// subject). A subject without categories compares against the default category it was shown with.
    /// </summary>
    private bool HasUnsavedChanges =>
        !string.Equals(Name.Trim(), _loadedName, StringComparison.Ordinal)
        || !string.Equals(ShortCode.Trim(), _loadedShortCode, StringComparison.Ordinal)
        || !SnapshotTemplates().SequenceEqual(_loadedTemplates);

    /// <summary>
    /// Loads the subject when the page opens for editing, with the subject id as <paramref name="parameter"/>.
    /// Otherwise resets the form to the add state.
    /// </summary>
    protected override async Task OnNavigatedToAsync(object? parameter)
    {
        _leaveGuard.Reset();
        var version = ++_loadVersion;
        _loadFailed = false;
        IsLoading = false;
        SaveCommand.NotifyCanExecuteChanged();
        SetFormState(null, string.Empty, string.Empty, BucketTemplateLayout.CreateDefault(DefaultTemplateName));

        if (parameter is not int id)
        {
            return;
        }

        // The form shows the add state until the subject has arrived, so saving must be impossible meanwhile.
        IsLoading = true;
        try
        {
            var subject = await _subjectService.GetSubjectForEditAsync(id, DefaultTemplateName);
            if (version != _loadVersion)
            {
                return;
            }

            if (subject is null)
            {
                _loadFailed = true;
                _snackbar.Show(TextResources.Text("Common_Error"), TextResources.Text("Subjects_DetailPage_NotFound"), ControlAppearance.Caution, new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(5));
                return;
            }

            SetFormState(subject.Id, subject.Name, subject.ShortCode, subject.Templates);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogLoadFailed(ex);
            if (version == _loadVersion)
            {
                _loadFailed = true;
                ShowError(TextResources.Text("Subjects_DetailPage_LoadFailed"));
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

    /// <summary>
    /// True while an existing subject is being loaded. The form still shows the add state then, so saving is disabled
    /// until the load has finished.
    /// </summary>
    public bool IsLoading
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                SaveCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Saving is allowed once no load is running and the requested subject was found.</summary>
    private bool CanSave => !IsLoading && !_loadFailed;

    /// <summary>Sets the mode, the values and the loaded baseline together, so the leave guard compares against what was loaded.</summary>
    private void SetFormState(int? subjectId, string name, string shortCode, IReadOnlyList<BucketTemplateDraft> templates)
    {
        _editingSubjectId = subjectId;
        _loadedName = name.Trim();
        _loadedShortCode = shortCode.Trim();
        Name = name;
        ShortCode = shortCode;
        ReplaceTemplates(templates);
        _loadedTemplates = SnapshotTemplates();
        Title = TextResources.Text(subjectId is null ? "Subjects_DetailPage_Add_Title" : "Subjects_DetailPage_Edit_Title");
        OnPropertyChanged(nameof(IsEditing));
    }

    /// <summary>Replaces both category lists with rows for <paramref name="templates"/>, active and archived apart.</summary>
    private void ReplaceTemplates(IReadOnlyList<BucketTemplateDraft> templates)
    {
        foreach (var row in Templates.Concat(ArchivedTemplates))
        {
            row.PropertyChanged -= OnTemplateRowPropertyChanged;
        }

        Templates.Clear();
        ArchivedTemplates.Clear();

        var culture = CultureInfo.CurrentCulture;
        foreach (var draft in templates)
        {
            var row = BucketTemplateRow.FromDraft(draft, culture);
            row.PropertyChanged += OnTemplateRowPropertyChanged;
            (row.IsArchived ? ArchivedTemplates : Templates).Add(row);
        }

        OnTemplatesChanged();
    }

    /// <summary>The categories as compared by the leave guard: active ones in order, then archived ones.</summary>
    private List<(int? Id, string Name, string Weight, bool IsArchived)> SnapshotTemplates() =>
        [.. Templates.Concat(ArchivedTemplates)
            .Select(row => (row.Id, (row.Name ?? string.Empty).Trim(), (row.WeightText ?? string.Empty).Trim(), row.IsArchived))];

    /// <summary>Appends a new, empty category at the end of the active list.</summary>
    [RelayCommand]
    private void AddTemplate()
    {
        var row = new BucketTemplateRow();
        row.PropertyChanged += OnTemplateRowPropertyChanged;
        Templates.Add(row);
        OnTemplatesChanged();
    }

    private bool CanMoveTemplateUp(BucketTemplateRow? row) => row is not null && Templates.IndexOf(row) > 0;

    /// <summary>Moves a category one place up.</summary>
    [RelayCommand(CanExecute = nameof(CanMoveTemplateUp))]
    private void MoveTemplateUp(BucketTemplateRow? row)
    {
        if (!CanMoveTemplateUp(row))
        {
            return;
        }

        var index = Templates.IndexOf(row!);
        Templates.Move(index, index - 1);
        OnTemplatesChanged();
    }

    private bool CanMoveTemplateDown(BucketTemplateRow? row) =>
        row is not null && Templates.IndexOf(row) is var index && index >= 0 && index < Templates.Count - 1;

    /// <summary>Moves a category one place down.</summary>
    [RelayCommand(CanExecute = nameof(CanMoveTemplateDown))]
    private void MoveTemplateDown(BucketTemplateRow? row)
    {
        if (!CanMoveTemplateDown(row))
        {
            return;
        }

        var index = Templates.IndexOf(row!);
        Templates.Move(index, index + 1);
        OnTemplatesChanged();
    }

    // A saved category with a blank or too long name cannot be archived: the archived row is read-only, so the user
    // could no longer fix the name that the save then rejects.
    private bool CanArchiveTemplate(BucketTemplateRow? row) =>
        row is not null
        && Templates.Contains(row)
        && Templates.Count > 1
        && (row.Id is null || IsValidTemplateName(row.Name));

    private static bool IsValidTemplateName(string? name)
    {
        var length = (name ?? string.Empty).Trim().Length;
        return length > 0 && length <= BucketTemplateLayout.MaxNameLength;
    }

    /// <summary>
    /// Archives a saved category (it moves to the archived list and is stored as archived on save), or simply removes
    /// a category added in this edit. At least one active category always remains.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanArchiveTemplate))]
    private void ArchiveTemplate(BucketTemplateRow? row)
    {
        if (!CanArchiveTemplate(row))
        {
            return;
        }

        Templates.Remove(row!);
        if (row!.Id is null)
        {
            row.PropertyChanged -= OnTemplateRowPropertyChanged;
        }
        else
        {
            // The archived row is read-only and save stores LoadedWeight when the typed text is not a number, so show
            // that weight rather than the unreadable text.
            if (row.LoadedWeight is not null && !row.TryGetWeight(CultureInfo.CurrentCulture, out _))
            {
                row.ResetWeightText(CultureInfo.CurrentCulture);
            }

            row.IsArchived = true;
            ArchivedTemplates.Add(row);
        }

        OnTemplatesChanged();
    }

    private bool CanRestoreTemplate(BucketTemplateRow? row) => row is not null && ArchivedTemplates.Contains(row);

    /// <summary>Restores an archived category to the end of the active list.</summary>
    [RelayCommand(CanExecute = nameof(CanRestoreTemplate))]
    private void RestoreTemplate(BucketTemplateRow? row)
    {
        if (!CanRestoreTemplate(row))
        {
            return;
        }

        ArchivedTemplates.Remove(row!);
        row!.IsArchived = false;
        Templates.Add(row);
        OnTemplatesChanged();
    }

    private void OnTemplateRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BucketTemplateRow.Name))
        {
            ArchiveTemplateCommand.NotifyCanExecuteChanged();
        }

        UpdateTemplateSummary();
    }

    /// <summary>Refreshes everything that depends on the lists themselves: the command states, the archived flag and the summary.</summary>
    private void OnTemplatesChanged()
    {
        for (var index = 0; index < Templates.Count; index++)
        {
            Templates[index].Number = index + 1;
        }

        OnPropertyChanged(nameof(HasArchivedTemplates));
        MoveTemplateUpCommand.NotifyCanExecuteChanged();
        MoveTemplateDownCommand.NotifyCanExecuteChanged();
        ArchiveTemplateCommand.NotifyCanExecuteChanged();
        RestoreTemplateCommand.NotifyCanExecuteChanged();
        UpdateTemplateSummary();
    }

    /// <summary>Recomputes the weight total and the first problem with the categories.</summary>
    private void UpdateTemplateSummary()
    {
        var formatCulture = CultureInfo.CurrentCulture;
        var total = 0m;
        foreach (var row in Templates)
        {
            if (row.TryGetWeight(formatCulture, out var weight))
            {
                total += weight;
            }
        }

        WeightTotalText = TextResources.Format("Subjects_DetailPage_Templates_Total_Format", total);
        TemplateIssueText = FindTemplateIssue();
    }

    /// <summary>
    /// Words the first problem with the categories: an active weight that is not a number, otherwise the first
    /// finding of <see cref="BucketTemplateLayout.Validate"/>. <see langword="null"/> when the categories can be saved.
    /// </summary>
    private string? FindTemplateIssue()
    {
        var textCulture = CultureInfo.CurrentUICulture;
        var formatCulture = CultureInfo.CurrentCulture;
        var drafts = TryBuildDrafts(out var invalidWeightPosition);
        if (drafts is null)
        {
            return BucketTemplateIssueText.InvalidWeight(invalidWeightPosition, textCulture, formatCulture);
        }

        var issues = BucketTemplateLayout.Validate(drafts);
        return issues.Count == 0 ? null : BucketTemplateIssueText.Format(issues[0], textCulture, formatCulture);
    }

    /// <summary>
    /// Builds the layout for the Domain: the active categories first, then the archived ones, so a finding's position
    /// plus one is the row number the form shows. <see langword="null"/> when an active weight is not a number, with
    /// that row's index in <paramref name="invalidWeightPosition"/>.
    /// </summary>
    private List<BucketTemplateDraft>? TryBuildDrafts(out int invalidWeightPosition)
    {
        var culture = CultureInfo.CurrentCulture;
        var drafts = new List<BucketTemplateDraft>(Templates.Count + ArchivedTemplates.Count);
        for (var index = 0; index < Templates.Count; index++)
        {
            var row = Templates[index];
            if (!row.TryGetWeight(culture, out var weight))
            {
                invalidWeightPosition = index;
                return null;
            }

            drafts.Add(row.ToDraft(weight));
        }

        // An archived row is read-only; if its weight text cannot be read, the weight it was loaded with is kept.
        foreach (var row in ArchivedTemplates)
        {
            drafts.Add(row.ToDraft(row.TryGetWeight(culture, out var weight) ? weight : row.LoadedWeight ?? 0m));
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

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        if (!CanSave)
        {
            return;
        }

        if (Name.Trim().Length > MaxNameLength)
        {
            ShowError(TextResources.Format("Subjects_DetailPage_Name_TooLong_Format", MaxNameLength));
            return;
        }

        if (ShortCode.Trim().Length > MaxShortCodeLength)
        {
            ShowError(TextResources.Format("Subjects_DetailPage_ShortCode_TooLong_Format", MaxShortCodeLength));
            return;
        }

        if (TemplateIssueText is { } templateIssue)
        {
            ShowError(templateIssue);
            return;
        }

        // Not null here: an active weight that is not a number sets TemplateIssueText.
        if (TryBuildDrafts(out _) is not { } templates)
        {
            return;
        }

        var (saved, createdSubject) = await TryStoreAsync(templates, cancellationToken);
        if (!saved)
        {
            return;
        }

        _snackbar.Show(TextResources.Text("Common_Success"), TextResources.Text("Subjects_DetailPage_Saved"), ControlAppearance.Success, new SymbolIcon(SymbolRegular.CheckmarkCircle32), TimeSpan.FromSeconds(5));

        // Only a new subject has no classes yet. The offer reports its own failures and skipping it leaves as before; the
        // running command keeps a second Save click from starting while the dialog is open.
        try
        {
            if (createdSubject is not null)
            {
                await TryOfferClassesAsync(createdSubject, cancellationToken);
            }
        }
        finally
        {
            // Always leave once saved, so a second Save cannot create the subject again.
            _leaveGuard.LeaveWithoutPrompt(_navigation.GoBack);
        }
    }

    /// <summary>Offers the class assignment for a newly created subject and logs, rather than throws, any failure.</summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types",
        Justification = "The subject is already stored: whatever the offer throws, the page must still leave.")]
    private async Task TryOfferClassesAsync(Subject createdSubject, CancellationToken cancellationToken)
    {
        try
        {
            await _classAssigner.OfferAsync(createdSubject.Id, createdSubject.Name, cancellationToken);
        }
        catch (Exception ex)
        {
            LogClassOfferFailed(ex);
        }
    }

    /// <summary>
    /// Stores the form as a new or an existing subject and reports a refused or failed save on a snackbar.
    /// </summary>
    /// <returns>
    /// Whether the save succeeded, and the created subject when it was new (<see langword="null"/> for an update).
    /// </returns>
    private async Task<(bool Saved, Subject? Created)> TryStoreAsync(
        IReadOnlyList<BucketTemplateDraft> templates, CancellationToken cancellationToken)
    {
        try
        {
            if (_editingSubjectId is { } id)
            {
                await _subjectService.UpdateSubjectAsync(id, Name, ShortCode, templates, cancellationToken);
                return (true, null);
            }

            return (true, await _subjectService.CreateSubjectAsync(Name, ShortCode, templates, cancellationToken));
        }
        catch (InvariantViolationException ex)
        {
            // A rule the form could not check itself, such as an empty name or short code; the Domain message is redacted in the log.
            LogSaveRejected(ex);
            ShowError(TextResources.Format(
                "Subjects_DetailPage_Save_Failed_Format", SubjectService.MaxNameLength, SubjectService.MaxShortCodeLength));
        }
        catch (Exception ex) when (ex is DbUpdateException or DbException or InvalidOperationException)
        {
            LogSaveFailed(ex);
            ShowError(TextResources.Text("Subjects_DetailPage_Save_Failed_Generic"));
        }

        return (false, null);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Loading the subject for editing failed.")]
    private partial void LogLoadFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Saving the subject was rejected by a business rule.")]
    private partial void LogSaveRejected(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Saving the subject failed.")]
    private partial void LogSaveFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Offering the new subject to classes failed.")]
    private partial void LogClassOfferFailed(Exception exception);

    private void ShowError(string message) =>
        _snackbar.Show(TextResources.Text("Common_Error"), message, ControlAppearance.Caution, new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(5));
}
