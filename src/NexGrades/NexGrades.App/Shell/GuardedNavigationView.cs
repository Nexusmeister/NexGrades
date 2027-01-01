using System.Collections.Specialized;
using System.Windows;
using NexGrades.App.Core;
using Wpf.Ui.Controls;

namespace NexGrades.App.Shell;

/// <summary>
/// A <see cref="NavigationView"/> whose back button asks <see cref="PageNavigator"/> whether the current page
/// may be left, and whose every back navigation hands the returned-to page its parameter again. It is styled by the
/// implicit style in <c>ShellControlStyles.xaml</c>. The WPF-UI back button calls <c>GoBack</c> directly, without
/// raising the <c>Navigating</c> event, so the shell's navigation guard would not see it otherwise.
/// It also puts a <see cref="NavigationEntryList"/> in the place of the two entry lists of the template, so that screen
/// readers and other UI Automation clients can open the entries.
/// </summary>
public sealed class GuardedNavigationView : NavigationView, INavigationView
{
    /// <summary>Creates the navigation control.</summary>
    public GuardedNavigationView() => NavigationStack.CollectionChanged += OnNavigationStackChanged;

    /// <summary>The navigator that decides whether the back button may proceed; unset means no guard.</summary>
    public PageNavigator? Guard { get; set; }

    /// <summary>
    /// The sidebar entry the open page belongs to: its own entry, or that of the page it was opened from. The
    /// <c>SelectedItem</c> and <c>IsActive</c> of WPF-UI are no substitute: when a sidebar page is opened with the
    /// hierarchy, the first keeps the entry of the page that was left, and the second marks both. A sidebar page is
    /// therefore opened with <see cref="PageNavigator.Navigate{TPage}(object?)"/>.
    /// </summary>
    internal NavigationViewItem? CurrentEntry { get; private set; }

    /// <inheritdoc />
    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        MenuItemsItemsControl = NavigationEntryList.Replace(MenuItemsItemsControl, this);
        FooterMenuItemsItemsControl = NavigationEntryList.Replace(FooterMenuItemsItemsControl, this);
    }

    /// <summary>
    /// Navigates back. It hides the base method, and re-implements <see cref="INavigationView"/> so that
    /// <c>INavigationService.GoBack</c> (used by view models) takes this path too: the WPF-UI journal re-creates a
    /// transient page from its type alone, and <see cref="PageNavigator"/> restores the parameter of that page.
    /// </summary>
    /// <remarks>
    /// Callers must hold the control as <see cref="INavigationView"/> or <see cref="GuardedNavigationView"/>: calling
    /// the base <see cref="NavigationView"/>'s <c>GoBack</c> bypasses the history and the guard.
    /// </remarks>
    /// <returns>Whether the navigation went back.</returns>
    public new bool GoBack() => Guard is { } guard ? guard.GoBack(base.GoBack) : base.GoBack();

    /// <inheritdoc />
    protected override void OnBackButtonClick(object sender, RoutedEventArgs e)
    {
        // A UI Automation client that found the button before a dialog opened can still press it.
        if (DialogShield.IsBehindDialog(this) || Guard?.TryGuardBack(GoBack) == true)
        {
            return;
        }

        _ = GoBack();
    }

    private void OnNavigationStackChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        var previous = CurrentEntry;
        var current = NavigationStack.OfType<NavigationViewItem>().LastOrDefault(entry => entry.IsMenuElement);
        if (ReferenceEquals(previous, current))
        {
            return;
        }

        CurrentEntry = current;
        (MenuItemsItemsControl as NavigationEntryList)?.OnCurrentEntryChanged(previous, current);
        (FooterMenuItemsItemsControl as NavigationEntryList)?.OnCurrentEntryChanged(previous, current);
    }
}
