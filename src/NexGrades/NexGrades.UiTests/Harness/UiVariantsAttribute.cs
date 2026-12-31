using System.Reflection;
using Xunit.Sdk;

namespace NexGrades.UiTests.Harness;

/// <summary>Runs a <see cref="UiTheoryAttribute"/> test once for each theme and language the app offers.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class UiVariantsAttribute : DataAttribute
{
    /// <inheritdoc />
    public override IEnumerable<object[]> GetData(MethodInfo testMethod) =>
    [
        ["Light", "English"],
        ["Dark", "English"],
        ["Light", "German"],
        ["Dark", "German"],
    ];
}
