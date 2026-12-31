using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class LabExperiments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LabExperimentSessions",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StudentUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExperimentId = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false),
                    Subject = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                    SettingsJson = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Prediction = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                    Observation = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Conclusion = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Feedback = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    TutorAgreed = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    LastActivityAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LabExperimentSessions", x => x.Id);
                    table.CheckConstraint("CK_LabExperimentSessions_Completed", "([Status] = 'Completed' AND [CompletedAt] IS NOT NULL) OR ([Status] = 'Active' AND [CompletedAt] IS NULL)");
                    table.CheckConstraint("CK_LabExperimentSessions_Status", "[Status] IN ('Active','Completed')");
                    table.ForeignKey(
                        name: "FK_LabExperimentSessions_AspNetUsers_StudentUserId",
                        column: x => x.StudentUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "LabMeasurements",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    SettingsJson = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    HandTime = table.Column<double>(type: "float", nullable: true),
                    TakenAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LabMeasurements", x => x.Id);
                    table.CheckConstraint("CK_LabMeasurements_Number", "[Number] > 0");
                    table.ForeignKey(
                        name: "FK_LabMeasurements_LabExperimentSessions_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "dbo",
                        principalTable: "LabExperimentSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LabExperimentSessions_StudentUserId_ExperimentId",
                schema: "dbo",
                table: "LabExperimentSessions",
                columns: new[] { "StudentUserId", "ExperimentId" },
                unique: true,
                filter: "[Status] = 'Active'");

            migrationBuilder.CreateIndex(
                name: "IX_LabExperimentSessions_StudentUserId_LastActivityAt",
                schema: "dbo",
                table: "LabExperimentSessions",
                columns: new[] { "StudentUserId", "LastActivityAt" });

            migrationBuilder.CreateIndex(
                name: "IX_LabMeasurements_SessionId_Number",
                schema: "dbo",
                table: "LabMeasurements",
                columns: new[] { "SessionId", "Number" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LabMeasurements",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "LabExperimentSessions",
                schema: "dbo");
        }
    }
}
