using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AdminTextbookMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BookType",
                schema: "ai",
                table: "KnowledgeSources",
                type: "varchar(16)",
                unicode: false,
                maxLength: 16,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "Semester",
                schema: "ai",
                table: "KnowledgeSources",
                type: "varchar(12)",
                unicode: false,
                maxLength: 12,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddCheckConstraint(
                name: "CK_KnowledgeSources_BookType_Values",
                schema: "ai",
                table: "KnowledgeSources",
                sql: "[BookType] IS NULL OR [BookType] IN ('StudentBook', 'Workbook', 'TeacherGuide')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_KnowledgeSources_Semester_Values",
                schema: "ai",
                table: "KnowledgeSources",
                sql: "[Semester] IS NULL OR [Semester] IN ('First', 'Second', 'FullYear')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_KnowledgeSources_BookType_Values",
                schema: "ai",
                table: "KnowledgeSources");

            migrationBuilder.DropCheckConstraint(
                name: "CK_KnowledgeSources_Semester_Values",
                schema: "ai",
                table: "KnowledgeSources");

            migrationBuilder.DropColumn(
                name: "BookType",
                schema: "ai",
                table: "KnowledgeSources");

            migrationBuilder.DropColumn(
                name: "Semester",
                schema: "ai",
                table: "KnowledgeSources");
        }
    }
}
