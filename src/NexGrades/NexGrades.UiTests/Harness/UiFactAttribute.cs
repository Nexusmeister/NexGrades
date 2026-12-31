namespace NexGrades.UiTests.Harness;

/// <summary>A <see cref="FactAttribute"/> for a test that drives the app; see <see cref="UiTestSwitch"/>.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class UiFactAttribute : FactAttribute
{
    /// <summary>Skips the test unless the UI tests are turned on.</summary>
    public UiFactAttribute() => Skip = UiTestSwitch.SkipReason;
}
