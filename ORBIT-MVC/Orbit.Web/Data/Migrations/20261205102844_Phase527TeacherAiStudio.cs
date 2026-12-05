using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase527TeacherAiStudio : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TeacherStudioDrafts",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TeacherUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CurriculumNodeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurriculumEditionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LessonPlanId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    GradeCode = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false),
                    SubjectCode = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false),
                    Topic = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Workflow = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false),
                    Language = table.Column<string>(type: "varchar(2)", unicode: false, maxLength: 2, nullable: false),
                    Strategy = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false),
                    Format = table.Column<string>(type: "varchar(5)", unicode: false, maxLength: 5, nullable: false),
                    DurationMinutes = table.Column<int>(type: "int", nullable: false),
                    SectionsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SourcesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeacherStudioDrafts", x => x.Id);
                    table.CheckConstraint("CK_TeacherStudioDrafts_Duration", "[DurationMinutes] BETWEEN 10 AND 240");
                    table.CheckConstraint("CK_TeacherStudioDrafts_Format", "[Format] IN ('docx','pptx','pdf')");
                    table.CheckConstraint("CK_TeacherStudioDrafts_JsonSize", "DATALENGTH([SectionsJson]) <= 131072 AND DATALENGTH([SourcesJson]) <= 32768");
                    table.CheckConstraint("CK_TeacherStudioDrafts_Language", "[Language] IN ('ar','en')");
                    table.CheckConstraint("CK_TeacherStudioDrafts_Workflow", "[Workflow] IN ('Create','Prepare')");
                    table.ForeignKey(
                        name: "FK_TeacherStudioDrafts_AspNetUsers_TeacherUserId",
                        column: x => x.TeacherUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TeacherStudioDrafts_CurriculumNodes_CurriculumEditionId",
                        column: x => x.CurriculumEditionId,
                        principalSchema: "ai",
                        principalTable: "CurriculumNodes",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TeacherStudioDrafts_CurriculumNodes_CurriculumNodeId",
                        column: x => x.CurriculumNodeId,
                        principalSchema: "ai",
                        principalTable: "CurriculumNodes",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TeacherStudioDrafts_LessonPlans_LessonPlanId",
                        column: x => x.LessonPlanId,
                        principalSchema: "dbo",
                        principalTable: "LessonPlans",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TeacherStudioDrafts_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_TeacherStudioDrafts_CurriculumEditionId",
                schema: "ai",
                table: "TeacherStudioDrafts",
                column: "CurriculumEditionId");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherStudioDrafts_CurriculumNodeId",
                schema: "ai",
                table: "TeacherStudioDrafts",
                column: "CurriculumNodeId");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherStudioDrafts_LessonPlanId",
                schema: "ai",
                table: "TeacherStudioDrafts",
                column: "LessonPlanId");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherStudioDrafts_SchoolId",
                schema: "ai",
                table: "TeacherStudioDrafts",
                column: "SchoolId");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherStudioDrafts_TeacherUserId_UpdatedAt",
                schema: "ai",
                table: "TeacherStudioDrafts",
                columns: new[] { "TeacherUserId", "UpdatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM [ai].[TeacherStudioDrafts]) THROW 51027, 'Teacher AI drafts must be archived before downgrade.', 1;");
            migrationBuilder.DropTable(
                name: "TeacherStudioDrafts",
                schema: "ai");
        }
    }
}
