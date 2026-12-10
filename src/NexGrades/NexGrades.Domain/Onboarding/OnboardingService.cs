using Microsoft.EntityFrameworkCore;
using NexGrades.Data;
using NexGrades.Domain.Common;

namespace NexGrades.Domain.Onboarding;

/// <summary>
/// Decides whether the first-start onboarding is due. It only reads: the onboarding itself creates its data through
/// the ordinary class, subject and student services.
/// </summary>
/// <param name="contextFactory">Opens one short-lived context per call.</param>
public sealed class OnboardingService(IDbContextFactory<AppDbContext> contextFactory)
{
    /// <summary>
    /// Tells whether the grade book holds no class, subject or student at all, in any school year and status. School
    /// year rows are ignored, because the app creates an Active year on its own at the first start.
    /// </summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns><see langword="true"/> when there is nothing to lose by starting over with the onboarding.</returns>
    public Task<bool> IsGradeBookEmptyAsync(CancellationToken cancellationToken = default) =>
        DomainOperation.RunAsync("OnboardingService.IsGradeBookEmpty", async () =>
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

            return !await context.ClassGroups.AsNoTracking().AnyAsync(cancellationToken)
                && !await context.ClassInstances.AsNoTracking().AnyAsync(cancellationToken)
                && !await context.Subjects.AsNoTracking().AnyAsync(cancellationToken)
                && !await context.Students.AsNoTracking().AnyAsync(cancellationToken);
        });

    /// <summary>
    /// Tells whether the onboarding is offered without the user asking: only while it is
    /// <see cref="OnboardingState.NotStarted"/> and the grade book is empty. Any other state answers without reading
    /// the database.
    /// </summary>
    /// <param name="state">The stored onboarding state.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public Task<bool> ShouldOfferAutomaticallyAsync(OnboardingState state, CancellationToken cancellationToken = default) =>
        DomainOperation.RunAsync("OnboardingService.ShouldOfferAutomatically", async () =>
            state == OnboardingState.NotStarted && await IsGradeBookEmptyAsync(cancellationToken));
}
