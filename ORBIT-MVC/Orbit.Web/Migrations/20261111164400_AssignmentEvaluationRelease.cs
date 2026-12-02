using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class AssignmentEvaluationRelease : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "MaximumScore",
                schema: "dbo",
                table: "EducationalAssignments",
                type: "decimal(7,2)",
                precision: 7,
                scale: 2,
                nullable: false,
                defaultValue: 100m);

            migrationBuilder.CreateTable(
                name: "AssignmentEvaluations",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubmissionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EvaluatorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Score = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: false),
                    Feedback = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    State = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ReleasedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssignmentEvaluations", x => x.Id);
                    table.CheckConstraint("CK_AssignmentEvaluations_Score", "[Score] BETWEEN 0 AND 10000");
                    table.CheckConstraint("CK_AssignmentEvaluations_State", "[State] IN ('Draft', 'Published') AND ([State] = 'Draft' OR [ReleasedAt] IS NOT NULL)");
                    table.CheckConstraint("CK_AssignmentEvaluations_Timestamps", "[UpdatedAt] >= [CreatedAt] AND ([ReleasedAt] IS NULL OR [ReleasedAt] BETWEEN [CreatedAt] AND [UpdatedAt])");
                    table.ForeignKey(
                        name: "FK_AssignmentEvaluations_AspNetUsers_EvaluatorId",
                        column: x => x.EvaluatorId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AssignmentEvaluations_AssignmentSubmissions_SubmissionId",
                        column: x => x.SubmissionId,
                        principalSchema: "dbo",
                        principalTable: "AssignmentSubmissions",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AssignmentEvaluationAudits",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EvaluationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Action = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OldScore = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: true),
                    OldFeedback = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    OldState = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: true),
                    NewScore = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: false),
                    NewFeedback = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    NewState = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssignmentEvaluationAudits", x => x.Id);
                    table.CheckConstraint("CK_AssignmentEvaluationAudits_Action", "[Action] IN ('Created','Edited','Published','Corrected') AND (([Action] IN ('Published','Corrected') AND [NewState] = 'Published') OR ([Action] IN ('Created','Edited') AND [NewState] = 'Draft'))");
                    table.CheckConstraint("CK_AssignmentEvaluationAudits_Revision", "[Revision] > 0");
                    table.ForeignKey(
                        name: "FK_AssignmentEvaluationAudits_AspNetUsers_ActorId",
                        column: x => x.ActorId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AssignmentEvaluationAudits_AssignmentEvaluations_EvaluationId",
                        column: x => x.EvaluationId,
                        principalSchema: "dbo",
                        principalTable: "AssignmentEvaluations",
                        principalColumn: "Id");
                });

            migrationBuilder.Sql("""
                EXEC(N'ALTER TABLE [dbo].[EducationalAssignments] ADD CONSTRAINT
                    [CK_EducationalAssignments_MaximumScore] CHECK ([MaximumScore] BETWEEN 0.01 AND 10000);');
                """);

            migrationBuilder.CreateIndex(
                name: "IX_AssignmentEvaluationAudits_ActorId",
                schema: "dbo",
                table: "AssignmentEvaluationAudits",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_AssignmentEvaluationAudits_EvaluationId_Revision",
                schema: "dbo",
                table: "AssignmentEvaluationAudits",
                columns: new[] { "EvaluationId", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AssignmentEvaluations_EvaluatorId",
                schema: "dbo",
                table: "AssignmentEvaluations",
                column: "EvaluatorId");

            migrationBuilder.CreateIndex(
                name: "IX_AssignmentEvaluations_SubmissionId",
                schema: "dbo",
                table: "AssignmentEvaluations",
                column: "SubmissionId",
                unique: true);
            migrationBuilder.Sql("DENY UPDATE, DELETE ON OBJECT::[dbo].[AssignmentEvaluationAudits] TO [public];");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AssignmentEvaluationAudits",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "AssignmentEvaluations",
                schema: "dbo");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EducationalAssignments_MaximumScore",
                schema: "dbo",
                table: "EducationalAssignments");

            migrationBuilder.DropColumn(
                name: "MaximumScore",
                schema: "dbo",
                table: "EducationalAssignments");
        }
    }
}
