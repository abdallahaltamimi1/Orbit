using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AssignmentWorksheetLength : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_EducationalAssignments_Text", schema: "dbo", table: "EducationalAssignments");
            migrationBuilder.AlterColumn<string>(
                name: "Instructions",
                schema: "dbo",
                table: "EducationalAssignments",
                type: "nvarchar(max)",
                maxLength: 8000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(4000)",
                oldMaxLength: 4000);
            migrationBuilder.AddCheckConstraint(
                name: "CK_EducationalAssignments_Text", schema: "dbo", table: "EducationalAssignments",
                sql: "LEN(LTRIM(RTRIM([Title]))) > 0 AND LEN(LTRIM(RTRIM([Instructions]))) > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM dbo.EducationalAssignments WHERE DATALENGTH([Instructions]) > 8000) THROW 51000, 'Cannot narrow assignment instructions while longer values exist.', 1;");
            migrationBuilder.DropCheckConstraint(
                name: "CK_EducationalAssignments_Text", schema: "dbo", table: "EducationalAssignments");
            migrationBuilder.AlterColumn<string>(
                name: "Instructions",
                schema: "dbo",
                table: "EducationalAssignments",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldMaxLength: 8000);
            migrationBuilder.AddCheckConstraint(
                name: "CK_EducationalAssignments_Text", schema: "dbo", table: "EducationalAssignments",
                sql: "LEN(LTRIM(RTRIM([Title]))) > 0 AND LEN(LTRIM(RTRIM([Instructions]))) > 0");
        }
    }
}
