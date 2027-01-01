using Microsoft.EntityFrameworkCore;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Classes;
using NexGrades.Domain.Common;
using NexGrades.Domain.Exceptions;
using NexGrades.Domain.Time;

namespace NexGrades.Domain.Subjects;

/// <summary>
/// Assigns catalogue subjects to classes and unassigns them. It lists the subjects of a class for the class page and
/// the classes of a subject for the subject pages. Subjects change only in an Active class instance of the Active
/// school year. Assigning creates a <see cref="SubjectInstance"/> with <see cref="GradeBucket"/> snapshots of the
/// subject's active templates for the class's grade level (<see cref="GradeLevels"/>); unassigning hides it (<see cref="SubjectInstance.UnassignedOn"/>), and assigning the
/// subject again restores the same row.
/// </summary>
/// <param name="contextFactory">Creates the short-lived context that each call opens.</param>
/// <param name="clock">Source of the timestamp that unassigning records.</param>
/// <remarks>
/// Nothing is deleted. A subject instance can be unassigned only while it has no grades, no assessments (voided ones
/// included) and no final grade rows, so hiding it never hides a record. Each subject is assigned at most once per class
/// instance, which the unique index on (class instance, subject) also enforces.
/// </remarks>
public sealed class SubjectAssignmentService(IDbContextFactory<AppDbContext> contextFactory, IClock clock)
{
    /// <summary>
    /// Assigns <paramref name="subjectIds"/> to <paramref name="classInstanceId"/> in one transaction: all of them, or,
    /// when one is refused, none.
    /// </summary>
    /// <param name="classInstanceId">An Active class instance of the Active school year.</param>
    /// <param name="subjectIds">The subjects to assign, each listed once.</param>
    /// <param name="defaultTemplateName">
    /// The name of the template added to a subject that needs its default layout and has no active template in it,
    /// in the user's language; see
    /// <see cref="BucketTemplateLayout.CreateDefault"/>.
    /// </param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>The assigned subject instances, in the order of <paramref name="subjectIds"/>.</returns>
    /// <exception cref="InvariantViolationException">
    /// The list is empty or names a subject twice, the default template name is empty or too long, the class instance or
    /// a subject does not exist, the class instance is not Active or its school year is not Active, or a subject is
    /// already assigned to the class instance.
    /// </exception>
    public Task<IReadOnlyList<SubjectInstance>> AssignSubjectsAsync(
        int classInstanceId,
        IReadOnlyList<int> subjectIds,
        string defaultTemplateName,
        CancellationToken cancellationToken = default) =>
        DomainOperation.RunAsync("SubjectAssignmentService.AssignSubjects", async () =>
        {
            ArgumentNullException.ThrowIfNull(subjectIds);
            var name = NormalizeDefaultTemplateName(defaultTemplateName);
            EnsureListedOnce(subjectIds, "subject", "Subject");

            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            return await AssignCoreAsync(
                context, [.. subjectIds.Select(subjectId => (classInstanceId, subjectId))], name, cancellationToken);
        });

    /// <summary>
    /// Assigns <paramref name="subjectId"/> to every class instance in <paramref name="classInstanceIds"/> in one
    /// transaction: all of them, or, when one is refused, none.
    /// </summary>
    /// <param name="subjectId">The subject to assign.</param>
    /// <param name="classInstanceIds">Active class instances of the Active school year, each listed once.</param>
    /// <param name="defaultTemplateName">
    /// The name of the template added when the subject needs its default layout and has no active template in it,
    /// in the user's language; see
    /// <see cref="BucketTemplateLayout.CreateDefault"/>.
    /// </param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>The assigned subject instances, in the order of <paramref name="classInstanceIds"/>.</returns>
    /// <exception cref="InvariantViolationException">
    /// The list is empty or names a class instance twice, the default template name is empty or too long, the subject or
    /// a class instance does not exist, a class instance is not Active or its school year is not Active, or the subject
    /// is already assigned to one of the class instances.
    /// </exception>
    public Task<IReadOnlyList<SubjectInstance>> AssignSubjectToClassesAsync(
        int subjectId,
        IReadOnlyList<int> classInstanceIds,
        string defaultTemplateName,
        CancellationToken cancellationToken = default) =>
        DomainOperation.RunAsync("SubjectAssignmentService.AssignSubjectToClasses", async () =>
        {
            ArgumentNullException.ThrowIfNull(classInstanceIds);
            var name = NormalizeDefaultTemplateName(defaultTemplateName);
            EnsureListedOnce(classInstanceIds, "class instance", "Class instance");

            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            return await AssignCoreAsync(
                context, [.. classInstanceIds.Select(classInstanceId => (classInstanceId, subjectId))], name, cancellationToken);
        });

    /// <summary>
    /// Unassigns a subject from its class: the subject instance is hidden everywhere from now on, and its buckets and
    /// participation overrides are kept, so assigning the subject again brings it back as it was.
    /// </summary>
    /// <param name="subjectInstanceId">The subject instance to unassign.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <exception cref="InvariantViolationException">
    /// The subject instance does not exist or is already unassigned, its class instance is not Active or its school year
    /// is not Active, or it has grades, assessments (voided ones included) or final grade rows (a cleared override
    /// included).
    /// </exception>
    public Task UnassignSubjectAsync(int subjectInstanceId, CancellationToken cancellationToken = default) =>
        DomainOperation.RunAsync("SubjectAssignmentService.UnassignSubject", async () =>
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

            var subjectInstance = await context.SubjectInstances
                .Include(si => si.ClassInstance).ThenInclude(ci => ci.SchoolYear)
                .FirstOrDefaultAsync(si => si.Id == subjectInstanceId, cancellationToken)
                ?? throw new InvariantViolationException($"Subject instance {subjectInstanceId} does not exist.");

            if (subjectInstance.UnassignedOn is not null)
            {
                throw new InvariantViolationException($"Subject instance {subjectInstanceId} is already unassigned.");
            }

            EnsureSubjectsChangeable(subjectInstance.ClassInstance, "unassigned");

            var hasGradeRecords = await WithGradeRecords(
                    context, context.SubjectInstances.AsNoTracking().Where(si => si.Id == subjectInstanceId))
                .AnyAsync(cancellationToken);
            if (hasGradeRecords)
            {
                throw new InvariantViolationException(
                    $"Subject instance {subjectInstanceId} has grades, assessments or final grades and cannot be unassigned.");
            }

            subjectInstance.UnassignedOn = clock.Now;
            await context.SaveChangesAsync(cancellationToken);
        });

    /// <summary>
    /// Reads the subjects of one class instance for the class page: the assigned ones with whether each can be
    /// unassigned, and the catalogue subjects that can still be assigned. Read-only, so it also works on closed years.
    /// </summary>
    /// <param name="classInstanceId">The class instance.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="InvariantViolationException">The class instance does not exist.</exception>
    public Task<ClassSubjectOverview> GetClassSubjectsAsync(int classInstanceId, CancellationToken cancellationToken = default) =>
        DomainOperation.RunAsync("SubjectAssignmentService.GetClassSubjects", async () =>
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

            var classInstance = await context.ClassInstances.AsNoTracking()
                .Where(ci => ci.Id == classInstanceId)
                .Select(ci => new { ci.Status, ci.Name, ci.GradeLevelOverride, YearStatus = ci.SchoolYear.Status })
                .FirstOrDefaultAsync(cancellationToken)
                ?? throw new InvariantViolationException($"Class instance {classInstanceId} does not exist.");
            var canChangeSubjects = classInstance.Status == ClassInstanceStatus.Active
                && classInstance.YearStatus == SchoolYearStatus.Active;

            var assignedQuery = context.SubjectInstances.AsNoTracking()
                .Where(si => si.ClassInstanceId == classInstanceId && si.UnassignedOn == null);
            var assignedRows = await assignedQuery
                .Select(si => new { si.Id, si.SubjectId, si.Subject.Name })
                .ToListAsync(cancellationToken);
            var withGradeRecords = canChangeSubjects
                ? (await WithGradeRecords(context, assignedQuery).ToListAsync(cancellationToken)).ToHashSet()
                : [];

            var assigned = assignedRows
                .Select(si => new ClassSubject(si.Id, si.SubjectId, si.Name, canChangeSubjects && !withGradeRecords.Contains(si.Id)))
                .OrderBy(s => s.SubjectName, StringComparer.CurrentCulture)
                .ThenBy(s => s.SubjectInstanceId)
                .ToList();

            var assignedSubjectIds = assignedRows.Select(si => si.SubjectId).ToHashSet();
            var levelUnknown = GradeLevels.Resolve(classInstance.GradeLevelOverride, classInstance.Name) is null;

            // An unassigned subject that comes back keeps its categories, so no layout is chosen for it.
            var keptSubjectIds = levelUnknown
                ? (await context.SubjectInstances.AsNoTracking()
                    .Where(si => si.ClassInstanceId == classInstanceId && si.GradeBuckets.Count != 0)
                    .Select(si => si.SubjectId)
                    .ToListAsync(cancellationToken)).ToHashSet()
                : [];
            var assignable = (await context.Subjects.AsNoTracking()
                    .Select(s => new
                    {
                        s.Id,
                        s.Name,
                        s.ShortCode,
                        HasLevelLayout = s.BucketTemplates.Any(t => t.GradeLevel != null && t.ArchivedOn == null),
                    })
                    .ToListAsync(cancellationToken))
                .Select(s => new AssignableSubject(
                    s.Id, s.Name, s.ShortCode, s.HasLevelLayout, levelUnknown && s.HasLevelLayout && !keptSubjectIds.Contains(s.Id)))
                .Where(s => !assignedSubjectIds.Contains(s.SubjectId))
                .OrderBy(s => s.Name, StringComparer.CurrentCulture)
                .ThenBy(s => s.SubjectId)
                .ToList();

            return new ClassSubjectOverview(classInstanceId, canChangeSubjects, assigned, assignable);
        });

    /// <summary>
    /// Reads the classes <paramref name="subjectId"/> can be assigned to in bulk: the Active class instances of the
    /// Active school year, each with whether the subject is already assigned to it. Read-only.
    /// </summary>
    /// <param name="subjectId">The catalogue subject.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="InvariantViolationException">The subject does not exist.</exception>
    public Task<SubjectClassChoices> GetClassesForSubjectAsync(int subjectId, CancellationToken cancellationToken = default) =>
        DomainOperation.RunAsync("SubjectAssignmentService.GetClassesForSubject", async () =>
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

            if (!await context.Subjects.AsNoTracking().AnyAsync(s => s.Id == subjectId, cancellationToken))
            {
                throw new InvariantViolationException($"Subject {subjectId} does not exist.");
            }

            var hasActiveYear = await context.SchoolYears.AsNoTracking()
                .AnyAsync(y => y.Status == SchoolYearStatus.Active, cancellationToken);
            if (!hasActiveYear)
            {
                return new SubjectClassChoices(false, []);
            }

            // A layout of a grade level is in use while it has an active template.
            var hasLevelLayout = await context.BucketTemplates.AsNoTracking()
                .AnyAsync(t => t.SubjectId == subjectId && t.GradeLevel != null && t.ArchivedOn == null, cancellationToken);
            var rows = await context.ClassInstances.AsNoTracking()
                .Where(ci => ci.Status == ClassInstanceStatus.Active && ci.SchoolYear.Status == SchoolYearStatus.Active)
                .Select(ci => new
                {
                    ci.Id,
                    ci.Name,
                    ci.GradeLevelOverride,
                    IsAssigned = ci.SubjectInstances.Any(si => si.SubjectId == subjectId && si.UnassignedOn == null),
                    KeepsCategories = ci.SubjectInstances.Any(si => si.SubjectId == subjectId && si.GradeBuckets.Count != 0),
                })
                .ToListAsync(cancellationToken);

            var classes = rows
                .Select(r => new ClassChoice(
                    r.Id,
                    r.Name,
                    r.IsAssigned,
                    hasLevelLayout && !r.KeepsCategories && GradeLevels.Resolve(r.GradeLevelOverride, r.Name) is null))
                .OrderBy(c => c.Name, StringComparer.CurrentCulture)
                .ThenBy(c => c.ClassInstanceId)
                .ToList();
            return new SubjectClassChoices(true, classes);
        });

    /// <summary>
    /// Assigns every (class instance, subject) pair on <paramref name="context"/> in one transaction. Ids are checked in
    /// phases, each in list order: first the class instances (missing, not Active, school year not Active), then that
    /// the subjects exist, then that no pair is already assigned; the first refusal found names the error. New and
    /// restored instances without buckets get a snapshot of the layout for the grade level of their own class. The default
    /// template that this may add to a subject rolls back with everything else when a later step throws.
    /// </summary>
    private static async Task<IReadOnlyList<SubjectInstance>> AssignCoreAsync(
        AppDbContext context,
        IReadOnlyList<(int ClassInstanceId, int SubjectId)> pairs,
        string defaultTemplateName,
        CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var classInstanceIds = pairs.Select(p => p.ClassInstanceId).Distinct().ToList();
        var gradeLevels = await ReadGradeLevelsOfChangeableClassesAsync(context, classInstanceIds, cancellationToken);

        var subjectIds = pairs.Select(p => p.SubjectId).Distinct().ToList();
        var subjects = await LoadSubjectsAsync(context, subjectIds, cancellationToken);

        // Unassigned instances are included: assigning such a subject again restores the row.
        var existing = (await context.SubjectInstances
                .Include(si => si.GradeBuckets)
                .Where(si => classInstanceIds.Contains(si.ClassInstanceId) && subjectIds.Contains(si.SubjectId))
                .ToListAsync(cancellationToken))
            .ToDictionary(si => (si.ClassInstanceId, si.SubjectId));

        var assigned = new List<SubjectInstance>();
        var needSnapshot = new List<SubjectInstance>();
        foreach (var (classInstanceId, subjectId) in pairs)
        {
            if (existing.TryGetValue((classInstanceId, subjectId), out var subjectInstance))
            {
                Restore(subjectInstance);
            }
            else
            {
                subjectInstance = new SubjectInstance { ClassInstanceId = classInstanceId, SubjectId = subjectId };
                context.SubjectInstances.Add(subjectInstance);
            }

            // A restored instance keeps its snapshot; it gets one only if it never had any.
            if (subjectInstance.GradeBuckets.Count == 0)
            {
                needSnapshot.Add(subjectInstance);
            }

            assigned.Add(subjectInstance);
        }

        // Saved now so the new instances have real ids before the buckets refer to them.
        await context.SaveChangesAsync(cancellationToken);

        foreach (var subjectInstance in needSnapshot)
        {
            var subject = subjects[subjectInstance.SubjectId];
            GradeBucketSnapshot.AddBuckets(
                context, subjectInstance.Id, subject, gradeLevels[subjectInstance.ClassInstanceId], defaultTemplateName);
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return assigned;
    }

    /// <summary>
    /// Checks, in list order, that every class instance exists and its subjects can be changed, and returns the grade
    /// level of each, <see langword="null"/> when it is unknown.
    /// </summary>
    private static async Task<Dictionary<int, int?>> ReadGradeLevelsOfChangeableClassesAsync(
        AppDbContext context, IReadOnlyList<int> classInstanceIds, CancellationToken cancellationToken)
    {
        var classInstances = await context.ClassInstances.AsNoTracking()
            .Include(ci => ci.SchoolYear)
            .Where(ci => classInstanceIds.Contains(ci.Id))
            .ToDictionaryAsync(ci => ci.Id, cancellationToken);
        foreach (var classInstanceId in classInstanceIds)
        {
            var classInstance = classInstances.GetValueOrDefault(classInstanceId)
                ?? throw new InvariantViolationException($"Class instance {classInstanceId} does not exist.");
            EnsureSubjectsChangeable(classInstance, "assigned");
        }

        return classInstances.ToDictionary(
            pair => pair.Key, pair => GradeLevels.Resolve(pair.Value.GradeLevelOverride, pair.Value.Name));
    }

    /// <summary>Loads the subjects, tracked and with their templates, and checks in list order that each exists.</summary>
    private static async Task<Dictionary<int, Subject>> LoadSubjectsAsync(
        AppDbContext context, IReadOnlyList<int> subjectIds, CancellationToken cancellationToken)
    {
        var subjects = await context.Subjects
            .Include(s => s.BucketTemplates)
            .Where(s => subjectIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, cancellationToken);
        foreach (var subjectId in subjectIds)
        {
            if (!subjects.ContainsKey(subjectId))
            {
                throw new InvariantViolationException($"Subject {subjectId} does not exist.");
            }
        }

        return subjects;
    }

    /// <summary>Restores an unassigned subject instance; one that is still assigned cannot be assigned again.</summary>
    private static void Restore(SubjectInstance subjectInstance)
    {
        if (subjectInstance.UnassignedOn is null)
        {
            throw new InvariantViolationException(
                $"Subject {subjectInstance.SubjectId} is already assigned to class instance {subjectInstance.ClassInstanceId} (subject instance {subjectInstance.Id}).");
        }

        subjectInstance.UnassignedOn = null;
    }

    /// <summary>
    /// The subject instances of <paramref name="candidates"/> that have a grade, an assessment (voided ones included) or
    /// a final grade row (a cleared override included). The one definition of "has grade records": such an instance
    /// cannot be unassigned, because hiding it would hide those records.
    /// </summary>
    private static IQueryable<int> WithGradeRecords(AppDbContext context, IQueryable<SubjectInstance> candidates) =>
        candidates
            .Where(si => context.Grades.Any(g => g.GradeBucket.SubjectInstanceId == si.Id)
                || context.Assessments.Any(a => a.GradeBucket.SubjectInstanceId == si.Id)
                || context.FinalGrades.Any(f => f.SubjectInstanceId == si.Id))
            .Select(si => si.Id);

    /// <summary>
    /// Subjects change only in an Active class instance of the Active school year. <paramref name="classInstance"/>
    /// must have its school year loaded; <paramref name="action"/> ("assigned" or "unassigned") words the message.
    /// </summary>
    private static void EnsureSubjectsChangeable(ClassInstance classInstance, string action)
    {
        if (classInstance.Status != ClassInstanceStatus.Active)
        {
            throw new InvariantViolationException(
                $"Class instance {classInstance.Id} is not Active (current status: {classInstance.Status}).");
        }

        if (classInstance.SchoolYear.Status != SchoolYearStatus.Active)
        {
            throw new InvariantViolationException(
                $"Class instance {classInstance.Id} is in school year {classInstance.SchoolYearId}, which is {classInstance.SchoolYear.Status}; subjects can only be {action} in the Active year.");
        }
    }

    private static string NormalizeDefaultTemplateName(string defaultTemplateName) =>
        RequiredText.Normalize(defaultTemplateName, "A default bucket template name", BucketTemplateLayout.MaxNameLength);

    /// <summary>Requires a non-empty list in which every id appears once.</summary>
    /// <param name="ids">The ids to check.</param>
    /// <param name="what">Names the ids in the empty-list message, e.g. "subject".</param>
    /// <param name="whatCapitalized">Starts the duplicate message, e.g. "Subject".</param>
    private static void EnsureListedOnce(IReadOnlyList<int> ids, string what, string whatCapitalized)
    {
        if (ids.Count == 0)
        {
            throw new InvariantViolationException($"At least one {what} must be listed.");
        }

        var seen = new HashSet<int>();
        foreach (var id in ids)
        {
            if (!seen.Add(id))
            {
                throw new InvariantViolationException($"{whatCapitalized} {id} is listed more than once.");
            }
        }
    }
}
