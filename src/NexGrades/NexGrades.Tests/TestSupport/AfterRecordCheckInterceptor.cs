using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace NexGrades.Tests.TestSupport;

/// <summary>
/// Runs <see cref="Action"/> once, right after the query that looks for the grades and assessments of the buckets, so a
/// test can try to write between that check and the save.
/// </summary>
internal sealed class AfterRecordCheckInterceptor : DbCommandInterceptor
{
    /// <summary>What to do after the check; <see langword="null"/> once it ran.</summary>
    public Func<Task>? Action { get; set; }

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
    {
        if (Action is { } action
            && command.CommandText.Contains("EXISTS", StringComparison.Ordinal)
            && command.CommandText.Contains("\"Assessments\"", StringComparison.Ordinal))
        {
            Action = null;
            await action();
        }

        return result;
    }
}
