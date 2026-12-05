using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase526StudentAiLearning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LearningSessions",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StudentUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CurriculumEditionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurriculumNodeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GradeCode = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false),
                    SubjectCode = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false),
                    Topic = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Mode = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    Language = table.Column<string>(type: "varchar(2)", unicode: false, maxLength: 2, nullable: false),
                    Stage = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                    StateJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CorrectCount = table.Column<int>(type: "int", nullable: false),
                    AttemptCount = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    LastActivityAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LearningSessions", x => x.Id);
                    table.CheckConstraint("CK_LearningSessions_Counts", "[CorrectCount] >= 0 AND [AttemptCount] >= 0 AND [CorrectCount] <= [AttemptCount]");
                    table.CheckConstraint("CK_LearningSessions_Mode", "[Mode] IN ('Smart','FromScratch','QuickReview','Examples')");
                    table.CheckConstraint("CK_LearningSessions_Stage", "[Stage] IN ('Discover','Learn','Practice','Understand','Experiment','Master')");
                    table.CheckConstraint("CK_LearningSessions_StateSize", "DATALENGTH([StateJson]) <= 131072");
                    table.ForeignKey(
                        name: "FK_LearningSessions_AspNetUsers_StudentUserId",
                        column: x => x.StudentUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_LearningSessions_CurriculumNodes_CurriculumEditionId",
                        column: x => x.CurriculumEditionId,
                        principalSchema: "ai",
                        principalTable: "CurriculumNodes",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_LearningSessions_CurriculumNodes_CurriculumNodeId",
                        column: x => x.CurriculumNodeId,
                        principalSchema: "ai",
                        principalTable: "CurriculumNodes",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_LearningSessions_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_LearningSessions_CurriculumEditionId",
                schema: "ai",
                table: "LearningSessions",
                column: "CurriculumEditionId");

            migrationBuilder.CreateIndex(
                name: "IX_LearningSessions_CurriculumNodeId",
                schema: "ai",
                table: "LearningSessions",
                column: "CurriculumNodeId");

            migrationBuilder.CreateIndex(
                name: "IX_LearningSessions_SchoolId",
                schema: "ai",
                table: "LearningSessions",
                column: "SchoolId");

            migrationBuilder.CreateIndex(
                name: "IX_LearningSessions_StudentUserId_LastActivityAt",
                schema: "ai",
                table: "LearningSessions",
                columns: new[] { "StudentUserId", "LastActivityAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM [ai].[LearningSessions]) THROW 51026, 'Learning sessions must be archived before downgrade.', 1;");
            migrationBuilder.DropTable(
                name: "LearningSessions",
                schema: "ai");
        }
    }
}
