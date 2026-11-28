using System.Globalization;
using NexGrades.App.Features.Subjects;
using NexGrades.Domain.Services;

namespace NexGrades.App.Tests.Features.Subjects;

public class BucketTemplateRowTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    [Fact]
    public void FromDraft_ShowsWholeWeightWithoutDecimals()
    {
        var row = BucketTemplateRow.FromDraft(new BucketTemplateDraft(3, "Written", 40.0m, false), English);

        Assert.Equal("40", row.WeightText);
        Assert.Equal(3, row.Id);
        Assert.Equal("Written", row.Name);
        Assert.Equal(40.0m, row.LoadedWeight);
    }

    [Theory]
    [InlineData("en-US", "60.5")]
    [InlineData("de-DE", "60,5")]
    public void FromDraft_ShowsNonWholeWeightExactly_InFormatCulture(string culture, string expected)
    {
        var row = BucketTemplateRow.FromDraft(new BucketTemplateDraft(1, "Written", 60.5m, false), CultureInfo.GetCultureInfo(culture));

        Assert.Equal(expected, row.WeightText);
    }

    [Fact]
    public void TryGetWeight_ReturnsFalse_ForNonNumericText()
    {
        var row = new BucketTemplateRow { WeightText = "abc" };

        Assert.False(row.TryGetWeight(English, out _));
    }

    [Fact]
    public void TryGetWeight_ParsesCommaDecimal_InGermanCulture()
    {
        var row = new BucketTemplateRow { WeightText = " 40,5 " };

        Assert.True(row.TryGetWeight(German, out var weight));
        Assert.Equal(40.5m, weight);
    }

    [Fact]
    public void TryGetWeight_ParsesWholeNumber()
    {
        var row = new BucketTemplateRow { WeightText = "40" };

        Assert.True(row.TryGetWeight(English, out var weight));
        Assert.Equal(40m, weight);
    }

    [Fact]
    public void ToDraft_CarriesIdNameAndArchivedFlag_WithGivenWeight()
    {
        var row = BucketTemplateRow.FromDraft(new BucketTemplateDraft(7, "Oral", 10m, true), English);

        var draft = row.ToDraft(25m);

        Assert.Equal(new BucketTemplateDraft(7, "Oral", 25m, true), draft);
    }
}
