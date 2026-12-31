using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Grading;

namespace NexGrades.Tests.Grading;

public class BucketTreeTests
{
    private sealed record Row(int Id, int? ParentId, int SortOrder, string Name, bool IsArchived = false);

    private static IReadOnlyList<BucketTreeNode<Row>> Build(params Row[] rows) =>
        BucketTree.Build(rows, r => r.Id, r => r.ParentId, r => r.SortOrder, r => r.Name);

    [Fact]
    public void Build_OrdersSiblingsBySortOrderThenId_AndFlattenListsParentsFirst()
    {
        var roots = Build(
            new Row(5, 1, 2, "Lessons"),
            new Row(2, null, 2, "Written"),
            new Row(4, 1, 1, "Poem"),
            new Row(3, 1, 2, "Other"),
            new Row(1, null, 1, "Oral"),
            new Row(6, 3, 1, "Deeper"));

        Assert.Equal([1, 2], roots.Select(n => n.Item.Id));
        Assert.Equal([1, 4, 3, 6, 5, 2], BucketTree.Flatten(roots).Select(n => n.Item.Id));
    }

    [Fact]
    public void Build_SetsDepthPathParentAndIsLeaf()
    {
        var nodes = BucketTree.Flatten(Build(
            new Row(1, null, 1, "Oral"), new Row(2, 1, 2, "Lessons"), new Row(3, 2, 3, "Homework")));

        Assert.Equal([1, 2, 3], nodes.Select(n => n.Depth));
        Assert.Equal(["Oral", "Oral > Lessons", "Oral > Lessons > Homework"], nodes.Select(n => n.Path));
        Assert.Equal([false, false, true], nodes.Select(n => n.IsLeaf));
        Assert.Null(nodes[0].Parent);
        Assert.Same(nodes[1], nodes[2].Parent);
        Assert.Same(nodes[2], Assert.Single(nodes[1].Children));
    }

    [Fact]
    public void Build_TreatsARowWithAMissingParent_AsTopLevel()
    {
        var roots = Build(new Row(1, null, 1, "Oral"), new Row(2, 99, 2, "Orphan"), new Row(3, 2, 3, "Child"));

        Assert.Equal([1, 2], roots.Select(n => n.Item.Id));
        Assert.Equal("Orphan", roots[1].Path);
        Assert.Equal("Orphan > Child", Assert.Single(roots[1].Children).Path);
    }

    [Fact]
    public void Build_KnowsNothingAboutArchiving_AndKeepsEveryRowGiven()
    {
        var roots = Build(new Row(1, null, 1, "Oral"), new Row(2, 1, 2, "Old", IsArchived: true));

        var group = Assert.Single(roots);
        Assert.False(group.IsLeaf);
        Assert.True(Assert.Single(group.Children).Item.IsArchived);
    }

    [Fact]
    public void Build_ReadsDeeperThanTheSaveLimit()
    {
        var rows = Enumerable.Range(1, BucketTree.MaxDepth + 3)
            .Select(i => new Row(i, i == 1 ? null : i - 1, i, "Level"))
            .ToArray();

        Assert.Equal(BucketTree.MaxDepth + 3, BucketTree.Flatten(Build(rows))[^1].Depth);
    }

    [Theory]
    [InlineData(1, "2")]
    [InlineData(2, "2, 3")]
    [InlineData(3, "2, 3, 4")]
    public void Build_Throws_WithTheIds_ForACycle(int length, string ids)
    {
        // Rows 2..(length+1) each point at the next one, and the last back at the first; row 1 stays reachable.
        var rows = Enumerable.Range(2, length)
            .Select(i => new Row(i, i == length + 1 ? 2 : i + 1, i, "Secret name"))
            .Prepend(new Row(1, null, 1, "Oral"))
            .ToArray();

        var exception = Assert.Throws<InvariantViolationException>(() => Build(rows));

        Assert.Contains($": {ids}.", exception.Message);
        Assert.DoesNotContain("Secret name", exception.Message);
    }

    [Fact]
    public void Build_Throws_ForRowsBelowACycle_Too()
    {
        var exception = Assert.Throws<InvariantViolationException>(() => Build(
            new Row(1, 2, 1, "A"), new Row(2, 1, 2, "B"), new Row(3, 1, 3, "C")));

        Assert.Contains(": 1, 2, 3.", exception.Message);
    }

    [Fact]
    public void Build_ReturnsNothing_ForNoRows()
    {
        Assert.Empty(Build());
        Assert.Empty(BucketTree.Flatten(Build()));
    }
}
