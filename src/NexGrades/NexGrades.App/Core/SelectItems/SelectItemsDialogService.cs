using Wpf.Ui;
using Wpf.Ui.Controls;

namespace NexGrades.App.Core.SelectItems;

/// <summary>Shows <see cref="SelectItemsDialog"/> in the shell dialog host.</summary>
/// <param name="contentDialogService">Hosts the dialog on top of the current page.</param>
public sealed class SelectItemsDialogService(IContentDialogService contentDialogService) : ISelectItemsDialogService
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<int>?> AskAsync(SelectItemsRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var viewModel = new SelectItemsDialogViewModel(request);
        var dialog = new SelectItemsDialog(contentDialogService.GetDialogHostEx(), viewModel);

        var result = await contentDialogService.ShowAsync(dialog, cancellationToken);

        return result == ContentDialogResult.Primary && viewModel.IsValid
            ? viewModel.SelectedIds
            : null;
    }
}
