using System.Windows.Automation;

namespace NexGrades.UiTests.Harness;

/// <summary>Text boxes and check boxes that repeat for every entry of a list, so they have no automation id.</summary>
internal sealed partial class AppSession
{
    /// <summary>Replaces the text of a text box inside a named entry of a list.</summary>
    /// <param name="listAutomationId">The list.</param>
    /// <param name="entryName">The accessible name of the entry before the change.</param>
    /// <param name="boxName">The accessible name of the text box.</param>
    /// <param name="text">The new text.</param>
    public void TypeInEntry(string listAutomationId, string entryName, string boxName, string text)
    {
        var value = (ValuePattern)InEntry(listAutomationId, entryName, boxName, ControlType.Edit).GetCurrentPattern(ValuePattern.Pattern);
        value.SetValue(text);
        Wait.Until($"the text of {boxName}", () => string.Equals(value.Current.Value, text, StringComparison.Ordinal));
    }

    /// <summary>Checks the check box of a named entry of a list; the box has the name of its entry.</summary>
    public void CheckEntry(string listAutomationId, string entryName)
    {
        var toggle = (TogglePattern)InEntry(listAutomationId, entryName, entryName, ControlType.CheckBox).GetCurrentPattern(TogglePattern.Pattern);
        toggle.Toggle();
        Wait.Until($"{entryName} to be checked", () => toggle.Current.ToggleState == ToggleState.On);
    }

    /// <summary>Selects the radio button of this name in a named entry of a list.</summary>
    public void SelectInEntry(string listAutomationId, string entryName, string buttonName) =>
        Select(InEntry(listAutomationId, entryName, buttonName, ControlType.RadioButton), $"{buttonName} of {entryName}");

    /// <summary>Waits until the combo box of this name in a named entry of a list shows the item as selected.</summary>
    public void WaitForSelectionInEntry(string listAutomationId, string entryName, string comboBoxName, string itemName)
    {
        var selection = (SelectionPattern)InEntry(listAutomationId, entryName, comboBoxName, ControlType.ComboBox)
            .GetCurrentPattern(SelectionPattern.Pattern);
        Wait.Until($"{itemName} to be selected in {comboBoxName} of {entryName}", () =>
            selection.Current.GetSelection().Any(item => string.Equals(item.Current.Name, itemName, StringComparison.Ordinal)));
    }

    private AutomationElement InEntry(string listAutomationId, string entryName, string name, ControlType type)
    {
        var condition = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, type),
            new PropertyCondition(AutomationElement.NameProperty, name));
        return Wait.Until($"the enabled {name} of {entryName}", () =>
            Enabled(FindEntry(listAutomationId, entryName)?.FindFirst(TreeScope.Descendants, condition)));
    }
}
