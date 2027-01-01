using System.Windows.Automation;
using System.Windows.Automation.Peers;
using NexGrades.App.Localization;

namespace NexGrades.App.DesignSystem;

/// <summary>
/// Reports an <see cref="AccessibleInfoBar"/> under the name made of its title and message. A bar without a title is
/// introduced by its <see cref="AutomationProperties.NameProperty"/> when it has one. A closed bar is not reported.
/// </summary>
/// <param name="owner">The bar.</param>
public sealed class AccessibleInfoBarAutomationPeer(AccessibleInfoBar owner) : FrameworkElementAutomationPeer(owner)
{
    /// <inheritdoc />
    protected override string GetClassNameCore() => "InfoBar";

    /// <inheritdoc />
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.StatusBar;

    /// <inheritdoc />
    protected override string GetNameCore()
    {
        var title = string.IsNullOrWhiteSpace(owner.Title) ? AutomationProperties.GetName(owner) : owner.Title;
        if (string.IsNullOrWhiteSpace(title))
        {
            return owner.Message ?? string.Empty;
        }

        return string.IsNullOrWhiteSpace(owner.Message)
            ? title
            : TextResources.Format("Common_InfoBar_Name_Format", title, owner.Message);
    }

    /// <inheritdoc />
    protected override bool IsControlElementCore() => owner.IsOpen && base.IsControlElementCore();

    /// <inheritdoc />
    protected override bool IsContentElementCore() => owner.IsOpen && base.IsContentElementCore();
}
