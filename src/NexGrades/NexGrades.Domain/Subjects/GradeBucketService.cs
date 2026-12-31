using Microsoft.EntityFrameworkCore;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Common;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Time;

namespace NexGrades.Domain.Subjects;

/// <summary>
/// Reads and edits the grade buckets of one subject instance, that is of one subject in one class and school year.
/// </summary>
/// <param name="contextFactory">Creates the short-lived context that each call opens.</param>
/// <param name="clock">Source of the timestamp when a bucket is archived.</param>
/// <remarks>
/// A bucket is a snapshot that is edited on its own row: edits never flow back to the subject's
/// <see cref="BucketTemplate"/>, and a rollover still copies the templates. A bucket is never deleted: removing one
/// archives it (<see cref="GradeBucket.ArchivedOn"/>), which is allowed only while it has no grade and no assessment,
/// and can be undone. The rules are in <see cref="GradeBucketLayout"/>. The service does not check the year lock; the
/// closed-year interceptor rejects a write to a closed year and audits one to an unlocked year.
/// </remarks>
public sealed class GradeBucketService(IDbContextFactory<AppDbContext> contextFactory, IClock clock)
{
    /// <summary>
    /// Reads the grade buckets of a subject instance for the edit page: the active ones in display order, then the
    /// archived ones. It also works in a closed year, where the page shows them read-only.
    /// </summary>
    /// <param name="subjectInstanceId">The subject instance to read.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The buckets, or <see langword="null"/> when the subject instance does not exist.</returns>
    /// <exception cref="InvariantViolationException">The subject is unassigned from the class.</exception>
    public Task<SubjectInstanceBuckets?> GetBucketsForEditAsync(
        int subjectInstanceId, CancellationToken cancellationToken = default) =>
        DomainOperation.RunAsync("GradeBucketService.GetBucketsForEdit", async () =>
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var header = await context.SubjectInstances.AsNoTracking()
                .Where(si => si.Id == subjectInstanceId)
                .Select(si => new
                {
                    si.UnassignedOn,
                    SubjectName = si.Subject.Name,
                    si.ClassInstanceId,
                    ClassName = si.ClassInstance.Name,
                    si.ClassInstance.SchoolYearId,
                    SchoolYearLabel = si.ClassInstance.SchoolYear.Label,
                })
                .FirstOrDefaultAsync(cancellationToken);
            if (header is null)
            {
                return null;
            }

            if (header.UnassignedOn is not null)
            {
                throw new InvariantViolationException($"Subject instance {subjectInstanceId} is unassigned.");
            }

            var rows = await context.GradeBuckets.AsNoTracking()
                .Where(b => b.SubjectInstanceId == subjectInstanceId)
                .Select(b => new
                {
                    b.Id,
                    b.Name,
                    b.Weight,
                    b.SortOrder,
                    IsArchived = b.ArchivedOn != null,
                    HasGradeRecords = b.Grades.Any() || b.Assessments.Any(),
                })
                .ToListAsync(cancellationToken);

            var buckets = rows
                .OrderBy(b => b.IsArchived).ThenBy(b => b.SortOrder).ThenBy(b => b.Id)
                .Select(b => new GradeBucketDetails(b.Id, b.Name, b.Weight, b.IsArchived, b.HasGradeRecords))
                .ToList();

            return new SubjectInstanceBuckets(
                subjectInstanceId, header.SubjectName, header.ClassInstanceId, header.ClassName,
                header.SchoolYearId, header.SchoolYearLabel, buckets);
        });

    /// <summary>
    /// Saves the whole bucket layout of a subject instance: stored buckets are renamed, reweighted, reordered,
    /// archived or restored in place, and new drafts are added. The position in the list becomes the sort order.
    /// Grades and assessments are untouched. An archived bucket keeps its stored weight.
    /// </summary>
    /// <param name="subjectInstanceId">The subject instance to change.</param>
    /// <param name="buckets">
    /// The whole layout in display order: every stored bucket of the subject instance, archived ones included, plus
    /// new drafts (no id, active). A bucket is removed by archiving it, never by leaving it out.
    /// </param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <exception cref="InvariantViolationException">
    /// The layout breaks a <see cref="GradeBucketLayout"/> rule, the subject instance does not exist or is unassigned,
    /// a draft names a bucket of another subject instance or appears twice, a stored bucket is missing from the list,
    /// a new draft is archived, a bucket that has grades or assessments is archived, or a stored bucket has a parent,
    /// because this version edits flat layouts only.
    /// </exception>
    /// <exception cref="ClosedYearException">The year is closed and not unlocked.</exception>
    public Task UpdateBucketsAsync(
        int subjectInstanceId, IReadOnlyList<GradeBucketDraft> buckets, CancellationToken cancellationToken = default) =>
        DomainOperation.RunAsync("GradeBucketService.UpdateBuckets", async () =>
        {
            ArgumentNullException.ThrowIfNull(buckets);

            var issues = GradeBucketLayout.Validate(buckets);
            if (issues.Count > 0)
            {
                throw new InvariantViolationException(GradeBucketLayout.Describe(issues[0], subjectInstanceId));
            }

            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var subjectInstance = await LoadForUpdateAsync(context, subjectInstanceId, cancellationToken);
            var stored = subjectInstance.GradeBuckets.ToDictionary(b => b.Id);
            EnsureEveryStoredBucketListedOnce(stored, buckets, subjectInstanceId);
            EnsureNewDraftsActive(buckets, subjectInstanceId);
            await EnsureArchivedBucketsHaveNoRecordsAsync(context, stored, buckets, subjectInstanceId, cancellationToken);

            var now = clock.Now;
            for (var index = 0; index < buckets.Count; index++)
            {
                var draft = buckets[index];
                var name = draft.Name.Trim();
                if (draft.Id is { } bucketId)
                {
                    var bucket = stored[bucketId];
                    bucket.Name = name;
                    bucket.SortOrder = index + 1;
                    if (draft.IsArchived)
                    {
                        // An already archived bucket keeps its weight and the date it was archived on.
                        bucket.ArchivedOn ??= now;
                    }
                    else
                    {
                        bucket.Weight = draft.Weight;
                        bucket.ArchivedOn = null;
                    }
                }
                else
                {
                    context.GradeBuckets.Add(new GradeBucket
                    {
                        SubjectInstanceId = subjectInstanceId,
                        Name = name,
                        Weight = draft.Weight,
                        SortOrder = index + 1,
                    });
                }
            }

            await context.SaveChangesAsync(cancellationToken);
        });

    /// <summary>Loads an assigned subject instance with its buckets, for a save that can change its flat layout.</summary>
    private static async Task<SubjectInstance> LoadForUpdateAsync(
        AppDbContext context, int subjectInstanceId, CancellationToken cancellationToken)
    {
        var subjectInstance = await context.SubjectInstances
            .Include(si => si.GradeBuckets)
            .FirstOrDefaultAsync(si => si.Id == subjectInstanceId, cancellationToken)
            ?? throw new InvariantViolationException($"Subject instance {subjectInstanceId} does not exist.");
        if (subjectInstance.UnassignedOn is not null)
        {
            throw new InvariantViolationException($"Subject instance {subjectInstanceId} is unassigned.");
        }

        EnsureFlatLayout(subjectInstance);
        return subjectInstance;
    }

    /// <summary>
    /// This save knows only flat layouts and would flatten a nested one, so it refuses one, archived rows included.
    /// Until the nested editor exists, such a layout can only come from a newer version (decision record 0005).
    /// </summary>
    private static void EnsureFlatLayout(SubjectInstance subjectInstance)
    {
        if (subjectInstance.GradeBuckets.Any(b => b.ParentId is not null))
        {
            throw new InvariantViolationException(
                $"Subject instance {subjectInstance.Id} has subcategories, which this version cannot edit.");
        }
    }

    /// <summary>
    /// Checks that the drafts with an id are exactly the subject instance's stored buckets, each listed once: a bucket
    /// is archived, never left out, and a draft cannot take over a bucket of another subject instance.
    /// </summary>
    private static void EnsureEveryStoredBucketListedOnce(
        Dictionary<int, GradeBucket> stored, IReadOnlyList<GradeBucketDraft> buckets, int subjectInstanceId)
    {
        var listed = new HashSet<int>();
        foreach (var draft in buckets)
        {
            if (draft.Id is not { } bucketId)
            {
                continue;
            }

            if (!stored.ContainsKey(bucketId))
            {
                throw new InvariantViolationException(
                    $"Grade bucket {bucketId} does not belong to subject instance {subjectInstanceId}.");
            }

            if (!listed.Add(bucketId))
            {
                throw new InvariantViolationException(
                    $"Grade bucket {bucketId} of subject instance {subjectInstanceId} is listed more than once.");
            }
        }

        var missing = stored.Keys.Where(id => !listed.Contains(id)).Order().ToList();
        if (missing.Count > 0)
        {
            throw new InvariantViolationException(
                $"Grade bucket {missing[0]} of subject instance {subjectInstanceId} is missing; buckets are archived, never removed.");
        }
    }

    /// <summary>A bucket that does not exist yet cannot start out archived.</summary>
    private static void EnsureNewDraftsActive(IReadOnlyList<GradeBucketDraft> buckets, int subjectInstanceId)
    {
        for (var index = 0; index < buckets.Count; index++)
        {
            if (buckets[index] is { Id: null, IsArchived: true })
            {
                throw new InvariantViolationException(
                    $"The new grade bucket at index {index} of subject instance {subjectInstanceId} cannot be archived.");
            }
        }
    }

    /// <summary>
    /// Refuses to newly archive a stored active bucket that has a grade or an assessment, voided ones included. A
    /// bucket that is archived already is left alone.
    /// </summary>
    private static async Task EnsureArchivedBucketsHaveNoRecordsAsync(
        AppDbContext context,
        Dictionary<int, GradeBucket> stored,
        IReadOnlyList<GradeBucketDraft> buckets,
        int subjectInstanceId,
        CancellationToken cancellationToken)
    {
        foreach (var draft in buckets)
        {
            if (draft.Id is not { } bucketId || !draft.IsArchived || stored[bucketId].ArchivedOn is not null)
            {
                continue;
            }

            if (await context.GradeBuckets.AsNoTracking()
                    .Where(b => b.Id == bucketId)
                    .AnyAsync(b => b.Grades.Any() || b.Assessments.Any(), cancellationToken))
            {
                throw new InvariantViolationException(
                    $"Grade bucket {bucketId} of subject instance {subjectInstanceId} has grades or assessments and cannot be archived.");
            }
        }
    }
}
