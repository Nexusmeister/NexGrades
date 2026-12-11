using CommunityToolkit.Mvvm.ComponentModel;

namespace NexGrades.App.Core.SelectItems;

/// <summary>One check box row of the checklist dialog.</summary>
/// <param name="id">The id the caller gets back when the row is checked.</param>
/// <param name="label">The row's text, already in the UI language.</param>
/// <param name="isDisabled">Whether the row is fixed: shown checked and not changeable.</param>
public sealed partial class SelectableItem(int id, string label, bool isDisabled = false) : ObservableObject
{
    /// <summary>
    /// Whether the row is checked. Rows start unchecked, except a disabled row, which shows checked but is never a
    /// choice (see <see cref="IsChosen"/>).
    /// </summary>
    [ObservableProperty]
    private bool _isSelected = isDisabled;

    /// <summary>The id the caller gets back when the row is checked.</summary>
    public int Id { get; } = id;

    /// <summary>The row's text.</summary>
    public string Label { get; } = label;

    /// <summary>Screen reader name of the row: its <see cref="Label"/>.</summary>
    public string AutomationName => Label;

    /// <summary>True for a fixed row, which the teacher cannot change.</summary>
    public bool IsDisabled { get; } = isDisabled;

    /// <summary>The inverse of <see cref="IsDisabled"/>, for binding the check box's <c>IsEnabled</c>.</summary>
    public bool IsEnabled => !IsDisabled;

    /// <summary>True when the teacher checked the row; a disabled row is never chosen.</summary>
    public bool IsChosen => !IsDisabled && IsSelected;
}
