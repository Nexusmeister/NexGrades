namespace NexGrades.App.Core.SelectItems;

/// <summary>One entry the checklist dialog offers.</summary>
/// <param name="Id">The id the caller gets back when the entry is chosen.</param>
/// <param name="Label">The entry's text, already in the UI language.</param>
public sealed record SelectableItemOption(int Id, string Label);
