using NexGrades.UiTests.Harness;

namespace NexGrades.UiTests.Pages;

/// <summary>The lock bar that every page with the data of one school year shows for a closed year.</summary>
internal sealed class YearLockSteps(AppSession app)
{
    public const string Reason = "Dialog.UnlockYear.Reason";
    public const string Duration = "Dialog.UnlockYear.Duration";
    public const string EndDate = "Dialog.UnlockYear.EndDate";

    private const string UnlockButton = "YearLock.Unlock";
    private const string RelockButton = "YearLock.Relock";

    private AppVariant Variant => app.Variant;

    /// <summary>Waits until the page says that its year is read-only.</summary>
    public void WaitUntilLocked()
    {
        _ = app.Element(UnlockButton);
        app.WaitUntilGone(RelockButton);
        app.WaitForText(Variant.Text("Core_YearLock_Locked_Message"));
    }

    /// <summary>Waits until the page says that its closed year can be changed.</summary>
    public void WaitUntilUnlocked()
    {
        _ = app.Element(RelockButton);
        app.WaitUntilGone(UnlockButton);
    }

    /// <summary>Opens the dialog that asks for the reason.</summary>
    public void BeginUnlock()
    {
        app.Click(UnlockButton);
        _ = app.Element(Reason);
    }

    /// <summary>Unlocks the year for an hour, which the dialog proposes.</summary>
    public void Unlock(string reason)
    {
        BeginUnlock();
        app.Type(Reason, reason);
        Confirm();
        WaitUntilUnlocked();
    }

    /// <summary>Presses the button of the dialog that unlocks the year.</summary>
    public void Confirm() => app.ClickDialogButton(Variant.Text("Core_UnlockDialog_Unlock"));

    public void Relock()
    {
        app.Click(RelockButton);
        WaitUntilLocked();
    }
}
