using System.Collections.ObjectModel;
using System.Data.Common;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NexGrades.App.Core;
using NexGrades.App.Core.SelectItems;
using NexGrades.App.Core.YearLock;
using NexGrades.App.Features.Export;
using NexGrades.App.Features.Grades;
using NexGrades.App.Infrastructure;
using NexGrades.App.Localization;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Classes;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Students;
using NexGrades.Domain.Subjects;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace NexGrades.App.Features.Classes;

/// <summary>
/// Add and edit form for a class. Editing changes the class name and the grade level, and an Active class of the Active year can have
/// subjects assigned and unassigned. A new class also gets its own class group, so it starts a new cohort. Changing
/// a student's joined date in the roster is a write too. Saving, subject changes and joined date changes follow the
/// year lock: an existing class is guarded by its own school year, a new class by the Active year (and there is no
/// write without one).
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
/// <param name="subjectAssignment">Lists, assigns and unassigns the subjects of the class.</param>
/// <param name="selectItemsDialog">Asks which subjects to assign.</param>
/// <param name="enrollmentService">Changes the joined date of a student in the class.</param>
/// <param name="logger">Records a failed read of the class subjects or roster.</param>
public partial class ClassViewModel(
    INavigationService navigation,
    ISnackbarService snackbar,
    IDbContextFactory<AppDbContext> dbContextFactory,
    ClassService classService,
    SubjectOverviewExporter exporter,
    IFileSaveDialogService fileSaveDialog,
    PageNavigator pageNavigator,
    IContentDialogService contentDialogService,
    YearLockViewModelFactory yearLockFactory,
    SubjectAssignmentService subjectAssignment,
    ISelectItemsDialogService selectItemsDialog,
    EnrollmentService enrollmentService,
    ILogger<ClassViewModel> logger) : ViewModel
{
    private int? _editingClassInstanceId;
    private int _loadVersion;
    private int _subjectsVersion;
    private int _rosterVersion;
    private readonly LeaveGuard _leaveGuard = new(contentDialogService);
    private string _loadedName = string.Empty;
    private int? _loadedGradeLevel;

    /// <summary>The catalogue subjects that can still be assigned, from the latest subjects read.</summary>
    private IReadOnlyList<AssignableSubject> _assignable = [];

    /// <summary>Set while an assign or unassign runs, so a second click cannot start another change.</summary>
    private bool _isChangingSubjects;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ClassValidationMessage), nameof(HasClassValidationMessage))]
    [NotifyPropertyChangedFor(nameof(ShowGradeLevelUnsavedHint))]
    [NotifyCanExecuteChangedFor(nameof(SaveClassCommand), nameof(AssignSubjectsCommand))]
    private string _name = string.Empty;

    /// <summary>The chosen entry of <see cref="GradeLevelChoices"/>; saved with the name.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowGradeLevelUnsavedHint))]
    [NotifyCanExecuteChangedFor(nameof(AssignSubjectsCommand))]
    private GradeLevelOption? _selectedGradeLevel;

    [ObservableProperty] private string _title = TextResources.Text("Classes_ClassPage_Add_Title");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ClassValidationMessage), nameof(HasClassValidationMessage))]
    [NotifyPropertyChangedFor(nameof(ShowSubjectActions), nameof(ShowSubjectsReadOnlyHint))]
    [NotifyPropertyChangedFor(nameof(IsNameEditable), nameof(IsNameReadOnly), nameof(NameReadOnlyHint), nameof(HasNameReadOnlyHint))]
    [NotifyPropertyChangedFor(nameof(IsGradeLevelEditable), nameof(ShowGradeLevelUnsavedHint))]
    [NotifyCanExecuteChangedFor(nameof(SaveClassCommand), nameof(AssignSubjectsCommand))]
    private bool _isEditing;

    /// <summary>The status of the class being edited; only an Active class can be renamed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNameEditable), nameof(IsNameReadOnly), nameof(NameReadOnlyHint), nameof(HasNameReadOnlyHint))]
    [NotifyPropertyChangedFor(nameof(IsGradeLevelEditable))]
    [NotifyCanExecuteChangedFor(nameof(SaveClassCommand))]
    private ClassInstanceStatus _instanceStatus = ClassInstanceStatus.Active;

    /// <summary>For a rolled-forward class, the name of its successor, or <see langword="null"/> when unknown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameReadOnlyHint))]
    private string? _successorName;

    /// <summary>
    /// Whether subjects can be assigned and unassigned in this class: only in an Active class of the Active school year.
    /// The year lock is separate; the commands also need <see cref="YearLockViewModel.IsWritable"/>.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSubjectActions), nameof(ShowSubjectsReadOnlyHint), nameof(ShowGradeLevelUnsavedHint))]
    [NotifyCanExecuteChangedFor(nameof(AssignSubjectsCommand))]
    private bool _canChangeSubjects;

    /// <summary>
    /// Whether the subjects of the shown class have been read. Until then neither the subject actions nor the read-only
    /// hint show, so the hint does not flash while the class is still loading.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSubjectActions), nameof(ShowSubjectsReadOnlyHint), nameof(ShowGradeLevelUnsavedHint))]
    private bool _subjectsLoaded;

    [ObservableProperty] private ObservableCollection<ClassStudentRow> _activeStudents = [];
    [ObservableProperty] private ObservableCollection<ClassStudentRow> _leftStudents = [];
    [ObservableProperty] private ObservableCollection<SubjectInstanceRow> _subjects = [];

    /// <summary>The roster row whose joined date is being edited, or <see langword="null"/> when none is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingJoinedOn))]
    [NotifyCanExecuteChangedFor(nameof(SaveJoinedOnCommand))]
    private ClassStudentRow? _editingJoinedStudent;

    /// <summary>The date typed for <see cref="EditingJoinedStudent"/>; bind a <c>DatePicker.SelectedDate</c> to it.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveJoinedOnCommand))]
    private DateTime? _joinedOnInput;

    /// <summary>
    /// First day of the class's school year; the earliest joined date, for the date picker's <c>DisplayDateStart</c>.
    /// The latest one differs per student: <see cref="ClassStudentRow.LatestJoinedOn"/>.
    /// </summary>
    [ObservableProperty] private DateTime _earliestJoinedOn;

    /// <summary>True while a joined date is being edited.</summary>
    public bool IsEditingJoinedOn => EditingJoinedStudent is not null;

    /// <summary>Set while a joined date save runs, so a second click cannot start another one.</summary>
    private bool _isSavingJoinedOn;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportSubjectOverviewCommand))]
    private bool _isExporting;

    /// <summary>
    /// The lock of the school year this form writes to; Save is available only while it is writable. The page shows
    /// it with a <c>YearLockBar</c>.
    /// </summary>
    public YearLockViewModel YearLock { get; } = yearLockFactory.Create();

    /// <summary>
    /// The choices of the class's grade level: "Automatic", worded after the typed name, and the levels. Shown for an
    /// existing class only.
    /// </summary>
    public ObservableCollection<GradeLevelOption> GradeLevelChoices { get; } = GradeLevelOptions.Create(string.Empty);

    /// <summary>True for an existing class that is Active; like the name, Save then follows the year lock.</summary>
    public bool IsGradeLevelEditable => IsEditing && InstanceStatus == ClassInstanceStatus.Active;

    /// <summary>
    /// True while the typed name or the chosen level gives the class another grade level than the stored ones, and a
    /// subject that can be assigned has layouts for grade levels. A subject gets the layout of the stored level and keeps
    /// it, so nothing can be assigned until the class is saved.
    /// </summary>
    private bool HasUnsavedEffectiveGradeLevel =>
        IsEditing
        && _assignable.Any(s => s.HasLevelLayout)
        && GradeLevels.Resolve(SelectedGradeLevel?.Level, Name) != GradeLevels.Resolve(_loadedGradeLevel, _loadedName);

    /// <summary>True when the page says why subjects cannot be assigned: the grade level is not saved yet.</summary>
    public bool ShowGradeLevelUnsavedHint => ShowSubjectActions && HasUnsavedEffectiveGradeLevel;

    partial void OnNameChanged(string value) => GradeLevelOptions.UpdateAutomatic(GradeLevelChoices, value);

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

    /// <summary>True for a new class and for an Active one; a rolled-forward or archived class keeps its name.</summary>
    public bool IsNameEditable => !IsEditing || InstanceStatus == ClassInstanceStatus.Active;

    /// <summary>True when the name is shown but cannot be changed; bind the name box's <c>IsReadOnly</c> to it.</summary>
    public bool IsNameReadOnly => !IsNameEditable;

    /// <summary>Explains why the name is read-only, or <see langword="null"/> when it can be edited.</summary>
    public string? NameReadOnlyHint
    {
        get
        {
            if (IsNameEditable)
            {
                return null;
            }

            return InstanceStatus switch
            {
                ClassInstanceStatus.Archived => TextResources.Text("Classes_ClassPage_Name_ReadOnly_Archived"),
                ClassInstanceStatus.RolledForward when SuccessorName is { } successor =>
                    TextResources.Format("Classes_ClassPage_Name_ReadOnly_RolledForward_Format", successor),
                ClassInstanceStatus.RolledForward => TextResources.Text("Classes_ClassPage_Name_ReadOnly_RolledForwardNoSuccessor"),
                _ => null,
            };
        }
    }

    /// <summary>True when <see cref="NameReadOnlyHint"/> has something to show.</summary>
    public bool HasNameReadOnlyHint => NameReadOnlyHint is not null;

    /// <summary>True when <see cref="ClassValidationMessage"/> has something to show.</summary>
    public bool HasClassValidationMessage => ClassValidationMessage is not null;

    /// <summary>True when the class has at least one subject to export.</summary>
    public bool HasSubjects => Subjects.Count > 0;
    /// <summary>True when no subject is taught to the class.</summary>
    public bool HasNoSubjects => Subjects.Count == 0;

    /// <summary>
    /// True when the page offers the Assign subjects action and the per-subject Unassign actions: an existing class
    /// whose subjects can be changed. Whether they are enabled follows the year lock.
    /// </summary>
    public bool ShowSubjectActions => IsEditing && SubjectsLoaded && CanChangeSubjects;

    /// <summary>
    /// True when the page explains why subjects cannot be changed: an existing class that is not Active, or whose school
    /// year is not Active.
    /// </summary>
    public bool ShowSubjectsReadOnlyHint => IsEditing && SubjectsLoaded && !CanChangeSubjects;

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
        ResetToAddState();

        // Subscribed here rather than in a constructor; removing first keeps repeated visits from stacking handlers.
        YearLock.WritabilityChanged -= OnYearLockWritabilityChanged;
        YearLock.WritabilityChanged += OnYearLockWritabilityChanged;

        var version = ++_loadVersion;
        await using var db = await dbContextFactory.CreateDbContextAsync();
        await LoadClassAsync(db, version);
    }

    /// <summary>Clears the form and the roster to the state of a new class.</summary>
    private void ResetToAddState()
    {
        ActiveStudents = [];
        LeftStudents = [];
        EditingJoinedStudent = null;
        JoinedOnInput = null;
        Subjects = [];
        _assignable = [];
        CanChangeSubjects = false;
        SubjectsLoaded = false;
        IsEditing = false;
        InstanceStatus = ClassInstanceStatus.Active;
        SuccessorName = null;
        _loadedName = string.Empty;
        _loadedGradeLevel = null;
        Name = string.Empty;
        SelectedGradeLevel = GradeLevelChoices[0];
        Title = TextResources.Text("Classes_ClassPage_Add_Title");
    }

    /// <summary>Shows the class being edited, or the add state when there is none; a superseded run assigns nothing.</summary>
    private async Task LoadClassAsync(AppDbContext db, int version)
    {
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

        var successorName = existing.Status == ClassInstanceStatus.RolledForward
            ? await ReadSuccessorNameAsync(id, CancellationToken.None)
            : null;
        if (version != _loadVersion)
        {
            return;
        }

        _loadedName = existing.Name;
        _loadedGradeLevel = existing.GradeLevelOverride;
        Name = existing.Name;
        SelectedGradeLevel = GradeLevelOptions.Find(GradeLevelChoices, existing.GradeLevelOverride);
        Title = TextResources.Text("Classes_ClassPage_Edit_Title");
        SuccessorName = successorName;
        InstanceStatus = existing.Status;
        IsEditing = true;

        await LoadRosterAsync(db, id, version);
    }

    /// <summary>
    /// Reads the name of the class a rolled-forward class went to. The name only words a hint, so a failed read falls
    /// back to <see langword="null"/>, which shows the hint without a name.
    /// </summary>
    private async Task<string?> ReadSuccessorNameAsync(int id, CancellationToken cancellationToken)
    {
        try
        {
            var state = await classService.GetRenameStateAsync(id, cancellationToken);
            return state.SuccessorName;
        }
        catch (Exception ex) when (ex is InvariantViolationException or DbException or InvalidOperationException)
        {
            LogSuccessorReadFailed(ex);
            return null;
        }
    }

    /// <summary>Loads the roster and the subjects of the class; a superseded run assigns nothing.</summary>
    private async Task LoadRosterAsync(AppDbContext db, int id, int version)
    {
        await LoadStudentsAsync(db, id, version);
        if (version != _loadVersion)
        {
            return;
        }

        var subjectsVersion = ++_subjectsVersion;
        var subjects = await subjectAssignment.GetClassSubjectsAsync(id);
        if (version != _loadVersion || subjectsVersion != _subjectsVersion)
        {
            return;
        }

        ApplySubjects(subjects);
    }

    /// <summary>
    /// Loads the student lists and the school year bounds of the class. The newest read wins, and a run for a page load
    /// that was superseded assigns nothing. Rows that did not change keep their place, so the lists are not rebuilt.
    /// </summary>
    private async Task LoadStudentsAsync(AppDbContext db, int id, int version)
    {
        var rosterVersion = ++_rosterVersion;
        var year = await db.ClassInstances.AsNoTracking()
            .Where(ci => ci.Id == id)
            .Select(ci => new { ci.SchoolYear.StartDate, ci.SchoolYear.EndDate })
            .FirstAsync();
        var enrollments = await db.Enrollments.AsNoTracking()
            .Where(e => e.ClassInstanceId == id)
            .OrderBy(e => e.Student.LastName).ThenBy(e => e.Student.FirstName)
            .Select(e => new { e.StudentId, e.Student.FirstName, e.Student.LastName, e.JoinedOn, e.LeftOn })
            .ToListAsync();
        if (version != _loadVersion || rosterVersion != _rosterVersion)
        {
            return;
        }

        // Left students are listed separately so the active roster matches the class's current size.
        var culture = TextResources.FormatCulture;
        ClassStudentRow ToRow(string first, string last, int studentId, DateTime joined, DateTime? left) => new(
            studentId,
            string.Format(culture, "{0}, {1}", last, first),
            left is { } l
                ? string.Format(culture, "{0:d} - {1:d}", joined, l)
                : string.Format(culture, "{0:d}", joined),
            joined,
            left is { } l2 ? l2.Date.AddDays(-1) : year.EndDate.Date);

        EarliestJoinedOn = year.StartDate.Date;
        ActiveStudents = Synchronize(ActiveStudents, [.. enrollments.Where(e => e.LeftOn is null)
            .Select(e => ToRow(e.FirstName, e.LastName, e.StudentId, e.JoinedOn, null))]);
        LeftStudents = Synchronize(LeftStudents, [.. enrollments.Where(e => e.LeftOn is not null)
            .Select(e => ToRow(e.FirstName, e.LastName, e.StudentId, e.JoinedOn, e.LeftOn))]);
    }

    /// <summary>
    /// Brings <paramref name="current"/> to <paramref name="next"/>. When the same students are listed in the same
    /// order, only the changed rows are replaced in place, so the list control keeps its items and its accessibility
    /// tree stays valid; otherwise a new collection is returned.
    /// </summary>
    private static ObservableCollection<ClassStudentRow> Synchronize(ObservableCollection<ClassStudentRow> current, List<ClassStudentRow> next)
    {
        if (current.Count != next.Count || !current.Select(r => r.StudentId).SequenceEqual(next.Select(r => r.StudentId)))
        {
            return next.ToObservableCollection();
        }

        for (var i = 0; i < next.Count; i++)
        {
            if (current[i] != next[i])
            {
                current[i] = next[i];
            }
        }

        return current;
    }

    /// <summary>
    /// Reads the subjects section again after an assign or unassign. It replaces only the subject list and never touches
    /// the typed name, so it needs no unsaved-input prompt. The newest read wins, and a run for a class that is no longer
    /// shown assigns nothing. A failed read leaves the list as it was.
    /// </summary>
    private async Task ReloadSubjectsAsync(CancellationToken cancellationToken)
    {
        if (_editingClassInstanceId is not { } id)
        {
            return;
        }

        var version = _loadVersion;
        var subjectsVersion = ++_subjectsVersion;
        try
        {
            var subjects = await subjectAssignment.GetClassSubjectsAsync(id, cancellationToken);
            if (version != _loadVersion || subjectsVersion != _subjectsVersion)
            {
                return;
            }

            ApplySubjects(subjects);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The list keeps what it showed; the outcome of the write was already reported.
            LogSubjectsReloadFailed(ex);
        }
    }

    /// <summary>Shows the subjects of a read and re-evaluates the subject commands.</summary>
    private void ApplySubjects(ClassSubjectOverview overview)
    {
        Subjects = overview.Assigned
            .Select(s => new SubjectInstanceRow(s.SubjectInstanceId, s.SubjectName, s.CanUnassign))
            .ToObservableCollection();
        _assignable = overview.Assignable;
        CanChangeSubjects = overview.CanChangeSubjects;
        SubjectsLoaded = true;
        OnPropertyChanged(nameof(ShowGradeLevelUnsavedHint));
        NotifySubjectCommandsChanged();
    }

    private void NotifySubjectCommandsChanged()
    {
        AssignSubjectsCommand.NotifyCanExecuteChanged();
        UnassignSubjectCommand.NotifyCanExecuteChanged();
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

    /// <summary>
    /// Re-evaluates Save and the subject commands when the lock state of the class's year changes. It never touches the
    /// typed name.
    /// </summary>
    private void OnYearLockWritabilityChanged(object? sender, EventArgs e)
    {
        SaveClassCommand.NotifyCanExecuteChanged();
        BeginEditJoinedOnCommand.NotifyCanExecuteChanged();
        SaveJoinedOnCommand.NotifyCanExecuteChanged();
        NotifySubjectCommandsChanged();
    }

    private bool CanBeginEditJoinedOn(ClassStudentRow? row) => row is not null && IsEditing && YearLock.IsWritable && !_isSavingJoinedOn;

    /// <summary>
    /// Starts editing the joined date of one student: sets <see cref="EditingJoinedStudent"/> and fills
    /// <see cref="JoinedOnInput"/> with the current date. Typed input of an earlier edit is replaced.
    /// </summary>
    /// <param name="row">The roster row (active or left list).</param>
    [RelayCommand(CanExecute = nameof(CanBeginEditJoinedOn))]
    private void BeginEditJoinedOn(ClassStudentRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        EditingJoinedStudent = row;
        JoinedOnInput = row.JoinedOn;
    }

    /// <summary>Leaves the joined date edit without saving.</summary>
    [RelayCommand]
    private void CancelEditJoinedOn()
    {
        EditingJoinedStudent = null;
        JoinedOnInput = null;
    }

    private bool CanSaveJoinedOn() =>
        EditingJoinedStudent is not null && JoinedOnInput is not null && IsEditing && YearLock.IsWritable && !_isSavingJoinedOn;

    /// <summary>
    /// Saves <see cref="JoinedOnInput"/> as the joined date of <see cref="EditingJoinedStudent"/> and reads the roster
    /// again. A date outside the school year or not before the leave date is reported and keeps the edit open; a closed
    /// year refreshes the lock and keeps the typed date.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSaveJoinedOn))]
    private async Task SaveJoinedOnAsync(CancellationToken cancellationToken = default)
    {
        if (_editingClassInstanceId is not { } classInstanceId
            || EditingJoinedStudent is not { } row
            || JoinedOnInput is not { } joinedOn)
        {
            return;
        }

        _isSavingJoinedOn = true;
        SaveJoinedOnCommand.NotifyCanExecuteChanged();
        BeginEditJoinedOnCommand.NotifyCanExecuteChanged();
        try
        {
            await enrollmentService.UpdateJoinedOnAsync(classInstanceId, row.StudentId, joinedOn, cancellationToken);
            snackbar.Show(TextResources.Text("Common_Success"), TextResources.Format("Classes_ClassPage_JoinedOn_Success_Format", row.FullName), ControlAppearance.Success, new SymbolIcon(SymbolRegular.CheckmarkCircle24), TimeSpan.FromSeconds(5));
        }
        catch (ClosedYearException)
        {
            snackbar.Show(TextResources.Text("Common_Error"), TextResources.Text("Classes_ClassPage_JoinedOn_ClosedYear"), ControlAppearance.Caution, new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(5));
            await YearLock.RefreshAsync(cancellationToken);
            return;
        }
        catch (Exception ex) when (ex is InvariantViolationException or DbUpdateException or DbException or InvalidOperationException)
        {
            snackbar.Show(TextResources.Text("Common_Error"), TextResources.Text("Classes_ClassPage_JoinedOn_Failed"), ControlAppearance.Caution, new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(5));
            return;
        }
        finally
        {
            _isSavingJoinedOn = false;
            SaveJoinedOnCommand.NotifyCanExecuteChanged();
            BeginEditJoinedOnCommand.NotifyCanExecuteChanged();
        }

        EditingJoinedStudent = null;
        JoinedOnInput = null;
        await ReloadRosterAsync(classInstanceId, cancellationToken);
    }

    /// <summary>
    /// Reads the student lists again after a joined date change. It touches neither the subjects, which a joined date
    /// does not change (rebuilding them would invalidate the accessibility tree), nor the typed name, so it needs no
    /// unsaved-input prompt. A failed read leaves the lists as they were, and a run for a page that is no longer shown
    /// assigns nothing.
    /// </summary>
    private async Task ReloadRosterAsync(int classInstanceId, CancellationToken cancellationToken)
    {
        var version = _loadVersion;
        try
        {
            await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
            await LoadStudentsAsync(db, classInstanceId, version);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogRosterReloadFailed(ex);
        }
    }

    private bool CanAssignSubjects() =>
        IsEditing && CanChangeSubjects && YearLock.IsWritable && !_isChangingSubjects && !HasUnsavedEffectiveGradeLevel;

    /// <summary>
    /// Asks which of the not yet assigned subjects to assign and assigns them in one step. A subject without bucket
    /// templates gets the default one, named in the UI language. When nothing is left to assign, it says why instead of
    /// opening the dialog.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanAssignSubjects))]
    private async Task AssignSubjectsAsync(CancellationToken cancellationToken = default)
    {
        if (_editingClassInstanceId is not { } classInstanceId)
        {
            return;
        }

        var assignable = _assignable;
        if (assignable.Count == 0)
        {
            // Every catalogue subject is either assigned or assignable, so both lists are empty only for an empty catalogue.
            snackbar.Show(
                TextResources.Text("Common_Info"),
                TextResources.Text(Subjects.Count == 0 ? "Classes_ClassPage_Assign_NoSubjects" : "Classes_ClassPage_Assign_NoneAvailable"),
                ControlAppearance.Info, new SymbolIcon(SymbolRegular.Info24), TimeSpan.FromSeconds(5));
            return;
        }

        var request = new SelectItemsRequest(
            TextResources.Text("Classes_ClassPage_AssignDialog_Title"),
            TextResources.Format("Classes_ClassPage_AssignDialog_Description_Format", _loadedName),
            TextResources.Text("Classes_ClassPage_AssignDialog_Primary"),
            TextResources.Text("Classes_ClassPage_AssignDialog_A11y"),
            [.. assignable.Select(s => new SelectableItemOption(s.SubjectId, s.Name))]);
        var subjectIds = await selectItemsDialog.AskAsync(request, cancellationToken);
        if (subjectIds is null || subjectIds.Count == 0)
        {
            return;
        }

        var success = subjectIds.Count == 1
            ? TextResources.Format("Classes_ClassPage_Assign_Success_One_Format", assignable.First(s => s.SubjectId == subjectIds[0]).Name)
            : TextResources.Format("Classes_ClassPage_Assign_Success_Many_Format", subjectIds.Count);
        var usingDefault = assignable.Where(s => s.GetsDefaultForUnknownLevel && subjectIds.Contains(s.SubjectId)).Select(s => s.Name).ToList();
        if (usingDefault.Count > 0)
        {
            success += " " + TextResources.Format("Classes_ClassPage_Assign_DefaultLayout_Format", string.Join(", ", usingDefault));
        }

        await ChangeSubjectsAsync(
            () => subjectAssignment.AssignSubjectsAsync(
                classInstanceId, subjectIds, TextResources.Text("Subjects_DetailPage_Templates_DefaultName"), cancellationToken),
            success,
            TextResources.Text("Classes_ClassPage_Assign_ClosedYear"),
            TextResources.Text("Classes_ClassPage_Assign_Failed"),
            cancellationToken,
            usingDefault.Count > 0 ? TimeSpan.FromSeconds(12) : null);
    }

    private bool CanUnassignSubject(SubjectInstanceRow? row) => row?.CanUnassign == true && YearLock.IsWritable && !_isChangingSubjects;

    /// <summary>
    /// Unassigns one subject from the class without asking: it has no grades yet, and assigning it again brings it back
    /// as it was.
    /// </summary>
    /// <param name="row">The subject row.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    [RelayCommand(CanExecute = nameof(CanUnassignSubject))]
    private Task UnassignSubjectAsync(SubjectInstanceRow row, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(row);

        return ChangeSubjectsAsync(
            () => subjectAssignment.UnassignSubjectAsync(row.SubjectInstanceId, cancellationToken),
            TextResources.Format("Classes_ClassPage_Unassign_Success_Format", row.SubjectName),
            TextResources.Text("Classes_ClassPage_Unassign_ClosedYear"),
            TextResources.Text("Classes_ClassPage_Unassign_Failed"),
            cancellationToken);
    }

    /// <summary>
    /// Runs one subject change with the double-click guard, reports its outcome and reads the subjects again. A closed
    /// year refreshes the lock instead, so the bar and the commands show the new state.
    /// </summary>
    private async Task ChangeSubjectsAsync(
        Func<Task> change,
        string successMessage,
        string closedYearMessage,
        string failedMessage,
        CancellationToken cancellationToken,
        TimeSpan? successTimeout = null)
    {
        _isChangingSubjects = true;
        NotifySubjectCommandsChanged();
        try
        {
            await change();
            snackbar.Show(TextResources.Text("Common_Success"), successMessage, ControlAppearance.Success, new SymbolIcon(SymbolRegular.CheckmarkCircle24), successTimeout ?? TimeSpan.FromSeconds(5));
        }
        catch (ClosedYearException)
        {
            snackbar.Show(TextResources.Text("Common_Error"), closedYearMessage, ControlAppearance.Caution, new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(5));
            await YearLock.RefreshAsync(cancellationToken);
            return;
        }
        catch (Exception ex) when (ex is InvariantViolationException or DbUpdateException or DbException or InvalidOperationException)
        {
            snackbar.Show(TextResources.Text("Common_Error"), failedMessage, ControlAppearance.Caution, new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(5));
        }
        finally
        {
            _isChangingSubjects = false;
            NotifySubjectCommandsChanged();
        }

        await ReloadSubjectsAsync(cancellationToken);
    }

    /// <summary>Opens the grade sheet of one subject taught to the class.</summary>
    /// <param name="row">The subject row.</param>
    [RelayCommand]
    private void OpenGrades(SubjectInstanceRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        pageNavigator.NavigateWithHierarchy<GradeSheetPage>(row.SubjectInstanceId);
    }

    /// <summary>Opens the page that edits the grade categories (buckets) of one subject taught to the class.</summary>
    /// <param name="row">The subject row.</param>
    [RelayCommand]
    private void OpenBuckets(SubjectInstanceRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        pageNavigator.NavigateWithHierarchy<ClassSubjectBucketsPage>(row.SubjectInstanceId);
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
            snackbar.Show(TextResources.Text("Common_Success"), TextResources.Format("Classes_ClassPage_Export_Success_Format", Path.GetFileName(path)), ControlAppearance.Success, new SymbolIcon(SymbolRegular.CheckmarkCircle24), TimeSpan.FromSeconds(5));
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

    private bool CanSaveClass() => IsNameEditable && ClassValidationMessage is null && YearLock.IsWritable;

    [RelayCommand(CanExecute = nameof(CanSaveClass))]
    private async Task SaveClassAsync(CancellationToken cancellationToken = default)
    {
        var editId = _editingClassInstanceId;
        var savingGradeLevel = false;
        try
        {
            if (editId is { } id)
            {
                await classService.RenameClassAsync(id, Name, cancellationToken);
                var gradeLevel = SelectedGradeLevel?.Level;
                if (gradeLevel != _loadedGradeLevel)
                {
                    // The name is stored now; should the level fail, only the level is still unsaved.
                    _loadedName = Name.Trim();
                    savingGradeLevel = true;
                    await classService.SetGradeLevelAsync(id, gradeLevel, cancellationToken);
                }
            }
            else
            {
                await classService.CreateClassAsync(Name, cancellationToken);
            }
        }
        catch (ClosedYearException)
        {
            ShowClosedYearOnSave(editId is null, savingGradeLevel);
            await YearLock.RefreshAsync(cancellationToken);
            return;
        }
        catch (ClassNotRenamableException ex)
        {
            // The class changed since the page loaded; show the true state and keep what the user typed.
            snackbar.Show(
                TextResources.Text("Common_Error"),
                TextResources.Text(ex.Status == ClassInstanceStatus.Archived ? "Classes_ClassPage_Rename_Archived" : "Classes_ClassPage_Rename_RolledForward"),
                ControlAppearance.Caution, new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(5));
            SuccessorName = ex.Status == ClassInstanceStatus.RolledForward && editId is { } renamedId
                ? await ReadSuccessorNameAsync(renamedId, cancellationToken)
                : null;
            InstanceStatus = ex.Status;
            return;
        }
        catch (Exception ex) when (ex is InvariantViolationException or DbUpdateException)
        {
            ShowSaveFailure(editId is null, savingGradeLevel);
            return;
        }

        snackbar.Show(TextResources.Text("Common_Success"), TextResources.Text("Classes_ClassPage_Saved"), ControlAppearance.Success, new SymbolIcon(SymbolRegular.CheckmarkCircle24), TimeSpan.FromSeconds(5));
        _leaveGuard.LeaveWithoutPrompt(navigation.GoBack);
    }

    private void ShowClosedYearOnSave(bool isNew, bool savingGradeLevel)
    {
        var key = savingGradeLevel ? "Classes_ClassPage_GradeLevel_ClosedYear"
            : isNew ? "Classes_ClassPage_Create_ClosedYear"
            : "Classes_ClassPage_Rename_ClosedYear";
        ShowSaveError(TextResources.Text(key));
    }

    private void ShowSaveFailure(bool isNew, bool savingGradeLevel) =>
        ShowSaveError(savingGradeLevel
            ? TextResources.Text("Classes_ClassPage_GradeLevel_Failed")
            : TextResources.Format(isNew ? "Classes_ClassPage_Create_Failed_Format" : "Classes_ClassPage_Rename_Failed_Format", MaxNameLength));

    private void ShowSaveError(string message) =>
        snackbar.Show(TextResources.Text("Common_Error"), message, ControlAppearance.Caution, new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(5));

    /// <summary>
    /// True when the typed class name differs from the loaded one (empty for a new class), the chosen grade level differs
    /// from the stored one, or an open joined date edit holds a date other than the row's current one.
    /// </summary>
    private bool HasUnsavedChanges =>
        !string.Equals(Name.Trim(), _loadedName.Trim(), StringComparison.Ordinal)
        || (IsEditing && SelectedGradeLevel?.Level != _loadedGradeLevel)
        || (EditingJoinedStudent is { } row && JoinedOnInput?.Date != row.JoinedOn.Date);

    /// <summary>Goes back without saving, asking first when the name has been changed.</summary>
    [RelayCommand]
    private Task CancelAsync(CancellationToken cancellationToken = default) =>
        _leaveGuard.CancelAsync(HasUnsavedChanges, navigation.GoBack, cancellationToken);

    /// <summary>Asks before sidebar navigation or the back button leaves the page with a changed name.</summary>
    public override Task<bool> CanLeaveAsync(CancellationToken cancellationToken = default) =>
        _leaveGuard.CanLeaveAsync(HasUnsavedChanges, cancellationToken);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reloading the class roster failed.")]
    private partial void LogRosterReloadFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading the successor of a rolled-forward class failed.")]
    private partial void LogSuccessorReadFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reloading the class subjects failed.")]
    private partial void LogSubjectsReloadFailed(Exception exception);
}
