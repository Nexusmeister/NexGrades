using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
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
/// <param name="snackbar">Reports when no subject is selected for assigning.</param>
public partial class SubjectsOverviewViewModel(
    PageNavigator navigator,
    IDbContextFactory<AppDbContext> dbContextFactory,
    SubjectClassAssigner classAssigner,
    ISnackbarService snackbar) : ViewModel
{
    /// <summary>
    /// True once the first load has finished, successfully or not, so the page shows its empty-state text only
    /// after the list is known to be empty rather than while it is still loading.
    /// </summary>
    [ObservableProperty]
    private bool _hasLoaded;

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
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A failed load still ends the loading state; the exception goes on to the command as before.
            HasLoaded = true;
            throw;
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
        HasLoaded = true;
    }
}
