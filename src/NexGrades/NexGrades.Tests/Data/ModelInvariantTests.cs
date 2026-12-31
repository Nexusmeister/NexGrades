using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using NexGrades.Data.Entities;
using NexGrades.Tests.TestSupport;

namespace NexGrades.Tests.Data;

/// <summary>
/// Guards the shape of the EF model against the invariants in AGENTS.md: the school year is derived by traversal,
/// grades are never floating point, a bucket snapshot has no link to its template, and the entity set is the
/// documented one.
/// </summary>
public class ModelInvariantTests
{
    private static IReadOnlyModel CreateModel()
    {
        using var db = new SqliteTestDatabase();
        using var context = db.CreateContext();
        return context.Model;
    }

    private static IEnumerable<IReadOnlyForeignKey> ForeignKeysTo<TPrincipal>(IReadOnlyModel model) =>
        model.GetEntityTypes()
            .SelectMany(e => e.GetForeignKeys())
            .Where(fk => fk.PrincipalEntityType.ClrType == typeof(TPrincipal));

    [Fact]
    public void Model_HasForeignKeysToSchoolYear_OnlyOnClassInstanceNoteAndClassGroup()
    {
        var model = CreateModel();

        var owners = ForeignKeysTo<SchoolYear>(model)
            .Select(fk => $"{fk.DeclaringEntityType.ClrType.Name}.{string.Join(",", fk.Properties.Select(p => p.Name))}")
            .Order(StringComparer.Ordinal)
            .ToList();

        // AGENTS.md says only SchoolYear, ClassInstance and Note carry a SchoolYearId column, and that holds (see the
        // next test). ClassGroup.FoundedInSchoolYearId is the cohort's founding year, not a scoping column, as
        // docs/domain/closed-year-lock-and-audit.md explains; grade data is still reached by traversal.
        Assert.Equal(
            ["ClassGroup.FoundedInSchoolYearId", "ClassInstance.SchoolYearId", "Note.SchoolYearId"],
            owners);
    }

    [Fact]
    public void Model_HasNoPropertyNamedSchoolYearId_OutsideClassInstanceAndNote()
    {
        var model = CreateModel();

        var owners = model.GetEntityTypes()
            .Where(e => e.GetProperties().Any(p => p.Name == "SchoolYearId"))
            .Select(e => e.ClrType.Name)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(["ClassInstance", "Note"], owners);
    }

    [Fact]
    public void Model_HasNoDoubleOrFloatProperties()
    {
        var model = CreateModel();

        var offenders = model.GetEntityTypes()
            .SelectMany(e => e.GetProperties().Select(p => (Entity: e.ClrType.Name, p.Name, Type: Nullable.GetUnderlyingType(p.ClrType) ?? p.ClrType)))
            .Where(x => x.Type == typeof(double) || x.Type == typeof(float))
            .Select(x => $"{x.Entity}.{x.Name}")
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void GradeBucket_HasNoForeignKey_ToBucketTemplate()
    {
        var model = CreateModel();

        // The only foreign key to a template is the template's own parent (decision record 0005).
        var toTemplates = ForeignKeysTo<BucketTemplate>(model)
            .Select(fk => $"{fk.DeclaringEntityType.ClrType.Name}.{string.Join(",", fk.Properties.Select(p => p.Name))}");
        Assert.Equal(["BucketTemplate.ParentId"], toTemplates);
        var bucket = model.FindEntityType(typeof(GradeBucket))!;
        Assert.DoesNotContain(bucket.GetNavigations(), n => n.TargetEntityType.ClrType == typeof(BucketTemplate));
        Assert.DoesNotContain(bucket.GetProperties(), p => p.Name.Contains("Template", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(typeof(GradeBucket))]
    [InlineData(typeof(BucketTemplate))]
    public void ParentId_RefersToItsOwnEntity(Type entityType)
    {
        var model = CreateModel();

        var declaring = model.FindEntityType(entityType)!;
        var parent = Assert.Single(declaring.GetForeignKeys(), fk => fk.Properties.Any(p => p.Name == "ParentId"));

        Assert.Equal(entityType, parent.PrincipalEntityType.ClrType);
        Assert.Equal(DeleteBehavior.Restrict, parent.DeleteBehavior);
        Assert.False(parent.IsRequired);
    }

    [Theory]
    [InlineData(typeof(Grade))]
    [InlineData(typeof(Assessment))]
    [InlineData(typeof(GradeBucket))]
    [InlineData(typeof(SubjectInstance))]
    [InlineData(typeof(FinalGrade))]
    public void Model_HasNoForeignKeyToClassGroup_FromGradeData(Type entityType)
    {
        var model = CreateModel();

        var declaring = model.FindEntityType(entityType)!;

        Assert.DoesNotContain(declaring.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(ClassGroup));
    }

    [Fact]
    public void Model_ContainsOnlyTheKnownEntityTypes()
    {
        var model = CreateModel();

        var names = model.GetEntityTypes().Select(e => e.ClrType.Name).Order(StringComparer.Ordinal).ToList();

        // The 16 entities of AGENTS.md; the model has no other types (no join entities, owned types or keyless types).
        string[] expected =
        [
            nameof(Assessment), nameof(AuditEntry), nameof(BucketTemplate), nameof(ClassGroup), nameof(ClassInstance),
            nameof(Enrollment), nameof(FinalGrade), nameof(Grade), nameof(GradeBucket), nameof(Note), nameof(SchoolYear),
            nameof(Student), nameof(Subject), nameof(SubjectInstance), nameof(SubjectParticipation), nameof(Teacher),
        ];
        Assert.Equal(expected.Order(StringComparer.Ordinal), names);
    }
}
