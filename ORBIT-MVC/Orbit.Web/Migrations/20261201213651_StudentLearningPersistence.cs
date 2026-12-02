using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class StudentLearningPersistence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "StudentAchievements",
                schema: "dbo",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Key = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false),
                    Xp = table.Column<int>(type: "int", nullable: false),
                    AwardedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentAchievements", x => new { x.UserId, x.Key });
                    table.CheckConstraint("CK_StudentAchievements_Xp", "[Xp] IN (15,20,30,50)");
                    table.ForeignKey(
                        name: "FK_StudentAchievements_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "StudentLearningProgress",
                schema: "dbo",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TopicKey = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: false),
                    Understood = table.Column<bool>(type: "bit", nullable: false),
                    CorrectQuestions = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentLearningProgress", x => new { x.UserId, x.TopicKey });
                    table.ForeignKey(
                        name: "FK_StudentLearningProgress_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "StudentQuizAttempts",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Answers = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    Correct = table.Column<int>(type: "int", nullable: false),
                    Score = table.Column<int>(type: "int", nullable: false),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentQuizAttempts", x => x.Id);
                    table.CheckConstraint("CK_StudentQuizAttempts_Score", "[Score] BETWEEN 0 AND 100 AND [Correct] BETWEEN 0 AND 3");
                    table.ForeignKey(
                        name: "FK_StudentQuizAttempts_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_StudentQuizAttempts_UserId_SubmittedAt",
                schema: "dbo",
                table: "StudentQuizAttempts",
                columns: new[] { "UserId", "SubmittedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StudentAchievements",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "StudentLearningProgress",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "StudentQuizAttempts",
                schema: "dbo");
        }
    }
}
