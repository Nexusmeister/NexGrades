namespace NexGrades.UiTests.Harness;

/// <summary>The one switch that turns the UI tests on, so no developer gets windows opening by surprise.</summary>
internal static class UiTestSwitch
{
    /// <summary>The skip reason, or <see langword="null"/> when the UI tests are turned on.</summary>
    public static string? SkipReason =>
        string.Equals(Environment.GetEnvironmentVariable("NEXGRADES_UI_TESTS"), "1", StringComparison.Ordinal)
            ? null
            : "UI tests open real windows. Set NEXGRADES_UI_TESTS=1 to run them (docs/domain/ui-tests.md).";
}
