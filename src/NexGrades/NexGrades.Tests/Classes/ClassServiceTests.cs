using Microsoft.EntityFrameworkCore;
using NexGrades.Data;
using NexGrades.Data.Entities;
using NexGrades.Domain.Auditing;
using NexGrades.Domain.Classes;
using NexGrades.Domain.Exceptions;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Classes;

public class ClassServiceTests
{
    private static readonly DateTime Now = new(2026, 3, 10, 9, 0, 0);

    private sealed class Env : IDisposable
    {
        public SqliteTestDatabase Db { get; }
        public ClassService Service { get; }

        public Env(bool failAfterClassSave = false)
        {
            var clock = new FixedClock(Now);
            var audit = new ClosedYearAuditInterceptor(clock);
            Db = failAfterClassSave
                ? new SqliteTestDatabase(audit, new ThrowAfterSaveInterceptor<ClassInstance>())
                : new SqliteTestDatabase(audit);
            Service = new ClassService(Db.CreateContextFactory());
        }

        /// <summary>A context without any interceptor, so seeding is allowed in any year state.</summary>
        public AppDbContext SeedContext() =>
            new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(Db.ConnectionString).Options);

        public void Dispose() => Db.Dispose();
    }

    private static async Task<int> SeedYearAsync(Env env, SchoolYearStatus status, int startYear = 2025)
    {
        await using var context = env.SeedContext();
        var year = new SchoolYear
        {
            Label = $"{startYear}/{startYear + 1}",
            StartDate = new DateTime(startYear, 8, 1),
            EndDate = new DateTime(startYear + 1, 7, 31),
            Status = status,
            ClosedOn = status == SchoolYearStatus.Closed ? new DateTime(startYear + 1, 7, 31) : null,
        };
        context.SchoolYears.Add(year);
        await context.SaveChangesAsync();
        return year.Id;
    }

    private static async Task<int> SeedClassAsync(
        Env env,
        SchoolYearStatus status = SchoolYearStatus.Active,
        ClassInstanceStatus classStatus = ClassInstanceStatus.Active,
        DateTime? unlockedUntil = null,
        string name = "Test 5A")
    {
        await using var context = env.SeedContext();
        var year = new SchoolYear
        {
            Label = "2025/26",
            StartDate = new DateTime(2025, 8, 1),
            EndDate = new DateTime(2026, 7, 31),
            Status = status,
            UnlockedUntil = unlockedUntil,
            ClosedOn = status == SchoolYearStatus.Closed ? new DateTime(2026, 7, 31) : null,
        };
        var group = new ClassGroup { CohortLabel = "Cohort Test", FoundedInSchoolYear = year };
        var instance = new ClassInstance
        {
            ClassGroup = group,
            SchoolYear = year,
            Name = name,
            Status = classStatus,
        };
        context.AddRange(year, group, instance);
        await context.SaveChangesAsync();
        return instance.Id;
    }

    private static async Task<ClassInstance> LoadInstanceAsync(Env env, int id)
    {
        await using var context = env.Db.CreateContext();
        return await context.ClassInstances.AsNoTracking().SingleAsync(ci => ci.Id == id);
    }

    private static async Task<List<AuditEntry>> ClassAuditEntriesAsync(Env env)
    {
        await using var context = env.Db.CreateContext();
        return await context.AuditEntries.AsNoTracking()
            .Where(a => a.EntityType == nameof(ClassInstance)).ToListAsync();
    }

    private static async Task AssertNoClassRowsAsync(Env env)
    {
        await using var context = env.Db.CreateContext();
        Assert.Equal(0, await context.ClassGroups.CountAsync());
        Assert.Equal(0, await context.ClassInstances.CountAsync());
    }

    // ---------- CreateClassAsync ----------

    [Fact]
    public async Task CreateClassAsync_CreatesGroupAndInstance_InActiveYear()
    {
        using var env = new Env();
        await SeedYearAsync(env, SchoolYearStatus.Closed, 2023);
        await SeedYearAsync(env, SchoolYearStatus.Planned, 2026);
        var activeYearId = await SeedYearAsync(env, SchoolYearStatus.Active, 2025);

        var created = await env.Service.CreateClassAsync("Test 7B");

        await using var verify = env.Db.CreateContext();
        var instance = await verify.ClassInstances.AsNoTracking().SingleAsync();
        Assert.Equal(created.Id, instance.Id);
        Assert.Equal("Test 7B", instance.Name);
        Assert.Equal(activeYearId, instance.SchoolYearId);
        Assert.Equal(ClassInstanceStatus.Active, instance.Status);
        Assert.Null(instance.TeacherId);
        var group = await verify.ClassGroups.AsNoTracking().SingleAsync();
        Assert.Equal(group.Id, instance.ClassGroupId);
        Assert.Equal("Test 7B", group.CohortLabel);
        Assert.Equal(activeYearId, group.FoundedInSchoolYearId);
    }

    [Fact]
    public async Task CreateClassAsync_TrimsName()
    {
        using var env = new Env();
        await SeedYearAsync(env, SchoolYearStatus.Active);

        await env.Service.CreateClassAsync("  Test 7B \t");

        await using var verify = env.Db.CreateContext();
        Assert.Equal("Test 7B", (await verify.ClassInstances.AsNoTracking().SingleAsync()).Name);
        Assert.Equal("Test 7B", (await verify.ClassGroups.AsNoTracking().SingleAsync()).CohortLabel);
    }

    [Fact]
    public async Task CreateClassAsync_Throws_WhenNoActiveYear()
    {
        using var env = new Env();
        await SeedYearAsync(env, SchoolYearStatus.Planned, 2026);
        await SeedYearAsync(env, SchoolYearStatus.Closed, 2024);

        await Assert.ThrowsAsync<InvariantViolationException>(() => env.Service.CreateClassAsync("Test 7B"));

        await AssertNoClassRowsAsync(env);
    }

    [Fact]
    public async Task CreateClassAsync_Throws_WhenMoreThanOneActiveYear()
    {
        using var env = new Env();
        await SeedYearAsync(env, SchoolYearStatus.Active, 2024);
        await SeedYearAsync(env, SchoolYearStatus.Active, 2025);

        await Assert.ThrowsAsync<InvariantViolationException>(() => env.Service.CreateClassAsync("Test 7B"));

        await AssertNoClassRowsAsync(env);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public async Task CreateClassAsync_Throws_ForEmptyOrWhitespaceName(string name)
    {
        using var env = new Env();
        await SeedYearAsync(env, SchoolYearStatus.Active);

        await Assert.ThrowsAsync<InvariantViolationException>(() => env.Service.CreateClassAsync(name));

        await AssertNoClassRowsAsync(env);
    }

    [Fact]
    public async Task CreateClassAsync_PersistsNothing_WhenSaveFailsBeforeCommit()
    {
        using var env = new Env(failAfterClassSave: true);
        await SeedYearAsync(env, SchoolYearStatus.Active);

        await Assert.ThrowsAsync<InvalidOperationException>(() => env.Service.CreateClassAsync("Test 7B"));

        await AssertNoClassRowsAsync(env);
    }

    // ---------- RenameClassAsync ----------

    [Fact]
    public async Task RenameClassAsync_UpdatesInstanceName_AndLeavesCohortLabel()
    {
        using var env = new Env();
        var id = await SeedClassAsync(env);

        await env.Service.RenameClassAsync(id, "  Test 5C ");

        var instance = await LoadInstanceAsync(env, id);
        Assert.Equal("Test 5C", instance.Name);
        await using var verify = env.Db.CreateContext();
        Assert.Equal("Cohort Test", (await verify.ClassGroups.AsNoTracking().SingleAsync()).CohortLabel);
    }

    [Fact]
    public async Task RenameClassAsync_Throws_ForUnknownClass()
    {
        using var env = new Env();
        await SeedClassAsync(env);

        await Assert.ThrowsAsync<InvariantViolationException>(() => env.Service.RenameClassAsync(9999, "Test 5C"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task RenameClassAsync_Throws_ForEmptyName(string name)
    {
        using var env = new Env();
        var id = await SeedClassAsync(env);

        await Assert.ThrowsAsync<InvariantViolationException>(() => env.Service.RenameClassAsync(id, name));

        Assert.Equal("Test 5A", (await LoadInstanceAsync(env, id)).Name);
    }

    [Theory]
    [InlineData(ClassInstanceStatus.RolledForward)]
    [InlineData(ClassInstanceStatus.Archived)]
    public async Task RenameClassAsync_Throws_ForNonActiveInstance(ClassInstanceStatus status)
    {
        using var env = new Env();
        var id = await SeedClassAsync(env, classStatus: status);

        var exception = await Assert.ThrowsAsync<ClassNotRenamableException>(() => env.Service.RenameClassAsync(id, "Test 5C"));

        Assert.Equal(status, exception.Status);
        Assert.Equal("Test 5A", (await LoadInstanceAsync(env, id)).Name);
        Assert.Empty(await ClassAuditEntriesAsync(env));
    }

    [Fact]
    public async Task RenameClassAsync_Throws_ForLockedClosedYear()
    {
        using var env = new Env();
        var id = await SeedClassAsync(env, SchoolYearStatus.Closed);

        await Assert.ThrowsAsync<ClosedYearException>(() => env.Service.RenameClassAsync(id, "Test 5C"));

        Assert.Equal("Test 5A", (await LoadInstanceAsync(env, id)).Name);
        Assert.Empty(await ClassAuditEntriesAsync(env));
    }

    [Fact]
    public async Task RenameClassAsync_WritesAuditEntry_ForUnlockedClosedYear()
    {
        using var env = new Env();
        var id = await SeedClassAsync(env, SchoolYearStatus.Closed, unlockedUntil: Now.AddDays(1));

        await env.Service.RenameClassAsync(id, "Test 5C");

        Assert.Equal("Test 5C", (await LoadInstanceAsync(env, id)).Name);
        var entry = Assert.Single(await ClassAuditEntriesAsync(env));
        Assert.Equal(id, entry.EntityId);
        Assert.Equal("Name", entry.Field);
        Assert.Equal("Test 5A", entry.OldValue);
        Assert.Equal("Test 5C", entry.NewValue);
    }

    [Fact]
    public async Task RenameClassAsync_WritesNothing_WhenNameUnchanged()
    {
        using var env = new Env();
        var id = await SeedClassAsync(env, SchoolYearStatus.Closed, unlockedUntil: Now.AddDays(1));

        await env.Service.RenameClassAsync(id, " Test 5A ");

        Assert.Equal("Test 5A", (await LoadInstanceAsync(env, id)).Name);
        Assert.Empty(await ClassAuditEntriesAsync(env));
    }

    // ---------- SetGradeLevelAsync ----------

    [Fact]
    public async Task SetGradeLevelAsync_StoresTheLevel_AndNullClearsIt()
    {
        using var env = new Env();
        var id = await SeedClassAsync(env, name: "1/2");

        await env.Service.SetGradeLevelAsync(id, GradeLevels.Max);
        Assert.Equal(GradeLevels.Max, (await LoadInstanceAsync(env, id)).GradeLevelOverride);

        await env.Service.SetGradeLevelAsync(id, null);
        Assert.Null((await LoadInstanceAsync(env, id)).GradeLevelOverride);
        Assert.Empty(await ClassAuditEntriesAsync(env));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(14)]
    public async Task SetGradeLevelAsync_Throws_ForALevelOutOfRange(int level)
    {
        using var env = new Env();
        var id = await SeedClassAsync(env);

        await Assert.ThrowsAsync<InvariantViolationException>(() => env.Service.SetGradeLevelAsync(id, level));

        Assert.Null((await LoadInstanceAsync(env, id)).GradeLevelOverride);
    }

    [Fact]
    public async Task SetGradeLevelAsync_Throws_ForUnknownClass()
    {
        using var env = new Env();

        await Assert.ThrowsAsync<InvariantViolationException>(() => env.Service.SetGradeLevelAsync(9999, 5));
    }

    [Theory]
    [InlineData(ClassInstanceStatus.RolledForward)]
    [InlineData(ClassInstanceStatus.Archived)]
    public async Task SetGradeLevelAsync_Throws_ForNonActiveInstance(ClassInstanceStatus status)
    {
        using var env = new Env();
        var id = await SeedClassAsync(env, classStatus: status);

        await Assert.ThrowsAsync<InvariantViolationException>(() => env.Service.SetGradeLevelAsync(id, 5));

        Assert.Null((await LoadInstanceAsync(env, id)).GradeLevelOverride);
    }

    [Fact]
    public async Task SetGradeLevelAsync_Throws_ForLockedClosedYear()
    {
        using var env = new Env();
        var id = await SeedClassAsync(env, SchoolYearStatus.Closed);

        await Assert.ThrowsAsync<ClosedYearException>(() => env.Service.SetGradeLevelAsync(id, 5));

        Assert.Null((await LoadInstanceAsync(env, id)).GradeLevelOverride);
        Assert.Empty(await ClassAuditEntriesAsync(env));
    }

    [Fact]
    public async Task SetGradeLevelAsync_WritesAuditEntry_ForUnlockedClosedYear()
    {
        using var env = new Env();
        var id = await SeedClassAsync(env, SchoolYearStatus.Closed, unlockedUntil: Now.AddDays(1));

        await env.Service.SetGradeLevelAsync(id, 5);
        await env.Service.SetGradeLevelAsync(id, 5);

        Assert.Equal(5, (await LoadInstanceAsync(env, id)).GradeLevelOverride);
        var entry = Assert.Single(await ClassAuditEntriesAsync(env));
        Assert.Equal(id, entry.EntityId);
        Assert.Equal("GradeLevelOverride", entry.Field);
        Assert.Null(entry.OldValue);
        Assert.Equal("5", entry.NewValue);
    }

    // ---------- Name length ----------

    private static readonly string Name20 = new('a', ClassService.MaxNameLength);
    private static readonly string Name21 = new('a', ClassService.MaxNameLength + 1);

    [Fact]
    public async Task CreateClassAsync_CreatesClass_ForNameOfExactlyMaxLength()
    {
        using var env = new Env();
        await SeedYearAsync(env, SchoolYearStatus.Active);

        await env.Service.CreateClassAsync(Name20);

        await using var verify = env.Db.CreateContext();
        Assert.Equal(Name20, (await verify.ClassInstances.AsNoTracking().SingleAsync()).Name);
    }

    [Fact]
    public async Task CreateClassAsync_Throws_ForNameOneOverMaxLength()
    {
        using var env = new Env();
        await SeedYearAsync(env, SchoolYearStatus.Active);

        await Assert.ThrowsAsync<InvariantViolationException>(() => env.Service.CreateClassAsync(Name21));

        await AssertNoClassRowsAsync(env);
    }

    [Fact]
    public async Task CreateClassAsync_TrimsPaddingBeforeCheckingLength()
    {
        using var env = new Env();
        await SeedYearAsync(env, SchoolYearStatus.Active);

        await env.Service.CreateClassAsync("  " + Name20 + "  ");

        await using var verify = env.Db.CreateContext();
        Assert.Equal(Name20, (await verify.ClassInstances.AsNoTracking().SingleAsync()).Name);
    }

    [Fact]
    public async Task RenameClassAsync_Renames_ToNameOfExactlyMaxLength()
    {
        using var env = new Env();
        var id = await SeedClassAsync(env);

        await env.Service.RenameClassAsync(id, " " + Name20 + " ");

        Assert.Equal(Name20, (await LoadInstanceAsync(env, id)).Name);
    }

    [Fact]
    public async Task RenameClassAsync_Throws_ForNameOneOverMaxLength()
    {
        using var env = new Env();
        var id = await SeedClassAsync(env);

        await Assert.ThrowsAsync<InvariantViolationException>(() => env.Service.RenameClassAsync(id, Name21));

        Assert.Equal("Test 5A", (await LoadInstanceAsync(env, id)).Name);
    }

    [Fact]
    public async Task RenameClassAsync_IsNoOp_ForUnchangedLegacyNameLongerThanMax()
    {
        using var env = new Env();
        var legacy = new string('L', 30);
        var id = await SeedClassAsync(env, SchoolYearStatus.Closed, unlockedUntil: Now.AddDays(1), name: legacy);

        await env.Service.RenameClassAsync(id, "  " + legacy + " ");

        Assert.Equal(legacy, (await LoadInstanceAsync(env, id)).Name);
        Assert.Empty(await ClassAuditEntriesAsync(env));
    }

    [Fact]
    public async Task RenameClassAsync_Throws_WhenLegacyLongNameChangesToAnotherLongName()
    {
        using var env = new Env();
        var legacy = new string('L', 30);
        var id = await SeedClassAsync(env, name: legacy);

        await Assert.ThrowsAsync<InvariantViolationException>(() => env.Service.RenameClassAsync(id, new string('M', 30)));

        Assert.Equal(legacy, (await LoadInstanceAsync(env, id)).Name);
    }

    [Fact]
    public async Task RenameClassAsync_Renames_FromLegacyLongNameToShortName()
    {
        using var env = new Env();
        var id = await SeedClassAsync(env, name: new string('L', 30));

        await env.Service.RenameClassAsync(id, "Test 5C");

        Assert.Equal("Test 5C", (await LoadInstanceAsync(env, id)).Name);
    }

    // ---------- GetRenameStateAsync ----------

    private static async Task<int> SeedInstanceInNewYearAsync(Env env, int groupId, int startYear, string name)
    {
        await using var context = env.SeedContext();
        var year = new SchoolYear
        {
            Label = $"{startYear}/{startYear + 1}",
            StartDate = new DateTime(startYear, 8, 1),
            EndDate = new DateTime(startYear + 1, 7, 31),
            Status = SchoolYearStatus.Planned,
        };
        var instance = new ClassInstance { ClassGroupId = groupId, SchoolYear = year, Name = name };
        context.AddRange(year, instance);
        await context.SaveChangesAsync();
        return instance.Id;
    }

    private static async Task<int> GroupIdOfAsync(Env env, int classId) =>
        (await LoadInstanceAsync(env, classId)).ClassGroupId;

    [Fact]
    public async Task GetRenameStateAsync_ReturnsActiveWithoutSuccessor_ForActiveInstance()
    {
        using var env = new Env();
        var id = await SeedClassAsync(env);
        await SeedInstanceInNewYearAsync(env, await GroupIdOfAsync(env, id), 2026, "Test 6A");

        var state = await env.Service.GetRenameStateAsync(id);

        Assert.Equal(ClassInstanceStatus.Active, state.Status);
        Assert.Null(state.SuccessorName);
    }

    [Fact]
    public async Task GetRenameStateAsync_ReturnsSuccessorName_ForRolledForwardInstance()
    {
        using var env = new Env();
        var id = await SeedClassAsync(env, classStatus: ClassInstanceStatus.RolledForward);
        await SeedInstanceInNewYearAsync(env, await GroupIdOfAsync(env, id), 2026, "Test 6A");

        var state = await env.Service.GetRenameStateAsync(id);

        Assert.Equal(ClassInstanceStatus.RolledForward, state.Status);
        Assert.Equal("Test 6A", state.SuccessorName);
    }

    [Fact]
    public async Task GetRenameStateAsync_ReturnsNullSuccessor_ForRolledForwardInstanceWithoutSuccessor()
    {
        using var env = new Env();
        var id = await SeedClassAsync(env, classStatus: ClassInstanceStatus.RolledForward);

        var state = await env.Service.GetRenameStateAsync(id);

        Assert.Equal(ClassInstanceStatus.RolledForward, state.Status);
        Assert.Null(state.SuccessorName);
    }

    [Fact]
    public async Task GetRenameStateAsync_IgnoresInstanceOfAnotherGroup_ForRolledForwardInstance()
    {
        using var env = new Env();
        var id = await SeedClassAsync(env, classStatus: ClassInstanceStatus.RolledForward);
        var otherId = await SeedClassAsync(env, name: "Test 7B");
        await SeedInstanceInNewYearAsync(env, await GroupIdOfAsync(env, otherId), 2026, "Test 8B");

        var state = await env.Service.GetRenameStateAsync(id);

        Assert.Null(state.SuccessorName);
    }

    [Fact]
    public async Task GetRenameStateAsync_ReturnsNullSuccessor_ForArchivedInstance()
    {
        using var env = new Env();
        var id = await SeedClassAsync(env, classStatus: ClassInstanceStatus.Archived);
        await SeedInstanceInNewYearAsync(env, await GroupIdOfAsync(env, id), 2026, "Test 6A");

        var state = await env.Service.GetRenameStateAsync(id);

        Assert.Equal(ClassInstanceStatus.Archived, state.Status);
        Assert.Null(state.SuccessorName);
    }

    [Fact]
    public async Task GetRenameStateAsync_PicksEarliestLaterYear_WhenTwoLaterYearsExist()
    {
        using var env = new Env();
        var id = await SeedClassAsync(env, classStatus: ClassInstanceStatus.RolledForward);
        var groupId = await GroupIdOfAsync(env, id);
        await SeedInstanceInNewYearAsync(env, groupId, 2027, "Test 7A");
        await SeedInstanceInNewYearAsync(env, groupId, 2026, "Test 6A");

        var state = await env.Service.GetRenameStateAsync(id);

        Assert.Equal("Test 6A", state.SuccessorName);
    }

    [Fact]
    public async Task GetRenameStateAsync_Throws_ForUnknownClass()
    {
        using var env = new Env();

        await Assert.ThrowsAsync<InvariantViolationException>(() => env.Service.GetRenameStateAsync(12345));
    }

    // ---------- HasActiveClassInActiveYearAsync ----------

    [Fact]
    public async Task HasActiveClassInActiveYearAsync_ReturnsTrue_WhenActiveYearHasActiveClass()
    {
        using var env = new Env();
        await SeedClassAsync(env);

        Assert.True(await env.Service.HasActiveClassInActiveYearAsync());
    }

    [Fact]
    public async Task HasActiveClassInActiveYearAsync_ReturnsFalse_WhenNoClassExists()
    {
        using var env = new Env();
        await SeedYearAsync(env, SchoolYearStatus.Active);

        Assert.False(await env.Service.HasActiveClassInActiveYearAsync());
    }

    [Fact]
    public async Task HasActiveClassInActiveYearAsync_ReturnsFalse_WhenOnlyPlannedYearHasClass()
    {
        using var env = new Env();
        await SeedYearAsync(env, SchoolYearStatus.Active, 2025);
        await SeedClassAsync(env, SchoolYearStatus.Planned);

        Assert.False(await env.Service.HasActiveClassInActiveYearAsync());
    }

    [Theory]
    [InlineData(ClassInstanceStatus.Archived)]
    [InlineData(ClassInstanceStatus.RolledForward)]
    public async Task HasActiveClassInActiveYearAsync_ReturnsFalse_WhenActiveYearClassIsNotActive(ClassInstanceStatus classStatus)
    {
        using var env = new Env();
        await SeedClassAsync(env, classStatus: classStatus);

        Assert.False(await env.Service.HasActiveClassInActiveYearAsync());
    }

    [Fact]
    public async Task HasActiveClassInActiveYearAsync_ReturnsFalse_WhenOnlyClosedYearHasActiveClass()
    {
        using var env = new Env();
        await SeedYearAsync(env, SchoolYearStatus.Active, 2026);
        await SeedClassAsync(env, SchoolYearStatus.Closed);

        Assert.False(await env.Service.HasActiveClassInActiveYearAsync());
    }

    [Fact]
    public async Task HasActiveClassInActiveYearAsync_ReturnsFalse_WhenNoActiveYearExists()
    {
        using var env = new Env();
        await SeedClassAsync(env, SchoolYearStatus.Closed);
        await SeedYearAsync(env, SchoolYearStatus.Planned, 2027);

        Assert.False(await env.Service.HasActiveClassInActiveYearAsync());
    }
}
