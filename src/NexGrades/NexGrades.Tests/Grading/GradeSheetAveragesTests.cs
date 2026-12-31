using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Grading;

namespace NexGrades.Tests.Grading;

public class GradeSheetAveragesTests
{
    private static GradeSheetBucket Bucket(int id, decimal weight) => new(id, $"Bucket {id}", weight, id, []);

    private static GradeSheetGrade Grade(int id, int bucketId, decimal value, DateTime? voidedOn = null) =>
        new(id, bucketId, value, "x", new DateOnly(2025, 9, 15), null, null, voidedOn);

    [Fact]
    public void Compute_ReturnsNullAverages_ForNoGrades()
    {
        var result = GradeSheetAverages.Compute([Bucket(1, 100m)], []);

        Assert.Null(result.BucketAverages[1]);
        Assert.Null(result.SubjectAverage);
        Assert.Null(result.ProposedFinalGrade);
    }

    [Fact]
    public void Compute_ReturnsNoBuckets_AndNullSubjectAverage_ForNoBuckets()
    {
        var result = GradeSheetAverages.Compute([], [Grade(1, 1, 2.0m)]);

        Assert.Empty(result.BucketAverages);
        Assert.Null(result.SubjectAverage);
    }

    [Fact]
    public void Compute_AveragesGradesPerBucket()
    {
        var result = GradeSheetAverages.Compute(
            [Bucket(1, 50m), Bucket(2, 50m)],
            [Grade(1, 1, 2.0m), Grade(2, 1, 3.0m), Grade(3, 2, 1.0m)]);

        Assert.Equal(2.5m, result.BucketAverages[1]);
        Assert.Equal(1.0m, result.BucketAverages[2]);
    }

    [Fact]
    public void Compute_WeightsBucketAverages_BySnapshottedWeight()
    {
        var result = GradeSheetAverages.Compute(
            [Bucket(1, 75m), Bucket(2, 25m)],
            [Grade(1, 1, 2.0m), Grade(2, 2, 4.0m)]);

        Assert.Equal(2.5m, result.SubjectAverage);
    }

    [Fact]
    public void Compute_NormalisesWeights_ThatDoNotSumToHundred()
    {
        var result = GradeSheetAverages.Compute(
            [Bucket(1, 30m), Bucket(2, 30m)],
            [Grade(1, 1, 2.0m), Grade(2, 2, 4.0m)]);

        Assert.Equal(3.0m, result.SubjectAverage);
    }

    [Fact]
    public void Compute_LeavesAnEmptyBucketOutOfTheSubjectAverage_NotCountedAsZero()
    {
        var result = GradeSheetAverages.Compute(
            [Bucket(1, 60m), Bucket(2, 40m)],
            [Grade(1, 1, 2.0m)]);

        Assert.Null(result.BucketAverages[2]);
        Assert.Equal(2.0m, result.SubjectAverage);
    }

    [Fact]
    public void Compute_SkipsVoidedGrades()
    {
        var result = GradeSheetAverages.Compute(
            [Bucket(1, 100m)],
            [Grade(1, 1, 2.0m), Grade(2, 1, 6.0m, voidedOn: new DateTime(2025, 10, 1))]);

        Assert.Equal(2.0m, result.BucketAverages[1]);
        Assert.Equal(2.0m, result.SubjectAverage);
        Assert.Equal(2m, result.ProposedFinalGrade);
    }

    [Fact]
    public void Compute_ReturnsNullAverages_WhenEveryGradeIsVoided()
    {
        var result = GradeSheetAverages.Compute(
            [Bucket(1, 100m)],
            [Grade(1, 1, 2.0m, voidedOn: new DateTime(2025, 10, 1))]);

        Assert.Null(result.BucketAverages[1]);
        Assert.Null(result.SubjectAverage);
    }

    [Fact]
    public void Compute_IgnoresGradesOfOtherBuckets()
    {
        var result = GradeSheetAverages.Compute([Bucket(1, 100m)], [Grade(1, 1, 2.0m), Grade(2, 99, 6.0m)]);

        Assert.Equal(2.0m, result.BucketAverages[1]);
    }

    [Fact]
    public void Compute_KeepsDecimalPrecision_WithoutRounding()
    {
        var result = GradeSheetAverages.Compute(
            [Bucket(1, 100m)],
            [Grade(1, 1, 1.0m), Grade(2, 1, 1.3m)]);

        Assert.Equal(1.15m, result.BucketAverages[1]);
    }

    [Fact]
    public void ProposedFinalGrade_UsesSnapshottedWeights_ForSubjectAverage()
    {
        var result = GradeSheetAverages.Compute(
            [Bucket(1, 50m), Bucket(2, 50m)],
            [Grade(1, 1, 2.0m), Grade(2, 2, 3.0m)]);

        Assert.Equal(2.5m, result.SubjectAverage);
        Assert.Equal(3m, result.ProposedFinalGrade);
    }

    [Fact]
    public void Compute_Throws_ForNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => GradeSheetAverages.Compute(null!, []));
        Assert.Throws<ArgumentNullException>(() => GradeSheetAverages.Compute([], null!));
    }

    private static GradeSheetBucket Sub(int id, decimal weight, int? parentId) =>
        new(id, $"Bucket {id}", weight, id, [], parentId);

    /// <summary>
    /// The example of issue 346: 30 % oral (20 poem, 30 other, 50 lessons, which is divided again 40 to 60) and
    /// 70 % written.
    /// </summary>
    private static readonly GradeSheetBucket[] OwnersExample =
    [
        Sub(1, 30m, null), Sub(2, 20m, 1), Sub(3, 30m, 1), Sub(4, 50m, 1), Sub(5, 40m, 4), Sub(6, 60m, 4), Sub(7, 70m, null),
    ];

    private static readonly GradeSheetGrade[] OwnersGrades =
    [
        Grade(1, 2, 2.0m), Grade(2, 3, 3.0m), Grade(3, 5, 1.0m), Grade(4, 6, 4.0m), Grade(5, 7, 1.7m),
    ];

    [Fact]
    public void Compute_WeightsEveryLevelAmongItsSiblings()
    {
        var result = GradeSheetAverages.Compute(OwnersExample, OwnersGrades);

        Assert.Equal(2.8m, result.BucketAverages[4]);
        Assert.Equal(2.7m, result.BucketAverages[1]);
        Assert.Equal(2.0m, result.SubjectAverage);
        Assert.Equal(7, result.BucketAverages.Count);
    }

    [Fact]
    public void Compute_SpreadsTheWeightOfAnEmptyLeaf_OverItsSiblingsOnly()
    {
        var result = GradeSheetAverages.Compute(OwnersExample, OwnersGrades.Where(g => g.GradeBucketId != 2));

        Assert.Null(result.BucketAverages[2]);
        Assert.Equal(2.875m, result.BucketAverages[1]);
        Assert.Equal(2.0525m, result.SubjectAverage);
    }

    [Fact]
    public void Compute_SpreadsTheWeightOfAnEmptyGroup_OverItsSiblingsOnly()
    {
        var result = GradeSheetAverages.Compute(OwnersExample, OwnersGrades.Where(g => g.GradeBucketId is not (5 or 6)));

        Assert.Null(result.BucketAverages[4]);
        Assert.Equal(2.6m, result.BucketAverages[1]);
        Assert.Equal(1.97m, result.SubjectAverage);
    }

    [Fact]
    public void Compute_ReturnsNullOnEveryLevel_WhenNothingIsGraded()
    {
        var result = GradeSheetAverages.Compute(OwnersExample, []);

        Assert.All(result.BucketAverages.Values, Assert.Null);
        Assert.Null(result.SubjectAverage);
    }

    [Fact]
    public void Compute_IgnoresVoidedGrades_InATree()
    {
        var result = GradeSheetAverages.Compute(
            OwnersExample, [.. OwnersGrades, Grade(6, 2, 6.0m, new DateTime(2025, 10, 1))]);

        Assert.Equal(2.0m, result.SubjectAverage);
    }

    [Fact]
    public void Compute_IgnoresGradesStoredInAGroup()
    {
        var result = GradeSheetAverages.Compute(OwnersExample, [.. OwnersGrades, Grade(6, 1, 6.0m), Grade(7, 4, 6.0m)]);

        Assert.Equal(2.8m, result.BucketAverages[4]);
        Assert.Equal(2.0m, result.SubjectAverage);
    }

    [Fact]
    public void Compute_GivesAGroupWithOneChildOfWeightHundred_ExactlyTheChildsAverage()
    {
        var result = GradeSheetAverages.Compute(
            [Sub(1, 100m, null), Sub(2, 100m, 1)],
            [Grade(1, 2, 1.0m), Grade(2, 2, 2.0m), Grade(3, 2, 2.0m)]);

        Assert.Equal(1.6666666666666666666666666666m, result.BucketAverages[2]);
        Assert.Equal(result.BucketAverages[2], result.BucketAverages[1]);
        Assert.Equal(result.BucketAverages[2], result.SubjectAverage);
    }

    [Fact]
    public void Compute_TreatsABucketWithAMissingParent_AsTopLevel()
    {
        var result = GradeSheetAverages.Compute(
            [Sub(1, 50m, null), Sub(2, 50m, 99)], [Grade(1, 1, 2.0m), Grade(2, 2, 3.0m)]);

        Assert.Equal(2.5m, result.SubjectAverage);
    }

    [Fact]
    public void Compute_Throws_ForACycle()
    {
        Assert.Throws<InvariantViolationException>(
            () => GradeSheetAverages.Compute([Sub(1, 50m, 2), Sub(2, 50m, 1)], []));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void Compute_GivesTheMidpoint_ForTheExampleOfIssue357_OnEveryDepth(int depth)
    {
        // Two chains of single-child groups, the lowest level of each holding the grades of the example.
        var buckets = new List<GradeSheetBucket>();
        foreach (var (chain, weight) in new[] { (100, 5m), (200, 95m) })
        {
            buckets.Add(Sub(chain + 1, weight, null));
            for (var level = 2; level <= depth; level++)
            {
                buckets.Add(Sub(chain + level, 100m, chain + level - 1));
            }
        }

        decimal[] first = [0.7m, 1.3m, 3.3m];
        decimal[] second = [1.0m, 1.3m, 5.3m];
        var grades = first.Select((v, i) => Grade(i + 1, 100 + depth, v))
            .Concat(second.Select((v, i) => Grade(i + 11, 200 + depth, v)));

        var result = GradeSheetAverages.Compute(buckets, grades);

        Assert.Equal(2.495m, result.SubjectAverage);
        Assert.Equal(2.50m, AverageCalculator.RoundForDisplay(result.SubjectAverage!.Value));
        Assert.Equal(3m, result.ProposedFinalGrade);
    }

    [Fact]
    public void Compute_EqualsTheFlatCalculationExactly_ForGeneratedFlatLayouts()
    {
        var random = new Random(346);
        var scale = GradingScale.LegalValues.Order().ToArray();

        for (var i = 0; i < 20_000; i++)
        {
            var layout = Enumerable.Range(1, random.Next(1, 7))
                .Select(id => (
                    Id: id,
                    Weight: (decimal)random.Next(1, 101),
                    Grades: Enumerable.Range(0, random.Next(0, 6)).Select(_ => scale[random.Next(scale.Length)]).ToArray()))
                .ToList();
            var gradeId = 0;

            var result = GradeSheetAverages.Compute(
                layout.Select(b => Sub(b.Id, b.Weight, null)),
                layout.SelectMany(b => b.Grades.Select(v => Grade(++gradeId, b.Id, v))));

            var expected = AverageCalculator.SubjectAverage(
                layout.Select(b => new AverageCalculator.WeightedBucketGrades(b.Weight, b.Grades)));
            Assert.Equal(expected, result.SubjectAverage);
            foreach (var bucket in layout)
            {
                Assert.Equal(AverageCalculator.BucketAverage(bucket.Grades), result.BucketAverages[bucket.Id]);
            }
        }
    }
}

