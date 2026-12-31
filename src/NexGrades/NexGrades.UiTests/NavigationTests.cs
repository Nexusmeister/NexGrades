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
            Assert.Equal(variant.Text("Shell_Navigation_Settings"), app.NameOf("Nav.Settings"));

            // Home is open at the start, so it is visited last to prove that its sidebar entry works.
            foreach (var (page, navigation, marker) in Roots.Skip(1).Append(Roots[0]))
            {
                app.ClickWithMouse(navigation);
                _ = app.Element(marker);
                WaitForContent(app, page);
                app.Screenshot(page);

                // The closed years show "none" while they load, so look again once the page has stopped changing.
                if (string.Equals(page, "school-year", StringComparison.Ordinal))
                {
                    Assert.False(app.HasText(variant.Text("SchoolYears_Closed_LoadFailed")), "The closed school years did not load.");
                    Assert.True(app.HasText(variant.Text("SchoolYears_Closed_Empty")), "The closed school years are not shown.");
                }
            }
        });
    }

    /// <summary>
    /// Waits for what a page shows once it has loaded from the empty grade book. A load that fails shows the same
    /// empty state on some pages; the log check of <see cref="AppSession.Run"/> catches that.
    /// </summary>
    private static void WaitForContent(AppSession app, string page)
    {
        var variant = app.Variant;
        switch (page)
        {
            case "home":
                Wait.Until("the greeting with the user name", () => app.NameOf("Home.Welcome").Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase));
                break;
            case "students":
                app.WaitForText(variant.Text("Students_Overview_Empty"));
                break;
            case "classes":
                app.WaitForText(variant.Text("Classes_Overview_Empty"));
                break;
            case "subjects":
                app.WaitForText(variant.Text("Subjects_Overview_Empty"));
                break;
            case "school-year":
                app.WaitForText(variant.Text("SchoolYears_Closed_Empty"));
                break;
            case "settings":
                app.WaitForSelection("Settings.Theme", variant.Text($"Settings_Theme_{variant.Theme}"));
                break;
            default:
                Assert.Fail($"Say what the loaded page {page} shows.");
                break;
        }
    }
}
