using System.Diagnostics;
using System.Windows.Automation;

namespace NexGrades.UiTests.Harness;

/// <summary>Waits for a condition with a timeout. Tests never wait for a fixed time.</summary>
internal static class Wait
{
    /// <summary>How long a condition may take on a slow CI runner before the test fails.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>Probes until the result is not <see langword="null"/> and returns it.</summary>
    /// <param name="what">What is waited for, for the failure message.</param>
    /// <param name="probe">Returns <see langword="null"/> while the condition does not hold.</param>
    /// <param name="timeout">How long to wait; <see cref="DefaultTimeout"/> when omitted.</param>
    public static T Until<T>(string what, Func<T?> probe, TimeSpan? timeout = null)
        where T : class
    {
        var limit = timeout ?? DefaultTimeout;
        var watch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                if (probe() is { } result)
                {
                    return result;
                }
            }
            catch (ElementNotAvailableException)
            {
                // The element was replaced while it was read, for example by a page change. Probe again.
            }

            if (watch.Elapsed > limit)
            {
                throw new TimeoutException($"Timed out after {limit.TotalSeconds:0} s waiting for {what}.");
            }

            Thread.Sleep(PollInterval);
        }
    }

    /// <summary>Probes until <paramref name="condition"/> holds.</summary>
    /// <param name="what">What is waited for, for the failure message.</param>
    /// <param name="condition">The condition.</param>
    /// <param name="timeout">How long to wait; <see cref="DefaultTimeout"/> when omitted.</param>
    public static void Until(string what, Func<bool> condition, TimeSpan? timeout = null) =>
        _ = Until<object>(what, () => condition() ? condition : null, timeout);
}
