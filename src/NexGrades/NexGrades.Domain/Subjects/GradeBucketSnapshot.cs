using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Common;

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
    /// Adds one bucket to <paramref name="subjectInstanceId"/> per active template of <paramref name="subject"/>, in sort
    /// order (then id), with the template's name, weight and sort order. Archived templates are skipped, and a subject
    /// without active templates gets no buckets.
    /// </summary>
    /// <param name="context">The context of the caller's unit of work; the buckets are added, not saved.</param>
    /// <param name="subjectInstanceId">The stored subject instance that receives the buckets.</param>
    /// <param name="subject">The subject with its <see cref="Subject.BucketTemplates"/> loaded.</param>
    public static void AddBuckets(AppDbContext context, int subjectInstanceId, Subject subject)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(subject);

        foreach (var template in subject.BucketTemplates
            .Where(t => t.ArchivedOn is null)
            .OrderBy(t => t.SortOrder)
            .ThenBy(t => t.Id))
        {
            context.GradeBuckets.Add(new GradeBucket
            {
                SubjectInstanceId = subjectInstanceId,
                Name = template.Name,
                Weight = template.Weight,
                SortOrder = template.SortOrder,
            });
        }
    }
}
