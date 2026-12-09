using System.IO;
using NexGrades.App.Infrastructure;
using NexGrades.App.Storage;
using NexGrades.App.Tests.TestSupport;

namespace NexGrades.App.Tests.Infrastructure;

public sealed class DatabaseResetCoordinatorTests : IDisposable
{
    private readonly ResetTestEnvironment _environment = new();
    private readonly FakeUserSettingsStore _store = new();

    public void Dispose() => _environment.Dispose();

    [Fact]
    public void IsAvailable_IsTrue_ForAFileDatabaseWithABackupFolder()
    {
        Assert.True(_environment.CreateCoordinator(_store, _environment.BackupDirectory).IsAvailable);
    }

    [Fact]
    public void IsAvailable_IsFalse_ForAnInMemoryDatabase()
    {
        var coordinator = _environment.CreateCoordinator(_store, _environment.BackupDirectory, "Data Source=:memory:");

        Assert.False(coordinator.IsAvailable);
    }

    [Fact]
    public void IsAvailable_IsFalse_WithoutABackupFolder()
    {
        Assert.False(_environment.CreateCoordinator(_store, backupDirectory: null).IsAvailable);
    }

    [Fact]
    public async Task ScheduleResetAsync_ReturnsTheBackupPathAndWritesTheMarker()
    {
        await _environment.AddSubjectAsync();
        _store.Current = new UserSettings { LastRunVersion = "1.2.3" };

        var path = await _environment.CreateCoordinator(_store, _environment.BackupDirectory).ScheduleResetAsync();

        Assert.NotNull(path);
        Assert.True(File.Exists(path));
        Assert.Equal(_environment.BackupDirectory, Path.GetDirectoryName(path));
        Assert.Contains("1.2.3", Path.GetFileName(path), StringComparison.Ordinal);
        Assert.Equal(path, (await File.ReadAllTextAsync(_environment.MarkerPath)).Trim());
        Assert.Equal(1, await _environment.CountSubjectsAsync());
    }

    [Fact]
    public async Task ScheduleResetAsync_LeavesTheSettingsFileByteIdentical()
    {
        var paths = new AppDataPaths(Path.Combine(_environment.Root, "data"));
        _ = Directory.CreateDirectory(Path.GetDirectoryName(paths.SettingsFilePath)!);
        await File.WriteAllTextAsync(paths.SettingsFilePath, "{ \"LastRunVersion\": \"1.2.3\", \"AutoCheckForUpdates\": false }");
        var before = await File.ReadAllBytesAsync(paths.SettingsFilePath);
        using var store = new JsonUserSettingsStore(paths, Microsoft.Extensions.Logging.Abstractions.NullLogger<JsonUserSettingsStore>.Instance);

        var path = await _environment.CreateCoordinator(store, _environment.BackupDirectory).ScheduleResetAsync();

        Assert.NotNull(path);
        Assert.Equal(before, await File.ReadAllBytesAsync(paths.SettingsFilePath));
    }

    [Fact]
    public async Task ScheduleResetAsync_ReturnsNullAndWritesNoMarker_WhenTheBackupFails()
    {
        var blocker = Path.Combine(_environment.Root, "blocked");
        await File.WriteAllTextAsync(blocker, "a file where the folder should be");

        var path = await _environment.CreateCoordinator(_store, blocker).ScheduleResetAsync();

        Assert.Null(path);
        Assert.False(File.Exists(_environment.MarkerPath));
        Assert.True(File.Exists(_environment.DatabasePath));
    }

    [Fact]
    public async Task ScheduleResetAsync_ReturnsNull_WhenTheDatabaseIsNotAFile()
    {
        var coordinator = _environment.CreateCoordinator(_store, _environment.BackupDirectory, "Data Source=:memory:");

        Assert.Null(await coordinator.ScheduleResetAsync());
        Assert.False(File.Exists(_environment.MarkerPath));
        Assert.False(Directory.Exists(_environment.BackupDirectory));
    }
}
