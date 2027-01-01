using System.Windows.Automation.Peers;

namespace NexGrades.App.Shell;

/// <summary>
/// Reports what a <see cref="DialogShield"/> holds, and nothing while a dialog is shown. The shield itself is not part
/// of the control view, so clients see the same tree as without it.
/// </summary>
/// <param name="shield">The shield it reports.</param>
internal sealed class DialogShieldAutomationPeer(DialogShield shield) : FrameworkElementAutomationPeer(shield)
{
    /// <inheritdoc />
    protected override List<AutomationPeer>? GetChildrenCore() => shield.Dialog is null ? base.GetChildrenCore() : null;

    /// <inheritdoc />
    protected override bool IsControlElementCore() => false;

    /// <inheritdoc />
    protected override bool IsContentElementCore() => false;

    /// <inheritdoc />
    protected override string GetClassNameCore() => nameof(DialogShield);
}
