using NexGrades.UiTests.Harness;

namespace NexGrades.UiTests;

public class NavigationTests
{
    /// <summary>Each sidebar entry and an element that only its page has.</summary>
    private static readonly (string Page, string Navigation, string Marker)[] Roots =
    [
        ("home", "Nav.Home", "Home.Welcome"),
        ("students", "Nav.Students", "Students.Grid"),
        ("classes", "Nav.Classes", "Classes.Grid"),
        ("subjects", "Nav.Subjects", "Subjects.Grid"),
        ("school-year", "Nav.SchoolYear", "SchoolYear.Start"),
        ("settings", "Nav.Settings", "Settings.Theme"),
    ];

    [UiTheory]
    [UiVariants]
    public void Navigate_OpensEveryRootPage(string theme, string language)
    {
        var variant = new AppVariant(theme, language);
        AppSession.Run("navigation", variant, onboarding: false, app =>
        {
            Assert.Equal(variant.SettingsNavigationText, app.NameOf("Nav.Settings"));

            // Home is open at the start, so it is visited last to prove that its sidebar entry works.
            foreach (var (page, navigation, marker) in Roots.Skip(1).Append(Roots[0]))
            {
                app.ClickWithMouse(navigation);
                _ = app.Element(marker);
                app.Screenshot(page);
            }
        });
    }
}
