using Microsoft.EntityFrameworkCore;
using NexGrades.Data;

namespace NexGrades.UiTests.Seeding;

/// <summary>Opens contexts on the database to fill. Without pooling, so that no handle outlives the seeding.</summary>
internal sealed class SeedContextFactory(string databasePath) : IDbContextFactory<AppDbContext>
{
    private readonly DbContextOptions<AppDbContext> _options =
        new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={databasePath};Pooling=False").Options;

    public AppDbContext CreateDbContext() => new(_options);
}
