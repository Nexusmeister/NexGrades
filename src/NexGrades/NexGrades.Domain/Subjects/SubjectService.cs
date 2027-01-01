using Microsoft.EntityFrameworkCore;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Common;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Grading;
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
/// Templates can be nested (<see cref="BucketTemplate.ParentId"/>); the sort order is the position in the whole layout,
/// read from top to bottom with a template before its children. Templates have no grades and no school year, so one
/// save stores the whole tree.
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
    /// The top-level templates in display order, each with its subcategories; every draft is new (no id) and active. A new subject normally gets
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

            var rows = BucketTemplateLayout.Flatten(templates);
            foreach (var row in rows)
            {
                if (row.Item.Id is { } templateId)
                {
                    throw new InvariantViolationException($"Bucket template {templateId} cannot be part of a new subject.");
                }
            }

            EnsureNewDraftsActive(rows, subjectId: null);

            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var subject = new Subject
            {
                Name = normalizedName,
                ShortCode = normalizedShortCode,
            };
            Apply(subject, rows, [], clock.Now);

            context.Subjects.Add(subject);
            await context.SaveChangesAsync(cancellationToken);

            return subject;
        });

    /// <summary>
    /// Changes the name, short code and bucket template layout of an existing subject. Stored templates are renamed,
    /// reweighted, reordered, moved, archived or restored in place, and new drafts are added. Existing grade buckets and
    /// subject instances are untouched. A subject is not year-scoped, so no closed-year lock applies; instances in past
    /// years show the new name.
    /// </summary>
    /// <param name="subjectId">The subject to change.</param>
    /// <param name="name">The subject's name.</param>
    /// <param name="shortCode">The subject's short code.</param>
    /// <param name="templates">
    /// The whole layout in display order: every stored template of the subject exactly once, at any level, archived
    /// ones included, plus new drafts (no id, active). A template is removed by archiving it, never by leaving it out.
    /// </param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <exception cref="InvariantViolationException">
    /// The subject does not exist, the name or short code is empty or too long, the layout breaks a
    /// <see cref="BucketTemplateLayout"/> rule, a draft names a template of another subject or appears twice, a stored
    /// template is missing from the list, or a new draft is archived.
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

            var rows = BucketTemplateLayout.Flatten(templates);
            var stored = subject.BucketTemplates.ToDictionary(t => t.Id);
            EnsureEveryStoredTemplateListedOnce(stored, rows, subjectId);
            EnsureNewDraftsActive(rows, subjectId);

            subject.Name = normalizedName;
            subject.ShortCode = normalizedShortCode;
            Apply(subject, rows, stored, clock.Now);

            await context.SaveChangesAsync(cancellationToken);
        });

    /// <summary>
    /// Reads one subject and its bucket templates for the edit form; <see langword="null"/> when it does not exist.
    /// The templates are a tree; siblings are in display order, archived ones included. A subject without templates gets the default
    /// layout, which is returned but not stored: it is stored when the subject is next saved.
    /// </summary>
    /// <param name="subjectId">The subject to read.</param>
    /// <param name="defaultTemplateName">
    /// The name of the default template for a subject without templates, in the user's language.
    /// </param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="InvariantViolationException">The parents of the templates form a cycle.</exception>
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

            IReadOnlyList<BucketTemplateDetails> templates = subject.BucketTemplates.Count == 0
                ? [.. BucketTemplateLayout.CreateDefault(defaultTemplateName)
                    .Select(d => new BucketTemplateDetails(d.Id, d.Name, d.Weight, d.IsArchived))]
                : ToDetails(BucketTree.Build(subject.BucketTemplates, t => t.Id, t => t.ParentId, t => t.SortOrder, t => t.Name));

            return new SubjectDetails(subject.Id, subject.Name, subject.ShortCode, templates);
        });

    /// <summary>Turns siblings and everything below them into details, in display order.</summary>
    private static List<BucketTemplateDetails> ToDetails(IReadOnlyList<BucketTreeNode<BucketTemplate>> siblings) =>
        [.. siblings.Select(node => new BucketTemplateDetails(
            node.Item.Id,
            node.Item.Name,
            node.Item.Weight,
            node.Item.ArchivedOn is not null,
            node.Children.Count == 0 ? null : ToDetails(node.Children),
            node.Item.ArchivedOn is { } archivedOn && archivedOn == node.Parent?.Item.ArchivedOn))];

    /// <summary>
    /// Writes <paramref name="rows"/> onto the templates of <paramref name="subject"/>: the position becomes the sort
    /// order, and each template gets its parent through the navigation, so that a new parent needs no id yet. All
    /// templates archived here get the same time, which is how a restore knows what belongs together.
    /// </summary>
    private static void Apply(
        Subject subject,
        List<BucketLayoutRow<BucketTemplateDraft>> rows,
        Dictionary<int, BucketTemplate> stored,
        DateTime now)
    {
        var saved = new BucketTemplate[rows.Count];
        for (var position = 0; position < rows.Count; position++)
        {
            var (draft, parentPosition, _) = rows[position];
            BucketTemplate template;
            if (draft.Id is { } templateId)
            {
                template = stored[templateId];
            }
            else
            {
                template = new BucketTemplate { Name = string.Empty };
                subject.BucketTemplates.Add(template);
            }

            saved[position] = template;
            template.Name = draft.Name.Trim();
            template.Weight = draft.IsArchived ? draft.Weight : decimal.Truncate(draft.Weight);
            template.SortOrder = position + 1;
            if (parentPosition is { } parent)
            {
                template.Parent = saved[parent];
            }
            else
            {
                template.Parent = null;
                template.ParentId = null;
            }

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
    }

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
        Dictionary<int, BucketTemplate> stored, List<BucketLayoutRow<BucketTemplateDraft>> rows, int subjectId)
    {
        var listed = new HashSet<int>();
        foreach (var row in rows)
        {
            if (row.Item.Id is not { } templateId)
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
    private static void EnsureNewDraftsActive(List<BucketLayoutRow<BucketTemplateDraft>> rows, int? subjectId)
    {
        for (var index = 0; index < rows.Count; index++)
        {
            if (rows[index].Item is { Id: null, IsArchived: true })
            {
                throw new InvariantViolationException(subjectId is { } id
                    ? $"The new bucket template at index {index} of subject {id} cannot be archived."
                    : $"The new bucket template at index {index} of the new subject cannot be archived.");
            }
        }
    }
}
