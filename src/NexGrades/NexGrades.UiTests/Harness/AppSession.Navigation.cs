using System.Windows.Automation;

namespace NexGrades.UiTests.Harness;

/// <summary>Using the sidebar. Its entries are operated through UI Automation, like every other control.</summary>
internal sealed partial class AppSession
{
    /// <summary>
    /// Selects the sidebar entry with this automation id, as a screen reader does. It returns before the page has
    /// loaded, and the current page may still ask whether it can be left.
    /// </summary>
    public void Navigate(string entryAutomationId) =>
        SelectionOf(Wait.Until($"the entry {entryAutomationId} to be enabled", () => Enabled(Find(entryAutomationId)))).Select();

    public bool Has(string id) => Find(id) is not null;

    /// <summary>Whether the sidebar entry with this automation id is the selected one.</summary>
    public bool IsSelected(string entryAutomationId) => SelectionOf(Element(entryAutomationId)).Current.IsSelected;

    private static SelectionItemPattern SelectionOf(AutomationElement entry) =>
        (SelectionItemPattern)entry.GetCurrentPattern(SelectionItemPattern.Pattern);
}
