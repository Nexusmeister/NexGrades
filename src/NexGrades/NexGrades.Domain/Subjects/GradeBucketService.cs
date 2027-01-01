using Microsoft.EntityFrameworkCore;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Common;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Grading;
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
/// and can be undone. Buckets can be nested (<see cref="GradeBucket.ParentId"/>); archiving one archives everything
/// below it. The rules are in <see cref="GradeBucketLayout"/>. The service does not check the year lock; the
/// closed-year interceptor rejects a write to a closed year and audits one to an unlocked year.
/// </remarks>
public sealed class GradeBucketService(IDbContextFactory<AppDbContext> contextFactory, IClock clock)
{
    /// <summary>
    /// Reads the tree of grade buckets of a subject instance for the edit page: in each group of siblings the active
    /// ones in display order, then the archived ones. It also works in a closed year, where the page shows them
    /// read-only.
    /// </summary>
    /// <param name="subjectInstanceId">The subject instance to read.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The buckets, or <see langword="null"/> when the subject instance does not exist.</returns>
    /// <exception cref="InvariantViolationException">
    /// The subject is unassigned from the class, or the parents of its buckets form a cycle.
    /// </exception>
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
                .Select(b => new StoredBucket(
                    b.Id, b.ParentId, b.Name, b.Weight, b.SortOrder, b.ArchivedOn, b.Grades.Any() || b.Assessments.Any()))
                .ToListAsync(cancellationToken);

            var tree = BucketTree.Build(rows, b => b.Id, b => b.ParentId, b => b.SortOrder, b => b.Name);
            return new SubjectInstanceBuckets(
                subjectInstanceId, header.SubjectName, header.ClassInstanceId, header.ClassName,
                header.SchoolYearId, header.SchoolYearLabel, ToDetails(tree));
        });

    /// <summary>Turns siblings and everything below them into details, in each group of siblings the archived ones last.</summary>
    private static List<GradeBucketDetails> ToDetails(IReadOnlyList<BucketTreeNode<StoredBucket>> siblings) =>
        [.. siblings.OrderBy(node => node.Item.ArchivedOn is not null).Select(node => new GradeBucketDetails(
            node.Item.Id,
            node.Item.Name,
            node.Item.Weight,
            node.Item.ArchivedOn is not null,
            node.Item.HasGradeRecords,
            node.Children.Count == 0 ? null : ToDetails(node.Children),
            node.Item.ArchivedOn is { } archivedOn && archivedOn == node.Parent?.Item.ArchivedOn))];

    /// <summary>
    /// Saves the whole bucket layout of a subject instance: stored buckets are renamed, reweighted, reordered, moved,
    /// archived or restored in place, and new drafts are added. The position in the layout, read from top to bottom,
    /// becomes the sort order. Grades and assessments are untouched. An archived bucket keeps its stored weight.
    /// </summary>
    /// <param name="subjectInstanceId">The subject instance to change.</param>
    /// <param name="buckets">
    /// The whole layout in display order: every stored bucket of the subject instance exactly once, at any level,
    /// archived ones included, plus new drafts (no id, active). A bucket is removed by archiving it, never by leaving
    /// it out.
    /// </param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <remarks>
    /// To divide a bucket that has grades, the caller puts a new bucket in its place and lists it as the first child of
    /// the new one, so no grade changes its bucket. The tree is saved one level at a time from the top, in one
    /// transaction: the closed-year audit reads the values before the insert, so a child must only be written once its
    /// parent has its stored id (decision record 0005).
    /// </remarks>
    /// <exception cref="InvariantViolationException">
    /// The layout breaks a <see cref="GradeBucketLayout"/> rule, the subject instance does not exist or is unassigned,
    /// a draft names a bucket of another subject instance or appears twice, a stored bucket is missing from the list,
    /// a new draft is archived, a bucket is archived while it or one below it has grades or assessments, or a bucket
    /// that has grades or assessments gets its first active subcategory.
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

            var rows = GradeBucketLayout.Flatten(buckets);
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

            var subjectInstance = await LoadForUpdateAsync(context, subjectInstanceId, cancellationToken);
            var stored = subjectInstance.GradeBuckets.ToDictionary(b => b.Id);
            EnsureEveryStoredBucketListedOnce(stored, rows, subjectInstanceId);
            EnsureNewDraftsActive(rows, subjectInstanceId);

            var withRecords = await LoadBucketIdsWithRecordsAsync(context, subjectInstanceId, cancellationToken);
            EnsureArchivedBucketsHaveNoRecords(stored, withRecords, rows, subjectInstanceId);
            EnsureNewGroupsHaveNoRecords(stored, withRecords, rows, subjectInstanceId);

            await SaveLevelByLevelAsync(context, stored, rows, subjectInstanceId, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });

    /// <summary>
    /// Writes <paramref name="rows"/> from the top level down, one save per level. Only the value of
    /// <see cref="GradeBucket.ParentId"/> is set, from the stored id of the parent, never a navigation: otherwise the
    /// audit entry of a new child would hold a temporary id.
    /// </summary>
    private async Task SaveLevelByLevelAsync(
        AppDbContext context,
        Dictionary<int, GradeBucket> stored,
        List<BucketLayoutRow<GradeBucketDraft>> rows,
        int subjectInstanceId,
        CancellationToken cancellationToken)
    {
        var now = clock.Now;
        var saved = new GradeBucket[rows.Count];
        var levels = rows.Select((row, position) => (Row: row, Position: position)).GroupBy(r => r.Row.Depth).OrderBy(g => g.Key);
        foreach (var level in levels)
        {
            foreach (var (row, position) in level)
            {
                var parentId = row.ParentPosition is { } parent ? saved[parent].Id : (int?)null;
                saved[position] = Apply(row.Item, parentId, position + 1);
            }

            await context.SaveChangesAsync(cancellationToken);
        }

        GradeBucket Apply(GradeBucketDraft draft, int? parentId, int sortOrder)
        {
            var name = draft.Name.Trim();
            if (draft.Id is not { } bucketId)
            {
                var added = new GradeBucket
                {
                    SubjectInstanceId = subjectInstanceId,
                    ParentId = parentId,
                    Name = name,
                    Weight = draft.Weight,
                    SortOrder = sortOrder,
                };
                context.GradeBuckets.Add(added);
                return added;
            }

            var bucket = stored[bucketId];
            bucket.ParentId = parentId;
            bucket.Name = name;
            bucket.SortOrder = sortOrder;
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

            return bucket;
        }
    }

    /// <summary>Loads an assigned subject instance with its buckets, for a save that can change its layout.</summary>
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

        return subjectInstance;
    }

    /// <summary>The buckets of the subject instance that have a grade or an assessment, voided ones included.</summary>
    private static async Task<HashSet<int>> LoadBucketIdsWithRecordsAsync(
        AppDbContext context, int subjectInstanceId, CancellationToken cancellationToken) =>
        [.. await context.GradeBuckets.AsNoTracking()
            .Where(b => b.SubjectInstanceId == subjectInstanceId && (b.Grades.Any() || b.Assessments.Any()))
            .Select(b => b.Id)
            .ToListAsync(cancellationToken)];

    /// <summary>
    /// Checks that the drafts with an id are exactly the subject instance's stored buckets, each listed once at any
    /// level: a bucket is archived, never left out, and a draft cannot take over a bucket of another subject instance.
    /// </summary>
    private static void EnsureEveryStoredBucketListedOnce(
        Dictionary<int, GradeBucket> stored, List<BucketLayoutRow<GradeBucketDraft>> rows, int subjectInstanceId)
    {
        var listed = new HashSet<int>();
        foreach (var row in rows)
        {
            if (row.Item.Id is not { } bucketId)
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
    private static void EnsureNewDraftsActive(List<BucketLayoutRow<GradeBucketDraft>> rows, int subjectInstanceId)
    {
        for (var position = 0; position < rows.Count; position++)
        {
            if (rows[position].Item is { Id: null, IsArchived: true })
            {
                throw new InvariantViolationException(
                    $"The new grade bucket at index {position} of subject instance {subjectInstanceId} cannot be archived.");
            }
        }
    }

    /// <summary>
    /// Refuses to newly archive a stored bucket while it or one below it has a grade or an assessment, voided ones
    /// included. A bucket that is archived already is left alone.
    /// </summary>
    private static void EnsureArchivedBucketsHaveNoRecords(
        Dictionary<int, GradeBucket> stored,
        HashSet<int> withRecords,
        List<BucketLayoutRow<GradeBucketDraft>> rows,
        int subjectInstanceId)
    {
        // A parent comes before its children, so its own answer is known when they need it.
        var isInNewlyArchived = new bool[rows.Count];
        for (var position = 0; position < rows.Count; position++)
        {
            var (draft, parentPosition, _) = rows[position];
            isInNewlyArchived[position] =
                (parentPosition is { } parent && isInNewlyArchived[parent])
                || (draft.IsArchived && draft.Id is { } id && stored[id].ArchivedOn is null);
            if (isInNewlyArchived[position] && draft.Id is { } bucketId && withRecords.Contains(bucketId))
            {
                throw new InvariantViolationException(
                    $"Grade bucket {bucketId} of subject instance {subjectInstanceId} has grades or assessments and cannot be archived.");
            }
        }
    }

    /// <summary>
    /// Refuses an active subcategory for a stored bucket that has a grade or an assessment, because grades are recorded
    /// in leaves only and are never moved. A bucket that already has an active subcategory is not checked, so a group in
    /// which a version without subcategories recorded a grade can still be edited.
    /// </summary>
    private static void EnsureNewGroupsHaveNoRecords(
        Dictionary<int, GradeBucket> stored,
        HashSet<int> withRecords,
        List<BucketLayoutRow<GradeBucketDraft>> rows,
        int subjectInstanceId)
    {
        var storedGroups = stored.Values
            .Where(b => b.ArchivedOn is null && b.ParentId is not null)
            .Select(b => b.ParentId!.Value)
            .ToHashSet();
        foreach (var row in rows)
        {
            if (!row.Item.IsArchived
                && row.ParentPosition is { } parent
                && rows[parent].Item.Id is { } groupId
                && withRecords.Contains(groupId)
                && !storedGroups.Contains(groupId))
            {
                throw new InvariantViolationException(
                    $"Grade bucket {groupId} of subject instance {subjectInstanceId} has grades or assessments and cannot get subcategories.");
            }
        }
    }

    private sealed record StoredBucket(
        int Id, int? ParentId, string Name, decimal Weight, int SortOrder, DateTime? ArchivedOn, bool HasGradeRecords);
}
