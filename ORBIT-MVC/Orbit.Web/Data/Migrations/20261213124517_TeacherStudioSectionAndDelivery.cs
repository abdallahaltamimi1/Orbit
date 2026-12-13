using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class TeacherStudioSectionAndDelivery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeliveredAt",
                schema: "ai",
                table: "TeacherStudioDrafts",
                type: "datetimeoffset(3)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SectionId",
                schema: "ai",
                table: "TeacherStudioDrafts",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TeacherStudioDrafts_SectionId",
                schema: "ai",
                table: "TeacherStudioDrafts",
                column: "SectionId");

            migrationBuilder.AddForeignKey(
                name: "FK_TeacherStudioDrafts_Sections_SectionId",
                schema: "ai",
                table: "TeacherStudioDrafts",
                column: "SectionId",
                principalSchema: "dbo",
                principalTable: "Sections",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TeacherStudioDrafts_Sections_SectionId",
                schema: "ai",
                table: "TeacherStudioDrafts");

            migrationBuilder.DropIndex(
                name: "IX_TeacherStudioDrafts_SectionId",
                schema: "ai",
                table: "TeacherStudioDrafts");

            migrationBuilder.DropColumn(
                name: "DeliveredAt",
                schema: "ai",
                table: "TeacherStudioDrafts");

            migrationBuilder.DropColumn(
                name: "SectionId",
                schema: "ai",
                table: "TeacherStudioDrafts");
        }
    }
}
