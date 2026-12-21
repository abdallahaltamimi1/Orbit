using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class LearningQuizAttempts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LearningQuizAttempts",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StudentUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CurriculumEditionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurriculumNodeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectCode = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false),
                    GradeCode = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false),
                    Topic = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Language = table.Column<string>(type: "varchar(2)", unicode: false, maxLength: 2, nullable: false),
                    QuizId = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    QuizNumber = table.Column<int>(type: "int", nullable: false),
                    AttemptNumber = table.Column<int>(type: "int", nullable: false),
                    Score = table.Column<int>(type: "int", nullable: false),
                    Total = table.Column<int>(type: "int", nullable: false),
                    QuestionsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LearningQuizAttempts", x => x.Id);
                    table.CheckConstraint("CK_LearningQuizAttempts_Language", "[Language] IN ('ar','en')");
                    table.CheckConstraint("CK_LearningQuizAttempts_Numbers", "[QuizNumber] >= 1 AND [AttemptNumber] >= 1");
                    table.CheckConstraint("CK_LearningQuizAttempts_QuestionsSize", "DATALENGTH([QuestionsJson]) <= 65536");
                    table.CheckConstraint("CK_LearningQuizAttempts_Score", "[Total] BETWEEN 1 AND 10 AND [Score] BETWEEN 0 AND [Total]");
                    table.CheckConstraint("CK_LearningQuizAttempts_Times", "[SubmittedAt] >= [StartedAt]");
                    table.ForeignKey(
                        name: "FK_LearningQuizAttempts_AspNetUsers_StudentUserId",
                        column: x => x.StudentUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_LearningQuizAttempts_CurriculumNodes_CurriculumNodeId",
                        column: x => x.CurriculumNodeId,
                        principalSchema: "ai",
                        principalTable: "CurriculumNodes",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_LearningQuizAttempts_LearningSessions_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "ai",
                        principalTable: "LearningSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_LearningQuizAttempts_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_LearningQuizAttempts_CurriculumNodeId",
                schema: "ai",
                table: "LearningQuizAttempts",
                column: "CurriculumNodeId");

            migrationBuilder.CreateIndex(
                name: "IX_LearningQuizAttempts_SchoolId",
                schema: "ai",
                table: "LearningQuizAttempts",
                column: "SchoolId");

            migrationBuilder.CreateIndex(
                name: "IX_LearningQuizAttempts_SessionId_QuizId_AttemptNumber",
                schema: "ai",
                table: "LearningQuizAttempts",
                columns: new[] { "SessionId", "QuizId", "AttemptNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LearningQuizAttempts_StudentUserId_SubjectCode_SubmittedAt",
                schema: "ai",
                table: "LearningQuizAttempts",
                columns: new[] { "StudentUserId", "SubjectCode", "SubmittedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LearningQuizAttempts",
                schema: "ai");
        }
    }
}
