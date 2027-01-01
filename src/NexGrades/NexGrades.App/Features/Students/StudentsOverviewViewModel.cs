using System.Collections.ObjectModel;
using System.Data.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NexGrades.App.Core;
using NexGrades.App.Features.Classes;
using NexGrades.App.Localization;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Classes;
using Wpf.Ui;
using Wpf.Ui.Controls;
using Wpf.Ui.Extensions;

namespace NexGrades.App.Features.Students;

/// <summary>
/// Lists all students with their class in the active school year, and opens the add and edit forms.
/// </summary>
/// <param name="navigator">Opens the student form and hands it the id of the student to edit.</param>
/// <param name="dbContextFactory">Creates the short-lived context used to load the students.</param>
/// <param name="snackbarService">Reports when no student is selected for editing, or a load or the class check fails.</param>
/// <param name="classService">Tells whether the active year has a class to add a student to.</param>
/// <param name="contentDialogService">Shows the dialog that offers to create a class first.</param>
/// <param name="logger">Records a failed load or class check, without record content.</param>
public partial class StudentsOverviewViewModel(
    PageNavigator navigator,
    IDbContextFactory<AppDbContext> dbContextFactory,
    ISnackbarService snackbarService,
    ClassService classService,
    IContentDialogService contentDialogService,
    ILogger<StudentsOverviewViewModel> logger) : ViewModel
{
    /// <summary>
    /// True once a load has succeeded, so the page shows its empty-state text only after the list is known to be
    /// empty rather than while it is still loading or after a failed load.
    /// </summary>
    [ObservableProperty]
    private bool _hasLoaded;

    /// <summary>True when the last load failed, so the list may be missing or out of date.</summary>
    [ObservableProperty]
    private bool _loadFailed;

    [ObservableProperty]
    private ObservableCollection<StudentRow> _students = [];

    [ObservableProperty]
    private StudentRow? _selectedStudent;

    [RelayCommand]
    private void OnEditStudent()
    {
        if (SelectedStudent is null)
        {
            snackbarService.Show(TextResources.Text("Students_Overview_NoSelection_Title"), TextResources.Text("Students_Overview_NoSelection_Message"), ControlAppearance.Info, new SymbolIcon(SymbolRegular.Info24), TimeSpan.FromSeconds(5));
            return;
        }

        navigator.NavigateWithHierarchy<StudentPage>(SelectedStudent.Id);
    }

    [RelayCommand]
    private async Task AddStudentAsync(CancellationToken cancellationToken = default)
    {
        // A student needs a class in the active year, so without one the form would be a dead end.
        bool hasClass;
        try
        {
            hasClass = await classService.HasActiveClassInActiveYearAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is DbException or InvalidOperationException)
        {
            LogAddCheckFailed(ex);
            snackbarService.Show(TextResources.Text("Common_Error"), TextResources.Text("Students_Overview_AddCheck_Failed"), ControlAppearance.Caution, new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(5));
            return;
        }

        if (hasClass)
        {
            navigator.NavigateWithHierarchy<StudentPage>();
            return;
        }

        if (await ConfirmCreateClassAsync(cancellationToken))
        {
            navigator.NavigateWithHierarchy<ClassPage>();
        }
    }

    private async Task<bool> ConfirmCreateClassAsync(CancellationToken cancellationToken)
    {
        var result = await contentDialogService.ShowSimpleDialogAsync(
            new SimpleContentDialogCreateOptions
            {
                Title = TextResources.Text("Students_Overview_NoClass_Title"),
                Content = TextResources.Text("Students_Overview_NoClass_Message"),
                PrimaryButtonText = TextResources.Text("Classes_Overview_Add"),
                CloseButtonText = TextResources.Text("Common_Cancel"),
            },
            cancellationToken);

        return result == ContentDialogResult.Primary;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Checking for an active class before adding a student failed; the student page was not opened.")]
    private partial void LogAddCheckFailed(Exception exception);

    [RelayCommand]
    private async Task LoadStudentsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await LoadCoreAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // A cancelled load has nothing to report.
        }
        catch (Exception ex)
        {
            LogLoadFailed(ex);
            HasLoaded = false;
            LoadFailed = true;
            snackbarService.Show(TextResources.Text("Common_Error"), TextResources.Text("Students_Overview_LoadFailed"), ControlAppearance.Caution, new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(5));
        }
    }

    private async Task LoadCoreAsync(CancellationToken cancellationToken)
    {
        await using var dbcontext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        // A student's "current" class is their enrollment in the currently Active school year; a student
        // with no such enrollment (e.g. imported but not yet placed) shows no class rather than being hidden.
        var students = await (from student in dbcontext.Students.AsQueryable()
                              let enrollment = student.Enrollments
                                  .Where(e => e.ClassInstance.SchoolYear.Status == SchoolYearStatus.Active && e.LeftOn == null)
                                  .OrderByDescending(e => e.JoinedOn)
                                  .FirstOrDefault()
                              orderby student.LastName, student.FirstName
                              select new StudentRow(
                                  student.Id,
                                  student.FirstName,
                                  student.LastName,
                                  enrollment != null ? enrollment.ClassInstance.Name : string.Empty))
            .ToListAsync(cancellationToken);

        Students = students.ToObservableCollection();
        LoadFailed = false;
        HasLoaded = true;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Loading the student list failed.")]
    private partial void LogLoadFailed(Exception exception);
}
