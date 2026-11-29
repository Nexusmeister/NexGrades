using NexGrades.App.Infrastructure;

namespace NexGrades.App.Tests.TestSupport;

/// <summary>Counts restart requests instead of ending the process.</summary>
internal sealed class FakeAppRestarter : IAppRestarter
{
    public int RestartRequests { get; private set; }

    public List<bool> Launches { get; } = [];

    public void RequestRestart() => RestartRequests++;

    public void LaunchRequestedProcess(bool updateApplied) => Launches.Add(updateApplied);
}
