using System.Windows.Automation.Peers;
using System.Windows.Controls;
using NexGrades.App.Shell;
using NexGrades.App.Tests.TestSupport;

namespace NexGrades.App.Tests.Shell;

/// <summary>
/// What UI Automation is told about the window while a dialog is shown, read through the automation peer. The test never
/// resets the peer's cached children itself, so it also shows that a change of the dialog does.
/// </summary>
public sealed class DialogShieldTests
{
    [Fact]
    public void Peer_ReportsNoChildren_WhileADialogIsShown() => SharedStaThread.Run(() =>
    {
        var button = new Button { Content = "Synthetic" };
        var shield = new DialogShield();
        _ = shield.Children.Add(button);
        var peer = UIElementAutomationPeer.CreatePeerForElement(shield);
        Assert.Single(peer.GetChildren());
        Assert.False(DialogShield.IsBehindDialog(button));

        shield.Dialog = new object();

        Assert.Null(peer.GetChildren());
        Assert.True(DialogShield.IsBehindDialog(button));
        Assert.True(button.IsEnabled);

        shield.Dialog = null;

        Assert.Single(peer.GetChildren());
        Assert.False(DialogShield.IsBehindDialog(button));
    });
}
