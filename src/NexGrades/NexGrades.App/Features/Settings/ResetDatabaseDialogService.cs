using Wpf.Ui;
using Wpf.Ui.Controls;

namespace NexGrades.App.Features.Settings;

/// <summary>Shows <see cref="ResetDatabaseDialog"/> in the shell dialog host.</summary>
/// <param name="contentDialogService">Hosts the dialog on top of the current page.</param>
public sealed class ResetDatabaseDialogService(IContentDialogService contentDialogService) : IResetDatabaseDialogService
{
    /// <inheritdoc />
    public async Task<bool> ConfirmAsync(CancellationToken cancellationToken = default)
    {
        var viewModel = new ResetDatabaseDialogViewModel();
        var dialog = new ResetDatabaseDialog(contentDialogService.GetDialogHostEx(), viewModel);

        var result = await contentDialogService.ShowAsync(dialog, cancellationToken);

        return result == ContentDialogResult.Primary && viewModel.IsConfirmed;
    }
}
