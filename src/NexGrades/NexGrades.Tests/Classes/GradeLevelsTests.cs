using NexGrades.Domain.Classes;
using NexGrades.Domain.Exceptions;

namespace NexGrades.Tests.Classes;

public class GradeLevelsTests
{
    [Theory]
    [InlineData("5A", 5)]
    [InlineData("10b", 10)]
    [InlineData("10 b", 10)]
    [InlineData("3. Klasse", 3)]
    [InlineData("  7c  ", 7)]
    [InlineData("1", 1)]
    [InlineData("13", 13)]
    [InlineData("05A", 5)]
    public void FromClassName_ReadsTheLevel_WhenTheNameSaysItWithoutDoubt(string name, int expected) =>
        Assert.Equal(expected, GradeLevels.FromClassName(name));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1/2")]
    [InlineData("1-2")]
    [InlineData("1a/2a")]
    [InlineData("5.2")]
    [InlineData("5/2")]
    [InlineData("5²")]
    [InlineData("5 ٣")]
    [InlineData("Igel")]
    [InlineData("Q1")]
    [InlineData("E2")]
    [InlineData("2026 AG")]
    [InlineData("100")]
    [InlineData("0a")]
    [InlineData("14a")]
    [InlineData("-5")]
    [InlineData("٣a")]
    [InlineData("5\U0001D7D0")]
    public void FromClassName_ReturnsNull_WhenTheNameCanMeanSomethingElse(string? name) =>
        Assert.Null(GradeLevels.FromClassName(name));

    [Theory]
    [InlineData(2, "5A", 2)]
    [InlineData(1, "1/2", 1)]
    [InlineData(null, "5A", 5)]
    [InlineData(null, "Igel", null)]
    public void Resolve_PrefersTheStoredLevelToTheName(int? gradeLevelOverride, string name, int? expected) =>
        Assert.Equal(expected, GradeLevels.Resolve(gradeLevelOverride, name));

    [Theory]
    [InlineData(1)]
    [InlineData(13)]
    public void Validate_Accepts_TheLimits(int level) => GradeLevels.Validate(level);

    [Theory]
    [InlineData(0)]
    [InlineData(14)]
    [InlineData(-1)]
    public void Validate_Throws_OutsideTheLimits(int level) =>
        Assert.Throws<InvariantViolationException>(() => GradeLevels.Validate(level));
}
