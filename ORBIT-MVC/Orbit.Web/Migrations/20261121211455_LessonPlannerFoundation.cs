using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class LessonPlannerFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LessonPlans",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TeacherId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TeachingAssignmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Title = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Subject = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Topic = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    GradeLevel = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    DurationMinutes = table.Column<int>(type: "int", nullable: false),
                    Objectives = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    Strategies = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    Activities = table.Column<string>(type: "nvarchar(max)", maxLength: 8000, nullable: false),
                    Materials = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    Assessment = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LessonPlans", x => x.Id);
                    table.CheckConstraint("CK_LessonPlans_Duration", "[DurationMinutes] BETWEEN 10 AND 240");
                    table.CheckConstraint("CK_LessonPlans_Status", "[Status] IN ('Draft','Ready')");
                    table.ForeignKey(
                        name: "FK_LessonPlans_AspNetUsers_TeacherId",
                        column: x => x.TeacherId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_LessonPlans_TeachingAssignments_TeachingAssignmentId",
                        column: x => x.TeachingAssignmentId,
                        principalSchema: "dbo",
                        principalTable: "TeachingAssignments",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "LessonPlanShares",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LessonPlanId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SharedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SharedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RevokedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LessonPlanShares", x => x.Id);
                    table.CheckConstraint("CK_LessonPlanShares_RevokedAt", "[RevokedAt] IS NULL OR [RevokedAt] >= [SharedAt]");
                    table.ForeignKey(
                        name: "FK_LessonPlanShares_AspNetUsers_SharedById",
                        column: x => x.SharedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_LessonPlanShares_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalSchema: "dbo",
                        principalTable: "Channels",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_LessonPlanShares_LessonPlans_LessonPlanId",
                        column: x => x.LessonPlanId,
                        principalSchema: "dbo",
                        principalTable: "LessonPlans",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_LessonPlans_TeacherId_UpdatedAt",
                schema: "dbo",
                table: "LessonPlans",
                columns: new[] { "TeacherId", "UpdatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_LessonPlans_TeachingAssignmentId",
                schema: "dbo",
                table: "LessonPlans",
                column: "TeachingAssignmentId");

            migrationBuilder.CreateIndex(
                name: "IX_LessonPlanShares_ChannelId_RevokedAt",
                schema: "dbo",
                table: "LessonPlanShares",
                columns: new[] { "ChannelId", "RevokedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_LessonPlanShares_LessonPlanId_ChannelId",
                schema: "dbo",
                table: "LessonPlanShares",
                columns: new[] { "LessonPlanId", "ChannelId" },
                unique: true,
                filter: "[RevokedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LessonPlanShares_SharedById",
                schema: "dbo",
                table: "LessonPlanShares",
                column: "SharedById");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LessonPlanShares",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "LessonPlans",
                schema: "dbo");
        }
    }
}
