using CommunityToolkit.Mvvm.ComponentModel;

namespace NexGrades.App.Core.SelectItems;

/// <summary>One check box row of the checklist dialog.</summary>
/// <param name="id">The id the caller gets back when the row is checked.</param>
/// <param name="label">The row's text, already in the UI language.</param>
public sealed partial class SelectableItem(int id, string label) : ObservableObject
{
    /// <summary>Whether the row is checked. Rows start unchecked.</summary>
    [ObservableProperty]
    private bool _isSelected;

    /// <summary>The id the caller gets back when the row is checked.</summary>
    public int Id { get; } = id;

    /// <summary>The row's text.</summary>
    public string Label { get; } = label;
}
