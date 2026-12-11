using Microsoft.EntityFrameworkCore;
using NexGrades.Data.Entities;
using NexGrades.Domain.Classes;

namespace NexGrades.Tests.TestSupport;

/// <summary>
/// <see cref="SqliteTestDatabase"/> turns EF's "row limiting operation without OrderBy" warning into an exception,
/// so a Take/First/Single without a deterministic order in Domain code fails the test run (issue 339).
/// </summary>
public class RowLimitingGuardTests
{
    [Fact]
    public async Task TestContext_Throws_ForTakeWithoutOrderBy()
    {
        using var db = new SqliteTestDatabase();
        await using var context = db.CreateContext();

        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SchoolYears.Take(2).ToListAsync());
    }

    [Fact]
    public async Task CreateClassAsync_DoesNotWarnAboutRowLimiting_ForActiveYearLookup()
    {
        // CreateClassAsync reads the Active year with Take(2) to detect duplicates; it must stay ordered.
        using var db = new SqliteTestDatabase();
        await using (var seed = db.CreateContext())
        {
            seed.SchoolYears.Add(new SchoolYear
            {
                Label = "2025/26",
                StartDate = new DateTime(2025, 8, 1),
                EndDate = new DateTime(2026, 7, 31),
                Status = SchoolYearStatus.Active,
            });
            await seed.SaveChangesAsync();
        }

        var service = new ClassService(db.CreateContextFactory());

        var created = await service.CreateClassAsync("Test 5A");

        await using var verify = db.CreateContext();
        Assert.True(await verify.ClassInstances.AnyAsync(c => c.Id == created.Id));
    }
}
