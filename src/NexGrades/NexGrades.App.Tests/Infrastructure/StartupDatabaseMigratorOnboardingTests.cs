using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NexGrades.App.Infrastructure;
using NexGrades.App.Localization;
using NexGrades.App.Tests.TestSupport;
using NexGrades.App.Theming;
using NexGrades.Data;
using NexGrades.Data.Services;
using NexGrades.Domain.Maintenance;
using NexGrades.Domain.Onboarding;

namespace NexGrades.App.Tests.Infrastructure;

public sealed class StartupDatabaseMigratorOnboardingTests : IDisposable
{
    private readonly ResetTestEnvironment _environment = new();
    private readonly FakeUserSettingsStore _settings = new()
    {
        Current = new UserSettings
        {
            OnboardingState = OnboardingState.Completed,
            Theme = ThemePreference.Dark,
            Language = LanguagePreference.German,
            AutoCheckForUpdates = false,
            ReceiveBetaUpdates = true,
            LastRunVersion = "1.2.3",
        },
    };

    public void Dispose() => _environment.Dispose();

    // IsOverride is true so the migrator leaves LastRunVersion alone and the assertion on it is about the reset only.
    private StartupDatabaseMigrator CreateMigrator()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_environment.DatabasePath};Pooling=False").Options;
        return new StartupDatabaseMigrator(
            _environment.CreateResetService(),
            new DatabaseMigrationService(new OptionsFactory(options), NullLogger<DatabaseMigrationService>.Instance),
            _environment.CreateBackupService(),
            new MigrationBackupMarker(NullLogger<MigrationBackupMarker>.Instance),
            new DatabaseBackupComparer(NullLogger<DatabaseBackupComparer>.Instance),
            new DatabaseBackupLocation(_environment.BackupDirectory),
            new DatabaseLocation($"Data Source={_environment.DatabasePath}", IsOverride: true),
            _settings,
            NullLoggerFactory.Instance,
            new StartupResetOutcome());
    }

    private async Task ScheduleResetAsync()
    {
        await _environment.AddSubjectAsync();
        _ = await _environment.CreateResetService().ScheduleResetAsync(_environment.DatabasePath, _environment.BackupDirectory, "1.0.0");
    }

    private void AssertOtherSettingsKept()
    {
        Assert.Equal(ThemePreference.Dark, _settings.Current.Theme);
        Assert.Equal(LanguagePreference.German, _settings.Current.Language);
        Assert.False(_settings.Current.AutoCheckForUpdates);
        Assert.True(_settings.Current.ReceiveBetaUpdates);
        Assert.Equal("1.2.3", _settings.Current.LastRunVersion);
    }

    [Fact]
    public async Task RunAsync_ResetsTheOnboardingStateAndKeepsOtherSettings_WhenAResetIsApplied()
    {
        await ScheduleResetAsync();

        await CreateMigrator().RunAsync();

        Assert.Equal(0, await _environment.CountSubjectsAsync());
        Assert.Equal(OnboardingState.NotStarted, _settings.Current.OnboardingState);
        AssertOtherSettingsKept();
    }

    [Fact]
    public async Task RunAsync_KeepsTheOnboardingState_WhenTheResetIsAbandoned()
    {
        await ScheduleResetAsync();
        await using var connection = new SqliteConnection($"Data Source={_environment.DatabasePath};Pooling=False");
        await connection.OpenAsync();

        await CreateMigrator().RunAsync();

        Assert.Equal(1, await _environment.CountSubjectsAsync());
        Assert.Equal(OnboardingState.Completed, _settings.Current.OnboardingState);
        AssertOtherSettingsKept();
    }

    [Fact]
    public async Task RunAsync_KeepsTheOnboardingState_WhenNoResetIsPending()
    {
        await CreateMigrator().RunAsync();

        Assert.Equal(OnboardingState.Completed, _settings.Current.OnboardingState);
        Assert.Equal(0, _settings.UpdateCalls);
    }

    [Fact]
    public async Task RunAsync_StillStarts_WhenTheOnboardingStateCannotBeWritten()
    {
        await ScheduleResetAsync();
        _settings.UpdateFailure = new IOException("disk full");

        var exception = await Record.ExceptionAsync(() => CreateMigrator().RunAsync());

        Assert.Null(exception);
        Assert.Equal(0, await _environment.CountSubjectsAsync());
        Assert.Equal(OnboardingState.Completed, _settings.Current.OnboardingState);
    }

    private sealed class OptionsFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);
    }
}
