using System.Globalization;
using NexGrades.App.Features.Subjects;
using NexGrades.Domain.Subjects;

namespace NexGrades.App.Tests.Features.Subjects;

public class BucketTemplateIssueTextTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public static TheoryData<BucketTemplateIssue, string, string> Cases => new()
    {
        { new(BucketTemplateIssueKind.NoActiveTemplate), "Keep at least one grade category.", "Mindestens ein Bewertungsbereich muss erhalten bleiben." },
        { new(BucketTemplateIssueKind.NameEmpty, 1), "Enter a name for grade category 2.", "Geben Sie eine Bezeichnung für Bewertungsbereich 2 ein." },
        { new(BucketTemplateIssueKind.NameTooLong, 0), "The name of grade category 1 can be at most 50 characters.", "Die Bezeichnung von Bewertungsbereich 1 darf höchstens 50 Zeichen lang sein." },
        { new(BucketTemplateIssueKind.NameDuplicate, 2), "Grade category 3 has the same name as another grade category.", "Bewertungsbereich 3 hat denselben Namen wie ein anderer Bewertungsbereich." },
        { new(BucketTemplateIssueKind.WeightOutOfRange, 2, 0m), "Enter the weight of grade category 3 as a whole number from 1 to 100.", "Geben Sie die Gewichtung von Bewertungsbereich 3 als ganze Zahl von 1 bis 100 ein." },
        { new(BucketTemplateIssueKind.WeightNotWhole, 0, 40.5m), "Enter the weight of grade category 1 as a whole number from 1 to 100.", "Geben Sie die Gewichtung von Bewertungsbereich 1 als ganze Zahl von 1 bis 100 ein." },
        { new(BucketTemplateIssueKind.WeightTotalNotHundred, Value: 90m), "The weights add up to 90%. They must add up to exactly 100%.", "Die Gewichtungen ergeben zusammen 90 %. Sie müssen genau 100 % ergeben." },
        { new(BucketTemplateIssueKind.WeightTotalNotHundred, 1, 90m), "The weights of the subcategories of grade category 2 add up to 90%. They must add up to exactly 100%.", "Die Gewichtungen der Unterkategorien von Bewertungsbereich 2 ergeben zusammen 90 %. Sie müssen genau 100 % ergeben." },
        { new(BucketTemplateIssueKind.TooDeep, 5), "Grade category 6 is too deep. Grade categories can have at most 5 levels.", "Bewertungsbereich 6 liegt zu tief. Bewertungsbereiche können höchstens 5 Ebenen haben." },
        { new(BucketTemplateIssueKind.ActiveUnderArchived, 1), "Grade category 2 is in an archived grade category. Restore that one first.", "Bewertungsbereich 2 liegt in einem archivierten Bewertungsbereich. Stellen Sie diesen zuerst wieder her." },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Format_WordsEachKind_InEnglish(BucketTemplateIssue issue, string english, string german)
    {
        Assert.Equal(english, BucketTemplateIssueText.Format(issue, English, English));
        Assert.NotEmpty(german);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Format_WordsEachKind_InGerman(BucketTemplateIssue issue, string english, string german)
    {
        Assert.Equal(german, BucketTemplateIssueText.Format(issue, German, German));
        Assert.NotEmpty(english);
    }

    [Fact]
    public void InvalidWeight_UsesTheInvalidWeightWording_WithRowNumber()
    {
        Assert.Equal(
            "Enter the weight of grade category 2 as a whole number from 1 to 100.",
            BucketTemplateIssueText.InvalidWeight(1, English, English));
        Assert.Equal(
            "Geben Sie die Gewichtung von Bewertungsbereich 2 als ganze Zahl von 1 bis 100 ein.",
            BucketTemplateIssueText.InvalidWeight(1, German, German));
    }

    [Fact]
    public void Format_NamesTheGivenRowNumber_InsteadOfThePosition()
    {
        var issue = new BucketTemplateIssue(BucketTemplateIssueKind.NameEmpty, 4);

        Assert.Equal("Enter a name for grade category 3.", BucketTemplateIssueText.Format(issue, English, English, rowNumber: 3));
    }

    [Fact]
    public void Format_Throws_ForUnknownKind()
    {
        var issue = new BucketTemplateIssue((BucketTemplateIssueKind)99);

        Assert.Throws<ArgumentOutOfRangeException>(() => BucketTemplateIssueText.Format(issue, English, English));
    }

    [Fact]
    public void TotalText_IsWordedWithNonBreakingSpace_InGerman()
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = German;
        try
        {
            Assert.Equal("Summe: 90 %", NexGrades.App.Localization.TextResources.Format("Subjects_DetailPage_Templates_Total_Format", 90m));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
