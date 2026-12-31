using System.Numerics;
using NexGrades.Domain.Grading;

namespace NexGrades.Tests.Grading;

/// <summary>
/// Averages are computed exactly and become a <see cref="decimal"/> only as a result (#357). The reference here is
/// calculated with whole numbers only and shares no code with <see cref="AverageCalculator"/>.
/// </summary>
public class ExactAverageTests
{
    private const int Seed = 357;

    private static readonly decimal[] Scale = [.. GradingScale.LegalValues.Order()];

    [Fact]
    public void SubjectAverage_ChangesOnlyResultsThatWereWrong_ForGeneratedFlatLayouts()
    {
        var random = new Random(Seed);
        var midpoints = 0;
        var corrected = 0;
        var correctedProposals = 0;

        for (var i = 0; i < 300_000; i++)
        {
            var layout = NextLayout(random);
            var reference = Reference(layout);

            var average = AverageCalculator.SubjectAverage(
                layout.Select(b => new AverageCalculator.WeightedBucketGrades(b.Weight, b.Grades)))!.Value;
            var oldAverage = OldSubjectAverage(layout);
            var shown = AverageCalculator.RoundForDisplay(average);
            var oldShown = AverageCalculator.RoundForDisplay(oldAverage);

            // Plain comparisons first: building a message for each of the layouts would be slow.
            if (shown != reference.Shown || GradingScale.ProposeFinalGrade(average) != reference.Proposal)
            {
                Assert.Fail($"Layout {i} ({Describe(layout)}): expected {reference.Shown}, got {shown}.");
            }

            if (reference.IsMidpoint)
            {
                midpoints++;
            }

            if (oldShown != shown)
            {
                // Only an average exactly on a midpoint was ever shown wrongly.
                Assert.True(reference.IsMidpoint, Describe(layout));
                corrected++;
            }

            if (GradingScale.ProposeFinalGrade(oldAverage) != GradingScale.ProposeFinalGrade(average))
            {
                Assert.NotEqual(oldShown, shown);
                correctedProposals++;
            }

            foreach (var (_, grades) in layout)
            {
                var bucket = AverageCalculator.BucketAverage(grades)!.Value;
                if (AverageCalculator.RoundForDisplay(bucket) != AverageCalculator.RoundForDisplay(grades.Average()))
                {
                    Assert.Fail($"Bucket average changed for {string.Join(' ', grades)}.");
                }
            }
        }

        // The run is only meaningful if it covers what the old calculation got wrong.
        Assert.True(midpoints > 100, $"midpoints: {midpoints}");
        Assert.True(corrected > 0, "no corrected average");
        Assert.True(correctedProposals > 0, "no corrected proposal");
    }

    [Fact]
    public void SubjectAverage_GivesTheMidpoint_ForTheExampleOfIssue357()
    {
        var average = AverageCalculator.SubjectAverage(
        [
            new AverageCalculator.WeightedBucketGrades(5m, [0.7m, 1.3m, 3.3m]),
            new AverageCalculator.WeightedBucketGrades(95m, [1.0m, 1.3m, 5.3m]),
        ]);

        Assert.Equal(2.495m, average);
        Assert.Equal(2.50m, AverageCalculator.RoundForDisplay(average!.Value));
        Assert.Equal(3m, GradingScale.ProposeFinalGrade(average));
    }

    /// <summary>
    /// Every average on a midpoint next to a whole-grade boundary (1.495, 1.50, ... 5.50) that two categories of up
    /// to three grades can reach, with every split in steps of 5 percent, plus its neighbours.
    /// </summary>
    [Fact]
    public void SubjectAverage_RoundsLikeTheReference_AroundEveryBoundaryOfTheScale()
    {
        var sums = new List<(int Count, int Tenths, decimal[] Grades)>();
        foreach (var a in Scale)
        {
            sums.Add((1, (int)(a * 10), [a]));
            foreach (var b in Scale.Where(b => b >= a))
            {
                sums.Add((2, (int)((a + b) * 10), [a, b]));
                foreach (var c in Scale.Where(c => c >= b))
                {
                    sums.Add((3, (int)((a + b + c) * 10), [a, b, c]));
                }
            }
        }

        var means = sums.DistinctBy(s => (s.Count, s.Tenths)).ToList();
        var reached = new HashSet<int>();

        foreach (var first in means)
        {
            foreach (var second in means)
            {
                for (var weight = 5; weight <= 95; weight += 5)
                {
                    // The average in thousandths, when it is a whole number of them.
                    long numerator = ((weight * first.Tenths * second.Count) + ((100 - weight) * second.Tenths * first.Count)) * 1000L;
                    long denominator = 1000L * first.Count * second.Count;
                    var thousandths = (int)(numerator / denominator);
                    if (thousandths % 1000 is < 494 or > 505)
                    {
                        continue;
                    }

                    (decimal Weight, decimal[] Grades)[] layout = [(weight, first.Grades), (100 - weight, second.Grades)];
                    var reference = Reference(layout);
                    var average = AverageCalculator.SubjectAverage(
                        layout.Select(b => new AverageCalculator.WeightedBucketGrades(b.Weight, b.Grades)))!.Value;

                    if (AverageCalculator.RoundForDisplay(average) != reference.Shown
                        || GradingScale.ProposeFinalGrade(average) != reference.Proposal)
                    {
                        Assert.Fail($"{Describe(layout)}: expected {reference.Shown}, got {average}.");
                    }

                    if (reference.IsMidpoint && numerator % denominator == 0)
                    {
                        reached.Add(thousandths);
                    }
                }
            }
        }

        Assert.Superset(new HashSet<int> { 1495, 2495, 3495, 4495, 5495 }, reached);
    }

    [Theory]
    [InlineData("0.7", "0.70", 1)]
    [InlineData("6.0", "6.00", 6)]
    public void SubjectAverage_KeepsTheEndsOfTheScale(string grade, string shown, int proposal)
    {
        var value = decimal.Parse(grade, System.Globalization.CultureInfo.InvariantCulture);
        var average = AverageCalculator.SubjectAverage(
        [
            new AverageCalculator.WeightedBucketGrades(33m, [value, value, value]),
            new AverageCalculator.WeightedBucketGrades(67m, [value]),
        ]);

        Assert.Equal(decimal.Parse(shown, System.Globalization.CultureInfo.InvariantCulture), AverageCalculator.RoundForDisplay(average!.Value));
        Assert.Equal((decimal)proposal, GradingScale.ProposeFinalGrade(average));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-2.50")]
    [InlineData("0.0000000000000000000000000001")]
    [InlineData("7.9228162514264337593543950335")]
    [InlineData("79228162514264337593543950335")]
    public void Fraction_RoundTripsEveryDecimal_Exactly(string text)
    {
        var value = decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(value, Fraction.FromDecimal(value).ToDecimal());
    }

    [Fact]
    public void BucketAverage_CutsOffAnEndlessMean_WithoutRoundingUp()
    {
        Assert.Equal(1.6666666666666666666666666666m, AverageCalculator.BucketAverage([1.0m, 2.0m, 2.0m]));
    }

    [Fact]
    public void WeightedMean_KeepsTheExactValue_ThroughNestedLevels()
    {
        var first = AverageCalculator.Mean([0.7m, 1.3m, 3.3m]);
        var second = AverageCalculator.Mean([1.0m, 1.3m, 5.3m]);

        // Five levels of groups with a single child, as nested categories will build them.
        for (var level = 0; level < 5; level++)
        {
            first = AverageCalculator.WeightedMean([(100m, first), (30m, null)]);
            second = AverageCalculator.WeightedMean([(7m, second)]);
        }

        var average = AverageCalculator.WeightedMean([(5m, first), (95m, second)]);

        Assert.Equal(2.495m, average!.ToDecimal());
    }

    [Fact]
    public void SubjectAverage_DoesNotOverflow_ForManyCategoriesAndGrades()
    {
        // Every category has another number of grades, so the common denominator grows far beyond 96 bits.
        var buckets = Enumerable.Range(1, 200)
            .Select(n => new AverageCalculator.WeightedBucketGrades(n, [.. Enumerable.Repeat(2.7m, n)]));

        Assert.Equal(2.7m, AverageCalculator.SubjectAverage(buckets));
    }

    private static List<(decimal Weight, decimal[] Grades)> NextLayout(Random random)
    {
        var count = random.Next(2, 5);
        var layout = new List<(decimal Weight, decimal[] Grades)>(count);
        var remaining = 100;
        for (var b = 0; b < count; b++)
        {
            // Whole percents that add up to 100; steps of five make midpoints more frequent.
            var weight = b == count - 1 ? remaining : 5 * random.Next(1, (remaining / 5) - (count - 1 - b) + 1);
            remaining -= weight;
            var grades = new decimal[random.Next(1, 7)];
            for (var g = 0; g < grades.Length; g++)
            {
                grades[g] = Scale[random.Next(Scale.Length)];
            }

            layout.Add((weight, grades));
        }

        return layout;
    }

    /// <summary>The exact average as a fraction of whole numbers, rounded with integer arithmetic.</summary>
    private static (decimal Shown, decimal Proposal, bool IsMidpoint) Reference(
        IReadOnlyList<(decimal Weight, decimal[] Grades)> layout)
    {
        var commonCount = layout.Aggregate(
            BigInteger.One,
            (lcm, b) => lcm / BigInteger.GreatestCommonDivisor(lcm, b.Grades.Length) * b.Grades.Length);
        var numerator = BigInteger.Zero;
        var weightSum = BigInteger.Zero;
        foreach (var (weight, grades) in layout)
        {
            var tenths = grades.Sum(g => (int)(g * 10m));
            numerator += (int)weight * (commonCount / grades.Length) * tenths;
            weightSum += (int)weight;
        }

        var denominator = 10 * commonCount * weightSum;

        // Half a hundredth rounds up; all grades are positive.
        var hundredths = (int)(((200 * numerator) + denominator) / (2 * denominator));
        var isMidpoint = (200 * numerator % denominator).IsZero && !(100 * numerator % denominator).IsZero;
        var proposal = Math.Clamp((hundredths + 50) / 100, 1, 6);
        return (hundredths / 100m, proposal, isMidpoint);
    }

    /// <summary>The calculation before #357, kept to show which results changed.</summary>
    private static decimal OldSubjectAverage(IReadOnlyList<(decimal Weight, decimal[] Grades)> layout) =>
        layout.Sum(b => b.Grades.Average() * b.Weight) / layout.Sum(b => b.Weight);

    private static string Describe(IReadOnlyList<(decimal Weight, decimal[] Grades)> layout) =>
        string.Join(" | ", layout.Select(b => $"{b.Weight}: {string.Join(' ', b.Grades)}"));
}
