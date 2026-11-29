using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using NexGrades.App.Localization;

namespace NexGrades.App.Core.SelectItems;

/// <summary>
/// Input state of the checklist dialog: the entries and which of them are checked. Confirming needs at least one checked
/// entry. The reason a confirm is refused shows only after the teacher has tried to confirm, so the dialog does not open
/// with an error, and it disappears as soon as an entry is checked.
/// </summary>
public sealed partial class SelectItemsDialogViewModel : ObservableObject
{
    private bool _confirmAttempted;

    /// <summary>
    /// Creates the state for <paramref name="request"/>, with every entry unchecked except the disabled ones.
    /// </summary>
    /// <param name="request">The texts and the entries to show.</param>
    public SelectItemsDialogViewModel(SelectItemsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        Title = request.Title;
        Description = request.Description;
        PrimaryButtonText = request.PrimaryButtonText;
        ListAutomationName = request.ListAutomationName;
        Items = [.. request.Items.Select(option => new SelectableItem(option.Id, option.Label, option.IsDisabled))];
        foreach (var item in Items)
        {
            item.PropertyChanged += OnItemPropertyChanged;
        }
    }

    /// <summary>The dialog title.</summary>
    public string Title { get; }

    /// <summary>The sentence above the list that says what the choice is for.</summary>
    public string Description { get; }

    /// <summary>The text of the button that confirms the choice.</summary>
    public string PrimaryButtonText { get; }

    /// <summary>The accessible name of the list.</summary>
    public string ListAutomationName { get; }

    /// <summary>The check box rows, in display order.</summary>
    public ObservableCollection<SelectableItem> Items { get; }

    /// <summary>True when at least one enabled entry is checked, so the choice can be confirmed.</summary>
    public bool IsValid => Items.Any(item => item.IsChosen);

    /// <summary>
    /// Why the choice cannot be confirmed; <see langword="null"/> when it can, or while the teacher has not tried to
    /// confirm yet.
    /// </summary>
    public string? ValidationMessage =>
        _confirmAttempted && !IsValid ? TextResources.Text("Core_SelectItemsDialog_NoneSelected") : null;

    /// <summary>True when <see cref="ValidationMessage"/> has something to show.</summary>
    public bool HasValidationMessage => ValidationMessage is not null;

    /// <summary>The ids of the checked entries, in list order.</summary>
    public IReadOnlyList<int> SelectedIds => [.. Items.Where(item => item.IsChosen).Select(item => item.Id)];

    /// <summary>
    /// Records that the teacher tried to confirm, re-raises the validation state and returns whether the choice is
    /// valid. The dialog calls it when the primary button is pressed, so a refused click shows its reason.
    /// </summary>
    /// <returns><see langword="true"/> when at least one entry is checked.</returns>
    public bool Revalidate()
    {
        _confirmAttempted = true;
        RaiseValidationChanged();
        return IsValid;
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SelectableItem.IsSelected))
        {
            RaiseValidationChanged();
        }
    }

    private void RaiseValidationChanged()
    {
        OnPropertyChanged(nameof(IsValid));
        OnPropertyChanged(nameof(ValidationMessage));
        OnPropertyChanged(nameof(HasValidationMessage));
    }
}
