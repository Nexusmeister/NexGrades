using System.Globalization;
using NexGrades.App.Features.Grades;

namespace NexGrades.App.Tests.Features.Grades;

public class GradeAverageFormatterTests
{
    [Theory]
    [InlineData("en-US", "2.35", "2.35")]
    [InlineData("de-DE", "2.35", "2,35")]
    [InlineData("en-US", null, "–")]
    [InlineData("de-DE", null, "–")]
    [InlineData("en-US", "0", "0.00")]
    [InlineData("en-US", "3", "3.00")]
    [InlineData("en-US", "0.7", "0.70")]
    [InlineData("en-US", "2.3333333333333333333333333333", "2.33")]
    [InlineData("en-US", "2.345", "2.35")]
    [InlineData("en-US", "2.495", "2.50")]
    public void Format_ReturnsText_ForCultureAndAverage(string culture, string? average, string expected)
    {
        var value = average is null ? (decimal?)null : decimal.Parse(average, CultureInfo.InvariantCulture);

        var text = FormatIn(culture, value);

        Assert.Equal(expected, text);
        Assert.Equal(average is null, text == GradeAverageFormatter.Missing);
    }

    private static string FormatIn(string cultureName, decimal? average)
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
        try
        {
            return GradeAverageFormatter.Format(average);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
