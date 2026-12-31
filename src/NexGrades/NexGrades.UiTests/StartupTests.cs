using NexGrades.UiTests.Harness;

namespace NexGrades.UiTests;

public class StartupTests
{
    [UiFact]
    public void Start_ShowsTheMainWindow_WithTheHomePage() =>
        AppSession.Run("startup", AppVariant.Default, onboarding: false, app =>
        {
            _ = app.Element("Nav.Home");
            _ = app.Element("Home.Welcome");
        });
}
