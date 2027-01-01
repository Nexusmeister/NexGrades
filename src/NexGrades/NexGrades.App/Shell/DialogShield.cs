using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;

namespace NexGrades.App.Shell;

/// <summary>
/// Holds everything of the window that a content dialog lies over, and takes it out of the UI Automation tree while a
/// dialog is shown. The dialog host only stops the mouse and the keyboard: without this, a screen reader or another UI
/// Automation client can still open a page or press a button behind the dialog. The elements are not disabled, so they
/// look and behave as before once the dialog is closed.
/// </summary>
internal sealed class DialogShield : Grid
{
    /// <summary>Identifies <see cref="Dialog"/>.</summary>
    public static readonly DependencyProperty DialogProperty = DependencyProperty.Register(
        nameof(Dialog),
        typeof(object),
        typeof(DialogShield),
        new PropertyMetadata(null, OnDialogChanged));

    /// <summary>The content of the dialog host: the open dialog, or <see langword="null"/> when there is none.</summary>
    public object? Dialog
    {
        get => GetValue(DialogProperty);
        set => SetValue(DialogProperty, value);
    }

    /// <summary>
    /// Whether <paramref name="element"/> lies behind an open dialog. A client that found an element before the dialog
    /// opened can still call it, so what opens another page asks this.
    /// </summary>
    /// <param name="element">An element of the window.</param>
    public static bool IsBehindDialog(DependencyObject element)
    {
        for (var current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is DialogShield { Dialog: not null })
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new DialogShieldAutomationPeer(this);

    // Reads the children again at once and tells the clients that the tree has changed. InvalidatePeer would not do:
    // WPF reads the cached children of a valid peer again only for some control types.
    private static void OnDialogChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        UIElementAutomationPeer.FromElement((DialogShield)d)?.ResetChildrenCache();
}
