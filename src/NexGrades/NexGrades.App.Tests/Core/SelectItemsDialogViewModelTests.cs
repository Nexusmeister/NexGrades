using NexGrades.App.Core.SelectItems;

namespace NexGrades.App.Tests.Core;

public class SelectItemsDialogViewModelTests
{
    private static SelectItemsDialogViewModel Create() => new(new SelectItemsRequest(
        "Title",
        "Description",
        "Confirm",
        "Items",
        [new SelectableItemOption(7, "Item one"), new SelectableItemOption(3, "Item two"), new SelectableItemOption(5, "Item three")]));

    [Fact]
    public void Revalidate_ReturnsFalseAndShowsAMessage_WhenNothingIsSelected()
    {
        var viewModel = Create();

        Assert.False(viewModel.Revalidate());
        Assert.False(viewModel.IsValid);
        Assert.True(viewModel.HasValidationMessage);
    }

    [Fact]
    public void Revalidate_ReturnsTrue_AfterSelectingAnItem()
    {
        var viewModel = Create();
        viewModel.Revalidate();

        viewModel.Items[1].IsSelected = true;

        Assert.True(viewModel.Revalidate());
        Assert.False(viewModel.HasValidationMessage);
    }

    [Fact]
    public void ValidationMessage_IsHidden_UntilConfirmWasAttempted()
    {
        var viewModel = Create();

        Assert.False(viewModel.IsValid);
        Assert.Null(viewModel.ValidationMessage);
    }

    [Fact]
    public void SelectedIds_ListsTheSelectedItems_InItemOrder()
    {
        var viewModel = Create();
        viewModel.Items[2].IsSelected = true;
        viewModel.Items[0].IsSelected = true;

        Assert.Equal([7, 5], viewModel.SelectedIds);
    }
}
