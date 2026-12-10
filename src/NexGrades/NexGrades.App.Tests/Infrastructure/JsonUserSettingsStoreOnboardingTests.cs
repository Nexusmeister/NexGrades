using System.IO;
using NexGrades.App.Infrastructure;
using NexGrades.App.Storage;
using NexGrades.App.Tests.TestSupport;
using NexGrades.Domain.Onboarding;

namespace NexGrades.App.Tests.Infrastructure;

public sealed class JsonUserSettingsStoreOnboardingTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly AppDataPaths _paths;
    private readonly JsonUserSettingsStore _store;

    public JsonUserSettingsStoreOnboardingTests()
    {
        _paths = new AppDataPaths(Path.Combine(_folder.Path, "data"));
        _store = new JsonUserSettingsStore(_paths, new CapturingLogger<JsonUserSettingsStore>());
    }

    public void Dispose()
    {
        _store.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public async Task LoadAsync_ReadsNotStarted_WhenThePropertyIsMissing()
    {
        _ = Directory.CreateDirectory(_paths.DataDirectory);
        await File.WriteAllTextAsync(_paths.SettingsFilePath, "{\"autoCheckForUpdates\": false}");

        var settings = await _store.LoadAsync();

        Assert.Equal(OnboardingState.NotStarted, settings.OnboardingState);
    }

    [Fact]
    public async Task UpdateAsync_WritesTheStateByName_AndReadsItBack()
    {
        _ = await _store.UpdateAsync(s => s with { OnboardingState = OnboardingState.Completed });

        var text = await File.ReadAllTextAsync(_paths.SettingsFilePath);
        Assert.Contains("\"Completed\"", text, StringComparison.Ordinal);
        Assert.Equal(OnboardingState.Completed, (await _store.LoadAsync()).OnboardingState);
    }
}
