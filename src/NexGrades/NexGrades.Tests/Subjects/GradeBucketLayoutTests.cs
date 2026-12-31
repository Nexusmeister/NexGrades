using NexGrades.Domain.Subjects;
namespace NexGrades.Tests.Subjects;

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

    // Nested layouts

    private static GradeBucketDraft Group(decimal weight, string name, params GradeBucketDraft[] children) =>
        new(null, name, weight, IsArchived: false, children);

    /// <summary>A chain of groups with weight 100 down to an active leaf at <paramref name="depth"/>.</summary>
    private static GradeBucketDraft Chain(int depth, GradeBucketDraft leaf) =>
        depth == 1 ? leaf : Group(100m, "Level", Chain(depth - 1, leaf));

    [Fact]
    public void Validate_ReportsNoIssues_ForTheOwnersNestedExample()
    {
        var issues = GradeBucketLayout.Validate(
        [
            Group(30m, "Oral", Active(20m, "Poem"), Active(30m, "Other"), Group(50m, "Lessons", Active(60m, "Tasks"), Active(40m, "Talk"))),
            Active(70m, "Written"),
        ]);

        Assert.Empty(issues);
    }

    [Fact]
    public void Validate_ReportsRowsThenTopLevelThenGroupTotalsThenNames_WithPositionsFromTopToBottom()
    {
        var issues = GradeBucketLayout.Validate(
        [
            Active(60m, "Written"),
            Group(30m, "Oral", Active(50m, ""), Group(40m, "Lessons", Active(10m, "Talk"), Active(80m, "talk")), Active(5m, "Lessons")),
        ]);

        Assert.Equal(
            [
                new BucketTemplateIssue(BucketTemplateIssueKind.NameEmpty, 2),
                new BucketTemplateIssue(BucketTemplateIssueKind.WeightTotalNotHundred, null, 90m),
                new BucketTemplateIssue(BucketTemplateIssueKind.WeightTotalNotHundred, 1, 95m),
                new BucketTemplateIssue(BucketTemplateIssueKind.WeightTotalNotHundred, 3, 90m),
                new BucketTemplateIssue(BucketTemplateIssueKind.NameDuplicate, 5),
                new BucketTemplateIssue(BucketTemplateIssueKind.NameDuplicate, 6),
            ],
            issues);
    }

    [Fact]
    public void Validate_AllowsEqualNames_InDifferentGroupsAndLevels()
    {
        var issues = GradeBucketLayout.Validate(
        [
            Group(50m, "Oral", Active(100m, "Test")),
            Group(50m, "Written", Active(50m, "Test"), Group(50m, "Written", Active(100m, "Test"))),
        ]);

        Assert.Empty(issues);
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(6, true)]
    public void Validate_ReportsTooDeep_OnlyBelowLevelFive(int depth, bool expected)
    {
        var issues = GradeBucketLayout.Validate([Chain(depth, Active(100m, "Leaf"))]);

        Assert.Equal(expected ? [new BucketTemplateIssue(BucketTemplateIssueKind.TooDeep, depth - 1)] : [], issues);
    }

    [Fact]
    public void Validate_AllowsAnArchivedRowAtLevelSix()
    {
        var leaf = new GradeBucketDraft(1, "Leaf", 100m, IsArchived: false, [Archived("Old", 2)]);

        Assert.Empty(GradeBucketLayout.Validate([Chain(5, leaf)]));
    }

    [Fact]
    public void Validate_ReportsActiveUnderArchived_ForAnActiveChildOfAnArchivedRow()
    {
        var archived = new GradeBucketDraft(1, "Old", 40m, IsArchived: true, [Active(30m, "Child")]);

        var issues = GradeBucketLayout.Validate([Active(100m, "Oral"), archived]);

        Assert.Equal([new BucketTemplateIssue(BucketTemplateIssueKind.ActiveUnderArchived, 2)], issues);
    }

    [Fact]
    public void Validate_ChecksNoTotal_ForACategoryWhoseChildrenAreAllArchived()
    {
        var leaf = new GradeBucketDraft(1, "Oral", 100m, IsArchived: false, [Archived("Poem", 2), Archived("Talk", 3)]);

        Assert.Empty(GradeBucketLayout.Validate([leaf]));
    }

    [Fact]
    public void Validate_IgnoresArchivedChildren_InTheTotalOfAGroupAndInItsNames()
    {
        var group = Group(100m, "Oral", Active(100m, "Poem"), Archived("Poem"));

        Assert.Empty(GradeBucketLayout.Validate([group]));
    }
}
