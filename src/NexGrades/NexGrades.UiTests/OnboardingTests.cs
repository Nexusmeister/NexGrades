using NexGrades.UiTests.Harness;

namespace NexGrades.UiTests;

public class OnboardingTests
{
    [UiTheory]
    [UiVariants]
    public void Start_OpensOnboarding_OnAnEmptyGradeBook_AndItCanBeLeft(string theme, string language) =>
        AppSession.Run("onboarding", new AppVariant(theme, language), onboarding: true, app =>
        {
            _ = app.Element("Onboarding.Start");
            app.Screenshot("onboarding");

            app.Click("Onboarding.Close");

            _ = app.Element("Home.Welcome");
            app.WaitUntilGone("Onboarding.Start");
            Wait.Until("the onboarding to be saved as dismissed", () => app.ReadSettings().Contains("Dismissed", StringComparison.Ordinal));
        });
}
