using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NexGrades.App.Extensions;
using NexGrades.App.Infrastructure;
using NexGrades.App.Logging;
using NexGrades.App.Storage;
using NexGrades.App.Tests.TestSupport;

namespace NexGrades.App.Tests.Storage;

/// <summary>
/// A database override (Aspire, tests, screenshots) moves only the database: logs and settings stay in the
/// per-user data folder, so a dev or test run never writes into the data folder of the override or loses its logs.
/// </summary>
public sealed class DatabaseOverridePathsTests
{
    public static TheoryData<string, string> OverrideKeys => new()
    {
        { Environments.Production, "sqlite" },
        { Environments.Development, "ConnectionStrings:sqlite" },
    };

    private static ServiceProvider Resolve(string environment, params (string Key, string Value)[] values)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = environment });
        _ = builder.Configuration.AddInMemoryCollection(values.ToDictionary(v => v.Key, v => (string?)v.Value, StringComparer.Ordinal));
        _ = builder.AddDatabase();
        return builder.Services.BuildServiceProvider();
    }

    private static string ConnectionFor(string overrideFolder) => $"Data Source={Path.Combine(overrideFolder, AppDataPaths.DatabaseFileName)}";

    [Theory]
    [MemberData(nameof(OverrideKeys))]
    public void AddDatabase_MarksTheLocationAsOverride_WhenTheKeyIsConfigured(string environment, string key)
    {
        var overrideFolder = Path.Combine(Path.GetTempPath(), $"nexgrades-override-{Guid.NewGuid():N}");
        using var provider = Resolve(environment, (key, ConnectionFor(overrideFolder)));

        var location = provider.GetRequiredService<DatabaseLocation>();

        Assert.True(location.IsOverride);
        Assert.Equal(Path.Combine(overrideFolder, AppDataPaths.DatabaseFileName), location.FilePath);
    }

    [Theory]
    [MemberData(nameof(OverrideKeys))]
    public void AddDatabase_KeepsLogsAndSettingsInTheUserDataFolder_WhenTheDatabaseIsOverridden(string environment, string key)
    {
        var overrideFolder = Path.Combine(Path.GetTempPath(), $"nexgrades-override-{Guid.NewGuid():N}");
        using var provider = Resolve(environment, (key, ConnectionFor(overrideFolder)));

        var paths = provider.GetRequiredService<IAppDataPaths>();

        var defaults = AppDataPaths.CreateDefault();
        Assert.Equal(defaults.LogDirectory, paths.LogDirectory);
        Assert.Equal(defaults.SettingsFilePath, paths.SettingsFilePath);
        Assert.DoesNotContain(overrideFolder, paths.LogDirectory, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(overrideFolder, paths.SettingsFilePath, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [MemberData(nameof(OverrideKeys))]
    public void AddDatabase_MovesOnlyTheSettingsFile_WhenSettingsFilePathIsConfigured(string environment, string key)
    {
        var overrideFolder = Path.Combine(Path.GetTempPath(), $"nexgrades-override-{Guid.NewGuid():N}");
        var settingsFile = Path.Combine(Path.GetTempPath(), $"nexgrades-settings-{Guid.NewGuid():N}", "custom.json");
        using var provider = Resolve(environment, (key, ConnectionFor(overrideFolder)), (AppDataPaths.SettingsFileConfigurationKey, settingsFile));

        var paths = provider.GetRequiredService<IAppDataPaths>();

        var defaults = AppDataPaths.CreateDefault();
        Assert.Equal(settingsFile, paths.SettingsFilePath);
        Assert.Equal(defaults.LogDirectory, paths.LogDirectory);
        Assert.Equal(defaults.DatabaseFilePath, paths.DatabaseFilePath);
    }

    [Fact]
    public void TryCreate_WritesLogsToTheDataFolderAndNotTheOverrideFolder_WhenTheDatabaseIsOverridden()
    {
        using var overrideFolder = new TempFolder();
        using var dataFolder = new TempFolder();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal) { ["sqlite"] = ConnectionFor(overrideFolder.Path) })
            .Build();
        var dataPaths = new AppDataPaths(dataFolder.Path);

        var logger = FileLogging.TryCreate(configuration, dataPaths);
        Assert.NotNull(logger);
        logger.Information("A line for the log file");
        logger.Dispose();

        _ = Assert.Single(Directory.GetFiles(dataPaths.LogDirectory, "*.log"));
        Assert.False(Directory.Exists(Path.Combine(overrideFolder.Path, AppDataPaths.LogDirectoryName)));
        Assert.Empty(Directory.GetFiles(overrideFolder.Path, "*.log", SearchOption.AllDirectories));
    }
}
