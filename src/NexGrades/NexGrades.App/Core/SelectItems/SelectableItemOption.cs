namespace NexGrades.App.Core.SelectItems;

/// <summary>One entry the checklist dialog offers.</summary>
/// <param name="Id">The id the caller gets back when the entry is chosen.</param>
/// <param name="Label">The entry's text, already in the UI language.</param>
/// <param name="IsDisabled">
/// True for an entry that is shown checked but cannot be changed, such as one that is already assigned. It never
/// counts as a choice, and its id is never part of the ids the dialog returns.
/// </param>
public sealed record SelectableItemOption(int Id, string Label, bool IsDisabled = false);
