using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using Wpf.Ui.Controls;

namespace NexGrades.App.DesignSystem;

/// <summary>
/// The app's <see cref="InfoBar"/>. WPF-UI's has no automation peer, and WPF leaves the texts its template draws out of
/// the control view, so a screen reader learns nothing from it. This one says its title and message, and announces them
/// when the bar appears or its text changes, for example when a school year is locked while the page is open. Every
/// view uses it instead of <c>ui:InfoBar</c>.
/// </summary>
public class AccessibleInfoBar : InfoBar
{
    /// <summary>Takes over the look of <see cref="InfoBar"/>, which WPF does not apply to a subclass by itself.</summary>
    public AccessibleInfoBar()
    {
        SetResourceReference(StyleProperty, typeof(InfoBar));
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new AccessibleInfoBarAutomationPeer(this);

    /// <inheritdoc />
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == TitleProperty || e.Property == MessageProperty || e.Property == IsOpenProperty || e.Property == IsVisibleProperty)
        {
            Announce();
        }
    }

    // A screen reader reads the name after it got the event, so several changes in a row are all in by then.
    private void Announce()
    {
        if (IsOpen && IsVisible && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
        {
            UIElementAutomationPeer.CreatePeerForElement(this)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }
}
