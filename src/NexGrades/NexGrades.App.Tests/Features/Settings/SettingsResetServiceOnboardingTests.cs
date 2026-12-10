using NexGrades.App.Features.Settings;
using NexGrades.App.Infrastructure;
using NexGrades.App.Localization;
using NexGrades.App.Tests.TestSupport;
using NexGrades.App.Theming;
using NexGrades.Domain.Onboarding;

namespace NexGrades.App.Tests.Features.Settings;

public sealed class SettingsResetServiceOnboardingTests
{
    [Theory]
    [InlineData(OnboardingState.Completed)]
    [InlineData(OnboardingState.Dismissed)]
    [InlineData(OnboardingState.NotStarted)]
    public async Task ResetAsync_KeepsTheOnboardingState(OnboardingState state)
    {
        var store = new FakeUserSettingsStore { Current = new UserSettings { OnboardingState = state, ReceiveBetaUpdates = true } };
        var service = new SettingsResetService(
            store,
            new AppThemeService(store, new FakeThemeApplier(), new CapturingLogger<AppThemeService>()),
            new AppLanguageService(store, new CapturingLogger<AppLanguageService>()),
            new CapturingLogger<SettingsResetService>());

        var reset = await service.ResetAsync();

        Assert.True(reset);
        Assert.Equal(state, store.Current.OnboardingState);
        Assert.False(store.Current.ReceiveBetaUpdates);
    }
}
