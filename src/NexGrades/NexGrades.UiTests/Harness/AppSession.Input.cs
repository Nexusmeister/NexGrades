using System.Windows.Automation;

namespace NexGrades.UiTests.Harness;

/// <summary>Tabs, grid rows and list entries.</summary>
internal sealed partial class AppSession
{
    /// <summary>Opens the tab with this automation id.</summary>
    public void SelectTab(string automationId) => Select(Element(automationId), automationId);

    /// <summary>Selects the row of a grid whose name contains all of <paramref name="parts"/>.</summary>
    public void SelectRow(string gridAutomationId, params string[] parts) =>
        Select(FindRow(gridAutomationId, parts), $"the row {string.Join(' ', parts)}");

    /// <summary>
    /// Presses a button inside a named entry of a list. Such a button has no automation id, because it repeats for every
    /// entry, so it is found by its accessible name within the entry.
    /// </summary>
    /// <param name="listAutomationId">The list, or <see langword="null"/> to look in the whole window.</param>
    /// <param name="entryName">The accessible name of the entry.</param>
    /// <param name="buttonName">The accessible name of the button.</param>
    public void ClickInEntry(string? listAutomationId, string entryName, string buttonName)
    {
        var button = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
            new PropertyCondition(AutomationElement.NameProperty, buttonName));
        Invoke(Wait.Until($"the enabled button {buttonName} of {entryName}", () => Enabled(FindEntry(listAutomationId, entryName)?.FindFirst(TreeScope.Descendants, button))));
    }

    /// <summary>Waits until a list has an entry with this accessible name.</summary>
    public void WaitForEntry(string? listAutomationId, string entryName) =>
        _ = Wait.Until($"the entry {entryName}", () => FindEntry(listAutomationId, entryName));

    private AutomationElement? FindEntry(string? listAutomationId, string entryName)
    {
        var list = listAutomationId is null ? Window : Find(listAutomationId);
        return list?.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.DataItem),
            new PropertyCondition(AutomationElement.NameProperty, entryName)));
    }

    private static void Select(AutomationElement element, string what)
    {
        var item = (SelectionItemPattern)element.GetCurrentPattern(SelectionItemPattern.Pattern);
        item.Select();
        Wait.Until($"{what} to be selected", () => item.Current.IsSelected);
    }
}
