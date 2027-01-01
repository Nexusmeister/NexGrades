using System.Diagnostics.CodeAnalysis;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Threading;
using Wpf.Ui.Controls;

namespace NexGrades.App.Shell;

/// <summary>
/// Reports a sidebar entry as a list item that can be selected and invoked. Both open its page through the peer of
/// WPF-UI, which calls the same method as a mouse click, so the leave guard is asked as usual. Entries with entries
/// below them are not supported, because the app has none.
/// </summary>
/// <param name="item">The entry, or another item of the list, such as a separator, which gets no pattern.</param>
/// <param name="list">The peer of the list.</param>
internal sealed class NavigationEntryAutomationPeer(object item, NavigationEntryListAutomationPeer list) : ItemAutomationPeer(item, list), ISelectionItemProvider, IInvokeProvider
{
    /// <summary>
    /// Whether the open page belongs to this entry. It follows the shown page, so it stays unchanged when the user
    /// decides not to leave a page.
    /// </summary>
    public bool IsSelected => Entry is { } entry && ReferenceEquals(list.CurrentEntry, entry);

    /// <inheritdoc />
    public IRawElementProviderSimple SelectionContainer => ProviderFromPeer(list);

    private NavigationViewItem? Entry => Item as NavigationViewItem;

    /// <inheritdoc />
    public override object? GetPattern(PatternInterface patternInterface) =>
        Entry is not null && patternInterface is (PatternInterface.SelectionItem or PatternInterface.Invoke)
            ? this
            : base.GetPattern(patternInterface);

    /// <summary>Opens the page of the entry. A page with unsaved input may still ask, and then nothing is selected yet.</summary>
    public void Select()
    {
        ThrowIfDisabled();
        Open();
    }

    /// <summary>The same as <see cref="Select"/>, because only one entry can be selected.</summary>
    public void AddToSelection() => Select();

    /// <summary>Not possible for the selected entry: a page is always open.</summary>
    /// <exception cref="InvalidOperationException">The entry is selected.</exception>
    public void RemoveFromSelection()
    {
        if (IsSelected)
        {
            throw new InvalidOperationException("The entry of the open page cannot be deselected.");
        }
    }

    /// <summary>Opens the page of the entry after returning, because UI Automation expects no wait for the result.</summary>
    [SuppressMessage("Usage", "VSTHRD001:Avoid legacy thread switching APIs", Justification = "Runs later on the same thread; no thread switch is awaited.")]
    public void Invoke()
    {
        ThrowIfDisabled();
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, Open);
    }

    /// <inheritdoc />
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;

    /// <inheritdoc />
    protected override string GetClassNameCore() => nameof(NavigationViewItem);

    private void ThrowIfDisabled()
    {
        // Behind a dialog the entry is as good as disabled, see DialogShield.
        if (!IsEnabled() || (Entry is { } entry && DialogShield.IsBehindDialog(entry)))
        {
            throw new ElementNotEnabledException();
        }
    }

    private void Open()
    {
        if (Entry is not { } entry
            || UIElementAutomationPeer.CreatePeerForElement(entry)?.GetPattern(PatternInterface.SelectionItem) is not ISelectionItemProvider provider)
        {
            throw new InvalidOperationException("The sidebar entry cannot be opened.");
        }

        // A click moves the focus to the entry, which commits a date still being typed, so the leave guard sees it.
        _ = entry.Focus();
        provider.Select();
    }
}
