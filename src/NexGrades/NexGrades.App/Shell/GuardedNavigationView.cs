using System.Windows;
using NexGrades.App.Core;
using Wpf.Ui.Controls;

namespace NexGrades.App.Shell;

/// <summary>
/// A <see cref="NavigationView"/> whose back button asks <see cref="PageNavigator"/> whether the current page
/// may be left, and whose every back navigation hands the returned-to page its parameter again. It is styled by the
/// implicit style in <c>ShellControlStyles.xaml</c>. The WPF-UI back button calls <c>GoBack</c> directly, without
/// raising the <c>Navigating</c> event, so the shell's navigation guard would not see it otherwise.
/// </summary>
public sealed class GuardedNavigationView : NavigationView, INavigationView
{
    /// <summary>The navigator that decides whether the back button may proceed; unset means no guard.</summary>
    public PageNavigator? Guard { get; set; }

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
        if (Guard?.TryGuardBack(GoBack) == true)
        {
            return;
        }

        _ = GoBack();
    }
}
