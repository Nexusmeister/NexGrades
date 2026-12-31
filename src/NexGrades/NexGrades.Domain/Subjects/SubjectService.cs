using Microsoft.EntityFrameworkCore;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Common;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Time;

namespace NexGrades.Domain.Subjects;

/// <summary>
/// Adds subjects to the catalogue and edits their name, short code and bucket template layout. A subject is not
/// year-scoped.
/// </summary>
/// <param name="contextFactory">Creates the short-lived context that each call opens.</param>
/// <param name="clock">Source of the timestamp when a bucket template is archived.</param>
/// <remarks>
/// The layout rules are in <see cref="BucketTemplateLayout"/>. Templates are never deleted: removing one archives it
/// (<see cref="BucketTemplate.ArchivedOn"/>), and it can be restored. Template edits never touch existing
/// <see cref="GradeBucket"/> snapshots or subject instances; they apply to subject instances created afterwards.
/// </remarks>
public sealed class SubjectService(IDbContextFactory<AppDbContext> contextFactory, IClock clock)
{
    /// <summary>Maximum length of a subject's name, after trimming.</summary>
    public const int MaxNameLength = 50;

    /// <summary>Maximum length of a subject's short code, after trimming.</summary>
    public const int MaxShortCodeLength = 10;

    /// <summary>Adds a subject to the catalogue with its bucket template layout.</summary>
    /// <param name="name">The subject's name.</param>
    /// <param name="shortCode">The subject's short code.</param>
    /// <param name="templates">
    /// The layout in display order; every draft is new (no id) and active. A new subject normally gets
    /// <see cref="BucketTemplateLayout.CreateDefault"/>.
    /// </param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <exception cref="InvariantViolationException">
    /// The name or short code is empty or too long, the layout breaks a <see cref="BucketTemplateLayout"/> rule, or a
    /// draft has an id or is archived.
    /// </exception>
    public Task<Subject> CreateSubjectAsync(
        string name,
        string shortCode,
        IReadOnlyList<BucketTemplateDraft> templates,
        CancellationToken cancellationToken = default) =>
        DomainOperation.RunAsync("SubjectService.CreateSubject", async () =>
        {
            ArgumentNullException.ThrowIfNull(templates);
            var (normalizedName, normalizedShortCode) = Normalize(name, shortCode);
            EnsureValidLayout(templates, subjectId: null);

            foreach (var draft in templates)
            {
                if (draft.Id is { } templateId)
                {
                    throw new InvariantViolationException($"Bucket template {templateId} cannot be part of a new subject.");
                }
            }

            EnsureNewDraftsActive(templates, subjectId: null);

            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var subject = new Subject
            {
                Name = normalizedName,
                ShortCode = normalizedShortCode,
            };
            for (var index = 0; index < templates.Count; index++)
            {
                var draft = templates[index];
                subject.BucketTemplates.Add(new BucketTemplate
                {
                    Name = draft.Name.Trim(),
                    Weight = (draft.IsArchived ? draft.Weight : decimal.Truncate(draft.Weight)),
                    SortOrder = index + 1,
                });
            }

            context.Subjects.Add(subject);
            await context.SaveChangesAsync(cancellationToken);

            return subject;
        });

    /// <summary>
    /// Changes the name, short code and bucket template layout of an existing subject. Stored templates are renamed,
    /// reweighted, reordered, archived or restored in place, and new drafts are added. Existing grade buckets and
    /// subject instances are untouched. A subject is not year-scoped, so no closed-year lock applies; instances in past
    /// years show the new name.
    /// </summary>
    /// <param name="subjectId">The subject to change.</param>
    /// <param name="name">The subject's name.</param>
    /// <param name="shortCode">The subject's short code.</param>
    /// <param name="templates">
    /// The whole layout in display order: every stored template of the subject, archived ones included, plus new
    /// drafts (no id, active). A template is removed by archiving it, never by leaving it out.
    /// </param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <exception cref="InvariantViolationException">
    /// The subject does not exist, the name or short code is empty or too long, the layout breaks a
    /// <see cref="BucketTemplateLayout"/> rule, a draft names a template of another subject or appears twice, a stored
    /// template is missing from the list, a new draft is archived, or a stored template has a parent, because this
    /// version edits flat layouts only.
    /// </exception>
    public Task UpdateSubjectAsync(
        int subjectId,
        string name,
        string shortCode,
        IReadOnlyList<BucketTemplateDraft> templates,
        CancellationToken cancellationToken = default) =>
        DomainOperation.RunAsync("SubjectService.UpdateSubject", async () =>
        {
            ArgumentNullException.ThrowIfNull(templates);
            var (normalizedName, normalizedShortCode) = Normalize(name, shortCode);
            EnsureValidLayout(templates, subjectId);

            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var subject = await context.Subjects
                .Include(s => s.BucketTemplates)
                .FirstOrDefaultAsync(s => s.Id == subjectId, cancellationToken)
                ?? throw new InvariantViolationException($"Subject {subjectId} does not exist.");

            // This save knows only flat layouts and would flatten a nested one. Until the nested editor exists, such
            // a layout can only come from a newer version (decision record 0005, slice S2).
            if (subject.BucketTemplates.Any(t => t.ParentId is not null))
            {
                throw new InvariantViolationException($"Subject {subjectId} has subcategories, which this version cannot edit.");
            }

            var stored = subject.BucketTemplates.ToDictionary(t => t.Id);
            EnsureEveryStoredTemplateListedOnce(stored, templates, subjectId);
            EnsureNewDraftsActive(templates, subjectId);

            subject.Name = normalizedName;
            subject.ShortCode = normalizedShortCode;

            var now = clock.Now;
            for (var index = 0; index < templates.Count; index++)
            {
                var draft = templates[index];
                if (draft.Id is { } templateId)
                {
                    var template = stored[templateId];
                    template.Name = draft.Name.Trim();
                    template.Weight = (draft.IsArchived ? draft.Weight : decimal.Truncate(draft.Weight));
                    template.SortOrder = index + 1;

                    // An already archived template keeps the date it was archived on.
                    if (draft.IsArchived)
                    {
                        template.ArchivedOn ??= now;
                    }
                    else
                    {
                        template.ArchivedOn = null;
                    }
                }
                else
                {
                    subject.BucketTemplates.Add(new BucketTemplate
                    {
                        Name = draft.Name.Trim(),
                        Weight = (draft.IsArchived ? draft.Weight : decimal.Truncate(draft.Weight)),
                        SortOrder = index + 1,
                    });
                }
            }

            await context.SaveChangesAsync(cancellationToken);
        });

    /// <summary>
    /// Reads one subject and its bucket templates for the edit form; <see langword="null"/> when it does not exist.
    /// The templates are in display order, archived ones included. A subject without templates gets the default
    /// layout, which is returned but not stored: it is stored when the subject is next saved.
    /// </summary>
    /// <param name="subjectId">The subject to read.</param>
    /// <param name="defaultTemplateName">
    /// The name of the default template for a subject without templates, in the user's language.
    /// </param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public Task<SubjectDetails?> GetSubjectForEditAsync(
        int subjectId, string defaultTemplateName, CancellationToken cancellationToken = default) =>
        DomainOperation.RunAsync("SubjectService.GetSubjectForEdit", async () =>
        {
            ArgumentNullException.ThrowIfNull(defaultTemplateName);

            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var subject = await context.Subjects
                .AsNoTracking()
                .Include(s => s.BucketTemplates)
                .FirstOrDefaultAsync(s => s.Id == subjectId, cancellationToken);
            if (subject is null)
            {
                return null;
            }

            IReadOnlyList<BucketTemplateDraft> templates = subject.BucketTemplates.Count == 0
                ? BucketTemplateLayout.CreateDefault(defaultTemplateName)
                : [.. subject.BucketTemplates
                    .OrderBy(t => t.SortOrder)
                    .ThenBy(t => t.Id)
                    .Select(t => new BucketTemplateDraft(t.Id, t.Name, t.Weight, t.ArchivedOn is not null))];

            return new SubjectDetails(subject.Id, subject.Name, subject.ShortCode, templates);
        });

    private static (string Name, string ShortCode) Normalize(string name, string shortCode) =>
        (RequiredText.Normalize(name, "A subject's name", MaxNameLength),
         RequiredText.Normalize(shortCode, "A subject's short code", MaxShortCodeLength));

    /// <summary>Throws for the first <see cref="BucketTemplateLayout"/> finding, worded without template names.</summary>
    private static void EnsureValidLayout(IReadOnlyList<BucketTemplateDraft> templates, int? subjectId)
    {
        var issues = BucketTemplateLayout.Validate(templates);
        if (issues.Count > 0)
        {
            throw new InvariantViolationException(BucketTemplateLayout.Describe(issues[0], subjectId));
        }
    }

    /// <summary>
    /// Checks that the drafts with an id are exactly the subject's stored templates, each listed once: a template is
    /// archived, never left out, and a draft cannot take over a template of another subject.
    /// </summary>
    private static void EnsureEveryStoredTemplateListedOnce(
        Dictionary<int, BucketTemplate> stored, IReadOnlyList<BucketTemplateDraft> templates, int subjectId)
    {
        var listed = new HashSet<int>();
        foreach (var draft in templates)
        {
            if (draft.Id is not { } templateId)
            {
                continue;
            }

            if (!stored.ContainsKey(templateId))
            {
                throw new InvariantViolationException(
                    $"Bucket template {templateId} does not belong to subject {subjectId}.");
            }

            if (!listed.Add(templateId))
            {
                throw new InvariantViolationException(
                    $"Bucket template {templateId} of subject {subjectId} is listed more than once.");
            }
        }

        var missing = stored.Keys.Where(id => !listed.Contains(id)).Order().ToList();
        if (missing.Count > 0)
        {
            throw new InvariantViolationException(
                $"Bucket template {missing[0]} of subject {subjectId} is missing; templates are archived, never removed.");
        }
    }

    /// <summary>A template that does not exist yet cannot start out archived.</summary>
    private static void EnsureNewDraftsActive(IReadOnlyList<BucketTemplateDraft> templates, int? subjectId)
    {
        for (var index = 0; index < templates.Count; index++)
        {
            if (templates[index] is { Id: null, IsArchived: true })
            {
                throw new InvariantViolationException(subjectId is { } id
                    ? $"The new bucket template at index {index} of subject {id} cannot be archived."
                    : $"The new bucket template at index {index} of the new subject cannot be archived.");
            }
        }
    }
}
