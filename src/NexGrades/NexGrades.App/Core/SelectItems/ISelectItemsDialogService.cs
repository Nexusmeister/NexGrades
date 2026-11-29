namespace NexGrades.App.Core.SelectItems;

/// <summary>
/// Asks the teacher to check one or more entries of a list. An interface so view models stay free of WPF dialogs.
/// </summary>
public interface ISelectItemsDialogService
{
    /// <summary>Shows the checklist dialog.</summary>
    /// <param name="request">The texts and the entries to show, already in the UI language.</param>
    /// <param name="cancellationToken">Closes the dialog when cancelled.</param>
    /// <returns>
    /// The ids of the entries the teacher checked, in list order, at least one. Disabled entries are never included.
    /// <see langword="null"/> when the teacher cancelled.
    /// </returns>
    Task<IReadOnlyList<int>?> AskAsync(SelectItemsRequest request, CancellationToken cancellationToken = default);
}
