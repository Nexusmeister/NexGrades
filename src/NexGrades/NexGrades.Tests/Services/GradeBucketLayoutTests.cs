using NexGrades.Domain.Services;

namespace NexGrades.Tests.Services;

public class GradeBucketLayoutTests
{
    private static GradeBucketDraft Active(decimal weight, string name = "Cat") => new(null, name, weight, IsArchived: false);

    private static GradeBucketDraft Archived(string name = "Old", int id = 1) => new(id, name, 25m, IsArchived: true);

    [Fact]
    public void Validate_ReportsNoIssues_ForValidLayout()
    {
        var issues = GradeBucketLayout.Validate([Active(60m, "Written"), Active(40m, "Oral"), Archived("Old")]);

        Assert.Empty(issues);
    }

    [Theory]
    [InlineData("Oral", "oral")]
    [InlineData("Oral", "  Oral  ")]
    [InlineData("Oral", "ORAL ")]
    public void Validate_ReportsNameDuplicateAtLaterPosition_ForActiveNamesDifferingInCaseOrWhitespace(string first, string second)
    {
        var issues = GradeBucketLayout.Validate([Active(50m, first), Active(50m, second)]);

        var issue = Assert.Single(issues);
        Assert.Equal(BucketTemplateIssueKind.NameDuplicate, issue.Kind);
        Assert.Equal(1, issue.Position);
    }

    [Fact]
    public void Validate_ReportsNameDuplicateForEveryLaterRow_WhenANameIsUsedThreeTimes()
    {
        var issues = GradeBucketLayout.Validate([Active(40m, "Oral"), Active(30m, "oral"), Active(30m, "ORAL")]);

        Assert.Equal([1, 2], [.. issues.Where(i => i.Kind == BucketTemplateIssueKind.NameDuplicate).Select(i => i.Position)]);
    }

    [Fact]
    public void Validate_AllowsDuplicateName_WhenTheOtherBucketIsArchived()
    {
        var issues = GradeBucketLayout.Validate([Archived("Oral"), Active(100m, "Oral")]);

        Assert.Empty(issues);
    }

    [Fact]
    public void Validate_AllowsDuplicateName_WhenTheEarlierBucketIsActiveAndTheLaterArchived()
    {
        var issues = GradeBucketLayout.Validate([Active(100m, "Oral"), Archived("Oral")]);

        Assert.Empty(issues);
    }

    [Fact]
    public void Validate_ReportsNoNameDuplicate_ForTwoEmptyNames()
    {
        var issues = GradeBucketLayout.Validate([Active(50m, ""), Active(50m, " ")]);

        Assert.DoesNotContain(issues, i => i.Kind == BucketTemplateIssueKind.NameDuplicate);
        Assert.Equal(2, issues.Count(i => i.Kind == BucketTemplateIssueKind.NameEmpty));
    }

    [Theory]
    [InlineData("", 100, BucketTemplateIssueKind.NameEmpty)]
    [InlineData("   ", 100, BucketTemplateIssueKind.NameEmpty)]
    [InlineData("0123456789012345678901234567890123456789012345678901", 100, BucketTemplateIssueKind.NameTooLong)]
    [InlineData("Cat", 99.5, BucketTemplateIssueKind.WeightNotWhole)]
    public void Validate_ReportsTemplateRuleFinding_ForSingleBucket(string name, decimal weight, BucketTemplateIssueKind kind)
    {
        var issues = GradeBucketLayout.Validate([Active(weight, name)]);

        Assert.Contains(issues, i => i.Kind == kind && i.Position == 0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void Validate_ReportsWeightOutOfRange_ForWeightOutsideOneToHundred(decimal weight)
    {
        var issues = GradeBucketLayout.Validate([Active(weight, "Cat")]);

        Assert.Contains(issues, i => i.Kind == BucketTemplateIssueKind.WeightOutOfRange && i.Position == 0);
    }

    [Fact]
    public void Validate_ReportsTotalNotHundred_ForWrongSum()
    {
        var issues = GradeBucketLayout.Validate([Active(60m, "A"), Active(30m, "B")]);

        var issue = Assert.Single(issues);
        Assert.Equal(BucketTemplateIssueKind.WeightTotalNotHundred, issue.Kind);
        Assert.Equal(90m, issue.Value);
    }

    [Fact]
    public void Validate_ReportsNoActiveTemplate_WhenEveryBucketIsArchived()
    {
        var issues = GradeBucketLayout.Validate([Archived("A", 1), Archived("B", 2)]);

        Assert.Contains(issues, i => i.Kind == BucketTemplateIssueKind.NoActiveTemplate);
    }

    [Fact]
    public void Validate_OfBucketTemplateLayout_NeverReportsNameDuplicate()
    {
        var issues = BucketTemplateLayout.Validate(
            [new BucketTemplateDraft(null, "Oral", 50m, false), new BucketTemplateDraft(null, "oral", 50m, false)]);

        Assert.DoesNotContain(issues, i => i.Kind == BucketTemplateIssueKind.NameDuplicate);
    }
}
