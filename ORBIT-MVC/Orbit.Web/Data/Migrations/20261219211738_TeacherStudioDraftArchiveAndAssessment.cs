using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class TeacherStudioDraftArchiveAndAssessment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ArchivedAt",
                schema: "ai",
                table: "TeacherStudioDrafts",
                type: "datetimeoffset(3)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AssessmentJson",
                schema: "ai",
                table: "TeacherStudioDrafts",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_TeacherStudioDrafts_AssessmentSize",
                schema: "ai",
                table: "TeacherStudioDrafts",
                sql: "[AssessmentJson] IS NULL OR DATALENGTH([AssessmentJson]) <= 131072");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_TeacherStudioDrafts_AssessmentSize",
                schema: "ai",
                table: "TeacherStudioDrafts");

            migrationBuilder.DropColumn(
                name: "ArchivedAt",
                schema: "ai",
                table: "TeacherStudioDrafts");

            migrationBuilder.DropColumn(
                name: "AssessmentJson",
                schema: "ai",
                table: "TeacherStudioDrafts");
        }
    }
}
