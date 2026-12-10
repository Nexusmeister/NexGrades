using System.IO;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Core;
using NexGrades.App.Features.Onboarding;
using NexGrades.App.Infrastructure;
using NexGrades.App.Localization;
using NexGrades.App.Tests.TestSupport;
using NexGrades.App.Theming;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Onboarding;

namespace NexGrades.App.Tests.Features.Onboarding;

[Collection(NavigationParametersState.Name)]
public sealed class OnboardingCoordinatorTests : IDisposable
{
    private readonly LockTestEnvironment _env = new(new DateTime(2025, 10, 1));
    private readonly FakeUserSettingsStore _store = new();
    private readonly RecordingNavigationService _navigation;
    private readonly PageNavigator _navigator;

    public OnboardingCoordinatorTests()
    {
        var (service, fake) = RecordingNavigationService.Create();
        _navigation = fake;
        _navigator = new PageNavigator(service, NullLogger<PageNavigator>.Instance, _ => { });
    }

    public void Dispose() => _env.Dispose();

    private OnboardingCoordinator Create(IDbContextFactory<AppDbContext>? factory = null) =>
        new(_store, new OnboardingService(factory ?? _env.Factory), _navigator, NullLogger<OnboardingCoordinator>.Instance);

    private async Task SeedYearAsync()
    {
        await using var context = new AppDbContext(_env.Options);
        context.SchoolYears.Add(new SchoolYear
        {
            Label = "2025/26",
            StartDate = new DateTime(2025, 8, 1),
            EndDate = new DateTime(2026, 7, 31),
            Status = SchoolYearStatus.Active,
        });
        await context.SaveChangesAsync();
    }

    private async Task SeedSubjectAsync()
    {
        await using var context = new AppDbContext(_env.Options);
        context.Subjects.Add(new Subject { Name = "Subject A", ShortCode = "SA" });
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task MarkCompletedAsync_SetsCompletedAndKeepsOtherSettings()
    {
        _store.Current = new UserSettings { Theme = ThemePreference.Dark, Language = LanguagePreference.German, LastRunVersion = "1.2.3", AutoCheckForUpdates = false };

        var saved = await Create().MarkCompletedAsync();

        Assert.True(saved);
        Assert.Equal(OnboardingState.Completed, _store.Current.OnboardingState);
        Assert.Equal(ThemePreference.Dark, _store.Current.Theme);
        Assert.Equal(LanguagePreference.German, _store.Current.Language);
        Assert.Equal("1.2.3", _store.Current.LastRunVersion);
        Assert.False(_store.Current.AutoCheckForUpdates);
    }

    [Fact]
    public async Task MarkDismissedAsync_SetsDismissed_FromNotStarted()
    {
        var saved = await Create().MarkDismissedAsync();

        Assert.True(saved);
        Assert.Equal(OnboardingState.Dismissed, _store.Current.OnboardingState);
    }

    [Fact]
    public async Task MarkDismissedAsync_KeepsCompleted_WhenAlreadyCompleted()
    {
        _store.Current = new UserSettings { OnboardingState = OnboardingState.Completed };

        var saved = await Create().MarkDismissedAsync();

        Assert.True(saved);
        Assert.Equal(OnboardingState.Completed, _store.Current.OnboardingState);
    }

    [Fact]
    public async Task MarkCompletedAsync_OverwritesDismissed()
    {
        _store.Current = new UserSettings { OnboardingState = OnboardingState.Dismissed };

        _ = await Create().MarkCompletedAsync();

        Assert.Equal(OnboardingState.Completed, _store.Current.OnboardingState);
    }

    [Fact]
    public async Task MarkCompletedAsync_ReturnsFalse_WhenTheWriteThrows()
    {
        _store.UpdateFailure = new IOException("disk full");

        var saved = await Create().MarkCompletedAsync();

        Assert.False(saved);
        Assert.Equal(OnboardingState.NotStarted, _store.Current.OnboardingState);
    }

    [Fact]
    public async Task MarkDismissedAsync_ReturnsFalse_WhenTheWriteThrows()
    {
        _store.UpdateFailure = new IOException("disk full");

        Assert.False(await Create().MarkDismissedAsync());
    }

    [Fact]
    public async Task ShouldOfferAutomaticallyAsync_ReturnsTrue_ForNotStartedAndEmptyGradeBook()
    {
        await SeedYearAsync();

        Assert.True(await Create().ShouldOfferAutomaticallyAsync());
    }

    [Fact]
    public async Task ShouldOfferAutomaticallyAsync_ReturnsFalse_WhenTheSettingsCannotBeRead()
    {
        await SeedYearAsync();
        _store.LoadFailure = new IOException("locked");

        Assert.False(await Create().ShouldOfferAutomaticallyAsync());
    }

    [Fact]
    public async Task ShouldOfferAutomaticallyAsync_ReturnsFalse_WhenTheDatabaseFails()
    {
        var offer = await Create(new FlakyContextFactory(_env.Factory, 0)).ShouldOfferAutomaticallyAsync();

        Assert.False(offer);
    }

    [Fact]
    public async Task OfferIfDueAsync_NavigatesToTheOnboardingPage_WhenDue()
    {
        await SeedYearAsync();

        await Create().OfferIfDueAsync();

        Assert.Equal([typeof(OnboardingPage)], _navigation.Navigated);
    }

    [Fact]
    public async Task OfferIfDueAsync_DoesNotNavigate_WhenTheGradeBookHasData()
    {
        await SeedSubjectAsync();

        await Create().OfferIfDueAsync();

        Assert.Empty(_navigation.Navigated);
    }

    [Fact]
    public async Task OfferIfDueAsync_DoesNotNavigate_WhenAlreadyDismissed()
    {
        await SeedYearAsync();
        _store.Current = new UserSettings { OnboardingState = OnboardingState.Dismissed };

        await Create().OfferIfDueAsync();

        Assert.Empty(_navigation.Navigated);
    }

    [Fact]
    public async Task OfferIfDueAsync_DoesNotThrowOrNavigate_WhenTheCheckFails()
    {
        _store.LoadFailure = new IOException("locked");

        var exception = await Record.ExceptionAsync(() => Create().OfferIfDueAsync());

        Assert.Null(exception);
        Assert.Empty(_navigation.Navigated);
    }
}
