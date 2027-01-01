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

    /// <summary>Whether the sidebar entry with this automation id is the selected one.</summary>
    public bool IsSelected(string entryAutomationId) => SelectionOf(Element(entryAutomationId)).Current.IsSelected;

    /// <summary>
    /// Whether the sidebar entry is drawn as highlighted right now: the accent-coloured marker at its left edge. UI
    /// Automation does not tell this; its selection is a state of its own. The pane behind the entry, also under the
    /// mouse, is grey, so any saturated colour there is the marker.
    /// </summary>
    public bool IsHighlighted(string entryAutomationId)
    {
        var bounds = Element(entryAutomationId).Current.BoundingRectangle;
        var middle = (int)(bounds.Top + (bounds.Height / 2));
        var marker = new NativeMethods.Rect
        {
            Left = (int)bounds.Left,
            Top = middle - 2,
            Right = (int)bounds.Left + 6,
            Bottom = middle + 2,
        };
        return Screen.Pixels(marker).Any(pixel => Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)) - Math.Min(pixel.R, Math.Min(pixel.G, pixel.B)) > 60);
    }

    private static SelectionItemPattern SelectionOf(AutomationElement entry) =>
        (SelectionItemPattern)entry.GetCurrentPattern(SelectionItemPattern.Pattern);
}
