using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Common;
using NexGrades.Domain.Grading;

namespace NexGrades.Domain.Subjects;

/// <summary>
/// Copies a subject's active <see cref="BucketTemplate"/> rows into the <see cref="GradeBucket"/> snapshots of a new
/// <see cref="SubjectInstance"/>, the one way buckets come into being. The rollover and the subject assignment share it,
/// so both take the same snapshot.
/// </summary>
internal static class GradeBucketSnapshot
{
    /// <summary>
    /// Gives <paramref name="subject"/> the default template when it has no active one, so a newly assigned or rolled
    /// forward subject gets a bucket. The template is the one <see cref="BucketTemplateLayout.CreateDefault"/> describes:
    /// the whole weight, at the end of the sort order. The subject assignment and the rollover both use it.
    /// </summary>
    /// <param name="subject">A tracked subject with its <see cref="Subject.BucketTemplates"/> loaded.</param>
    /// <param name="defaultTemplateName">The name of the default template, in the user's language.</param>
    /// <returns><see langword="true"/> when a template was added; <see langword="false"/> when one was already active.</returns>
    /// <exception cref="Exceptions.InvariantViolationException">The name is empty or too long.</exception>
    public static bool EnsureActiveTemplate(Subject subject, string defaultTemplateName)
    {
        ArgumentNullException.ThrowIfNull(subject);

        if (subject.BucketTemplates.Any(t => t.ArchivedOn is null))
        {
            return false;
        }

        var name = RequiredText.Normalize(defaultTemplateName, "A default bucket template name", BucketTemplateLayout.MaxNameLength);
        var draft = BucketTemplateLayout.CreateDefault(name)[0];
        var sortOrder = subject.BucketTemplates.Count == 0 ? 1 : subject.BucketTemplates.Max(t => t.SortOrder) + 1;
        subject.BucketTemplates.Add(new BucketTemplate
        {
            Name = draft.Name,
            Weight = draft.Weight,
            SortOrder = sortOrder,
        });

        return true;
    }

    /// <summary>
    /// Adds the buckets of <paramref name="subjectInstanceId"/> as a copy of the active template tree of
    /// <paramref name="subject"/>: one bucket per active template, with its name, weight and sort order, under the
    /// copy of the template's parent. The copies are linked through <see cref="GradeBucket.Parent"/>, so one save
    /// stores them; a snapshot is only taken in a Planned or Active year, which is not audited, so no temporary id
    /// reaches the audit. Archived templates are skipped, and a subject without active templates gets no buckets.
    /// </summary>
    /// <param name="context">The context of the caller's unit of work; the buckets are added, not saved.</param>
    /// <param name="subjectInstanceId">The stored subject instance that receives the buckets.</param>
    /// <param name="subject">The subject with its <see cref="Subject.BucketTemplates"/> loaded.</param>
    /// <exception cref="Exceptions.InvariantViolationException">The parents of the templates form a cycle.</exception>
    public static void AddBuckets(AppDbContext context, int subjectInstanceId, Subject subject)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(subject);

        var tree = BucketTree.Build(
            subject.BucketTemplates.Where(t => t.ArchivedOn is null),
            t => t.Id, t => t.ParentId, t => t.SortOrder, t => t.Name);

        // Flatten lists a parent before its children, so the parent's copy exists when a child needs it.
        var copies = new Dictionary<BucketTreeNode<BucketTemplate>, GradeBucket>();
        foreach (var node in BucketTree.Flatten(tree))
        {
            var bucket = new GradeBucket
            {
                SubjectInstanceId = subjectInstanceId,
                Name = node.Item.Name,
                Weight = node.Item.Weight,
                SortOrder = node.Item.SortOrder,
                Parent = node.Parent is { } parent ? copies[parent] : null,
            };
            copies.Add(node, bucket);
            context.GradeBuckets.Add(bucket);
        }
    }
}
