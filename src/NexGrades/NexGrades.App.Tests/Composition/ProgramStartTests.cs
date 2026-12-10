namespace NexGrades.App.Tests.Composition;

public sealed class ProgramStartTests
{
    [Fact]
    public void Start_HandlesTheInstallerHooksWithTheArguments_BeforeRunningTheApplication()
    {
        string[] args = ["--veloapp-install", "1.0.0"];
        var calls = new List<string>();
        string[]? received = null;

        _ = Program.Start(
            args,
            a =>
            {
                calls.Add("hooks");
                received = a;
            },
            () =>
            {
                calls.Add("run");
                return 0;
            });

        Assert.Equal(["hooks", "run"], calls);
        Assert.Same(args, received);
    }

    [Fact]
    public void Start_ReturnsTheExitCodeOfTheApplication()
    {
        var exitCode = Program.Start([], _ => { }, () => 42);

        Assert.Equal(42, exitCode);
    }

    [Fact]
    public void Start_DoesNotRunTheApplicationAndPropagates_WhenTheHookHandlerThrows()
    {
        var ran = false;
        var failure = new InvalidOperationException("hook failed");

        var thrown = Assert.Throws<InvalidOperationException>(() => Program.Start(
            [],
            _ => throw failure,
            () =>
            {
                ran = true;
                return 0;
            }));

        Assert.Same(failure, thrown);
        Assert.False(ran);
    }
}
