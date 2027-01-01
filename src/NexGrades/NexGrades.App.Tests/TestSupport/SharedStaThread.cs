using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Windows.Threading;

namespace NexGrades.App.Tests.TestSupport;

/// <summary>
/// One STA thread for the whole test run. A WPF <c>Application</c> and its resources belong to the thread that
/// created them, and only one can exist per process, so every test that loads WPF views must run on this thread.
/// </summary>
internal static class SharedStaThread
{
    private static readonly Lazy<BlockingCollection<Action>> _queue = new(Start);

    public static void Run(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        using var done = new ManualResetEventSlim();
        _queue.Value.Add(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
            finally
            {
                done.Set();
            }
        });
        done.Wait();
        failure?.Throw();
    }

    /// <summary>
    /// Runs an async body on the thread with its dispatcher pumping, as in the running app: layout, data binding and
    /// continuations all happen on this thread while the body awaits.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "VSTHRD002:Avoid problematic synchronous waits", Justification = "The task has completed when the frame ends; this only rethrows its failure.")]
    public static void RunPumped(Func<Task> body) => Run(() =>
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            var frame = new DispatcherFrame();
            var task = body();
            _ = task.ContinueWith(_ => frame.Continue = false, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
            task.GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    });

    private static BlockingCollection<Action> Start()
    {
        var queue = new BlockingCollection<Action>();
        var thread = new Thread(() =>
        {
            foreach (var work in queue.GetConsumingEnumerable())
            {
                work();
            }
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        return queue;
    }
}
