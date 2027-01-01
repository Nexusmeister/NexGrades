using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Common;
using NexGrades.Domain.Grading;

namespace NexGrades.Domain.Subjects;

/// <summary>
/// Copies the active <see cref="BucketTemplate"/> rows of one of a subject's layouts into the <see cref="GradeBucket"/>
/// snapshots of a new <see cref="SubjectInstance"/>, the one way buckets come into being. The rollover and the subject
/// assignment share it, so both choose the same layout and take the same snapshot.
/// </summary>
internal static class GradeBucketSnapshot
{
    /// <summary>
    /// Adds the buckets of <paramref name="subjectInstanceId"/> as a copy of one layout of <paramref name="subject"/>:
    /// the one of <paramref name="gradeLevel"/> when it has an active template, otherwise the default layout. A default
    /// layout without an active template first gets one. Layouts are never merged.
    /// </summary>
    /// <remarks>
    /// Each active template becomes one bucket with its name, weight and sort order, under the copy of the template's
    /// parent. The copies are linked through <see cref="GradeBucket.Parent"/>, so one save stores them; a snapshot is
    /// only taken in a Planned or Active year, which is not audited, so no temporary id reaches the audit.
    /// </remarks>
    /// <param name="context">The context of the caller's unit of work; the buckets are added, not saved.</param>
    /// <param name="subjectInstanceId">The stored subject instance that receives the buckets.</param>
    /// <param name="subject">The tracked subject with its <see cref="Subject.BucketTemplates"/> loaded.</param>
    /// <param name="gradeLevel">The grade level of the class, or <see langword="null"/> when it is unknown.</param>
    /// <param name="defaultTemplateName">
    /// The name of the template that a default layout without an active one gets, in the user's language.
    /// </param>
    /// <exception cref="Exceptions.InvariantViolationException">
    /// The parents of the templates form a cycle, or the needed default template name is empty or too long.
    /// </exception>
    public static void AddBuckets(
        AppDbContext context, int subjectInstanceId, Subject subject, int? gradeLevel, string defaultTemplateName)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(subject);

        var layoutLevel = gradeLevel is not null
            && subject.BucketTemplates.Any(t => t.GradeLevel == gradeLevel && t.ArchivedOn is null)
                ? gradeLevel
                : null;
        if (layoutLevel is null)
        {
            EnsureActiveTemplate(subject, defaultTemplateName);
        }

        var tree = BucketTree.Build(
            subject.BucketTemplates.Where(t => t.GradeLevel == layoutLevel && t.ArchivedOn is null),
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

    /// <summary>
    /// Gives the default layout of <paramref name="subject"/> the default template when it has no active one, so a newly
    /// assigned or rolled forward subject gets a bucket. The template is the one
    /// <see cref="BucketTemplateLayout.CreateDefault"/> describes: the whole weight, at the end of the sort order. The
    /// layouts of grade levels are not looked at.
    /// </summary>
    private static void EnsureActiveTemplate(Subject subject, string defaultTemplateName)
    {
        var templates = subject.BucketTemplates.Where(t => t.GradeLevel is null).ToList();
        if (templates.Exists(t => t.ArchivedOn is null))
        {
            return;
        }

        var name = RequiredText.Normalize(defaultTemplateName, "A default bucket template name", BucketTemplateLayout.MaxNameLength);
        var draft = BucketTemplateLayout.CreateDefault(name)[0];
        subject.BucketTemplates.Add(new BucketTemplate
        {
            Name = draft.Name,
            Weight = draft.Weight,
            SortOrder = templates.Count == 0 ? 1 : templates.Max(t => t.SortOrder) + 1,
        });
    }
}
