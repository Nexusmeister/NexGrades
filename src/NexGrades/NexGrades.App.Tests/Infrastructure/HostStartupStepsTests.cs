using NexGrades.App.Infrastructure;

namespace NexGrades.App.Tests.Infrastructure;

public sealed class HostStartupStepsTests
{
    private const string SecretText = "secret-startup-detail-Q7";

    [Fact]
    public async Task RunAsync_ShowsTheDialogOnceAndExitsWithOne_WhenTheHostCannotBeCreated()
    {
        var dialog = new FakeDialog();
        var exitCodes = new List<int>();
        var steps = new HostStartupSteps(() => throw new InvalidOperationException(SecretText), () => null, dialog, exitCodes.Add);

        await new StartupSequence(steps).RunAsync();

        var message = Assert.Single(dialog.Messages);
        Assert.DoesNotContain(SecretText, message, StringComparison.Ordinal);
        Assert.Equal([StartupFailureHandler.FailureExitCode], exitCodes);
    }

    private sealed class FakeDialog : IStartupErrorDialog
    {
        public List<string> Messages { get; } = [];

        public void Show(string message) => Messages.Add(message);
    }
}
