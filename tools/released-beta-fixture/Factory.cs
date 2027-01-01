using Microsoft.EntityFrameworkCore;
using NexGrades.Data;

namespace ReleasedBetaFixture;

internal sealed class Factory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext() => new(options);
}
