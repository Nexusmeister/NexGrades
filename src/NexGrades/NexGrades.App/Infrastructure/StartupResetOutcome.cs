using NexGrades.Domain.Maintenance;

namespace NexGrades.App.Infrastructure;

/// <summary>
/// Remembers what the startup did with a scheduled database reset, so the shell can tell the user once the main window
/// is up. <see cref="StartupDatabaseMigrator"/> records it before anything else runs. It holds only the outcome and the
/// reason category, never a path or any data. Registered as a singleton.
/// </summary>
public sealed class StartupResetOutcome
{
    private readonly Lock _gate = new();
    private DatabaseResetResult _result = new(DatabaseResetOutcome.NotPending);
    private bool _noticeTaken;

    /// <summary>What the startup did; <see cref="DatabaseResetOutcome.NotPending"/> until a reset was looked at.</summary>
    public DatabaseResetResult Result
    {
        get
        {
            lock (_gate)
            {
                return _result;
            }
        }
    }

    /// <summary>Stores the outcome of this start's reset step and re-arms the notice.</summary>
    /// <param name="result">What <see cref="DatabaseResetService"/> reported.</param>
    public void Record(DatabaseResetResult result)
    {
        lock (_gate)
        {
            _result = result;
            _noticeTaken = false;
        }
    }

    /// <summary>
    /// Hands out the abandon reason once, so the user is told a single time per start.
    /// </summary>
    /// <param name="reason">The reason when this call returns <see langword="true"/>.</param>
    /// <returns><see langword="true"/> on the first call after an abandoned reset was recorded; otherwise <see langword="false"/>.</returns>
    public bool TryTakeAbandonedNotice(out DatabaseResetAbandonReason reason)
    {
        lock (_gate)
        {
            if (!_noticeTaken && _result is { Outcome: DatabaseResetOutcome.Abandoned, AbandonReason: { } abandonReason })
            {
                _noticeTaken = true;
                reason = abandonReason;
                return true;
            }
        }

        reason = default;
        return false;
    }
}
