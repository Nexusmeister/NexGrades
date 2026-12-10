using System.Data.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NexGrades.App.Core;
using NexGrades.App.Features.Classes;
using NexGrades.App.Features.Grades;
using NexGrades.App.Features.Home;
using NexGrades.App.Localization;
using NexGrades.Domain.Classes;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.SchoolYears;
using NexGrades.Domain.Students;
using NexGrades.Domain.Subjects;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace NexGrades.App.Features.Onboarding;

/// <summary>
/// Drives the first-start onboarding: a short guided path from an empty grade book to a first class, subject and
/// student. Every write goes through the ordinary Domain services, so the same rules apply as on the regular pages,
/// and what a step created stays when the user skips a later step or leaves. Leaving before the last step records
/// the onboarding as dismissed; reaching it records it as completed.
/// </summary>
/// <remarks>
/// A subject is created together with the default grade category and assigned to the class from the class step. When
/// the assignment fails after the subject exists, the step stays open with its input locked, and "Create" retries
/// only the assignment, so no second subject appears.
/// </remarks>
/// <param name="schoolYearService">Reads the Active school year.</param>
/// <param name="classService">Creates the first class.</param>
/// <param name="subjectService">Creates the first subject.</param>
/// <param name="subjectAssignmentService">Assigns the subject to the class.</param>
/// <param name="studentService">Creates and enrolls the first student.</param>
/// <param name="coordinator">Records how far the user got.</param>
/// <param name="pageNavigator">Opens the class page and the grade sheet.</param>
/// <param name="navigation">Leaves the onboarding.</param>
/// <param name="contentDialogService">Asks before typed input is discarded.</param>
/// <param name="snackbar">Reports failures.</param>
/// <param name="logger">Records failures, without record content.</param>
public sealed partial class OnboardingViewModel(
    SchoolYearService schoolYearService,
    ClassService classService,
    SubjectService subjectService,
    SubjectAssignmentService subjectAssignmentService,
    StudentService studentService,
    OnboardingCoordinator coordinator,
    PageNavigator pageNavigator,
    INavigationService navigation,
    IContentDialogService contentDialogService,
    ISnackbarService snackbar,
    ILogger<OnboardingViewModel> logger) : ViewModel
{
    private const int StepCount = 5;

    private readonly LeaveGuard _leaveGuard = new(contentDialogService);
    private int _loadVersion;
    private int? _classInstanceId;
    private int? _subjectId;
    private int? _subjectInstanceId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWelcomeStep))]
    [NotifyPropertyChangedFor(nameof(IsSchoolYearStep))]
    [NotifyPropertyChangedFor(nameof(IsClassStep))]
    [NotifyPropertyChangedFor(nameof(IsSubjectStep))]
    [NotifyPropertyChangedFor(nameof(IsStudentStep))]
    [NotifyPropertyChangedFor(nameof(IsDoneStep))]
    [NotifyPropertyChangedFor(nameof(ProgressText))]
    [NotifyPropertyChangedFor(nameof(CanSkip))]
    [NotifyCanExecuteChangedFor(nameof(SkipStepCommand))]
    private OnboardingStep _currentStep = OnboardingStep.Welcome;

    /// <summary>Set while a read or write runs, so a second click cannot start another one.</summary>
    [ObservableProperty]
    private bool _isBusy;

    /// <summary>The Active school year worded for display, or the text that says there is none.</summary>
    [ObservableProperty]
    private string _activeYearText = string.Empty;

    /// <summary>Whether there is an Active school year; the onboarding cannot go on without one.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ContinueCommand))]
    private bool _hasActiveYear;

    /// <summary>The name typed for the first class.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateClassCommand))]
    private string _className = string.Empty;

    /// <summary>The problem with <see cref="ClassName"/>, or empty when there is none.</summary>
    [ObservableProperty]
    private string _classNameError = string.Empty;

    /// <summary>The name typed for the first subject.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateSubjectCommand))]
    private string _subjectName = string.Empty;

    /// <summary>The short code typed for the first subject.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateSubjectCommand))]
    private string _subjectShortCode = string.Empty;

    /// <summary>The problem with <see cref="SubjectName"/>, or empty when there is none.</summary>
    [ObservableProperty]
    private string _subjectNameError = string.Empty;

    /// <summary>The problem with <see cref="SubjectShortCode"/>, or empty when there is none.</summary>
    [ObservableProperty]
    private string _subjectShortCodeError = string.Empty;

    /// <summary>
    /// Whether the subject was created but not yet assigned to the class. The subject inputs are then locked
    /// (<see cref="CanEditSubject"/>) and "Create" only retries the assignment.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditSubject))]
    [NotifyCanExecuteChangedFor(nameof(CreateSubjectCommand))]
    private bool _isSubjectCreated;

    /// <summary>The first name typed for the first student.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateStudentCommand))]
    private string _studentFirstName = string.Empty;

    /// <summary>The last name typed for the first student.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateStudentCommand))]
    private string _studentLastName = string.Empty;

    /// <summary>The problem with <see cref="StudentFirstName"/>, or empty when there is none.</summary>
    [ObservableProperty]
    private string _studentFirstNameError = string.Empty;

    /// <summary>The problem with <see cref="StudentLastName"/>, or empty when there is none.</summary>
    [ObservableProperty]
    private string _studentLastNameError = string.Empty;

    /// <summary>The name of the class the onboarding created, or empty when none was.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasClass))]
    [NotifyPropertyChangedFor(nameof(SubjectMessage))]
    [NotifyPropertyChangedFor(nameof(StudentMessage))]
    [NotifyPropertyChangedFor(nameof(CanOpenClass))]
    [NotifyPropertyChangedFor(nameof(DoneClassText))]
    [NotifyCanExecuteChangedFor(nameof(CreateStudentCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenClassCommand))]
    private string _createdClassName = string.Empty;

    /// <summary>The name of the subject the onboarding created, or empty when none was.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DoneSubjectText))]
    private string _createdSubjectName = string.Empty;

    /// <summary>The full name of the student the onboarding created, or empty when none was.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DoneStudentText))]
    private string _createdStudentName = string.Empty;

    /// <summary>Whether the grade sheet of the new subject can be opened.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenGradeSheetCommand))]
    private bool _canOpenGradeSheet;

    /// <summary>Whether the welcome step is shown.</summary>
    public bool IsWelcomeStep => CurrentStep == OnboardingStep.Welcome;

    /// <summary>Whether the school year step is shown.</summary>
    public bool IsSchoolYearStep => CurrentStep == OnboardingStep.SchoolYear;

    /// <summary>Whether the class step is shown.</summary>
    public bool IsClassStep => CurrentStep == OnboardingStep.Class;

    /// <summary>Whether the subject step is shown.</summary>
    public bool IsSubjectStep => CurrentStep == OnboardingStep.Subject;

    /// <summary>Whether the student step is shown.</summary>
    public bool IsStudentStep => CurrentStep == OnboardingStep.Student;

    /// <summary>Whether the last step is shown.</summary>
    public bool IsDoneStep => CurrentStep == OnboardingStep.Done;

    /// <summary>"Step n of 5" for the class, subject and student steps and the ones before them; empty on the last step.</summary>
    public string ProgressText => CurrentStep == OnboardingStep.Done
        ? string.Empty
        : TextResources.Format("Onboarding_Progress_Format", (int)CurrentStep + 1, StepCount);

    /// <summary>Whether "Skip" is offered: the steps that create something can be skipped.</summary>
    public bool CanSkip => CurrentStep is OnboardingStep.Class or OnboardingStep.Subject or OnboardingStep.Student;

    /// <summary>Whether the subject inputs can be edited; they are locked once the subject exists.</summary>
    public bool CanEditSubject => !IsSubjectCreated;

    /// <summary>Whether the onboarding created a class.</summary>
    public bool HasClass => _classInstanceId is not null;

    /// <summary>Whether the class page of the new class can be opened.</summary>
    public bool CanOpenClass => HasClass;

    /// <summary>The text of the subject step: which class the subject goes into, or that there is none.</summary>
    public string SubjectMessage => HasClass
        ? TextResources.Format("Onboarding_Subject_Message_Format", CreatedClassName)
        : TextResources.Text("Onboarding_Subject_Message_NoClass");

    /// <summary>The text of the student step: which class the student joins, or that a class is needed.</summary>
    public string StudentMessage => HasClass
        ? TextResources.Format("Onboarding_Student_Message_Format", CreatedClassName)
        : TextResources.Text("Onboarding_Student_NoClass");

    /// <summary>The line on the last step about the class; empty when none was created.</summary>
    public string DoneClassText => HasClass ? TextResources.Format("Onboarding_Done_Class_Format", CreatedClassName) : string.Empty;

    /// <summary>The line on the last step about the subject; empty when none was created.</summary>
    public string DoneSubjectText => CreatedSubjectName.Length > 0 ? TextResources.Format("Onboarding_Done_Subject_Format", CreatedSubjectName) : string.Empty;

    /// <summary>The line on the last step about the student; empty when none was created.</summary>
    public string DoneStudentText => CreatedStudentName.Length > 0 ? TextResources.Format("Onboarding_Done_Student_Format", CreatedStudentName) : string.Empty;

    private bool HasUnsavedInput => CurrentStep switch
    {
        OnboardingStep.Class => !string.IsNullOrWhiteSpace(ClassName),
        OnboardingStep.Subject => !IsSubjectCreated && (!string.IsNullOrWhiteSpace(SubjectName) || !string.IsNullOrWhiteSpace(SubjectShortCode)),
        OnboardingStep.Student => !string.IsNullOrWhiteSpace(StudentFirstName) || !string.IsNullOrWhiteSpace(StudentLastName),
        _ => false,
    };

    private bool CanContinue => !IsBusy && HasActiveYear;

    /// <summary>Starts again from the welcome step, forgetting what an earlier visit created, and reads the Active year.</summary>
    /// <param name="parameter">Not used; the onboarding takes no parameter.</param>
    protected override async Task OnNavigatedToAsync(object? parameter)
    {
        _leaveGuard.Reset();
        _classInstanceId = null;
        _subjectId = null;
        _subjectInstanceId = null;
        ClassName = string.Empty;
        SubjectName = string.Empty;
        SubjectShortCode = string.Empty;
        StudentFirstName = string.Empty;
        StudentLastName = string.Empty;
        IsSubjectCreated = false;
        CanOpenGradeSheet = false;
        CreatedClassName = string.Empty;
        CreatedSubjectName = string.Empty;
        CreatedStudentName = string.Empty;
        CurrentStep = OnboardingStep.Welcome;
        HasActiveYear = false;
        ActiveYearText = string.Empty;

        var version = ++_loadVersion;
        IsBusy = true;
        try
        {
            var year = await schoolYearService.GetActiveYearAsync();
            if (version != _loadVersion)
            {
                return;
            }

            HasActiveYear = year is not null;
            ActiveYearText = year is null
                ? TextResources.Text("Onboarding_SchoolYear_Missing")
                : TextResources.Format("Onboarding_SchoolYear_Range_Format", year.Label, year.StartDate, year.EndDate);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogLoadFailed(ex);
            if (version == _loadVersion)
            {
                ActiveYearText = TextResources.Text("Onboarding_SchoolYear_Missing");
            }
        }
        finally
        {
            if (version == _loadVersion)
            {
                IsBusy = false;
            }
        }
    }

    /// <summary>Asks before typed input of the current step is discarded by leaving.</summary>
    /// <param name="cancellationToken">Cancels the dialog.</param>
    public override Task<bool> CanLeaveAsync(CancellationToken cancellationToken = default) =>
        _leaveGuard.CanLeaveAsync(HasUnsavedInput, cancellationToken);

    /// <summary>Records the onboarding as dismissed when the user leaves before the last step.</summary>
    public override async Task OnNavigatedFromAsync()
    {
        await base.OnNavigatedFromAsync();
        if (CurrentStep != OnboardingStep.Done)
        {
            _ = await coordinator.MarkDismissedAsync();
        }
    }

    partial void OnIsBusyChanged(bool value)
    {
        ContinueCommand.NotifyCanExecuteChanged();
        StartCommand.NotifyCanExecuteChanged();
        SkipStepCommand.NotifyCanExecuteChanged();
        CreateClassCommand.NotifyCanExecuteChanged();
        CreateSubjectCommand.NotifyCanExecuteChanged();
        CreateStudentCommand.NotifyCanExecuteChanged();
    }

    partial void OnClassNameChanged(string value) =>
        ClassNameError = TooLongText(value, ClassService.MaxNameLength, "Onboarding_Class_Name_TooLong_Format");

    partial void OnSubjectNameChanged(string value) =>
        SubjectNameError = TooLongText(value, SubjectService.MaxNameLength, "Onboarding_Subject_Name_TooLong_Format");

    partial void OnSubjectShortCodeChanged(string value) =>
        SubjectShortCodeError = TooLongText(value, SubjectService.MaxShortCodeLength, "Onboarding_Subject_ShortCode_TooLong_Format");

    partial void OnStudentFirstNameChanged(string value) =>
        StudentFirstNameError = TooLongText(value, StudentService.MaxNameLength, "Onboarding_Student_Name_TooLong_Format");

    partial void OnStudentLastNameChanged(string value) =>
        StudentLastNameError = TooLongText(value, StudentService.MaxNameLength, "Onboarding_Student_Name_TooLong_Format");

    private static string TooLongText(string value, int maxLength, string key) =>
        value.Trim().Length > maxLength ? TextResources.Format(key, maxLength) : string.Empty;

    private static bool IsValid(string value, int maxLength) =>
        !string.IsNullOrWhiteSpace(value) && value.Trim().Length <= maxLength;

    private static bool IsExpectedFailure(Exception ex) =>
        ex is InvariantViolationException or DbUpdateException or DbException or InvalidOperationException;

    private bool CanCreateClass() => !IsBusy && IsValid(ClassName, ClassService.MaxNameLength);

    private bool CanCreateSubject() =>
        !IsBusy && (IsSubjectCreated || (IsValid(SubjectName, SubjectService.MaxNameLength) && IsValid(SubjectShortCode, SubjectService.MaxShortCodeLength)));

    private bool CanCreateStudent() =>
        !IsBusy && HasClass && IsValid(StudentFirstName, StudentService.MaxNameLength) && IsValid(StudentLastName, StudentService.MaxNameLength);

    private bool CanSkipStep() => !IsBusy && CanSkip;

    private bool CanStart() => !IsBusy;

    /// <summary>Leaves the welcome step.</summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private void Start() => CurrentStep = OnboardingStep.SchoolYear;

    /// <summary>Leaves the school year step, which only shows the Active year.</summary>
    [RelayCommand(CanExecute = nameof(CanContinue))]
    private void Continue() => CurrentStep = OnboardingStep.Class;

    /// <summary>Creates the first class in the Active year and moves on to the subject.</summary>
    [RelayCommand(CanExecute = nameof(CanCreateClass))]
    private async Task CreateClassAsync()
    {
        IsBusy = true;
        try
        {
            var created = await classService.CreateClassAsync(ClassName);
            _classInstanceId = created.Id;
            CreatedClassName = created.Name;
            ClassName = string.Empty;
            CurrentStep = OnboardingStep.Subject;
        }
        catch (Exception ex) when (IsExpectedFailure(ex))
        {
            LogClassFailed(ex);
            ShowCaution(TextResources.Text("Onboarding_Class_Failed"));
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Creates the first subject with the default grade category and assigns it to the class. A failed assignment
    /// keeps the subject and is retried by the next click.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCreateSubject))]
    private async Task CreateSubjectAsync()
    {
        IsBusy = true;
        try
        {
            var defaultName = TextResources.Text("Subjects_DetailPage_Templates_DefaultName");
            if (_subjectId is null)
            {
                try
                {
                    var subject = await subjectService.CreateSubjectAsync(
                        SubjectName, SubjectShortCode, BucketTemplateLayout.CreateDefault(defaultName));
                    _subjectId = subject.Id;
                    CreatedSubjectName = subject.Name;
                }
                catch (Exception ex) when (IsExpectedFailure(ex))
                {
                    LogSubjectFailed(ex);
                    ShowCaution(TextResources.Text("Onboarding_Subject_Failed"));
                    return;
                }
            }

            if (_classInstanceId is { } classInstanceId)
            {
                try
                {
                    var assigned = await subjectAssignmentService.AssignSubjectsAsync(classInstanceId, [_subjectId.Value], defaultName);
                    _subjectInstanceId = assigned[0].Id;
                    CanOpenGradeSheet = true;
                }
                catch (Exception ex) when (IsExpectedFailure(ex))
                {
                    LogAssignFailed(ex);
                    IsSubjectCreated = true;
                    ShowCaution(TextResources.Text("Onboarding_Subject_AssignFailed"));
                    return;
                }
            }

            IsSubjectCreated = false;
            SubjectName = string.Empty;
            SubjectShortCode = string.Empty;
            CurrentStep = OnboardingStep.Student;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Creates the first student, enrolled in the class, and moves on to the last step.</summary>
    [RelayCommand(CanExecute = nameof(CanCreateStudent))]
    private async Task CreateStudentAsync()
    {
        if (_classInstanceId is not { } classInstanceId)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var student = await studentService.CreateStudentAsync(StudentFirstName, StudentLastName, classInstanceId);
            CreatedStudentName = TextResources.Format("Onboarding_Done_StudentName_Format", student.FirstName, student.LastName);
            StudentFirstName = string.Empty;
            StudentLastName = string.Empty;
            await EnterDoneAsync();
        }
        catch (Exception ex) when (IsExpectedFailure(ex))
        {
            LogStudentFailed(ex);
            ShowCaution(TextResources.Text("Onboarding_Student_Failed"));
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Moves to the next step without writing anything; typed input of the skipped step is discarded.</summary>
    [RelayCommand(CanExecute = nameof(CanSkipStep))]
    private async Task SkipStepAsync()
    {
        IsBusy = true;
        try
        {
            switch (CurrentStep)
            {
                case OnboardingStep.Class:
                    ClassName = string.Empty;
                    CurrentStep = OnboardingStep.Subject;
                    break;
                case OnboardingStep.Subject:
                    SubjectName = string.Empty;
                    SubjectShortCode = string.Empty;
                    IsSubjectCreated = false;
                    CurrentStep = OnboardingStep.Student;
                    break;
                case OnboardingStep.Student:
                    StudentFirstName = string.Empty;
                    StudentLastName = string.Empty;
                    await EnterDoneAsync();
                    break;
                case OnboardingStep.Welcome:
                case OnboardingStep.SchoolYear:
                case OnboardingStep.Done:
                default:
                    break;
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Aborts the onboarding, asking first when input was typed. The dismissal is recorded on leaving.</summary>
    /// <param name="cancellationToken">Cancels the dialog.</param>
    [RelayCommand]
    private Task CloseAsync(CancellationToken cancellationToken = default) =>
        _leaveGuard.CancelAsync(HasUnsavedInput, GoBackOrHome, cancellationToken);

    /// <summary>Opens the class the onboarding created.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenClass))]
    private void OpenClass() => _ = pageNavigator.NavigateWithHierarchy<ClassPage>(_classInstanceId);

    /// <summary>Opens the grade sheet of the subject the onboarding assigned to the class.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenGradeSheet))]
    private void OpenGradeSheet() => _ = pageNavigator.NavigateWithHierarchy<GradeSheetPage>(_subjectInstanceId);

    /// <summary>Leaves the finished onboarding.</summary>
    [RelayCommand]
    private void Finish() => _leaveGuard.LeaveWithoutPrompt(GoBackOrHome);

    private async Task EnterDoneAsync()
    {
        CurrentStep = OnboardingStep.Done;
        if (!await coordinator.MarkCompletedAsync())
        {
            ShowCaution(TextResources.Text("Onboarding_Done_SaveFailed"));
        }
    }

    private bool GoBackOrHome() => navigation.GoBack() || navigation.Navigate(typeof(HomePage));

    private void ShowCaution(string message) =>
        snackbar.Show(
            TextResources.Text("Common_Error"),
            message,
            ControlAppearance.Caution,
            new SymbolIcon(SymbolRegular.ErrorCircle24),
            TimeSpan.FromSeconds(5));

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading the Active school year for the onboarding failed.")]
    private partial void LogLoadFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Creating the first class in the onboarding failed.")]
    private partial void LogClassFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Creating the first subject in the onboarding failed.")]
    private partial void LogSubjectFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Assigning the first subject to the class in the onboarding failed.")]
    private partial void LogAssignFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Creating the first student in the onboarding failed.")]
    private partial void LogStudentFailed(Exception exception);
}
