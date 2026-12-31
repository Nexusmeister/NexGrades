namespace NexGrades.UiTests.Harness;

/// <summary>A <see cref="TheoryAttribute"/> for a test that drives the app; see <see cref="UiTestSwitch"/>.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class UiTheoryAttribute : TheoryAttribute
{
    /// <summary>Skips the test unless the UI tests are turned on.</summary>
    public UiTheoryAttribute() => Skip = UiTestSwitch.SkipReason;
}
