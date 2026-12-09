using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Core;
using NexGrades.App.Features.Onboarding;
using NexGrades.App.Features.Settings;
using NexGrades.App.Tests.TestSupport;

namespace NexGrades.App.Tests.Features.Settings;

[Collection(NavigationParametersState.Name)]
public sealed class SettingsViewModelOnboardingTests
{
    [Fact]
    public Task StartOnboardingCommand_NavigatesToTheOnboardingPageAsync() => StaTestRunner.RunAsync(async () =>
    {
        var (service, fake) = RecordingNavigationService.Create();
        var navigator = new PageNavigator(service, NullLogger<PageNavigator>.Instance, _ => { });
        var (snackbar, _) = FakeSnackbar.Create();
        var viewModel = new SettingsViewModel(null!, snackbar, null!, null!, NullLogger<SettingsViewModel>.Instance, null!, null!, null!, null!, null!, null!, navigator);

        viewModel.StartOnboardingCommand.Execute(null);

        Assert.Equal([typeof(OnboardingPage)], fake.Navigated);
        await Task.CompletedTask;
    });
}
