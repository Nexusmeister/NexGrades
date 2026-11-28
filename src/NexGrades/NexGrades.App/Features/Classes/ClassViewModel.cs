using System.Collections.ObjectModel;
using System.Data.Common;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using NexGrades.App.Core;
using NexGrades.App.Core.YearLock;
using NexGrades.App.Features.Export;
using NexGrades.App.Features.Grades;
using NexGrades.App.Infrastructure;
using NexGrades.App.Localization;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Services;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace NexGrades.App.Features.Classes;

/// <summary>
/// Add and edit form for a class. Editing changes the class name only. A new class also gets its own class group,
/// so it starts a new cohort. Saving is a write, so it follows the year lock: an existing class is guarded by its own
/// school year, a new class by the Active year (and there is no write without one).
/// </summary>
/// <param name="navigation">Navigates back after a save or a cancel.</param>
/// <param name="snackbar">Reports the outcome of a save.</param>
/// <param name="dbContextFactory">Creates the short-lived context for loading the class and its roster.</param>
/// <param name="classService">Creates and renames the class.</param>
/// <param name="exporter">Writes the class overview of a subject to an Excel file.</param>
/// <param name="fileSaveDialog">Asks where to save the export.</param>
/// <param name="pageNavigator">Opens the grade sheet of a subject.</param>
/// <param name="contentDialogService">Asks before unsaved input is discarded.</param>
/// <param name="yearLockFactory">Creates the lock view model that tracks whether the class's school year can be written.</param>
public partial class ClassViewModel(
    INavigationService navigation,
    ISnackbarService snackbar,
    IDbContextFactory<AppDbContext> dbContextFactory,
    ClassService classService,
    SubjectOverviewExporter exporter,
    IFileSaveDialogService fileSaveDialog,
    PageNavigator pageNavigator,
    IContentDialogService contentDialogService,
    YearLockViewModelFactory yearLockFactory) : ViewModel
{
    private int? _editingClassInstanceId;
    private int _loadVersion;
    private readonly LeaveGuard _leaveGuard = new(contentDialogService);
    private string _loadedName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ClassValidationMessage), nameof(HasClassValidationMessage))]
    [NotifyCanExecuteChangedFor(nameof(SaveClassCommand))]
    private string _name = string.Empty;

    [ObservableProperty] private string _title = TextResources.Text("Classes_ClassPage_Add_Title");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ClassValidationMessage), nameof(HasClassValidationMessage))]
    [NotifyCanExecuteChangedFor(nameof(SaveClassCommand))]
    private bool _isEditing;

    [ObservableProperty] private ObservableCollection<ClassStudentRow> _activeStudents = [];
    [ObservableProperty] private ObservableCollection<ClassStudentRow> _leftStudents = [];
    [ObservableProperty] private ObservableCollection<SubjectInstanceRow> _subjects = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportSubjectOverviewCommand))]
    private bool _isExporting;

    /// <summary>
    /// The lock of the school year this form writes to; Save is available only while it is writable. The page shows
    /// it with a <c>YearLockBar</c>.
    /// </summary>
    public YearLockViewModel YearLock { get; } = yearLockFactory.Create();

    /// <summary>Longest class name the form accepts; for the text box's <c>MaxLength</c> and a counter.</summary>
    public int MaxNameLength { get; } = ClassService.MaxNameLength;

    /// <summary>
    /// Why the class can't be saved yet, shown next to the form; <see langword="null"/> when the input is valid.
    /// When editing, a name that is unchanged from the loaded one is never too long, because a rolled-forward class
    /// can carry a name that is longer than the limit for new names.
    /// </summary>
    public string? ClassValidationMessage
    {
        get
        {
            var trimmed = Name.Trim();
            if (trimmed.Length == 0)
            {
                return TextResources.Text("Classes_ClassPage_Name_Required");
            }

            var unchanged = IsEditing && string.Equals(trimmed, _loadedName, StringComparison.Ordinal);
            return !unchanged && trimmed.Length > MaxNameLength
                ? TextResources.Format("Classes_ClassPage_Name_TooLong_Format", MaxNameLength)
                : null;
        }
    }

    /// <summary>True when <see cref="ClassValidationMessage"/> has something to show.</summary>
    public bool HasClassValidationMessage => ClassValidationMessage is not null;

    /// <summary>True when the class has at least one subject to export.</summary>
    public bool HasSubjects => Subjects.Count > 0;
    /// <summary>True when no subject is taught to the class.</summary>
    public bool HasNoSubjects => Subjects.Count == 0;

    partial void OnSubjectsChanged(ObservableCollection<SubjectInstanceRow> value)
    {
        OnPropertyChanged(nameof(HasSubjects));
        OnPropertyChanged(nameof(HasNoSubjects));
    }

    /// <summary>True when the roster has no students, neither active nor left.</summary>
    public bool HasNoStudents => ActiveStudents.Count == 0 && LeftStudents.Count == 0;
    /// <summary>True when at least one student has left the class.</summary>
    public bool HasLeftStudents => LeftStudents.Count > 0;

    partial void OnActiveStudentsChanged(ObservableCollection<ClassStudentRow> value) => OnPropertyChanged(nameof(HasNoStudents));

    partial void OnLeftStudentsChanged(ObservableCollection<ClassStudentRow> value)
    {
        OnPropertyChanged(nameof(HasNoStudents));
        OnPropertyChanged(nameof(HasLeftStudents));
    }

    /// <summary>
    /// Loads the class and its roster when the page opens for editing, with the class id as <paramref name="parameter"/>.
    /// Otherwise resets the form to the add state.
    /// </summary>
    protected override async Task OnNavigatedToAsync(object? parameter)
    {
        _leaveGuard.Reset();
        _editingClassInstanceId = parameter as int?;

        ActiveStudents = [];
        LeftStudents = [];
        Subjects = [];
        IsEditing = false;
        _loadedName = string.Empty;
        Name = string.Empty;
        Title = TextResources.Text("Classes_ClassPage_Add_Title");

        // Subscribed here rather than in a constructor; removing first keeps repeated visits from stacking handlers.
        YearLock.WritabilityChanged -= OnYearLockWritabilityChanged;
        YearLock.WritabilityChanged += OnYearLockWritabilityChanged;

        var version = ++_loadVersion;
        await using var db = await dbContextFactory.CreateDbContextAsync();

        if (_editingClassInstanceId is not { } id)
        {
            await ShowActiveYearLockAsync(db, version);
            return;
        }

        var existing = await db.ClassInstances.AsNoTracking().FirstOrDefaultAsync(ci => ci.Id == id);
        if (version != _loadVersion)
        {
            return;
        }

        if (existing is null)
        {
            _editingClassInstanceId = null;
            await ShowActiveYearLockAsync(db, version);
            return;
        }

        await YearLock.ShowAsync(existing.SchoolYearId);
        if (version != _loadVersion)
        {
            return;
        }

        _loadedName = existing.Name;
        Name = existing.Name;
        Title = TextResources.Text("Classes_ClassPage_Edit_Title");
        IsEditing = true;

        await LoadRosterAsync(db, id, version);
    }

    /// <summary>Loads the roster and the subjects of the class; a superseded run assigns nothing.</summary>
    private async Task LoadRosterAsync(AppDbContext db, int id, int version)
    {
        var enrollments = await db.Enrollments.AsNoTracking()
            .Where(e => e.ClassInstanceId == id)
            .OrderBy(e => e.Student.LastName).ThenBy(e => e.Student.FirstName)
            .Select(e => new { e.StudentId, e.Student.FirstName, e.Student.LastName, e.JoinedOn, e.LeftOn })
            .ToListAsync();
        if (version != _loadVersion)
        {
            return;
        }

        // Left students are listed separately so the active roster matches the class's current size.
        var culture = CultureInfo.CurrentCulture;
        ClassStudentRow ToRow(string first, string last, int studentId, DateTime joined, DateTime? left) => new(
            studentId,
            string.Format(culture, "{0}, {1}", last, first),
            left is { } l
                ? string.Format(culture, "{0:d} - {1:d}", joined, l)
                : string.Format(culture, "{0:d}", joined));

        ActiveStudents = enrollments.Where(e => e.LeftOn is null)
            .Select(e => ToRow(e.FirstName, e.LastName, e.StudentId, e.JoinedOn, null)).ToObservableCollection();
        LeftStudents = enrollments.Where(e => e.LeftOn is not null)
            .Select(e => ToRow(e.FirstName, e.LastName, e.StudentId, e.JoinedOn, e.LeftOn)).ToObservableCollection();

        var subjects = await db.SubjectInstances.AsNoTracking()
            .Where(si => si.ClassInstanceId == id)
            .OrderBy(si => si.Subject.Name)
            .Select(si => new SubjectInstanceRow(si.Id, si.Subject.Name))
            .ToListAsync();
        if (version != _loadVersion)
        {
            return;
        }

        Subjects = subjects.ToObservableCollection();
    }

    /// <summary>
    /// Points the lock at the Active school year, which is where a new class is created; no Active year means no
    /// lock state, so the form is not writable.
    /// </summary>
    private async Task ShowActiveYearLockAsync(AppDbContext db, int version)
    {
        var activeYearId = await db.SchoolYears.AsNoTracking()
            .Where(sy => sy.Status == SchoolYearStatus.Active)
            .Select(sy => (int?)sy.Id)
            .FirstOrDefaultAsync();
        if (version != _loadVersion)
        {
            return;
        }

        await YearLock.ShowAsync(activeYearId);
    }

    /// <summary>Re-evaluates Save when the lock state of the class's year changes. It never touches the typed name.</summary>
    private void OnYearLockWritabilityChanged(object? sender, EventArgs e) => SaveClassCommand.NotifyCanExecuteChanged();

    /// <summary>Opens the grade sheet of one subject taught to the class.</summary>
    /// <param name="row">The subject row.</param>
    [RelayCommand]
    private void OpenGrades(SubjectInstanceRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        pageNavigator.NavigateWithHierarchy<GradeSheetPage>(row.SubjectInstanceId);
    }

    private bool CanExportSubjectOverview() => !IsExporting;

    /// <summary>Asks for a file and exports the class overview of one subject to it as an Excel workbook.</summary>
    [RelayCommand(CanExecute = nameof(CanExportSubjectOverview))]
    private async Task ExportSubjectOverviewAsync(SubjectInstanceRow row, CancellationToken cancellationToken = default)
    {
        IsExporting = true;
        try
        {
            var table = await exporter.BuildAsync(row.SubjectInstanceId, cancellationToken);
            var path = fileSaveDialog.SelectSaveFile(SubjectOverviewExporter.SuggestFileName(table));
            if (path is null)
            {
                return;
            }

            await exporter.ExportAsync(table, path, cancellationToken);
            snackbar.Show(TextResources.Text("Common_Success"), TextResources.Format("Classes_ClassPage_Export_Success_Format", Path.GetFileName(path)), ControlAppearance.Success, new SymbolIcon(SymbolRegular.CheckmarkCircle32), TimeSpan.FromSeconds(5));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            snackbar.Show(TextResources.Text("Common_Error"), TextResources.Text("Classes_ClassPage_Export_SaveFailed"), ControlAppearance.Caution, new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(5));
        }
        catch (Exception ex) when (ex is InvariantViolationException or DbException)
        {
            snackbar.Show(TextResources.Text("Common_Error"), TextResources.Text("Classes_ClassPage_Export_CreateFailed"), ControlAppearance.Caution, new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(5));
        }
        finally
        {
            IsExporting = false;
        }
    }

    private bool CanSaveClass() => ClassValidationMessage is null && YearLock.IsWritable;

    [RelayCommand(CanExecute = nameof(CanSaveClass))]
    private async Task SaveClassAsync(CancellationToken cancellationToken = default)
    {
        var editId = _editingClassInstanceId;
        try
        {
            if (editId is { } id)
            {
                await classService.RenameClassAsync(id, Name, cancellationToken);
            }
            else
            {
                await classService.CreateClassAsync(Name, cancellationToken);
            }
        }
        catch (ClosedYearException)
        {
            snackbar.Show(
                TextResources.Text("Common_Error"),
                TextResources.Text(editId is null ? "Classes_ClassPage_Create_ClosedYear" : "Classes_ClassPage_Rename_ClosedYear"),
                ControlAppearance.Caution, new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(5));
            await YearLock.RefreshAsync(cancellationToken);
            return;
        }
        catch (Exception ex) when (ex is InvariantViolationException or DbUpdateException)
        {
            snackbar.Show(
                TextResources.Text("Common_Error"),
                TextResources.Format(editId is null ? "Classes_ClassPage_Create_Failed_Format" : "Classes_ClassPage_Rename_Failed_Format", MaxNameLength),
                ControlAppearance.Caution,
                new SymbolIcon(SymbolRegular.ErrorCircle24),
                TimeSpan.FromSeconds(5));
            return;
        }

        snackbar.Show(TextResources.Text("Common_Success"), TextResources.Text("Classes_ClassPage_Saved"), ControlAppearance.Success, new SymbolIcon(SymbolRegular.CheckmarkCircle32), TimeSpan.FromSeconds(5));
        _leaveGuard.LeaveWithoutPrompt(navigation.GoBack);
    }

    /// <summary>True when the typed class name differs from the loaded one (empty for a new class).</summary>
    private bool HasUnsavedChanges => !string.Equals(Name.Trim(), _loadedName.Trim(), StringComparison.Ordinal);

    /// <summary>Goes back without saving, asking first when the name has been changed.</summary>
    [RelayCommand]
    private Task CancelAsync(CancellationToken cancellationToken = default) =>
        _leaveGuard.CancelAsync(HasUnsavedChanges, navigation.GoBack, cancellationToken);

    /// <summary>Asks before sidebar navigation or the back button leaves the page with a changed name.</summary>
    public override Task<bool> CanLeaveAsync(CancellationToken cancellationToken = default) =>
        _leaveGuard.CanLeaveAsync(HasUnsavedChanges, cancellationToken);
}
