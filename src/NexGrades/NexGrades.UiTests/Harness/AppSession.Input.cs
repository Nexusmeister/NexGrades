using System.Windows;
using System.Windows.Automation;

namespace NexGrades.UiTests.Harness;

/// <summary>Switches, dates, tabs, list rows, grid cells and the keyboard.</summary>
internal sealed partial class AppSession
{
    /// <summary>Sets a switch or check box and waits until it shows the new state.</summary>
    public void Toggle(string automationId, bool on)
    {
        var element = Wait.Until($"the switch {automationId} to be enabled", () => Enabled(Find(automationId)));
        var toggle = (TogglePattern)element.GetCurrentPattern(TogglePattern.Pattern);
        var wanted = on ? ToggleState.On : ToggleState.Off;
        if (toggle.Current.ToggleState != wanted)
        {
            toggle.Toggle();
        }

        Wait.Until($"the switch {automationId} to be {wanted}", () => toggle.Current.ToggleState == wanted);
    }

    /// <summary>Enters a date into a date picker, in the format the app shows dates in.</summary>
    public void SetDate(string automationId, DateOnly date)
    {
        var picker = Wait.Until($"the date picker {automationId} to be enabled", () => Enabled(Find(automationId)));
        var value = (ValuePattern)picker.GetCurrentPattern(ValuePattern.Pattern);
        var text = date.ToString("d", Variant.FormatCulture);
        value.SetValue(text);
        Wait.Until($"the date {text} in {automationId}", () => value.Current.Value.StartsWith(text, StringComparison.Ordinal));
    }

    /// <summary>Closes an expander and waits until it is closed.</summary>
    public void Collapse(string automationId)
    {
        var expander = (ExpandCollapsePattern)Element(automationId).GetCurrentPattern(ExpandCollapsePattern.Pattern);
        expander.Collapse();
        Wait.Until($"{automationId} to be closed", () => expander.Current.ExpandCollapseState == ExpandCollapseState.Collapsed);
    }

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
        Invoke(Wait.Until($"the enabled button {buttonName} of {entryName}", () =>
            Enabled(FindInEntry(listAutomationId, entryName, ControlType.Button, buttonName))));
    }

    /// <summary>Picks a radio button inside a named entry of a list.</summary>
    public void ChooseInEntry(string listAutomationId, string entryName, string radioButtonName) =>
        Select(Wait.Until($"the option {radioButtonName} of {entryName}", () =>
            Enabled(FindInEntry(listAutomationId, entryName, ControlType.RadioButton, radioButtonName))), radioButtonName);

    /// <summary>Ticks a check box inside a named entry of a list.</summary>
    public void TickInEntry(string listAutomationId, string entryName, string checkBoxName)
    {
        var toggle = (TogglePattern)Wait.Until($"the check box {checkBoxName} of {entryName}", () =>
            Enabled(FindInEntry(listAutomationId, entryName, ControlType.CheckBox, checkBoxName))).GetCurrentPattern(TogglePattern.Pattern);
        toggle.Toggle();
        Wait.Until($"{checkBoxName} to be ticked", () => toggle.Current.ToggleState == ToggleState.On);
    }

    /// <summary>Replaces the text of a text box inside a named entry of a list.</summary>
    public void TypeInEntry(string listAutomationId, string entryName, string textBoxName, string text)
    {
        var value = TextBoxInEntry(listAutomationId, entryName, textBoxName);
        value.SetValue(text);
        Wait.Until($"the text of {textBoxName}", () => string.Equals(value.Current.Value, text, StringComparison.Ordinal));
    }

    /// <summary>The text of a text box inside a named entry of a list.</summary>
    public string ValueInEntry(string listAutomationId, string entryName, string textBoxName) =>
        TextBoxInEntry(listAutomationId, entryName, textBoxName).Current.Value;

    /// <summary>Whether a text box inside a named entry of a list takes no input.</summary>
    public bool IsReadOnlyInEntry(string listAutomationId, string entryName, string textBoxName) =>
        TextBoxInEntry(listAutomationId, entryName, textBoxName).Current.IsReadOnly;

    /// <summary>Whether a named entry of a list, which must be there, offers an enabled button with this name right now.</summary>
    public bool OffersInEntry(string? listAutomationId, string entryName, string buttonName)
    {
        WaitForEntry(listAutomationId, entryName);
        return Enabled(FindInEntry(listAutomationId, entryName, ControlType.Button, buttonName)) is not null;
    }

    /// <summary>Waits until a named entry of a list shows this text.</summary>
    public void WaitForTextInEntry(string listAutomationId, string entryName, string text) =>
        Wait.Until($"the text '{text}' of {entryName}", () =>
        {
            var request = new CacheRequest { TreeFilter = Automation.RawViewCondition };
            using (request.Activate())
            {
                return FindEntry(listAutomationId, entryName)?.FindFirst(
                    TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, text)) is not null;
            }
        });

    /// <summary>The accessible names of the entries of a list, in order; none while the list is not shown.</summary>
    public IReadOnlyList<string> EntryNames(string listAutomationId) =>
    [
        .. Find(listAutomationId)?
            .FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.DataItem))
            .Cast<AutomationElement>()
            .Select(entry => entry.Current.Name) ?? [],
    ];

    /// <summary>Waits until a list has exactly these entries in this order.</summary>
    public void WaitForEntries(string listAutomationId, params string[] entryNames)
    {
        try
        {
            Wait.Until($"{listAutomationId} to have {entryNames.Length} entries", () => EntryNames(listAutomationId).SequenceEqual(entryNames, StringComparer.Ordinal));
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"{ex.Message} It has: {string.Join(" | ", EntryNames(listAutomationId))}", ex);
        }
    }

    /// <summary>Waits until a list has an entry with this accessible name.</summary>
    public void WaitForEntry(string? listAutomationId, string entryName) =>
        _ = Wait.Until($"the entry {entryName}", () => FindEntry(listAutomationId, entryName));

    /// <summary>Whether a list has an entry with this accessible name right now.</summary>
    public bool HasEntry(string? listAutomationId, string entryName) => FindEntry(listAutomationId, entryName) is not null;

    /// <summary>Whether an element with this automation id exists right now.</summary>
    public bool Exists(string automationId) => Find(automationId) is not null;

    /// <summary>Whether the element with this automation id can be used right now.</summary>
    public bool IsEnabled(string automationId) => Element(automationId).Current.IsEnabled;

    /// <summary>The text of a text box or the name of the selected item of a combo box.</summary>
    public string ValueOf(string automationId)
    {
        var element = Element(automationId);
        return element.TryGetCurrentPattern(SelectionPattern.Pattern, out var selection)
            ? ((SelectionPattern)selection).Current.GetSelection().FirstOrDefault()?.Current.Name ?? string.Empty
            : ((ValuePattern)element.GetCurrentPattern(ValuePattern.Pattern)).Current.Value;
    }

    /// <summary>Waits until a text box or combo box shows this text.</summary>
    public void WaitForValue(string automationId, string text)
    {
        Wait.Until($"{automationId} to show '{text}'", () => string.Equals(ValueOf(automationId), text, StringComparison.Ordinal));
        Assert.Equal(text, ValueOf(automationId));
    }

    /// <summary>Waits until the element with this automation id can, or cannot, be used.</summary>
    public void WaitForEnabled(string automationId, bool enabled) =>
        Wait.Until($"{automationId} to be {(enabled ? "enabled" : "disabled")}", () => IsEnabled(automationId) == enabled);

    /// <summary>
    /// The cell of a grid whose name starts with <paramref name="namePrefix"/>. Cells are named after their row, their
    /// column and their value, so the prefix picks the cell whatever it shows.
    /// </summary>
    public AutomationElement? FindCell(string gridAutomationId, string rowName, string namePrefix) =>
        CellsOf(gridAutomationId, rowName).FirstOrDefault(cell => cell.Current.Name.StartsWith(namePrefix, StringComparison.Ordinal));

    /// <summary>The accessible names of the cells of a row, or none while the row does not exist.</summary>
    public IReadOnlyList<string> CellNames(string gridAutomationId, string rowName) =>
        [.. CellsOf(gridAutomationId, rowName).Select(cell => cell.Current.Name)];

    /// <summary>
    /// Clicks a cell with the mouse, as a user does before typing into it, and waits until it has the keyboard focus. A
    /// cell that has the focus already is not clicked again, because that would open its editor.
    /// </summary>
    public void ClickCell(string gridAutomationId, string rowName, string namePrefix)
    {
        var cell = Wait.Until($"the cell {namePrefix}", () => FindCell(gridAutomationId, rowName, namePrefix));
        if (cell.Current.HasKeyboardFocus)
        {
            return;
        }

        ((ScrollItemPattern)cell.GetCurrentPattern(ScrollItemPattern.Pattern)).ScrollIntoView();
        var name = cell.Current.Name;
        var centre = (Point)Wait.Until<object>($"the cell {name} to be clickable", () =>
            cell.Current.BoundingRectangle is { IsEmpty: false } bounds && AutomationElement.FromPoint(Centre(bounds)).Current.ProcessId == _process!.Id
                ? Centre(bounds)
                : null);
        NativeMethods.LeftClick(centre);
        try
        {
            Wait.Until($"the cell {name} to have the focus", () => cell.Current.HasKeyboardFocus);
        }
        catch (TimeoutException ex)
        {
            var focused = AutomationElement.FocusedElement?.Current;
            throw new TimeoutException($"{ex.Message} After a click at {centre} it is on {focused?.ClassName} '{focused?.Name}'.", ex);
        }
    }

    /// <summary>Types text at the keyboard focus, which must be in the app.</summary>
    public void TypeKeys(string text)
    {
        WaitForKeyboard();
        NativeMethods.TypeText(text);
    }

    /// <summary>Presses a key at the keyboard focus, which must be in the app.</summary>
    public void Press(VirtualKey key)
    {
        WaitForKeyboard();
        NativeMethods.PressKey(key);
    }

    /// <summary>Presses Tab until the element with this automation id has the focus, as a teacher without a mouse does.</summary>
    public void TabTo(string automationId)
    {
        const int MostStops = 60;
        for (var stop = 0; stop < MostStops; stop++)
        {
            WaitForKeyboard();
            var before = AutomationElement.FocusedElement;
            if (string.Equals(before.Current.AutomationId, automationId, StringComparison.Ordinal))
            {
                return;
            }

            Press(VirtualKey.Tab);
            Wait.Until("the focus to move", () => AutomationElement.FocusedElement is { } focused && !Automation.Compare(focused, before));
        }

        throw new InvalidOperationException($"{automationId} cannot be reached with Tab.");
    }

    /// <summary>Presses a key with Alt held at the keyboard focus, which must be in the app.</summary>
    public void PressWithAlt(VirtualKey key)
    {
        WaitForKeyboard();
        NativeMethods.PressWithAlt(key);
    }

    private void WaitForKeyboard() =>
        Wait.Until("the app to have the keyboard focus", () => AutomationElement.FocusedElement?.Current.ProcessId == _process!.Id);

    private static Point Centre(Rect bounds) => new(bounds.Left + (bounds.Width / 2), bounds.Top + (bounds.Height / 2));

    private IEnumerable<AutomationElement> CellsOf(string gridAutomationId, string rowName)
    {
        var condition = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.DataItem),
            new PropertyCondition(AutomationElement.NameProperty, rowName));
        return Find(gridAutomationId)?.FindFirst(TreeScope.Children, condition)?
            .FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition)
            .Cast<AutomationElement>() ?? [];
    }

    private ValuePattern TextBoxInEntry(string listAutomationId, string entryName, string textBoxName) =>
        (ValuePattern)Wait.Until($"the text box {textBoxName} of {entryName}", () =>
            FindInEntry(listAutomationId, entryName, ControlType.Edit, textBoxName)).GetCurrentPattern(ValuePattern.Pattern);

    private AutomationElement? FindInEntry(string? listAutomationId, string entryName, ControlType type, string name) =>
        FindEntry(listAutomationId, entryName)?.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, type),
            new PropertyCondition(AutomationElement.NameProperty, name)));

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
