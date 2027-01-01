using NexGrades.Data;
using NexGrades.UiTests.Seeding;

namespace NexGrades.UiTests.Harness;

/// <summary>The throwaway database while the app uses it, to check what is stored and not only what is shown.</summary>
internal sealed partial class AppSession
{
    /// <summary>Runs a query on a context of its own.</summary>
    public T Read<T>(Func<AppDbContext, T> query)
    {
        using var context = new SeedContextFactory(DatabasePath).CreateDbContext();
        return query(context);
    }

    /// <summary>Waits until the database holds this, for a write that the page does not confirm.</summary>
    public void WaitForStored(string what, Func<AppDbContext, bool> condition) =>
        Wait.Until($"the database to hold {what}", () => Read(condition));

    /// <summary>
    /// Changes the database behind the app's back. Only for what no page can do and no test can wait for, such as an
    /// unlock that ends in a few seconds.
    /// </summary>
    public void Write(Action<AppDbContext> change)
    {
        using var context = new SeedContextFactory(DatabasePath).CreateDbContext();
        change(context);
        _ = context.SaveChanges();
    }
}
