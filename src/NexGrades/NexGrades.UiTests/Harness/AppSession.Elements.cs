using System.Text;
using System.Windows;
using System.Windows.Automation;

namespace NexGrades.UiTests.Harness;

/// <summary>Finding and using the elements of the app window. Every method waits for what it needs.</summary>
internal sealed partial class AppSession
{
    private AutomationElement Window => _window ?? throw new InvalidOperationException("The app is not started.");

    /// <summary>Waits for the element with this automation id.</summary>
    public AutomationElement Element(string automationId) =>
        Wait.Until($"the element {automationId}", () => Find(automationId));

    /// <summary>Waits until no element has this automation id.</summary>
    public void WaitUntilGone(string automationId) =>
        Wait.Until($"the element {automationId} to disappear", () => Find(automationId) is null);

    /// <summary>Waits until the window shows this text.</summary>
    public void WaitForText(string text) => Wait.Until($"the text '{text}'", () => HasText(text));

    /// <summary>
    /// Whether the window shows this text right now. It looks at the raw view, because a text drawn by a control
    /// template, such as an empty state, is not part of the control view.
    /// </summary>
    public bool HasText(string text)
    {
        var request = new CacheRequest { TreeFilter = Automation.RawViewCondition };
        using (request.Activate())
        {
            return Window.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, text)) is not null;
        }
    }

    /// <summary>Waits until the combo box with this automation id shows the item with this name as selected.</summary>
    public void WaitForSelection(string comboBoxAutomationId, string itemName) =>
        Wait.Until($"{itemName} to be selected in {comboBoxAutomationId}", () =>
            Find(comboBoxAutomationId)?.GetCurrentPattern(SelectionPattern.Pattern) is SelectionPattern selection
            && selection.Current.GetSelection().Any(item => string.Equals(item.Current.Name, itemName, StringComparison.Ordinal)));

    /// <summary>The accessible name of the element with this automation id.</summary>
    public string NameOf(string automationId) => Element(automationId).Current.Name;

    /// <summary>Presses the button with this automation id once it is enabled.</summary>
    public void Click(string automationId) =>
        Invoke(Wait.Until($"the button {automationId} to be enabled", () => Enabled(Find(automationId))));

    /// <summary>Presses a button of an open dialog, which has a text but no automation id of the app.</summary>
    public void ClickDialogButton(string text)
    {
        var condition = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
            new PropertyCondition(AutomationElement.NameProperty, text));
        Invoke(Wait.Until($"the dialog button {text}", () => Window.FindAll(TreeScope.Descendants, condition)
            .Cast<AutomationElement>()
            .FirstOrDefault(button => !button.Current.AutomationId.Contains('.', StringComparison.Ordinal) && button.Current.IsEnabled)));
    }

    /// <summary>Does something that loses typed input, expects this question and chooses to keep the input.</summary>
    public void KeepEditing(string messageKey, Action action)
    {
        var keepEditing = Variant.Text("Common_KeepEditing");
        action();
        WaitForText(Variant.Text(messageKey));
        ClickDialogButton(keepEditing);
        Wait.Until("the dialog to close", () => !HasText(keepEditing));
    }

    /// <summary>Does something that loses typed input and chooses to discard it.</summary>
    public void Discard(Action action)
    {
        action();
        ClickDialogButton(Variant.Text("Common_Discard"));
    }

    /// <summary>
    /// Clicks the element with the mouse, for a test of the mouse itself or an element that offers UI Automation no way to
    /// operate it. Use a pattern wherever the element has one.
    /// </summary>
    public void ClickWithMouse(string automationId)
    {
        var target = Wait.Until<object>($"{automationId} to be clickable", () =>
        {
            if (Enabled(Find(automationId)) is not { } element || element.Current.BoundingRectangle is not { IsEmpty: false } bounds)
            {
                return null;
            }

            var centre = Centre(bounds);

            // The click goes to whatever is on top at that point, so wait until that is this app.
            return AutomationElement.FromPoint(centre).Current.ProcessId == _process!.Id ? centre : null;
        });
        NativeMethods.LeftClick((Point)target);
    }

    /// <summary>Replaces the text of a text box.</summary>
    public void Type(string automationId, string text)
    {
        var box = Wait.Until($"the text box {automationId} to be enabled", () => Enabled(Find(automationId)));
        var value = (ValuePattern)box.GetCurrentPattern(ValuePattern.Pattern);
        value.SetValue(text);
        Wait.Until($"the text of {automationId}", () => string.Equals(value.Current.Value, text, StringComparison.Ordinal));
    }

    /// <summary>Picks the item with this name from a combo box.</summary>
    public void Choose(string comboBoxAutomationId, string itemName)
    {
        var comboBox = Wait.Until($"the combo box {comboBoxAutomationId} to be enabled", () => Enabled(Find(comboBoxAutomationId)));
        var expander = (ExpandCollapsePattern)comboBox.GetCurrentPattern(ExpandCollapsePattern.Pattern);
        var condition = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem),
            new PropertyCondition(AutomationElement.NameProperty, itemName));
        var item = Wait.Until($"the item {itemName} of {comboBoxAutomationId}", () =>
        {
            // The items are loaded after the page, and a list opened before that stays empty.
            expander.Expand();
            return comboBox.FindFirst(TreeScope.Descendants, condition);
        });
        ((SelectionItemPattern)item.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        expander.Collapse();
    }

    /// <summary>Waits for a row of the grid whose name contains all of <paramref name="parts"/>.</summary>
    public void WaitForRow(string gridAutomationId, params string[] parts) => _ = FindRow(gridAutomationId, parts);

    private AutomationElement FindRow(string gridAutomationId, string[] parts)
    {
        var rows = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.DataItem);
        return Wait.Until($"a row with {string.Join(" and ", parts)} in {gridAutomationId}", () => Find(gridAutomationId)?
            .FindAll(TreeScope.Children, rows)
            .Cast<AutomationElement>()
            .FirstOrDefault(row => parts.All(part => row.Current.Name.Contains(part, StringComparison.Ordinal))));
    }

    private AutomationElement? Find(string automationId) =>
        Window.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));

    private static AutomationElement? Enabled(AutomationElement? element) => element?.Current.IsEnabled == true ? element : null;

    private static void Invoke(AutomationElement button) =>
        ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();

    /// <summary>The control view of the window, one element per line, to see why something was not found.</summary>
    private string DescribeTree()
    {
        var text = new StringBuilder();
        Append(Window, 0);
        return text.ToString();

        void Append(AutomationElement element, int depth)
        {
            var current = element.Current;
            _ = text.Append(' ', depth * 2)
                .Append(current.ControlType.ProgrammaticName).Append(" id='").Append(current.AutomationId)
                .Append("' name='").Append(current.Name).Append("' class='").Append(current.ClassName).Append("' patterns='")
                .AppendJoin(',', element.GetSupportedPatterns().Select(p => p.ProgrammaticName.Split("Pattern")[0])).AppendLine("'");
            for (var child = TreeWalker.ControlViewWalker.GetFirstChild(element); child is not null; child = TreeWalker.ControlViewWalker.GetNextSibling(child))
            {
                Append(child, depth + 1);
            }
        }
    }
}
