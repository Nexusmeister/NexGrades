using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NexGrades.App.Core.SelectItems;
using NexGrades.App.Localization;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Subjects;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace NexGrades.App.Features.Subjects;

/// <summary>
/// Offers the teacher a checklist of the Active classes of the Active school year and assigns one subject to the ones
/// ticked, in one step. Both the subject list and the subject form use it, so the flow and its messages are the same
/// in both places. A class the subject is already assigned to is shown as assigned and cannot be ticked.
/// </summary>
/// <param name="subjectAssignment">Reads the classes to offer and assigns the subject to the chosen ones.</param>
/// <param name="selectItemsDialog">Shows the checklist.</param>
/// <param name="snackbar">Reports why nothing is offered and the outcome of the assignment.</param>
/// <param name="logger">Records a failed read or assignment, without record content.</param>
public sealed partial class SubjectClassAssigner(
    SubjectAssignmentService subjectAssignment,
    ISelectItemsDialogService selectItemsDialog,
    ISnackbarService snackbar,
    ILogger<SubjectClassAssigner> logger)
{
    /// <summary>
    /// Set while an offer runs, so a second click cannot open another dialog or start another assignment.
    /// </summary>
    private bool _isAssigning;

    /// <summary>
    /// Reads the classes the subject can be assigned to and, when there are any, asks which to assign it to and assigns
    /// it. Without an Active year, or when every class already has the subject, it says so instead of opening the
    /// dialog. Skipping the dialog changes nothing. The expected failures of the read and of the assignment (a refused
    /// rule, a failed database call) are reported on a snackbar and not thrown; cancellation and other exceptions still
    /// propagate.
    /// </summary>
    /// <param name="subjectId">The subject to assign.</param>
    /// <param name="subjectName">The subject's name, for the dialog text.</param>
    /// <param name="cancellationToken">Cancels the read, the dialog and the save.</param>
    public async Task OfferAsync(int subjectId, string subjectName, CancellationToken cancellationToken = default)
    {
        if (_isAssigning)
        {
            return;
        }

        _isAssigning = true;
        try
        {
            await OfferCoreAsync(subjectId, subjectName, cancellationToken);
        }
        finally
        {
            _isAssigning = false;
        }
    }

    private async Task OfferCoreAsync(int subjectId, string subjectName, CancellationToken cancellationToken)
    {
        SubjectClassChoices choices;
        try
        {
            choices = await subjectAssignment.GetClassesForSubjectAsync(subjectId, cancellationToken);
        }
        catch (Exception ex) when (ex is InvariantViolationException or DbUpdateException or DbException or InvalidOperationException)
        {
            LogReadFailed(ex);
            ShowFailure(TextResources.Text("Subjects_AssignClasses_Failed"));
            return;
        }

        if (!choices.HasActiveYear)
        {
            ShowInfo(TextResources.Text("Subjects_AssignClasses_NoActiveYear"));
            return;
        }

        if (!choices.Classes.Any(c => !c.IsAssigned))
        {
            ShowInfo(TextResources.Text("Subjects_AssignClasses_NoClasses"));
            return;
        }

        var request = new SelectItemsRequest(
            TextResources.Text("Subjects_AssignClasses_Dialog_Title"),
            TextResources.Format("Subjects_AssignClasses_Dialog_Description_Format", subjectName),
            TextResources.Text("Subjects_AssignClasses_Dialog_Primary"),
            TextResources.Text("Subjects_AssignClasses_Dialog_A11y"),
            [.. choices.Classes.Select(c => c.IsAssigned
                ? new SelectableItemOption(c.ClassInstanceId, TextResources.Format("Subjects_AssignClasses_AlreadyAssigned_Format", c.Name), IsDisabled: true)
                : new SelectableItemOption(c.ClassInstanceId, c.Name))]);
        var classInstanceIds = await selectItemsDialog.AskAsync(request, cancellationToken);
        if (classInstanceIds is null || classInstanceIds.Count == 0)
        {
            return;
        }

        try
        {
            await subjectAssignment.AssignSubjectToClassesAsync(
                subjectId, classInstanceIds, TextResources.Text("Subjects_DetailPage_Templates_DefaultName"), cancellationToken);
        }
        catch (ClosedYearException)
        {
            ShowFailure(TextResources.Text("Subjects_AssignClasses_ClosedYear"));
            return;
        }
        catch (Exception ex) when (ex is InvariantViolationException or DbUpdateException or DbException or InvalidOperationException)
        {
            LogAssignFailed(ex);
            ShowFailure(TextResources.Text("Subjects_AssignClasses_Failed"));
            return;
        }

        ShowAssigned(choices, classInstanceIds);
    }

    /// <summary>
    /// Reports the assignment, and names the classes that got the default layout because their grade level is unknown.
    /// </summary>
    private void ShowAssigned(SubjectClassChoices choices, IReadOnlyList<int> classInstanceIds)
    {
        var message = classInstanceIds.Count == 1
            ? TextResources.Format("Subjects_AssignClasses_Success_One_Format", choices.Classes.First(c => c.ClassInstanceId == classInstanceIds[0]).Name)
            : TextResources.Format("Subjects_AssignClasses_Success_Many_Format", classInstanceIds.Count);
        var usingDefault = choices.Classes
            .Where(c => c.GetsDefaultForUnknownLevel && classInstanceIds.Contains(c.ClassInstanceId))
            .Select(c => c.Name)
            .ToList();
        var timeout = TimeSpan.FromSeconds(5);
        if (usingDefault.Count > 0)
        {
            message += " " + TextResources.Format("Subjects_AssignClasses_DefaultLayout_Format", string.Join(", ", usingDefault));
            timeout = TimeSpan.FromSeconds(12);
        }

        snackbar.Show(TextResources.Text("Common_Success"), message, ControlAppearance.Success, new SymbolIcon(SymbolRegular.CheckmarkCircle24), timeout);
    }

    private void ShowInfo(string message) =>
        snackbar.Show(TextResources.Text("Common_Info"), message, ControlAppearance.Info, new SymbolIcon(SymbolRegular.Info24), TimeSpan.FromSeconds(5));

    private void ShowFailure(string message) =>
        snackbar.Show(TextResources.Text("Common_Error"), message, ControlAppearance.Caution, new SymbolIcon(SymbolRegular.ErrorCircle24), TimeSpan.FromSeconds(5));

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading the classes to assign a subject to failed.")]
    private partial void LogReadFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Assigning a subject to classes failed.")]
    private partial void LogAssignFailed(Exception exception);
}
