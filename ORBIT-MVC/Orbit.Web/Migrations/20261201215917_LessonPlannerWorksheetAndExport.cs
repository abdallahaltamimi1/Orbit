using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class LessonPlannerWorksheetAndExport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AnswerKey",
                schema: "dbo",
                table: "LessonPlanTemplates",
                type: "nvarchar(max)",
                maxLength: 8000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VideoLinks",
                schema: "dbo",
                table: "LessonPlanTemplates",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Worksheet",
                schema: "dbo",
                table: "LessonPlanTemplates",
                type: "nvarchar(max)",
                maxLength: 8000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AnswerKey",
                schema: "dbo",
                table: "LessonPlans",
                type: "nvarchar(max)",
                maxLength: 8000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VideoLinks",
                schema: "dbo",
                table: "LessonPlans",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Worksheet",
                schema: "dbo",
                table: "LessonPlans",
                type: "nvarchar(max)",
                maxLength: 8000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AnswerKey",
                schema: "dbo",
                table: "LessonPlanTemplates");

            migrationBuilder.DropColumn(
                name: "VideoLinks",
                schema: "dbo",
                table: "LessonPlanTemplates");

            migrationBuilder.DropColumn(
                name: "Worksheet",
                schema: "dbo",
                table: "LessonPlanTemplates");

            migrationBuilder.DropColumn(
                name: "AnswerKey",
                schema: "dbo",
                table: "LessonPlans");

            migrationBuilder.DropColumn(
                name: "VideoLinks",
                schema: "dbo",
                table: "LessonPlans");

            migrationBuilder.DropColumn(
                name: "Worksheet",
                schema: "dbo",
                table: "LessonPlans");
        }
    }
}
