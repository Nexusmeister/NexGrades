using Microsoft.EntityFrameworkCore;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Auditing;
using NexGrades.Domain.Common;
using NexGrades.Domain.Exceptions;

namespace NexGrades.Domain.Classes;

/// <summary>
/// Creates and renames classes and sets their grade level. A brand-new class starts its own cohort in the Active school year.
/// </summary>
/// <param name="contextFactory">Creates the short-lived context that each call opens.</param>
/// <remarks>
/// Writes to closed years are rejected and audited by <see cref="ClosedYearAuditInterceptor"/>; this service
/// only adds the class-specific rules.
/// </remarks>
public sealed class ClassService(IDbContextFactory<AppDbContext> contextFactory)
{
    /// <summary>
    /// Longest class name, after trimming, that a new or changed name may have. It is not a schema limit: a longer
    /// name that already exists (for example from a rollover) stays valid and can be saved unchanged.
    /// </summary>
    public const int MaxNameLength = 20;

    /// <summary>
    /// Tells whether the Active school year has at least one Active class. A student can only be enrolled into such
    /// a class, so the students overview checks this before it opens the add-student form.
    /// </summary>
    /// <remarks>
    /// The student form and the student service use the same predicate (Active class in the Active year) to decide
    /// which classes a student can join.
    /// </remarks>
    public async Task<bool> HasActiveClassInActiveYearAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        return await db.ClassInstances
            .AsNoTracking()
            .AnyAsync(
                ci => ci.SchoolYear.Status == SchoolYearStatus.Active && ci.Status == ClassInstanceStatus.Active,
                cancellationToken);
    }

    /// <summary>
    /// Creates a <see cref="ClassGroup"/> and its first <see cref="ClassInstance"/> in the Active school year,
    /// both named <paramref name="name"/>, in one transaction. A new class is its own cohort, as opposed to one
    /// rolled forward from a prior year.
    /// </summary>
    /// <exception cref="InvariantViolationException">
    /// The name is empty or longer than <see cref="MaxNameLength"/>, or there is not exactly one Active school year.
    /// </exception>
    public Task<ClassInstance> CreateClassAsync(string name, CancellationToken cancellationToken = default) =>
        DomainOperation.RunAsync("ClassService.CreateClass", async () =>
        {
            var normalizedName = RequiredText.Normalize(name, "A class name", MaxNameLength);

            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

            var activeYearIds = await context.SchoolYears
                .AsNoTracking()
                .Where(sy => sy.Status == SchoolYearStatus.Active)
                .OrderBy(sy => sy.Id)
                .Select(sy => sy.Id)
                .Take(2)
                .ToListAsync(cancellationToken);

            if (activeYearIds.Count == 0)
            {
                throw new InvariantViolationException("There is no Active school year to create a class in.");
            }

            if (activeYearIds.Count > 1)
            {
                throw new InvariantViolationException(
                    $"School years {activeYearIds[0]} and {activeYearIds[1]} are both Active; " +
                    "a class can only be created when exactly one school year is Active.");
            }

            var yearId = activeYearIds[0];
            var classGroup = new ClassGroup
            {
                CohortLabel = normalizedName,
                FoundedInSchoolYearId = yearId,
            };
            var classInstance = new ClassInstance
            {
                ClassGroup = classGroup,
                SchoolYearId = yearId,
                Name = normalizedName,
            };
            context.ClassGroups.Add(classGroup);
            context.ClassInstances.Add(classInstance);

            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return classInstance;
        });

    /// <summary>
    /// Reads the status of a class instance and, for a rolled-forward one, the name of its successor, so the class page
    /// can explain why the name is read-only. The successor is the instance of the same cohort in the earliest later
    /// school year.
    /// </summary>
    /// <exception cref="InvariantViolationException">The class does not exist.</exception>
    public Task<ClassRenameState> GetRenameStateAsync(int classInstanceId, CancellationToken cancellationToken = default) =>
        DomainOperation.RunAsync("ClassService.GetRenameState", async () =>
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var classInstance = await context.ClassInstances
                .AsNoTracking()
                .Where(ci => ci.Id == classInstanceId)
                .Select(ci => new { ci.Status, ci.ClassGroupId, ci.SchoolYear.StartDate })
                .FirstOrDefaultAsync(cancellationToken)
                ?? throw new InvariantViolationException($"Class instance {classInstanceId} does not exist.");

            if (classInstance.Status != ClassInstanceStatus.RolledForward)
            {
                return new ClassRenameState(classInstance.Status, null);
            }

            var successorName = await context.ClassInstances
                .AsNoTracking()
                .Where(ci => ci.ClassGroupId == classInstance.ClassGroupId && ci.SchoolYear.StartDate > classInstance.StartDate)
                .OrderBy(ci => ci.SchoolYear.StartDate).ThenBy(ci => ci.Id)
                .Select(ci => ci.Name)
                .FirstOrDefaultAsync(cancellationToken);

            return new ClassRenameState(classInstance.Status, successorName);
        });

    /// <summary>
    /// Renames an Active class instance. The cohort label of its <see cref="ClassGroup"/> is left alone. Saving
    /// the same name is a no-op, even if that name is longer than <see cref="MaxNameLength"/>.
    /// </summary>
    /// <exception cref="InvariantViolationException">
    /// The name is empty, the class does not exist, or the name changes and is longer than <see cref="MaxNameLength"/>.
    /// </exception>
    /// <exception cref="ClassNotRenamableException">The class is no longer Active (rolled forward or archived).</exception>
    /// <exception cref="ClosedYearException">The class's school year is closed and not unlocked.</exception>
    public Task RenameClassAsync(int classInstanceId, string newName, CancellationToken cancellationToken = default) =>
        DomainOperation.RunAsync("ClassService.RenameClass", async () =>
        {
            // Empty check first; the length limit applies only once the name is known to differ from the stored one.
            var trimmedName = RequiredText.Normalize(newName, "A class name");

            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var classInstance = await context.ClassInstances
                .FirstOrDefaultAsync(ci => ci.Id == classInstanceId, cancellationToken)
                ?? throw new InvariantViolationException($"Class instance {classInstanceId} does not exist.");

            if (classInstance.Status != ClassInstanceStatus.Active)
            {
                throw new ClassNotRenamableException(classInstanceId, classInstance.Status);
            }

            if (classInstance.Name == trimmedName)
            {
                return;
            }

            var normalizedName = RequiredText.Normalize(trimmedName, "A class name", MaxNameLength);
            classInstance.Name = normalizedName;
            await context.SaveChangesAsync(cancellationToken);
        });

    /// <summary>
    /// Stores the grade level of an Active class instance, or clears it, so that the level follows from the class name
    /// again (<see cref="GradeLevels"/>). The level is used when the class gets a subject; the subjects it already has
    /// keep their buckets. Saving the stored value again is a no-op.
    /// </summary>
    /// <param name="classInstanceId">The class instance to change.</param>
    /// <param name="gradeLevel">The level, or <see langword="null"/> to go by the name.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <exception cref="InvariantViolationException">
    /// The level is out of range, or the class does not exist or is no longer Active (rolled forward or archived).
    /// </exception>
    /// <exception cref="ClosedYearException">The class's school year is closed and not unlocked.</exception>
    public Task SetGradeLevelAsync(int classInstanceId, int? gradeLevel, CancellationToken cancellationToken = default) =>
        DomainOperation.RunAsync("ClassService.SetGradeLevel", async () =>
        {
            GradeLevels.ValidateOverride(gradeLevel);

            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var classInstance = await context.ClassInstances
                .FirstOrDefaultAsync(ci => ci.Id == classInstanceId, cancellationToken)
                ?? throw new InvariantViolationException($"Class instance {classInstanceId} does not exist.");

            if (classInstance.Status != ClassInstanceStatus.Active)
            {
                throw new InvariantViolationException(
                    $"Class instance {classInstanceId} is not Active (current status: {classInstance.Status}); its grade level can no longer change.");
            }

            classInstance.GradeLevelOverride = gradeLevel;
            await context.SaveChangesAsync(cancellationToken);
        });
}
