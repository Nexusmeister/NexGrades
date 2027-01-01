using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using Wpf.Ui.Controls;

namespace NexGrades.App.Shell;

/// <summary>
/// A list of sidebar entries that UI Automation clients, such as a screen reader, can operate. It takes the place of
/// the plain <see cref="ItemsControl"/> in the WPF-UI template: WPF wraps every item of a plain
/// <see cref="ItemsControl"/> in an internal automation peer that offers no pattern, which hides the peer of the
/// <see cref="NavigationViewItem"/>. Only the control itself can choose another peer for its items.
/// </summary>
internal sealed class NavigationEntryList : ItemsControl
{
    /// <summary>
    /// Everything the WPF-UI templates set on their list. The template itself stays untouched; a test compares the
    /// two lists, so a setting added by a WPF-UI update is noticed.
    /// </summary>
    private static readonly DependencyProperty[] _templateSettings =
    [
        MarginProperty,
        FocusableProperty,
        ItemsPanelProperty,
        Grid.RowProperty,
        Grid.ColumnProperty,
        AutomationProperties.AutomationIdProperty,
        KeyboardNavigation.DirectionalNavigationProperty,
        ScrollViewer.HorizontalScrollBarVisibilityProperty,
        ScrollViewer.VerticalScrollBarVisibilityProperty,
    ];

    private readonly GuardedNavigationView _navigation;

    private NavigationEntryList(GuardedNavigationView navigation) => _navigation = navigation;

    /// <summary>The entry of this list whose page is open, or <see langword="null"/> when another list has it.</summary>
    public NavigationViewItem? CurrentEntry =>
        _navigation.CurrentEntry is { } entry && Items.Contains(entry) ? entry : null;

    /// <summary>
    /// Puts a <see cref="NavigationEntryList"/> with the same settings and entries in the place of
    /// <paramref name="original"/>.
    /// </summary>
    /// <param name="original">The list the template created. It is empty afterwards.</param>
    /// <param name="navigation">The navigation control the list belongs to.</param>
    /// <returns>
    /// The new list, or <paramref name="original"/>, unchanged, when it sits in a kind of parent this does not know. The
    /// sidebar then still works, without the UI Automation patterns.
    /// </returns>
    public static ItemsControl Replace(ItemsControl original, GuardedNavigationView navigation)
    {
        var list = new NavigationEntryList(navigation);
        foreach (var setting in _templateSettings)
        {
            list.SetValue(setting, original.GetValue(setting));
        }

        switch (original.Parent)
        {
            case ContentControl host when ReferenceEquals(host.Content, original):
                host.Content = list;
                break;
            case Panel panel:
                var index = panel.Children.IndexOf(original);
                panel.Children.RemoveAt(index);
                panel.Children.Insert(index, list);
                break;
            default:
                return original;
        }

        // An entry can be shown by one list only, so the old one lets go of them first.
        var entries = original.ItemsSource;
        original.ItemsSource = null;
        list.ItemsSource = entries;

        return list;
    }

    /// <summary>Tells UI Automation clients, if there are any, that another entry is the current one.</summary>
    /// <param name="previous">The entry that was current.</param>
    /// <param name="current">The entry that is current now.</param>
    public void OnCurrentEntryChanged(NavigationViewItem? previous, NavigationViewItem? current)
    {
        if (UIElementAutomationPeer.FromElement(this) is NavigationEntryListAutomationPeer peer)
        {
            peer.RaiseSelectionChanged(previous, current);
        }
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new NavigationEntryListAutomationPeer(this);
}
