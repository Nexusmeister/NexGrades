using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using NexGrades.App.Core;
using NexGrades.App.Infrastructure;
using NexGrades.Domain.Onboarding;

namespace NexGrades.App.Features.Onboarding;

/// <summary>
/// Keeps the onboarding's progress in <c>settings.json</c> and opens the onboarding by itself at startup when it is
/// due. Nothing here may stop the app from starting, so every failure becomes "not due" or <see langword="false"/>
/// and is logged by exception type only.
/// </summary>
/// <param name="store">Reads and writes <see cref="UserSettings.OnboardingState"/>.</param>
/// <param name="onboardingService">Tells whether the grade book is empty.</param>
/// <param name="pageNavigator">Opens the onboarding page.</param>
/// <param name="logger">Logs failures with a constant message and the exception type only.</param>
public sealed partial class OnboardingCoordinator(
    IUserSettingsStore store,
    OnboardingService onboardingService,
    PageNavigator pageNavigator,
    ILogger<OnboardingCoordinator> logger)
{
    /// <summary>
    /// Whether the onboarding is due: its stored state is <see cref="OnboardingState.NotStarted"/> and the grade book
    /// is empty. A failed read of the settings or of the database means "not due".
    /// </summary>
    /// <param name="cancellationToken">Cancels the check.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failed check must never stop the app; not offering the onboarding is the safe outcome.")]
    public async Task<bool> ShouldOfferAutomaticallyAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var settings = await store.LoadAsync(cancellationToken);
            return await onboardingService.ShouldOfferAutomaticallyAsync(settings.OnboardingState, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogCheckFailed(ex.GetType().Name);
            return false;
        }
    }

    /// <summary>
    /// Opens the onboarding page below the current one when it is due. Never throws, so the start of the app is not
    /// affected.
    /// </summary>
    /// <param name="cancellationToken">Cancels the check.</param>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Offering the onboarding is optional; whatever fails must not stop the app.")]
    public async Task OfferIfDueAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (await ShouldOfferAutomaticallyAsync(cancellationToken))
            {
                _ = pageNavigator.NavigateWithHierarchy<OnboardingPage>();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogOfferFailed(ex.GetType().Name);
        }
    }

    /// <summary>Records that the user went through the onboarding.</summary>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns><see langword="false"/> when the state could not be saved.</returns>
    public Task<bool> MarkCompletedAsync(CancellationToken cancellationToken = default) =>
        TryUpdateAsync(settings => settings with { OnboardingState = OnboardingState.Completed }, cancellationToken);

    /// <summary>
    /// Records that the user left the onboarding early. A completed onboarding stays completed.
    /// </summary>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns><see langword="false"/> when the state could not be saved.</returns>
    public Task<bool> MarkDismissedAsync(CancellationToken cancellationToken = default) =>
        TryUpdateAsync(
            settings => settings.OnboardingState == OnboardingState.Completed
                ? settings
                : settings with { OnboardingState = OnboardingState.Dismissed },
            cancellationToken);

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failed write is reported by the result and must not crash the app.")]
    private async Task<bool> TryUpdateAsync(Func<UserSettings, UserSettings> update, CancellationToken cancellationToken)
    {
        try
        {
            _ = await store.UpdateAsync(update, cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSaveFailed(ex.GetType().Name);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Checking whether the onboarding is due failed: {ExceptionType}")]
    private partial void LogCheckFailed(string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Opening the onboarding failed: {ExceptionType}")]
    private partial void LogOfferFailed(string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The onboarding state could not be saved: {ExceptionType}")]
    private partial void LogSaveFailed(string exceptionType);
}
