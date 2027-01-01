using System.Globalization;
using NexGrades.App.Features.Subjects;
using NexGrades.Domain.Subjects;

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
    public void ResetWeightText_RestoresWholeLoadedWeightWithoutDecimals()
    {
        var row = BucketTemplateRow.FromDraft(new BucketTemplateDraft(1, "Written", 40.0m, false), English);
        row.WeightText = "abc";

        row.ResetWeightText(English);

        Assert.Equal("40", row.WeightText);
    }

    [Fact]
    public void ResetWeightText_RestoresNonWholeLoadedWeightExactly_InGermanCulture()
    {
        var row = BucketTemplateRow.FromDraft(new BucketTemplateDraft(1, "Written", 60.5m, false), German);
        row.WeightText = string.Empty;

        row.ResetWeightText(German);

        Assert.Equal("60,5", row.WeightText);
    }

    [Fact]
    public void ResetWeightText_LeavesText_WhenLoadedWeightIsNull()
    {
        var row = new BucketTemplateRow { WeightText = "abc" };

        row.ResetWeightText(English);

        Assert.Equal("abc", row.WeightText);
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

    [Theory]
    [InlineData("en-US", "1,0")]
    [InlineData("en-US", "1,000")]
    [InlineData("de-DE", "2.5")]
    [InlineData("de-DE", "1.000")]
    public void TryGetWeight_ReturnsFalse_ForThousandsSeparatorOfTheCulture(string cultureName, string text)
    {
        var row = new BucketTemplateRow { WeightText = text };

        Assert.False(row.TryGetWeight(CultureInfo.GetCultureInfo(cultureName), out _));
    }

    [Theory]
    [InlineData("en-US", "10", 10)]
    [InlineData("en-US", " 10 ", 10)]
    [InlineData("en-US", "2.5", 2.5)]
    [InlineData("de-DE", "10", 10)]
    [InlineData("de-DE", "2,5", 2.5)]
    public void TryGetWeight_ReturnsTheWeight_ForTextInTheCulture(string cultureName, string text, double expected)
    {
        var row = new BucketTemplateRow { WeightText = text };

        Assert.True(row.TryGetWeight(CultureInfo.GetCultureInfo(cultureName), out var weight));
        Assert.Equal((decimal)expected, weight);
    }

    [Fact]
    public void Number_RaisesPropertyChangedForAllNumberedAutomationNames()
    {
        var row = new BucketTemplateRow();
        var raised = new List<string?>();
        row.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        row.Number = 2;

        Assert.Contains(nameof(BucketTemplateRow.NameAutomationName), raised);
        Assert.Contains(nameof(BucketTemplateRow.WeightAutomationName), raised);
        Assert.Contains(nameof(BucketTemplateRow.MoveUpAutomationName), raised);
        Assert.Contains(nameof(BucketTemplateRow.MoveDownAutomationName), raised);
        Assert.Contains(nameof(BucketTemplateRow.ArchiveAutomationName), raised);
    }

    [Fact]
    public void AutomationNames_UseTheRowNumberAndName_InEnglish()
    {
        var row = new BucketTemplateRow { Name = "Written", Number = 2 };

        Assert.Equal("Name of grade category 2", row.NameAutomationName);
        Assert.Equal("Weight of grade category 2", row.WeightAutomationName);
        Assert.Equal("Move grade category 2 up", row.MoveUpAutomationName);
        Assert.Equal("Move grade category 2 down", row.MoveDownAutomationName);
        Assert.Equal("Archive grade category 2", row.ArchiveAutomationName);
        Assert.Equal("Restore grade category Written", row.RestoreAutomationName);
    }

    [Fact]
    public void AutomationNames_UseTheRowNumberAndName_InGerman()
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = German;
        try
        {
            var row = new BucketTemplateRow { Name = "Klausur", Number = 3 };

            Assert.Equal("Bezeichnung von Bewertungsbereich 3", row.NameAutomationName);
            Assert.Equal("Gewichtung von Bewertungsbereich 3", row.WeightAutomationName);
            Assert.Equal("Bewertungsbereich 3 nach oben verschieben", row.MoveUpAutomationName);
            Assert.Equal("Bewertungsbereich 3 nach unten verschieben", row.MoveDownAutomationName);
            Assert.Equal("Bewertungsbereich 3 archivieren", row.ArchiveAutomationName);
            Assert.Equal("Bewertungsbereich Klausur wiederherstellen", row.RestoreAutomationName);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void AutomationNames_SayPathAndLevel_InANestedLayoutInEnglish()
    {
        var row = CreateSubcategory("Oral", "Poem");

        Assert.Equal("Oral > Poem", row.Path);
        Assert.Equal("Oral > Poem, level 2", row.AutomationName);
        Assert.Equal("Name of grade category 3, level 2", row.NameAutomationName);
        Assert.Equal("Weight of grade category 3, Oral > Poem, level 2", row.WeightAutomationName);
        Assert.Equal("Add a subcategory to grade category 3, Oral > Poem, level 2", row.AddSubcategoryAutomationName);
        Assert.Equal("Remove the level of grade category 3, Oral > Poem, level 2", row.RemoveLevelAutomationName);
        Assert.Equal("Move up grade category 3, Oral > Poem, level 2", row.MoveUpAutomationName);
        Assert.Equal("Move down grade category 3, Oral > Poem, level 2", row.MoveDownAutomationName);
        Assert.Equal("Archive grade category 3, Oral > Poem, level 2", row.ArchiveAutomationName);
        Assert.Equal("Restore grade category Oral > Poem", row.RestoreAutomationName);
    }

    [Fact]
    public void AutomationNames_SayPathAndLevel_InANestedLayoutInGerman()
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = German;
        try
        {
            var row = CreateSubcategory("Mündlich", "Gedicht");

            Assert.Equal("Mündlich > Gedicht, Ebene 2", row.AutomationName);
            Assert.Equal("Bezeichnung von Bewertungsbereich 3, Ebene 2", row.NameAutomationName);
            Assert.Equal("Gewichtung von Bewertungsbereich 3, Mündlich > Gedicht, Ebene 2", row.WeightAutomationName);
            Assert.Equal("Unterkategorie hinzufügen zu Bewertungsbereich 3, Mündlich > Gedicht, Ebene 2", row.AddSubcategoryAutomationName);
            Assert.Equal("Ebene entfernen von Bewertungsbereich 3, Mündlich > Gedicht, Ebene 2", row.RemoveLevelAutomationName);
            Assert.Equal("Nach oben verschieben: Bewertungsbereich 3, Mündlich > Gedicht, Ebene 2", row.MoveUpAutomationName);
            Assert.Equal("Nach unten verschieben: Bewertungsbereich 3, Mündlich > Gedicht, Ebene 2", row.MoveDownAutomationName);
            Assert.Equal("Archivieren: Bewertungsbereich 3, Mündlich > Gedicht, Ebene 2", row.ArchiveAutomationName);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void Path_GivesARowWithoutNameByItsNumber()
    {
        var row = CreateSubcategory("Oral", " ");

        Assert.Equal("Oral > Grade category 3", row.Path);
    }

    private static BucketTemplateRow CreateSubcategory(string parent, string name) => new()
    {
        Parent = new BucketTemplateRow { Name = parent, Number = 2, IsInNestedLayout = true },
        Name = name,
        Number = 3,
        IsInNestedLayout = true,
    };

    [Fact]
    public void RestoreAutomationName_FollowsTheName()
    {
        var row = new BucketTemplateRow { Name = "Old" };

        row.Name = "Renamed";

        Assert.Equal("Restore grade category Renamed", row.RestoreAutomationName);
    }
}
