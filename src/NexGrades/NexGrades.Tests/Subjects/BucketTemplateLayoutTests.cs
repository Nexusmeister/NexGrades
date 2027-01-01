using NexGrades.Domain.Subjects;
namespace NexGrades.Tests.Subjects;

public class BucketTemplateLayoutTests
{
    private static BucketTemplateDraft Active(decimal weight, string name = "Cat") => new(null, name, weight, IsArchived: false);

    private static BucketTemplateDraft Archived(decimal weight, string name = "Old") => new(1, name, weight, IsArchived: true);

    [Fact]
    public void Validate_ReportsNoIssues_ForSingleTemplateOfHundred()
    {
        Assert.Empty(BucketTemplateLayout.Validate([Active(100m)]));
    }

    [Theory]
    [InlineData(40, 60, 0)]
    [InlineData(1, 99, 0)]
    [InlineData(1, 1, 98)]
    public void Validate_ReportsNoIssues_ForSplitsSummingToHundred(decimal first, decimal second, decimal third)
    {
        var layout = third == 0
            ? new[] { Active(first), Active(second) }
            : [Active(first), Active(second), Active(third)];

        Assert.Empty(BucketTemplateLayout.Validate(layout));
    }

    [Theory]
    [InlineData(60, 39, 99)]
    [InlineData(60, 41, 101)]
    [InlineData(99, 0.5, 99.5)]
    public void Validate_ReportsTotalNotHundredWithTotal_ForWrongSum(decimal first, decimal second, decimal total)
    {
        var issues = BucketTemplateLayout.Validate([Active(first), Active(second)]);

        var issue = Assert.Single(issues, i => i.Kind == BucketTemplateIssueKind.WeightTotalNotHundred);
        Assert.Null(issue.Position);
        Assert.Equal(total, issue.Value);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(101)]
    public void Validate_ReportsWeightOutOfRangeWithPosition_ForWeightOutsideRange(decimal weight)
    {
        var issues = BucketTemplateLayout.Validate([Active(100m), Active(weight)]);

        var issue = Assert.Single(issues, i => i.Kind == BucketTemplateIssueKind.WeightOutOfRange);
        Assert.Equal(1, issue.Position);
        Assert.Equal(weight, issue.Value);
    }

    [Fact]
    public void Validate_AcceptsWeightOfOne_AsLowerBoundary()
    {
        Assert.Empty(BucketTemplateLayout.Validate([Active(1m), Active(99m)]));
    }

    [Fact]
    public void Validate_AcceptsWeightOfHundred_AsUpperBoundary()
    {
        Assert.Empty(BucketTemplateLayout.Validate([Active(100m)]));
    }

    [Fact]
    public void Validate_ReportsWeightNotWhole_ForFractionalWeight()
    {
        var issues = BucketTemplateLayout.Validate([Active(40.5m), Active(59.5m)]);

        var first = Assert.Single(issues, i => i.Position == 0);
        Assert.Equal(BucketTemplateIssueKind.WeightNotWhole, first.Kind);
        Assert.Equal(40.5m, first.Value);
    }

    [Fact]
    public void Validate_ReportsNoActiveTemplate_ForEmptyList()
    {
        var issue = Assert.Single(BucketTemplateLayout.Validate([]));

        Assert.Equal(BucketTemplateIssueKind.NoActiveTemplate, issue.Kind);
        Assert.Null(issue.Position);
    }

    [Fact]
    public void Validate_ReportsNoActiveTemplate_WhenAllAreArchived()
    {
        var issue = Assert.Single(BucketTemplateLayout.Validate([Archived(100m)]));

        Assert.Equal(BucketTemplateIssueKind.NoActiveTemplate, issue.Kind);
    }

    [Fact]
    public void Validate_IgnoresArchivedRows_InTotalAndRange()
    {
        var issues = BucketTemplateLayout.Validate([Active(100m), Archived(0m), Archived(250m), Archived(33.3m)]);

        Assert.Empty(issues);
    }

    [Fact]
    public void ActiveWeightTotal_LeavesOutArchivedTemplates()
    {
        Assert.Equal(70m, BucketTemplateLayout.ActiveWeightTotal([Active(40m), Active(30m), Archived(60m)]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_ReportsNameEmpty_ForBlankName(string name)
    {
        var issue = Assert.Single(BucketTemplateLayout.Validate([Active(100m, name)]));

        Assert.Equal(BucketTemplateIssueKind.NameEmpty, issue.Kind);
        Assert.Equal(0, issue.Position);
    }

    [Fact]
    public void Validate_ReportsNameTooLong_ForFiftyOneCharacters()
    {
        var issue = Assert.Single(BucketTemplateLayout.Validate([Active(100m, new string('a', BucketTemplateLayout.MaxNameLength + 1))]));

        Assert.Equal(BucketTemplateIssueKind.NameTooLong, issue.Kind);
        Assert.Equal(0, issue.Position);
    }

    [Fact]
    public void Validate_AcceptsName_AtFiftyCharacters()
    {
        Assert.Empty(BucketTemplateLayout.Validate([Active(100m, new string('a', BucketTemplateLayout.MaxNameLength))]));
    }

    [Fact]
    public void Validate_MeasuresNameAfterTrimming()
    {
        var padded = "  " + new string('a', BucketTemplateLayout.MaxNameLength) + "  ";

        Assert.Empty(BucketTemplateLayout.Validate([Active(100m, padded)]));
    }

    [Fact]
    public void CreateDefault_ReturnsOneActiveTemplateOfHundred_WithTrimmedName()
    {
        var layout = BucketTemplateLayout.CreateDefault("  Noten ");

        var draft = Assert.Single(layout);
        Assert.Null(draft.Id);
        Assert.Equal("Noten", draft.Name);
        Assert.Equal(100m, draft.Weight);
        Assert.False(draft.IsArchived);
        Assert.Empty(BucketTemplateLayout.Validate(layout));
    }

    private static BucketTemplateDraft Group(decimal weight, string name, params BucketTemplateDraft[] children) =>
        new(null, name, weight, IsArchived: false, children);

    [Fact]
    public void Validate_AcceptsANestedLayout_WithOneTotalPerGroup_AndEqualNames()
    {
        var issues = BucketTemplateLayout.Validate(
        [
            Group(40m, "Oral", Active(50m, "Part"), Active(50m, "Part")),
            Group(60m, "Written", Active(100m, "Part")),
        ]);

        Assert.Empty(issues);
    }

    [Fact]
    public void Validate_ReportsTheTotalOfAGroup_AtItsPosition()
    {
        var issue = Assert.Single(BucketTemplateLayout.Validate([Group(100m, "Oral", Active(60m, "Poem"), Active(30m, "Talk"))]));

        Assert.Equal(BucketTemplateIssueKind.WeightTotalNotHundred, issue.Kind);
        Assert.Equal(0, issue.Position);
        Assert.Equal(90m, issue.Value);
    }

    [Fact]
    public void Validate_RefusesASixthLevel_AndAnActiveTemplateInAnArchivedOne()
    {
        var deep = Group(100m, "1", Group(100m, "2", Group(100m, "3", Group(100m, "4", Group(100m, "5", Active(100m, "6"))))));
        var archivedParent = Group(0m, "Old", Active(100m, "Part")) with { IsArchived = true };

        Assert.Equal(BucketTemplateIssueKind.TooDeep, Assert.Single(BucketTemplateLayout.Validate([deep])).Kind);
        Assert.Equal(
            BucketTemplateIssueKind.ActiveUnderArchived,
            Assert.Single(BucketTemplateLayout.Validate([Active(100m, "Written"), archivedParent])).Kind);
    }

    [Fact]
    public void ActiveWeightTotal_CountsTheTopLevelOnly()
    {
        Assert.Equal(100m, BucketTemplateLayout.ActiveWeightTotal([Group(100m, "Oral", Active(100m, "Poem"))]));
    }
}
