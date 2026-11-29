using System.Globalization;
using System.IO;
using NexGrades.App.Features.Settings;
using NexGrades.App.Infrastructure;
using NexGrades.App.Localization;
using NexGrades.App.Tests.TestSupport;
using NexGrades.App.Theming;

namespace NexGrades.App.Tests.Features.Settings;

public sealed class SettingsResetServiceTests
{
    private static readonly CultureInfo _windows = CultureInfo.GetCultureInfo("en-US");

    private readonly FakeUserSettingsStore _store = new()
    {
        Current = new UserSettings
        {
            AutoCheckForUpdates = false,
            ReceiveBetaUpdates = true,
            Theme = ThemePreference.Dark,
            Language = LanguagePreference.German,
            LastRunVersion = "1.2.3",
        },
    };

    private readonly FakeThemeApplier _applier = new();
    private readonly AppThemeService _theme;
    private readonly AppLanguageService _language;
    private readonly SettingsResetService _service;

    public SettingsResetServiceTests()
    {
        _theme = new AppThemeService(_store, _applier, new CapturingLogger<AppThemeService>());
        _language = new AppLanguageService(_store, new CapturingLogger<AppLanguageService>());
        _service = new SettingsResetService(_store, _theme, _language, new CapturingLogger<SettingsResetService>());
    }

    [Fact]
    public async Task ResetAsync_ReturnsDefaultsInAllFourSettingsAndKeepsLastRunVersion()
    {
        var reset = await _service.ResetAsync();

        Assert.True(reset);
        Assert.True(_store.Current.AutoCheckForUpdates);
        Assert.False(_store.Current.ReceiveBetaUpdates);
        Assert.Equal(ThemePreference.System, _store.Current.Theme);
        Assert.Equal(LanguagePreference.System, _store.Current.Language);
        Assert.Equal("1.2.3", _store.Current.LastRunVersion);
        Assert.Equal(1, _store.UpdateCalls);
    }

    [Fact]
    public async Task ResetAsync_AppliesTheSystemTheme()
    {
        await _theme.InitializeAsync();
        _applier.Applied.Clear();

        _ = await _service.ResetAsync();

        Assert.Equal([ThemePreference.System], _applier.Applied);
        Assert.Equal(ThemePreference.System, _theme.Current);
    }

    [Fact]
    public async Task ResetAsync_SetsRestartPending_WhenTheSavedLanguageWasGerman()
    {
        await _language.InitializeAsync(_windows, _windows);
        Assert.Equal(LanguagePreference.German, _language.Saved);

        _ = await _service.ResetAsync();

        Assert.Equal(LanguagePreference.System, _language.Saved);
        Assert.True(_language.IsRestartPending);
    }

    [Fact]
    public async Task ResetAsync_ReturnsFalseAndChangesNothing_WhenTheStoreFails()
    {
        await _theme.InitializeAsync();
        await _language.InitializeAsync(_windows, _windows);
        _applier.Applied.Clear();
        var before = _store.Current;
        _store.UpdateFailure = new IOException("disk full");

        var reset = await _service.ResetAsync();

        Assert.False(reset);
        Assert.Equal(before, _store.Current);
        Assert.Empty(_applier.Applied);
        Assert.Equal(ThemePreference.Dark, _theme.Current);
        Assert.Equal(LanguagePreference.German, _language.Saved);
    }

    [Fact]
    public async Task ResetAsync_Propagates_WhenCancelled()
    {
        _store.UpdateFailure = new OperationCanceledException();

        _ = await Assert.ThrowsAsync<OperationCanceledException>(() => _service.ResetAsync());
    }
}
