using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NexGrades.App.Core;
using NexGrades.App.Localization;
using NexGrades.Data;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace NexGrades.App.Features.Subjects;

/// <summary>Lists the subject catalogue, opens the form to add or edit a subject and assigns a subject to classes.</summary>
/// <param name="navigator">Opens the subject form.</param>
/// <param name="dbContextFactory">Creates the short-lived context used to load the subjects.</param>
/// <param name="classAssigner">Offers the classes a subject can be assigned to and assigns it.</param>
/// <param name="snackbar">Reports when no subject is selected for assigning, or a load fails.</param>
/// <param name="logger">Records a failed load, without record content.</param>
public partial class SubjectsOverviewViewModel(
    PageNavigator navigator,
    IDbContextFactory<AppDbContext> dbContextFactory,
    SubjectClassAssigner classAssigner,
    ISnackbarService snackbar,
    ILogger<SubjectsOverviewViewModel> logger) : ViewModel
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
    private ObservableCollection<SubjectRow> _subjects = [];

    /// <summary>Opens the form for a new subject.</summary>
    [RelayCommand]
    public void AddSubject()
    {
        navigator.NavigateWithHierarchy<SubjectDetailPage>();
    }

    /// <summary>Opens the form to edit one subject's name and short code.</summary>
    /// <param name="subject">The subject row to edit.</param>
    [RelayCommand]
    private void EditSubject(SubjectRow subject)
    {
        ArgumentNullException.ThrowIfNull(subject);

        navigator.NavigateWithHierarchy<SubjectDetailPage>(subject.Id);
    }

    /// <summary>
    /// Offers the Active classes the subject can be assigned to and assigns it to the ones the teacher ticks.
    /// Without a subject it says so instead.
    /// </summary>
    /// <param name="subject">The subject row to assign.</param>
    /// <param name="cancellationToken">Cancels the read, the dialog and the save.</param>
    [RelayCommand]
    private async Task AssignToClassesAsync(SubjectRow? subject, CancellationToken cancellationToken = default)
    {
        if (subject is null)
        {
            snackbar.Show(TextResources.Text("Common_Info"), TextResources.Text("Subjects_Overview_Assign_NoSelection"), ControlAppearance.Info, new SymbolIcon(SymbolRegular.Info24), TimeSpan.FromSeconds(5));
            return;
        }

        await classAssigner.OfferAsync(subject.Id, subject.Name, cancellationToken);
    }

    [RelayCommand]
    private async Task LoadSubjectsAsync(CancellationToken cancellationToken = default)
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
            snackbar.Show(TextResources.Text("Common_Error"), TextResources.Text("Subjects_Overview_LoadFailed"), ControlAppearance.Caution, new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(5));
        }
    }

    private async Task LoadCoreAsync(CancellationToken cancellationToken)
    {
        await using var dbcontext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var subjects = await dbcontext.Subjects
            .OrderBy(s => s.Name)
            .Select(s => new SubjectRow(s.Id, s.Name, s.ShortCode))
            .ToListAsync(cancellationToken);

        Subjects = subjects.ToObservableCollection();
        LoadFailed = false;
        HasLoaded = true;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Loading the subject list failed.")]
    private partial void LogLoadFailed(Exception exception);
}
