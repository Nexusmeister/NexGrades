using NexGrades.Domain.Grading;
using NexGrades.Domain.SchoolYears;

namespace NexGrades.Tests.SchoolYears;

public class CloseReadinessWeightTotalTests
{
    private sealed record Row(int Id, int? ParentId, string Name, decimal Weight);

    private static List<(string? Path, decimal Total)> Find(params Row[] rows) =>
        [.. YearCloseService.FindWeightTotalsNotHundred(
            BucketTree.Build(rows, r => r.Id, r => r.ParentId, r => r.Id, r => r.Name), r => r.Weight)];

    [Fact]
    public void FindWeightTotalsNotHundred_ReportsNothing_WhenEverySiblingGroupTotalsHundred()
    {
        Assert.Empty(Find(
            new Row(1, null, "Oral", 30m), new Row(2, null, "Written", 70m),
            new Row(3, 1, "Poem", 40m), new Row(4, 1, "Lessons", 60m)));
    }

    [Fact]
    public void FindWeightTotalsNotHundred_ReportsEachSiblingGroup_InTreeOrder()
    {
        var found = Find(
            new Row(1, null, "Oral", 30m), new Row(2, null, "Written", 60m),
            new Row(3, 1, "Lessons", 90m), new Row(4, 3, "Homework", 50m), new Row(5, 2, "Tests", 80m));

        Assert.Equal(
            [(null, 90m), ("Oral", 90m), ("Oral > Lessons", 50m), ("Written", 80m)],
            found);
    }

    [Fact]
    public void FindWeightTotalsNotHundred_ReportsZero_ForASubjectWithoutBuckets()
    {
        Assert.Equal([(null, 0m)], Find());
    }
}
