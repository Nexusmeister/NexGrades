using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Interop;
using NexGrades.App.DesignSystem;
using NexGrades.App.Localization;
using NexGrades.App.Tests.TestSupport;

namespace NexGrades.App.Tests.Composition;

/// <summary>What <see cref="AccessibleInfoBar"/> tells a screen reader.</summary>
public class AccessibleInfoBarTests
{
    [Fact]
    public void Peer_SaysTitleAndMessage_OfAnOpenBar() => SharedStaThread.Run(() =>
    {
        var bar = new AccessibleInfoBar { Title = "Test title", Message = "Test message", IsOpen = true };
        using var window = Show(bar);

        var peer = UIElementAutomationPeer.CreatePeerForElement(bar);

        Assert.Equal(TextResources.Format("Common_InfoBar_Name_Format", "Test title", "Test message"), peer.GetName());
        Assert.Equal(AutomationControlType.StatusBar, peer.GetAutomationControlType());
        Assert.True(peer.IsControlElement());
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(bar));
    });

    [Theory]
    [InlineData("Test title", "", "", "Test title")]
    [InlineData("", "Test message", "", "Test message")]
    [InlineData("", "", "", "")]
    public void Peer_SaysWhatThereIs_WhenTitleOrMessageIsMissing(string title, string message, string name, string expected) =>
        SharedStaThread.Run(() =>
        {
            var bar = new AccessibleInfoBar { Title = title, Message = message, IsOpen = true };
            AutomationProperties.SetName(bar, name);

            Assert.Equal(expected, UIElementAutomationPeer.CreatePeerForElement(bar).GetName());
        });

    [Fact]
    public void Peer_IntroducesTheMessageWithTheAutomationName_WhenThereIsNoTitle() => SharedStaThread.Run(() =>
    {
        var bar = new AccessibleInfoBar { Message = "Test message", IsOpen = true };
        AutomationProperties.SetName(bar, "Test notice");

        Assert.Equal(
            TextResources.Format("Common_InfoBar_Name_Format", "Test notice", "Test message"),
            UIElementAutomationPeer.CreatePeerForElement(bar).GetName());
    });

    [Fact]
    public void Peer_IsNotReported_WhenTheBarIsClosed() => SharedStaThread.Run(() =>
    {
        var bar = new AccessibleInfoBar { Title = "Test title", IsOpen = true };
        using var window = Show(bar);
        var peer = UIElementAutomationPeer.CreatePeerForElement(bar);
        Assert.True(peer.IsControlElement());

        // The style of WPF-UI collapses a closed bar, so it is closed while shown.
        bar.IsOpen = false;
        bar.UpdateLayout();

        Assert.False(peer.IsControlElement());
        Assert.False(peer.IsContentElement());
    });

    // WPF reports an element as part of the control view only while it is visible, so it needs a window.
    private static HwndSource Show(AccessibleInfoBar bar)
    {
        var window = new HwndSource(new HwndSourceParameters("AccessibleInfoBarTests")) { RootVisual = bar };
        bar.UpdateLayout();
        Assert.True(bar.IsVisible, "The bar is not shown, so the test would prove nothing.");
        return window;
    }

    // WPF applies an implicit style only to its exact type, so without this the bar would have no look at all.
    [Fact]
    public void Bar_TakesTheLookOfTheInfoBarOfWpfUi() => SharedStaThread.Run(() =>
    {
        var style = new Style(typeof(Wpf.Ui.Controls.InfoBar));
        var host = new System.Windows.Controls.Grid();
        host.Resources.Add(typeof(Wpf.Ui.Controls.InfoBar), style);
        var bar = new AccessibleInfoBar();

        host.Children.Add(bar);

        Assert.Same(style, bar.Style);
    });
}
