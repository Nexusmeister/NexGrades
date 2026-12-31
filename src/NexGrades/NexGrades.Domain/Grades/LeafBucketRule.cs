using Microsoft.EntityFrameworkCore;
using NexGrades.Data;
using NexGrades.Domain.Exceptions;

namespace NexGrades.Domain.Grades;

/// <summary>
/// The rule that only a category without subcategories takes new grades and assessments. A group's average comes from
/// its subcategories, so a grade stored in the group itself would not count. Existing grades and assessments of a
/// group can still be changed, voided and restored. See
/// <c>docs/decisions/0005-nested-grade-categories-and-grade-levels.md</c>.
/// </summary>
internal static class LeafBucketRule
{
    /// <summary>Refuses <paramref name="gradeBucketId"/> when it has an active subcategory.</summary>
    /// <exception cref="InvariantViolationException">The bucket has an active subcategory.</exception>
    public static async Task EnsureLeafAsync(AppDbContext context, int gradeBucketId, CancellationToken cancellationToken)
    {
        var hasActiveChild = await context.GradeBuckets.AsNoTracking()
            .AnyAsync(b => b.ParentId == gradeBucketId && b.ArchivedOn == null, cancellationToken);
        if (hasActiveChild)
        {
            throw new InvariantViolationException(
                $"Grade bucket {gradeBucketId} has subcategories; grades and assessments are recorded in them.");
        }
    }
}
