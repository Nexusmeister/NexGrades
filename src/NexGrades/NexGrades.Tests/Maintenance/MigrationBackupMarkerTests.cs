using Microsoft.Extensions.Logging;
using NexGrades.Domain.Maintenance;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Maintenance;

public sealed class MigrationBackupMarkerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("nexgrades-marker-").FullName;
    private readonly CapturingLogger<MigrationBackupMarker> _logger = new();
    private readonly string _databasePath;
    private readonly string _backupPath;

    public MigrationBackupMarkerTests()
    {
        _databasePath = Path.Combine(_folder, "app.db");
        _backupPath = Path.Combine(_folder, "Sicherung ä", "app-20261115-103000-v0.1.0.db");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(_backupPath)!);
        File.WriteAllText(_backupPath, "x");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private MigrationBackupMarker CreateMarker() => new(_logger);

    [Fact]
    public async Task ReadAsync_ReturnsNull_WhenNoMigrationIsUnfinished() =>
        Assert.Null(await CreateMarker().ReadAsync(_databasePath));

    [Fact]
    public async Task ReadAsync_ReturnsTheRememberedBackup_AfterARestart()
    {
        await CreateMarker().WriteAsync(_databasePath, _backupPath);

        Assert.Equal(_backupPath, await CreateMarker().ReadAsync(_databasePath));
        Assert.False(File.Exists(MigrationBackupMarker.MarkerPathFor(_databasePath) + ".tmp"));
    }

    [Fact]
    public async Task ReadAsync_ReturnsNull_WhenTheBackupIsGone()
    {
        await CreateMarker().WriteAsync(_databasePath, _backupPath);
        File.Delete(_backupPath);

        Assert.Null(await CreateMarker().ReadAsync(_databasePath));
    }

    [Fact]
    public async Task ReadAsync_ReturnsNull_WhenTheNameDoesNotSayWhenTheBackupWasTaken()
    {
        await CreateMarker().WriteAsync(_databasePath, _databasePath);
        await File.WriteAllTextAsync(_databasePath, "x");

        Assert.Null(await CreateMarker().ReadAsync(_databasePath));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\0\0\0\0")]
    public async Task ReadAsync_ReturnsNull_WhenAPowerCutDamagedTheMarker(string content)
    {
        await File.WriteAllTextAsync(MigrationBackupMarker.MarkerPathFor(_databasePath), content);

        Assert.Null(await CreateMarker().ReadAsync(_databasePath));
    }

    [Fact]
    public async Task Clear_ForgetsTheBackupAndKeepsItsFile()
    {
        var marker = CreateMarker();
        await marker.WriteAsync(_databasePath, _backupPath);

        marker.Clear(_databasePath);
        marker.Clear(_databasePath);

        Assert.Null(await marker.ReadAsync(_databasePath));
        Assert.True(File.Exists(_backupPath));
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task WriteAsync_LogsNoPathAndDoesNotThrow_WhenTheMarkerCannotBeWritten()
    {
        await CreateMarker().WriteAsync(Path.Combine(_folder, "missing", "app.db"), _backupPath);

        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.DoesNotContain(_folder, entry.Message, StringComparison.OrdinalIgnoreCase);
    }
}
