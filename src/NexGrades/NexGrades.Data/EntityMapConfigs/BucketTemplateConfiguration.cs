using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NexGrades.Data.Entities;

namespace NexGrades.Data.EntityMapConfigs;

/// <summary>Maps <see cref="BucketTemplate"/> to the BucketTemplates table.</summary>
public class BucketTemplateConfiguration : IEntityTypeConfiguration<BucketTemplate>
{
    /// <summary>Applies the table, column, index and relationship rules for <see cref="BucketTemplate"/>.</summary>
    public void Configure(EntityTypeBuilder<BucketTemplate> builder)
    {
        builder.ToTable("BucketTemplates");

        builder.Property(e => e.Name).IsRequired();

        // Decimal weight maps to TEXT, not REAL, to avoid float drift in weighted averages.
        builder.Property(e => e.Weight).HasColumnType("TEXT");

        builder.Property(e => e.ArchivedOn);

        builder.HasOne(e => e.Subject)
            .WithMany(s => s.BucketTemplates)
            .HasForeignKey(e => e.SubjectId)
            .OnDelete(DeleteBehavior.Restrict);

        // Deliberately without a database constraint: adding one would rebuild the table in several transactions, so an
        // interrupted migration could not be repeated. The Domain guarantees that the parent has the same owner.
        // See docs/decisions/0005-nested-grade-categories-and-grade-levels.md.
        builder.HasOne(e => e.Parent)
            .WithMany(e => e.Children)
            .HasForeignKey(e => e.ParentId)
            .OnDelete(DeleteBehavior.Restrict)
            .ExcludeForeignKeyFromMigrations();
    }
}
