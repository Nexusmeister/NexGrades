using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NexGrades.App.Infrastructure;
using NexGrades.App.Tests.TestSupport;
using NexGrades.App.Updates;

namespace NexGrades.App.Tests.Infrastructure;

public sealed class AppRestarterTests
{
    private const string ExePath = @"C:\Apps\NexGrades\NexGrades.exe";

    private readonly FakeUpdateClient _client = new();
    private readonly FakeUserSettingsStore _store = new();
    private readonly FakeAppShutdown _shutdown = new();
    private readonly CapturingLogger<AppRestarter> _logger = new();
    private readonly List<ProcessStartInfo> _started = [];
    private readonly UpdateCoordinator _coordinator;

    public AppRestarterTests()
    {
        _coordinator = new UpdateCoordinator(_client, _store, Options.Create(new UpdateFeedOptions()), NullLogger<UpdateCoordinator>.Instance);
    }

    private AppRestarter Create(string? path = ExePath, string[]? arguments = null, Action<ProcessStartInfo>? launcher = null) =>
        new(_coordinator, _shutdown, _logger, launcher ?? _started.Add, () => path, () => arguments ?? []);

    [Fact]
    public void RequestRestart_ShutsDownOnce()
    {
        var restarter = Create();

        restarter.RequestRestart();

        Assert.Equal(1, _shutdown.Calls);
    }

    [Fact]
    public async Task RequestRestart_MakesTheUpdateApplyWithRestart_WhenAnUpdateIsReady()
    {
        _client.Pending = FakeUpdateClient.Candidate("0.2.0");
        await _coordinator.CheckOnStartupAsync();
        var restarter = Create();

        restarter.RequestRestart();

        Assert.True(_coordinator.ApplyPendingOnExit());
        Assert.True(Assert.Single(_client.Applied).Restart);
    }

    [Fact]
    public void LaunchRequestedProcess_StartsTheSameExecutableWithTheSameArguments_WhenRequested()
    {
        var restarter = Create(arguments: ["--flag", "value with space"]);
        restarter.RequestRestart();

        restarter.LaunchRequestedProcess(updateApplied: false);

        var info = Assert.Single(_started);
        Assert.Equal(ExePath, info.FileName);
        Assert.Equal(["--flag", "value with space"], info.ArgumentList);
        Assert.False(info.UseShellExecute);
    }

    [Fact]
    public void LaunchRequestedProcess_StartsNothing_WhenTheUpdaterWasStarted()
    {
        var restarter = Create();
        restarter.RequestRestart();

        restarter.LaunchRequestedProcess(updateApplied: true);

        Assert.Empty(_started);
    }

    [Fact]
    public void LaunchRequestedProcess_StartsNothing_WhenNoRestartWasRequested()
    {
        var restarter = Create();

        restarter.LaunchRequestedProcess(updateApplied: false);

        Assert.Empty(_started);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void LaunchRequestedProcess_StartsNothingAndLogsWarning_WhenTheProcessPathIsUnknown(string? path)
    {
        var restarter = Create(path);
        restarter.RequestRestart();

        restarter.LaunchRequestedProcess(updateApplied: false);

        Assert.Empty(_started);
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Warning);
    }

    [Theory]
    [InlineData(typeof(Win32Exception))]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(PlatformNotSupportedException))]
    public void LaunchRequestedProcess_DoesNotThrowAndLogsTypeOnly_WhenStartingFails(Type failure)
    {
        var restarter = Create(launcher: _ => throw (Exception)Activator.CreateInstance(failure, "secret-user-path")!);
        restarter.RequestRestart();

        var exception = Record.Exception(() => restarter.LaunchRequestedProcess(updateApplied: false));

        Assert.Null(exception);
        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.DoesNotContain("secret-user-path", entry.Message, StringComparison.Ordinal);
    }
}
