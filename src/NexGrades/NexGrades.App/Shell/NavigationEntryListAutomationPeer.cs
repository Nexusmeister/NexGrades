using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using Wpf.Ui.Controls;

namespace NexGrades.App.Shell;

/// <summary>Reports a <see cref="NavigationEntryList"/> as a list in which the entry of the open page is selected.</summary>
/// <param name="list">The list it reports.</param>
internal sealed class NavigationEntryListAutomationPeer(NavigationEntryList list) : ItemsControlAutomationPeer(list), ISelectionProvider
{
    /// <inheritdoc />
    public bool CanSelectMultiple => false;

    /// <summary>Not required: the open page can belong to the other list of the sidebar.</summary>
    public bool IsSelectionRequired => false;

    /// <summary>The entry whose page is open.</summary>
    internal NavigationViewItem? CurrentEntry => list.CurrentEntry;

    /// <inheritdoc />
    public IRawElementProviderSimple[] GetSelection() =>
        list.CurrentEntry is { } entry ? [ProviderFromPeer(FindOrCreateItemAutomationPeer(entry))] : [];

    /// <inheritdoc />
    public override object? GetPattern(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.Selection ? this : base.GetPattern(patternInterface);

    /// <summary>Raises the selection events of the entries of this list that lost or got the selection.</summary>
    /// <param name="previous">The entry that was current.</param>
    /// <param name="current">The entry that is current now.</param>
    internal void RaiseSelectionChanged(NavigationViewItem? previous, NavigationViewItem? current)
    {
        Raise(previous, isSelected: false);
        Raise(current, isSelected: true);
    }

    /// <inheritdoc />
    protected override ItemAutomationPeer CreateItemAutomationPeer(object item) => new NavigationEntryAutomationPeer(item, this);

    /// <inheritdoc />
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;

    /// <inheritdoc />
    protected override string GetClassNameCore() => nameof(NavigationEntryList);

    private void Raise(NavigationViewItem? entry, bool isSelected)
    {
        if (entry is null || !list.Items.Contains(entry))
        {
            return;
        }

        var peer = FindOrCreateItemAutomationPeer(entry);
        peer.RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, !isSelected, isSelected);
        if (isSelected)
        {
            peer.RaiseAutomationEvent(AutomationEvents.SelectionItemPatternOnElementSelected);
        }
    }
}
