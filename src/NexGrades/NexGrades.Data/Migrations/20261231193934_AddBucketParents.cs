using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NexGrades.Data.Migrations;

/// <inheritdoc />
public partial class _20261231193934_AddBucketParents : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "ParentId",
            table: "GradeBuckets",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "ParentId",
            table: "BucketTemplates",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_GradeBuckets_ParentId",
            table: "GradeBuckets",
            column: "ParentId");

        migrationBuilder.CreateIndex(
            name: "IX_BucketTemplates_ParentId",
            table: "BucketTemplates",
            column: "ParentId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_GradeBuckets_ParentId",
            table: "GradeBuckets");

        migrationBuilder.DropIndex(
            name: "IX_BucketTemplates_ParentId",
            table: "BucketTemplates");

        migrationBuilder.DropColumn(
            name: "ParentId",
            table: "GradeBuckets");

        migrationBuilder.DropColumn(
            name: "ParentId",
            table: "BucketTemplates");
    }
}
