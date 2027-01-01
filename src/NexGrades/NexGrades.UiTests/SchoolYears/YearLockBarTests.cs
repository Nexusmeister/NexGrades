using System.Windows.Automation;
using NexGrades.UiTests.Harness;
using NexGrades.UiTests.Pages;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.SchoolYears;

/// <summary>The bar that tells on a page that its school year is closed, and unlocks it right there.</summary>
public class YearLockBarTests
{
    private const string UnlockButton = "YearLock.Unlock";
    private const string RelockButton = "YearLock.Relock";
    private const string Reason = "Corrected a typing mistake";

    /// <summary>Without a mouse, on the page of a class of the closed year.</summary>
    [UiTheory]
    [UiVariants]
    public Task Buttons_UnlockAndRelockTheYear_WithTheKeyboardAsync(string theme, string language)
    {
        var variant = new AppVariant(theme, language);
        var plan = new SheetPlan(60, ["Test A"], [], new SheetStudent("Anna", "2")) { ClosedAndRolledForwardAs = "8x-Test" };
        return GradeSheetSteps.RunAsync("year-lock-bar", variant, plan, (app, _) =>
        {
            var bar = new YearLockSteps(app);
            new ClassSteps(app).OpenInYear(plan.YearLabel, SheetPlan.ClassName);
            bar.WaitUntilLocked();
            ExpectButton(app, UnlockButton, variant.Text("Core_YearLock_Unlock_A11y"));
            app.Screenshot("class-year-locked");

            // Unlock needs a reason.
            app.Element("Class.Name").SetFocus();
            app.TabTo(UnlockButton);
            app.Press(VirtualKey.Enter);
            app.WaitForValue(YearLockSteps.Reason, string.Empty);
            bar.Confirm();
            app.WaitForText(variant.Text("Core_UnlockDialog_Reason_Required"));
            Assert.Equal((null, null), Stored(app, plan));
            app.Type(YearLockSteps.Reason, Reason);
            bar.Confirm();
            bar.WaitUntilUnlocked();
            ExpectButton(app, RelockButton, variant.Text("Core_YearLock_Relock_A11y"));
            app.Screenshot("class-year-unlocked");
            var (until, reason) = Stored(app, plan);
            Assert.InRange(until!.Value, DateTime.Now, DateTime.Now.AddHours(1));
            Assert.Equal(Reason, reason);

            app.Element("Class.Name").SetFocus();
            app.TabTo(RelockButton);
            app.Press(VirtualKey.Space);
            bar.WaitUntilLocked();
            Assert.Equal((null, null), Stored(app, plan));

            // The text wraps in a small window and leaves the button its room.
            app.Resize(900, 600);
            app.Screenshot("class-year-locked-small");
            ExpectButton(app, UnlockButton, variant.Text("Core_YearLock_Unlock_A11y"));
        });
    }

    private static void ExpectButton(AppSession app, string automationId, string name)
    {
        var button = app.Element(automationId).Current;
        Assert.Equal(name, button.Name);
        Assert.Equal(ControlType.Button, button.ControlType);
        Assert.True(button.IsEnabled && button.IsKeyboardFocusable && !button.IsOffscreen, $"{automationId} cannot be used.");
    }

    private static (DateTime? Until, string? Reason) Stored(AppSession app, SheetPlan plan)
    {
        var year = app.Read(db => db.SchoolYears.Single(y => y.Label == plan.YearLabel));
        return (year.UnlockedUntil, year.UnlockReason);
    }
}
