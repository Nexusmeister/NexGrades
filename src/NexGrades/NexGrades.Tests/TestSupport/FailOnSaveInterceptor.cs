using Microsoft.EntityFrameworkCore.Diagnostics;

namespace NexGrades.Tests.TestSupport;

/// <summary>
/// Fails the save with the given number while it is <see cref="Armed"/>, before anything of it is written, so a test can
/// show that the saves before it are rolled back.
/// </summary>
/// <param name="number">The save that fails, counted from 1 after arming.</param>
internal sealed class FailOnSaveInterceptor(int number) : SaveChangesInterceptor
{
    private int _saves;

    public bool Armed { get; set; }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (Armed && ++_saves == number)
        {
            throw new InvalidOperationException($"Simulated failure of save {number}.");
        }

        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}
