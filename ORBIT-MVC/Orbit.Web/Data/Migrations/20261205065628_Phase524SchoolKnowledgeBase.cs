using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase524SchoolKnowledgeBase : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SchoolKind",
                schema: "ai",
                table: "KnowledgeSources",
                type: "varchar(20)",
                unicode: false,
                maxLength: 20,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddCheckConstraint(
                name: "CK_KnowledgeSources_SchoolKind_Scope",
                schema: "ai",
                table: "KnowledgeSources",
                sql: "[SchoolKind] IS NULL OR [Scope] = 'School'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_KnowledgeSources_SchoolKind_Values",
                schema: "ai",
                table: "KnowledgeSources",
                sql: "[SchoolKind] IS NULL OR [SchoolKind] IN ('Policy', 'Instruction', 'CurriculumResource', 'EducationalMaterial')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_KnowledgeSources_SchoolKind_Scope",
                schema: "ai",
                table: "KnowledgeSources");

            migrationBuilder.DropCheckConstraint(
                name: "CK_KnowledgeSources_SchoolKind_Values",
                schema: "ai",
                table: "KnowledgeSources");

            migrationBuilder.DropColumn(
                name: "SchoolKind",
                schema: "ai",
                table: "KnowledgeSources");
        }
    }
}
