namespace NexGrades.App.Core.SelectItems;

/// <summary>
/// What the checklist dialog shows. The caller words every text in the UI language, so the dialog serves any list,
/// such as the subjects to assign to a class or the classes to assign a subject to.
/// </summary>
/// <param name="Title">The dialog title.</param>
/// <param name="Description">The sentence above the list that says what the choice is for.</param>
/// <param name="PrimaryButtonText">The text of the button that confirms the choice, such as "Assign".</param>
/// <param name="ListAutomationName">The accessible name of the list, for screen readers.</param>
/// <param name="Items">
/// The entries in display order. None is checked at first, except the disabled entries, which show checked.
/// </param>
public sealed record SelectItemsRequest(
    string Title,
    string Description,
    string PrimaryButtonText,
    string ListAutomationName,
    IReadOnlyList<SelectableItemOption> Items);
