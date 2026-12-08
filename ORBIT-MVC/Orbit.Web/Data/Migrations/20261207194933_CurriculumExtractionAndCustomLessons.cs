using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class CurriculumExtractionAndCustomLessons : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LessonSource",
                schema: "ai",
                table: "TeacherStudioDrafts",
                type: "varchar(8)",
                unicode: false,
                maxLength: 8,
                nullable: false,
                defaultValue: "Official");

            migrationBuilder.AddColumn<string>(
                name: "UnitTitle",
                schema: "ai",
                table: "TeacherStudioDrafts",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ExtractionId",
                schema: "ai",
                table: "CurriculumNodes",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SourcePageEnd",
                schema: "ai",
                table: "CurriculumNodes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SourcePageStart",
                schema: "ai",
                table: "CurriculumNodes",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CurriculumExtractions",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SourceVersion = table.Column<int>(type: "int", nullable: false),
                    SubjectNodeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Method = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ModelName = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    DraftJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Warnings = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    PublishedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CurriculumExtractions", x => x.Id);
                    table.CheckConstraint("CK_CurriculumExtractions_JsonSize", "DATALENGTH([DraftJson]) <= 262144");
                    table.CheckConstraint("CK_CurriculumExtractions_Method", "[Method] IN ('Model', 'Parser')");
                    table.CheckConstraint("CK_CurriculumExtractions_Status", "[Status] IN ('Draft', 'Published', 'Discarded')");
                    table.ForeignKey(
                        name: "FK_CurriculumExtractions_AspNetUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CurriculumExtractions_AspNetUsers_PublishedByUserId",
                        column: x => x.PublishedByUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CurriculumExtractions_CurriculumNodes_SubjectNodeId",
                        column: x => x.SubjectNodeId,
                        principalSchema: "ai",
                        principalTable: "CurriculumNodes",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CurriculumExtractions_KnowledgeSources_SourceId",
                        column: x => x.SourceId,
                        principalSchema: "ai",
                        principalTable: "KnowledgeSources",
                        principalColumn: "Id");
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_TeacherStudioDrafts_LessonSource",
                schema: "ai",
                table: "TeacherStudioDrafts",
                sql: "[LessonSource] IN ('Official','Custom')");

            migrationBuilder.CreateIndex(
                name: "IX_CurriculumNodes_ExtractionId",
                schema: "ai",
                table: "CurriculumNodes",
                column: "ExtractionId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CurriculumNodes_SourcePages",
                schema: "ai",
                table: "CurriculumNodes",
                sql: "[SourcePageStart] IS NULL OR ([SourcePageStart] >= 1 AND ([SourcePageEnd] IS NULL OR [SourcePageEnd] >= [SourcePageStart]))");

            migrationBuilder.CreateIndex(
                name: "IX_CurriculumExtractions_CreatedByUserId",
                schema: "ai",
                table: "CurriculumExtractions",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CurriculumExtractions_PublishedByUserId",
                schema: "ai",
                table: "CurriculumExtractions",
                column: "PublishedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CurriculumExtractions_SourceId_SourceVersion",
                schema: "ai",
                table: "CurriculumExtractions",
                columns: new[] { "SourceId", "SourceVersion" },
                unique: true,
                filter: "[Status] = 'Draft'");

            migrationBuilder.CreateIndex(
                name: "IX_CurriculumExtractions_SubjectNodeId_Status",
                schema: "ai",
                table: "CurriculumExtractions",
                columns: new[] { "SubjectNodeId", "Status" });

            migrationBuilder.AddForeignKey(
                name: "FK_CurriculumNodes_CurriculumExtractions_ExtractionId",
                schema: "ai",
                table: "CurriculumNodes",
                column: "ExtractionId",
                principalSchema: "ai",
                principalTable: "CurriculumExtractions",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CurriculumNodes_CurriculumExtractions_ExtractionId",
                schema: "ai",
                table: "CurriculumNodes");

            migrationBuilder.DropTable(
                name: "CurriculumExtractions",
                schema: "ai");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TeacherStudioDrafts_LessonSource",
                schema: "ai",
                table: "TeacherStudioDrafts");

            migrationBuilder.DropIndex(
                name: "IX_CurriculumNodes_ExtractionId",
                schema: "ai",
                table: "CurriculumNodes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CurriculumNodes_SourcePages",
                schema: "ai",
                table: "CurriculumNodes");

            migrationBuilder.DropColumn(
                name: "LessonSource",
                schema: "ai",
                table: "TeacherStudioDrafts");

            migrationBuilder.DropColumn(
                name: "UnitTitle",
                schema: "ai",
                table: "TeacherStudioDrafts");

            migrationBuilder.DropColumn(
                name: "ExtractionId",
                schema: "ai",
                table: "CurriculumNodes");

            migrationBuilder.DropColumn(
                name: "SourcePageEnd",
                schema: "ai",
                table: "CurriculumNodes");

            migrationBuilder.DropColumn(
                name: "SourcePageStart",
                schema: "ai",
                table: "CurriculumNodes");
        }
    }
}
