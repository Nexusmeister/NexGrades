using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NexGrades.Data.Migrations;

/// <inheritdoc />
public partial class _20270101060722_AddGradeLevels : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "GradeLevelOverride",
            table: "ClassInstances",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "GradeLevel",
            table: "BucketTemplates",
            type: "INTEGER",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "GradeLevelOverride",
            table: "ClassInstances");

        migrationBuilder.DropColumn(
            name: "GradeLevel",
            table: "BucketTemplates");
    }
}
