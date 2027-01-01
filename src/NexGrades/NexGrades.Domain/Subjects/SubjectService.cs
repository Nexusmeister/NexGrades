using Microsoft.EntityFrameworkCore;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Classes;
using NexGrades.Domain.Common;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Grading;
using NexGrades.Domain.Time;

namespace NexGrades.Domain.Subjects;

/// <summary>
/// Adds subjects to the catalogue and edits their name, short code and bucket template layouts. A subject is not
/// year-scoped.
/// </summary>
/// <param name="contextFactory">Creates the short-lived context that each call opens.</param>
/// <param name="clock">Source of the timestamp when a bucket template is archived.</param>
/// <remarks>
/// The layout rules are in <see cref="BucketTemplateLayout"/>. Templates are never deleted: removing one archives it
/// (<see cref="BucketTemplate.ArchivedOn"/>), and it can be restored. Template edits never touch existing
/// <see cref="GradeBucket"/> snapshots or subject instances; they apply to subject instances created afterwards.
/// Templates can be nested (<see cref="BucketTemplate.ParentId"/>); the sort order is the position in the layout, read
/// from top to bottom with a template before its children. Templates have no grades and no school year, so one save
/// stores the whole tree.
/// <para>
/// A subject has a default layout and any number of layouts for a grade level (<see cref="BucketTemplate.GradeLevel"/>),
/// each complete in itself. A level's layout is in use while it has an active template, so it is removed by archiving
/// all of them. A stored template never changes its layout.
/// </para>
/// </remarks>
public sealed class SubjectService(IDbContextFactory<AppDbContext> contextFactory, IClock clock)
{
    /// <summary>Maximum length of a subject's name, after trimming.</summary>
    public const int MaxNameLength = 50;

    /// <summary>Maximum length of a subject's short code, after trimming.</summary>
    public const int MaxShortCodeLength = 10;

    /// <summary>Adds a subject to the catalogue with its bucket template layouts.</summary>
    /// <param name="name">The subject's name.</param>
    /// <param name="shortCode">The subject's short code.</param>
    /// <param name="templates">
    /// The default layout: the top-level templates in display order, each with its subcategories; every draft is new (no
    /// id) and active. A new subject normally gets <see cref="BucketTemplateLayout.CreateDefault"/>.
    /// </param>
    /// <param name="levelLayouts">
    /// The layouts for grade levels, each level once, with new and active drafts only; <see langword="null"/> for none.
    /// </param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <exception cref="InvariantViolationException">
    /// The name or short code is empty or too long, a layout breaks a <see cref="BucketTemplateLayout"/> rule, a draft
    /// has an id or is archived, or a grade level is out of range or listed twice.
    /// </exception>
    public Task<Subject> CreateSubjectAsync(
        string name,
        string shortCode,
        IReadOnlyList<BucketTemplateDraft> templates,
        IReadOnlyList<LevelLayoutDraft>? levelLayouts = null,
        CancellationToken cancellationToken = default) =>
        DomainOperation.RunAsync("SubjectService.CreateSubject", async () =>
        {
            ArgumentNullException.ThrowIfNull(templates);
            var (normalizedName, normalizedShortCode) = Normalize(name, shortCode);
            var layouts = ReadLayouts(templates, levelLayouts, subjectId: null);
            foreach (var layout in layouts)
            {
                foreach (var row in layout.Rows)
                {
                    if (row.Item.Id is { } templateId)
                    {
                        throw new InvariantViolationException($"Bucket template {templateId} cannot be part of a new subject.");
                    }
                }

                EnsureNewDraftsActive(layout, subjectId: null);
            }

            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var subject = new Subject
            {
                Name = normalizedName,
                ShortCode = normalizedShortCode,
            };
            foreach (var layout in layouts)
            {
                Apply(subject, layout, [], clock.Now);
            }

            context.Subjects.Add(subject);
            await context.SaveChangesAsync(cancellationToken);

            return subject;
        });

    /// <summary>
    /// Changes the name, short code and bucket template layouts of an existing subject. Stored templates are renamed,
    /// reweighted, reordered, moved, archived or restored in place, and new drafts are added. Existing grade buckets and
    /// subject instances are untouched. A subject is not year-scoped, so no closed-year lock applies; instances in past
    /// years show the new name.
    /// </summary>
    /// <remarks>
    /// A save that leaves a grade level without an active template removes its layout. It then archives the stored
    /// layout and not the edited one: the level's active templates get <see cref="BucketTemplate.ArchivedOn"/>, and every
    /// other change to that level is ignored and not checked. So the templates marked
    /// <see cref="BucketTemplateDetails.ArchivedWithLayout"/> are the layout that was last saved as valid.
    /// </remarks>
    /// <param name="subjectId">The subject to change.</param>
    /// <param name="name">The subject's name.</param>
    /// <param name="shortCode">The subject's short code.</param>
    /// <param name="templates">
    /// The whole default layout in display order: every stored template of it exactly once, at any depth, archived
    /// ones included, plus new drafts (no id, active). A template is removed by archiving it, never by leaving it out.
    /// </param>
    /// <param name="levelLayouts">
    /// The layouts of all grade levels that have stored templates, and of new ones, each level once and complete like
    /// <paramref name="templates"/>. All templates of a level may be archived. <see langword="null"/> leaves the layouts
    /// of the grade levels as they are.
    /// </param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <exception cref="InvariantViolationException">
    /// The subject does not exist, the name or short code is empty or too long, a layout breaks a
    /// <see cref="BucketTemplateLayout"/> rule, a draft names a template of another subject or layout or appears twice, a
    /// stored template is missing from the lists, a new draft is archived, or a grade level is out of range or listed
    /// twice.
    /// </exception>
    public Task UpdateSubjectAsync(
        int subjectId,
        string name,
        string shortCode,
        IReadOnlyList<BucketTemplateDraft> templates,
        IReadOnlyList<LevelLayoutDraft>? levelLayouts = null,
        CancellationToken cancellationToken = default) =>
        DomainOperation.RunAsync("SubjectService.UpdateSubject", async () =>
        {
            ArgumentNullException.ThrowIfNull(templates);
            var (normalizedName, normalizedShortCode) = Normalize(name, shortCode);
            var layouts = ReadLayouts(templates, levelLayouts, subjectId);

            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var subject = await context.Subjects
                .Include(s => s.BucketTemplates)
                .FirstOrDefaultAsync(s => s.Id == subjectId, cancellationToken)
                ?? throw new InvariantViolationException($"Subject {subjectId} does not exist.");

            var stored = subject.BucketTemplates.ToDictionary(t => t.Id);
            EnsureEveryStoredTemplateListedOnce(stored, layouts, levelLayouts is not null, subjectId);
            foreach (var layout in layouts)
            {
                EnsureNewDraftsActive(layout, subjectId);
            }

            subject.Name = normalizedName;
            subject.ShortCode = normalizedShortCode;
            var now = clock.Now;
            foreach (var layout in layouts)
            {
                if (layout.IsRemoved)
                {
                    ArchiveStoredLayout([.. stored.Values.Where(t => t.GradeLevel == layout.GradeLevel)], now);
                }
                else
                {
                    Apply(subject, layout, stored, now);
                }
            }

            await context.SaveChangesAsync(cancellationToken);
        });

    /// <summary>
    /// Reads one subject and its bucket templates for the edit form; <see langword="null"/> when it does not exist.
    /// The templates are a tree; siblings are in display order, archived ones included. A subject without templates in
    /// its default layout gets <see cref="BucketTemplateLayout.CreateDefault"/>, which is returned but not stored: it is
    /// stored when the subject is next saved. The layouts of grade levels are listed apart, removed ones included.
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

            var defaultLayout = subject.BucketTemplates.Where(t => t.GradeLevel is null).ToList();
            IReadOnlyList<BucketTemplateDetails> templates = defaultLayout.Count == 0
                ? [.. BucketTemplateLayout.CreateDefault(defaultTemplateName)
                    .Select(d => new BucketTemplateDetails(d.Id, d.Name, d.Weight, d.IsArchived))]
                : ToDetails(defaultLayout, removedOn: null);

            var levelLayouts = subject.BucketTemplates
                .Where(t => t.GradeLevel is not null)
                .GroupBy(t => t.GradeLevel!.Value)
                .OrderBy(level => level.Key)
                .Select(level => new LevelLayoutDetails(level.Key, ToDetails([.. level], RemovedOn(level))))
                .ToList();

            return new SubjectDetails(subject.Id, subject.Name, subject.ShortCode, templates, levelLayouts);
        });

    /// <summary>
    /// When the layout of a grade level was removed: the latest time one of its templates was archived, or
    /// <see langword="null"/> while it has an active one.
    /// </summary>
    private static DateTime? RemovedOn(IEnumerable<BucketTemplate> levelTemplates) =>
        levelTemplates.Any(t => t.ArchivedOn is null) ? null : levelTemplates.Max(t => t.ArchivedOn);

    /// <summary>Turns the templates of one layout into a tree of details, in display order.</summary>
    private static List<BucketTemplateDetails> ToDetails(List<BucketTemplate> layout, DateTime? removedOn) =>
        ToDetails(BucketTree.Build(layout, t => t.Id, t => t.ParentId, t => t.SortOrder, t => t.Name), removedOn);

    /// <summary>Turns siblings and everything below them into details, in display order.</summary>
    private static List<BucketTemplateDetails> ToDetails(
        IReadOnlyList<BucketTreeNode<BucketTemplate>> siblings, DateTime? removedOn) =>
        [.. siblings.Select(node => new BucketTemplateDetails(
            node.Item.Id,
            node.Item.Name,
            node.Item.Weight,
            node.Item.ArchivedOn is not null,
            node.Children.Count == 0 ? null : ToDetails(node.Children, removedOn),
            node.Item.ArchivedOn is { } archivedOn && archivedOn == node.Parent?.Item.ArchivedOn,
            removedOn is not null && node.Item.ArchivedOn == removedOn))];

    /// <summary>
    /// Checks the layouts that are stored by themselves, the default one first, and lists their rows from top to bottom.
    /// A grade level whose templates are all archived is removed by the save, so what was typed there is not checked.
    /// </summary>
    private static List<DraftLayout> ReadLayouts(
        IReadOnlyList<BucketTemplateDraft> templates, IReadOnlyList<LevelLayoutDraft>? levelLayouts, int? subjectId)
    {
        EnsureValidLayout(templates, subjectId, gradeLevel: null);
        var layouts = new List<DraftLayout> { new(null, BucketTemplateLayout.Flatten(templates)) };
        var levels = new HashSet<int>();
        foreach (var (gradeLevel, levelTemplates) in levelLayouts ?? [])
        {
            GradeLevels.Validate(gradeLevel);
            if (!levels.Add(gradeLevel))
            {
                throw new InvariantViolationException(
                    $"The bucket templates of {BucketTemplateLayout.DescribeOwner(subjectId, gradeLevel)} are listed more than once.");
            }

            var layout = new DraftLayout(gradeLevel, BucketTemplateLayout.Flatten(levelTemplates));
            if (!layout.IsRemoved)
            {
                EnsureValidLayout(levelTemplates, subjectId, gradeLevel);
            }

            layouts.Add(layout);
        }

        return layouts;
    }

    /// <summary>
    /// Archives what is stored of a grade level's layout and changes nothing else. The time is later than that of every
    /// template archived before, even when the clock was set back, because the latest time marks what belongs to the
    /// removed layout.
    /// </summary>
    private static void ArchiveStoredLayout(List<BucketTemplate> levelTemplates, DateTime now)
    {
        var archivedOn = levelTemplates.Max(t => t.ArchivedOn) is { } latest && latest >= now ? latest.AddTicks(1) : now;
        foreach (var template in levelTemplates.Where(t => t.ArchivedOn is null))
        {
            template.ArchivedOn = archivedOn;
        }
    }

    /// <summary>
    /// Writes the rows of <paramref name="layout"/> onto the templates of <paramref name="subject"/>: the position becomes the sort
    /// order, and each template gets its parent through the navigation, so that a new parent needs no id yet. All
    /// templates archived here get the same time, which is how a restore knows what belongs together.
    /// </summary>
    private static void Apply(
        Subject subject,
        DraftLayout layout,
        Dictionary<int, BucketTemplate> stored,
        DateTime now)
    {
        var rows = layout.Rows;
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
                template = new BucketTemplate { Name = string.Empty, GradeLevel = layout.GradeLevel };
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
    private static void EnsureValidLayout(IReadOnlyList<BucketTemplateDraft> templates, int? subjectId, int? gradeLevel)
    {
        var issues = BucketTemplateLayout.Validate(templates);
        if (issues.Count > 0)
        {
            throw new InvariantViolationException(BucketTemplateLayout.Describe(issues[0], subjectId, gradeLevel));
        }
    }

    /// <summary>
    /// Checks that the drafts with an id are exactly the subject's stored templates, each listed once and in its own
    /// layout: a template is archived, never left out, and a draft cannot take over a template of another subject.
    /// Without <paramref name="withLevels"/> only the default layout is saved, so only its templates are listed.
    /// </summary>
    private static void EnsureEveryStoredTemplateListedOnce(
        Dictionary<int, BucketTemplate> stored, List<DraftLayout> layouts, bool withLevels, int subjectId)
    {
        var listed = new HashSet<int>();
        foreach (var layout in layouts)
        {
            foreach (var row in layout.Rows)
            {
                if (row.Item.Id is not { } templateId)
                {
                    continue;
                }

                if (!stored.TryGetValue(templateId, out var template))
                {
                    throw new InvariantViolationException(
                        $"Bucket template {templateId} does not belong to subject {subjectId}.");
                }

                if (template.GradeLevel != layout.GradeLevel)
                {
                    throw new InvariantViolationException(
                        $"Bucket template {templateId} of subject {subjectId} cannot move to the layout of another grade level.");
                }

                if (!listed.Add(templateId))
                {
                    throw new InvariantViolationException(
                        $"Bucket template {templateId} of subject {subjectId} is listed more than once.");
                }
            }
        }

        var missing = stored.Values
            .Where(t => (withLevels || t.GradeLevel is null) && !listed.Contains(t.Id))
            .Select(t => t.Id)
            .Order()
            .ToList();
        if (missing.Count > 0)
        {
            throw new InvariantViolationException(
                $"Bucket template {missing[0]} of subject {subjectId} is missing; templates are archived, never removed.");
        }
    }

    /// <summary>A template that does not exist yet cannot start out archived.</summary>
    private static void EnsureNewDraftsActive(DraftLayout layout, int? subjectId)
    {
        for (var index = 0; index < layout.Rows.Count; index++)
        {
            if (layout.Rows[index].Item is { Id: null, IsArchived: true })
            {
                throw new InvariantViolationException(
                    $"The new bucket template at index {index} of {BucketTemplateLayout.DescribeOwner(subjectId, layout.GradeLevel)} cannot be archived.");
            }
        }
    }

    /// <summary>One layout as it is saved: the rows from top to bottom, a template before its children.</summary>
    /// <param name="GradeLevel">The grade level, or <see langword="null"/> for the default layout.</param>
    /// <param name="Rows">The rows; the index plus one becomes the sort order.</param>
    private sealed record DraftLayout(int? GradeLevel, List<BucketLayoutRow<BucketTemplateDraft>> Rows)
    {
        /// <summary>True when the save leaves the grade level without an active template. The default layout always keeps one.</summary>
        public bool IsRemoved => GradeLevel is not null && Rows.TrueForAll(row => row.Item.IsArchived);
    }
}
