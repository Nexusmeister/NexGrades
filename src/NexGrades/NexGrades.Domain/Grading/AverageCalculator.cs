namespace NexGrades.Domain.Grading;

/// <summary>
/// Pure, testable average computation. Takes already-loaded data rather than querying itself, so it can be
/// unit tested without a database. Uses <see cref="decimal"/> at its boundary — never <see cref="double"/>/<see cref="float"/> —
/// and exact fractions in between (<see cref="Fraction"/>): means and weighted sums are never cut or rounded on
/// the way, so <see cref="RoundForDisplay"/> gives the rounding of the exact average.
/// </summary>
public static class AverageCalculator
{
    /// <summary>
    /// The number of decimals an average is shown with. The proposed final grade is derived from the average
    /// rounded to this many decimals, so the teacher can check the proposal against the number on screen.
    /// </summary>
    public const int DisplayDecimals = 2;

    /// <summary>
    /// Rounds <paramref name="average"/> to <see cref="DisplayDecimals"/> decimals, with a midpoint rounded away
    /// from zero (2.345 becomes 2.35). This is the value the UI shows and the one the final grade proposal uses.
    /// </summary>
    /// <param name="average">The unrounded average.</param>
    /// <returns>The average as it is displayed.</returns>
    public static decimal RoundForDisplay(decimal average) =>
        Math.Round(average, DisplayDecimals, MidpointRounding.AwayFromZero);

    /// <summary>
    /// A bucket's snapshotted weight together with one student's counting grades in it. It takes the grades, not
    /// their mean, because a mean that was already cut to a <see cref="decimal"/> would make the subject average
    /// inexact.
    /// </summary>
    /// <param name="Weight">The bucket's snapshotted weight.</param>
    /// <param name="GradeValues">The student's grade values in the bucket; empty when there are none.</param>
    public readonly record struct WeightedBucketGrades(decimal Weight, IEnumerable<decimal> GradeValues);

    /// <summary>
    /// Bucket average = plain arithmetic mean of the grade values in that bucket for one student.
    /// A bucket with zero grades has no average: returns <see langword="null"/>, not zero. A mean with more
    /// digits than a <see cref="decimal"/> holds is cut off, not rounded.
    /// </summary>
    public static decimal? BucketAverage(IEnumerable<decimal> gradeValues) => Mean(gradeValues)?.ToDecimal();

    /// <summary>
    /// Subject average = Σ(bucketAvg × bucket.Weight) ÷ Σ(bucket.Weight), summed only over buckets that
    /// contain at least one grade for the student. If no bucket has any grades, there is no subject average:
    /// returns <see langword="null"/>. Must be called with the snapshotted <c>GradeBucket.Weight</c>, never
    /// the live <c>BucketTemplate.Weight</c> — the whole point of the snapshot is that it doesn't drift.
    /// The calculation is exact; only the result is cut to a <see cref="decimal"/>.
    /// </summary>
    public static decimal? SubjectAverage(IEnumerable<WeightedBucketGrades> buckets) =>
        WeightedMean(buckets.Select(b => (b.Weight, Mean(b.GradeValues))))?.ToDecimal();

    /// <summary>The exact mean of <paramref name="gradeValues"/>, or null when there are none.</summary>
    internal static Fraction? Mean(IEnumerable<decimal> gradeValues)
    {
        var sum = Fraction.Zero;
        var count = 0;

        foreach (var value in gradeValues)
        {
            sum = sum.Add(Fraction.FromDecimal(value));
            count++;
        }

        return count == 0 ? null : sum.Divide(Fraction.FromDecimal(count));
    }

    /// <summary>
    /// The exact weighted mean of one group of sibling categories, over those that have an average; null when none
    /// has one. It takes and returns exact values, so the result of one level can feed the next without loss.
    /// </summary>
    internal static Fraction? WeightedMean(IEnumerable<(decimal Weight, Fraction? Average)> siblings)
    {
        var weightedSum = Fraction.Zero;
        var weightSum = Fraction.Zero;

        foreach (var (weight, average) in siblings)
        {
            if (average is null)
            {
                continue;
            }

            var exactWeight = Fraction.FromDecimal(weight);
            weightedSum = weightedSum.Add(average.Multiply(exactWeight));
            weightSum = weightSum.Add(exactWeight);
        }

        return weightSum.IsZero ? null : weightedSum.Divide(weightSum);
    }
}
