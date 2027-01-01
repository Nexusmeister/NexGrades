using System.Collections.ObjectModel;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NexGrades.App.Core;
using NexGrades.App.Localization;
using NexGrades.Data.Entities;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Subjects;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace NexGrades.App.Features.Subjects;

/// <summary>
/// Add and edit form for a subject: its name, short code and grade categories (bucket templates). The categories can
/// be added, renamed, reweighted, reordered, divided into subcategories, archived and restored; the rows and the
/// commands that change them are in <see cref="Editor"/>, and the layout rules are the Domain's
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
    private IReadOnlyList<BucketRowState> _loadedTemplates = [];

    [ObservableProperty] private string _title = TextResources.Text("Subjects_DetailPage_Add_Title");
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _shortCode = string.Empty;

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
        SetFormState(null, string.Empty, string.Empty, DefaultDetails());
    }

    /// <summary>Longest subject name the form accepts; for the text box's <c>MaxLength</c> and a counter.</summary>
    public int MaxNameLength { get; } = SubjectService.MaxNameLength;

    /// <summary>Longest short code the form accepts; for the text box's <c>MaxLength</c> and a counter.</summary>
    public int MaxShortCodeLength { get; } = SubjectService.MaxShortCodeLength;

    /// <summary>Longest category name the form accepts; for the text box's <c>MaxLength</c>.</summary>
    public int MaxTemplateNameLength { get; } = BucketTemplateLayout.MaxNameLength;

    /// <summary>True when the form edits an existing subject rather than adding a new one.</summary>
    public bool IsEditing => _editingSubjectId is not null;

    /// <summary>The rows, their commands and the live check; the page binds to it. The form has no year lock, so it is always writable.</summary>
    public BucketTreeEditor Editor { get; } = new(editsTemplates: true) { IsWritable = true };

    /// <summary>The active categories from top to bottom, see <see cref="BucketTreeEditor.Rows"/>.</summary>
    public ObservableCollection<BucketTemplateRow> Templates => Editor.Rows;

    /// <summary>The archived categories, see <see cref="BucketTreeEditor.ArchivedRows"/>.</summary>
    public ObservableCollection<BucketTemplateRow> ArchivedTemplates => Editor.ArchivedRows;

    /// <summary>True when there are archived categories.</summary>
    public bool HasArchivedTemplates => Editor.HasArchivedRows;

    /// <summary>The sum of the top-level weights, see <see cref="BucketTreeEditor.WeightTotalText"/>.</summary>
    public string WeightTotalText => Editor.WeightTotalText;

    /// <summary>The first problem with the categories, or <see langword="null"/>, see <see cref="BucketTreeEditor.IssueText"/>.</summary>
    public string? TemplateIssueText => Editor.IssueText;

    /// <summary>True when the categories cannot be saved as they are.</summary>
    public bool HasTemplateIssue => Editor.HasIssue;

    /// <summary>Appends a category, see <see cref="BucketTreeEditor"/>.</summary>
    public IRelayCommand AddTemplateCommand => Editor.AddCommand;

    /// <summary>Moves a category up among its siblings, see <see cref="BucketTreeEditor"/>.</summary>
    public IRelayCommand<BucketTemplateRow?> MoveTemplateUpCommand => Editor.MoveUpCommand;

    /// <summary>Moves a category down among its siblings, see <see cref="BucketTreeEditor"/>.</summary>
    public IRelayCommand<BucketTemplateRow?> MoveTemplateDownCommand => Editor.MoveDownCommand;

    /// <summary>Archives a category, see <see cref="BucketTreeEditor"/>.</summary>
    public IRelayCommand<BucketTemplateRow?> ArchiveTemplateCommand => Editor.ArchiveCommand;

    /// <summary>Restores an archived category, see <see cref="BucketTreeEditor"/>.</summary>
    public IRelayCommand<BucketTemplateRow?> RestoreTemplateCommand => Editor.RestoreCommand;

    private static string DefaultTemplateName => TextResources.Text("Subjects_DetailPage_Templates_DefaultName");

    /// <summary>
    /// True when the name, the short code or the categories differ from what was loaded (the add state for a new
    /// subject). A subject without categories compares against the default category it was shown with.
    /// </summary>
    private bool HasUnsavedChanges =>
        !string.Equals(Name.Trim(), _loadedName, StringComparison.Ordinal)
        || !string.Equals(ShortCode.Trim(), _loadedShortCode, StringComparison.Ordinal)
        || !Editor.Snapshot().SequenceEqual(_loadedTemplates);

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
        SetFormState(null, string.Empty, string.Empty, DefaultDetails());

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
    private void SetFormState(int? subjectId, string name, string shortCode, IReadOnlyList<BucketTemplateDetails> templates)
    {
        _editingSubjectId = subjectId;
        _loadedName = name.Trim();
        _loadedShortCode = shortCode.Trim();
        Name = name;
        ShortCode = shortCode;
        Editor.LoadTemplates(templates);
        _loadedTemplates = Editor.Snapshot();
        Title = TextResources.Text(subjectId is null ? "Subjects_DetailPage_Add_Title" : "Subjects_DetailPage_Edit_Title");
        OnPropertyChanged(nameof(IsEditing));
    }

    /// <summary>The layout of a new subject, as the editor loads it.</summary>
    private static List<BucketTemplateDetails> DefaultDetails() =>
        [.. BucketTemplateLayout.CreateDefault(DefaultTemplateName)
            .Select(d => new BucketTemplateDetails(d.Id, d.Name, d.Weight, d.IsArchived))];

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
        if (Editor.TryBuildTemplateDrafts() is not { } templates)
        {
            return;
        }

        var (saved, createdSubject) = await TryStoreAsync(templates, cancellationToken);
        if (!saved)
        {
            return;
        }

        _snackbar.Show(TextResources.Text("Common_Success"), TextResources.Text("Subjects_DetailPage_Saved"), ControlAppearance.Success, new SymbolIcon(SymbolRegular.CheckmarkCircle24), TimeSpan.FromSeconds(5));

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
