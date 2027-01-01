using System.Collections.Concurrent;
using System.Windows.Automation;
using Microsoft.EntityFrameworkCore;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.UiTests.Harness;

namespace NexGrades.UiTests;

public class NavigationTests
{
    /// <summary>The back button of the WPF-UI template.</summary>
    private const string BackButton = "NavigationBackButton";

    private const byte TabKey = 0x09;
    private const byte SpaceKey = 0x20;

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
            WaitForSelected(app, "Nav.Home");
            foreach (var (_, navigation, _) in Roots)
            {
                var entry = app.Element(navigation);
                Assert.Equal(variant.Text($"Shell_Navigation_{navigation["Nav.".Length..]}"), entry.Current.Name);
                Assert.Equal(ControlType.ListItem, entry.Current.ControlType);
            }

            // Home is open at the start, so it is visited last to prove that its sidebar entry works.
            foreach (var (page, navigation, marker) in Roots.Skip(1).Append(Roots[0]))
            {
                app.Navigate(navigation);
                _ = app.Element(marker);
                WaitForSelected(app, navigation);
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

    [UiFact]
    public void Invoke_OpensThePage() => Run("navigation-invoke", app =>
    {
        app.Click("Nav.Students");

        _ = app.Element("Students.Grid");
        WaitForSelected(app, "Nav.Students");
    });

    /// <summary>The one test that clicks an entry, because the other tests don't touch the mouse.</summary>
    [UiFact]
    public void Click_OpensThePage_WithTheMouse() => Run("navigation-mouse", app =>
    {
        app.ClickWithMouse("Nav.Students");
        _ = app.Element("Students.Grid");
        WaitForSelected(app, "Nav.Students");

        app.ClickWithMouse("Nav.Settings");
        _ = app.Element("Settings.Theme");
        WaitForSelected(app, "Nav.Settings");
    });

    [UiFact]
    public void Keyboard_MovesThroughTheEntries_AndOpensAPage() => Run("navigation-keyboard", app =>
    {
        app.Element("Nav.Home").SetFocus();
        WaitForFocus(app, "Nav.Home");

        NativeMethods.PressKey(TabKey);
        WaitForFocus(app, "Nav.Students");
        WaitForSelected(app, "Nav.Home");

        NativeMethods.PressKey(SpaceKey);
        _ = app.Element("Students.Grid");
        WaitForSelected(app, "Nav.Students");
    });

    [UiFact]
    public void Selection_FollowsThePage_AfterGoingBack() => Run("navigation-back", app =>
    {
        app.Navigate("Nav.Settings");
        _ = app.Element("Settings.Theme");
        app.Navigate("Nav.Subjects");
        app.Click("Subjects.Add");
        _ = app.Element("Subject.Name");

        // A page opened from an overview belongs to the entry of the overview.
        WaitForSelected(app, "Nav.Subjects");

        app.Click(BackButton);
        _ = app.Element("Subjects.Grid");
        WaitForSelected(app, "Nav.Subjects");

        app.Click(BackButton);
        _ = app.Element("Settings.Theme");
        WaitForSelected(app, "Nav.Settings");
    });

    /// <summary>A screen reader announces the new entry because of this event.</summary>
    [UiFact]
    public void Navigate_RaisesTheSelectedEvent() => Run("navigation-event", app =>
    {
        var selected = new ConcurrentQueue<string>();
        var entries = app.Element("NavigationItems");
        AutomationEventHandler handler = (sender, _) => selected.Enqueue(((AutomationElement)sender).Current.AutomationId);
        Automation.AddAutomationEventHandler(SelectionItemPattern.ElementSelectedEvent, entries, TreeScope.Descendants, handler);
        try
        {
            app.Navigate("Nav.Students");

            Wait.Until("the event that Nav.Students is selected", () => selected.Contains("Nav.Students", StringComparer.Ordinal));
            Assert.Contains("Nav.Students", selected);
        }
        finally
        {
            Automation.RemoveAutomationEventHandler(SelectionItemPattern.ElementSelectedEvent, entries, handler);
        }
    });

    [UiFact]
    public void Navigate_AsksBeforeUnsavedInputIsLost() => Run("navigation-guard", app =>
    {
        var keepEditing = app.Variant.Text("Common_KeepEditing");
        app.Navigate("Nav.Classes");
        app.Click("Classes.Add");
        app.Type("Class.Name", "7x-Test");

        app.Navigate("Nav.Students");
        app.WaitForText(app.Variant.Text("Core_DiscardChanges_Title"));
        WaitForSelected(app, "Nav.Classes");
        app.ClickDialogButton(keepEditing);
        WaitUntilClosed(app, keepEditing);
        Assert.Equal("7x-Test", ((ValuePattern)app.Element("Class.Name").GetCurrentPattern(ValuePattern.Pattern)).Current.Value);
        WaitForSelected(app, "Nav.Classes");

        app.Click("Nav.Students");
        app.ClickDialogButton(app.Variant.Text("Common_Discard"));
        _ = app.Element("Students.Grid");
        WaitForSelected(app, "Nav.Students");
    });

    /// <summary>The year-end reminder on the Home page opens another sidebar page (#378).</summary>
    [UiTheory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public Task Highlight_MarksOnlyTheOpenPage_AfterTheHomePageOpensTheSchoolYear(string theme) =>
        AppSession.RunSeededAsync("navigation-highlight", new AppVariant(theme, "English"), SeedEndingYearAsync, app =>
        {
            _ = app.Element("Home.YearEnd.Open");
            WaitForOnlyEntry(app, "Nav.Home");

            app.Click("Home.YearEnd.Open");
            _ = app.Element("SchoolYear.NextYear.Label");
            WaitForOnlyEntry(app, "Nav.SchoolYear");
            app.Screenshot("highlight-school-year");

            app.Click(BackButton);
            _ = app.Element("Home.YearEnd.Open");
            WaitForOnlyEntry(app, "Nav.Home");

            app.Click("Home.YearEnd.Open");
            _ = app.Element("SchoolYear.NextYear.Label");
            app.Navigate("Nav.Home");
            _ = app.Element("Home.YearEnd.Open");
            WaitForOnlyEntry(app, "Nav.Home");
            app.Screenshot("highlight-home");

            app.Navigate("Nav.Students");
            _ = app.Element("Students.Grid");
            WaitForOnlyEntry(app, "Nav.Students");
        });

    /// <summary>A grade book whose Active school year ends in a week, so the Home page shows the reminder.</summary>
    private static async Task SeedEndingYearAsync(string databasePath)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={databasePath};Pooling=False").Options;
        await using var context = new AppDbContext(options);
        await context.Database.MigrateAsync();
        var end = DateTime.Today.AddDays(7);
        _ = context.SchoolYears.Add(new SchoolYear
        {
            Label = "Testjahr",
            StartDate = end.AddDays(-300),
            EndDate = end,
            Status = SchoolYearStatus.Active,
        });
        _ = await context.SaveChangesAsync();
    }

    /// <summary>Waits until this entry, and no other, is selected and drawn as highlighted.</summary>
    private static void WaitForOnlyEntry(AppSession app, string navigation)
    {
        WaitForSelected(app, navigation);
        Wait.Until($"{navigation} to be the only highlighted entry", () =>
            Roots.All(root => app.IsHighlighted(root.Navigation) == string.Equals(root.Navigation, navigation, StringComparison.Ordinal)));
    }

    private static void Run(string testName, Action<AppSession> test) =>
        AppSession.Run(testName, AppVariant.Default, onboarding: false, test);

    /// <summary>Waits until this entry, and no other, is reported as selected.</summary>
    private static void WaitForSelected(AppSession app, string navigation)
    {
        Wait.Until($"{navigation} to be the only selected entry", () =>
            Roots.All(root => app.IsSelected(root.Navigation) == string.Equals(root.Navigation, navigation, StringComparison.Ordinal)));

        // The wait fails on its own; SonarCloud only counts an assertion of xUnit (S2699).
        Assert.True(app.IsSelected(navigation));
    }

    private static void WaitForFocus(AppSession app, string navigation) =>
        Wait.Until($"{navigation} to have the keyboard focus", () => app.Element(navigation).Current.HasKeyboardFocus);

    private static void WaitUntilClosed(AppSession app, string dialogButton) =>
        Wait.Until("the dialog to close", () => !app.HasText(dialogButton));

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
