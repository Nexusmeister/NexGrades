namespace NexGrades.App.Features.Settings;

/// <summary>Asks the user to confirm that the whole database is to be removed.</summary>
public interface IResetDatabaseDialogService
{
    /// <summary>
    /// Shows the reset dialog. Its confirm button works only after the user ticked the acknowledgement.
    /// </summary>
    /// <param name="cancellationToken">Closes the dialog.</param>
    /// <returns><see langword="true"/> only when the user acknowledged and confirmed; cancelling returns <see langword="false"/>.</returns>
    Task<bool> ConfirmAsync(CancellationToken cancellationToken = default);
}
