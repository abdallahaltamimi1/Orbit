using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class LessonPlannerTemplatesAndResources : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LessonPlanResources",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LessonPlanId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    ContentType = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Size = table.Column<int>(type: "int", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    UploadedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LessonPlanResources", x => x.Id);
                    table.CheckConstraint("CK_LessonPlanResources_Size", "[Size] > 0 AND [Size] = DATALENGTH([Content])");
                    table.CheckConstraint("CK_LessonPlanResources_Type", "[ContentType] IN ('application/pdf', 'image/jpeg', 'image/png', 'image/webp')");
                    table.ForeignKey(
                        name: "FK_LessonPlanResources_LessonPlans_LessonPlanId",
                        column: x => x.LessonPlanId,
                        principalSchema: "dbo",
                        principalTable: "LessonPlans",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "LessonPlanTemplates",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TeacherId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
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
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LessonPlanTemplates", x => x.Id);
                    table.CheckConstraint("CK_LessonPlanTemplates_Duration", "[DurationMinutes] BETWEEN 10 AND 240");
                    table.ForeignKey(
                        name: "FK_LessonPlanTemplates_AspNetUsers_TeacherId",
                        column: x => x.TeacherId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_LessonPlanResources_LessonPlanId",
                schema: "dbo",
                table: "LessonPlanResources",
                column: "LessonPlanId");

            migrationBuilder.CreateIndex(
                name: "IX_LessonPlanTemplates_TeacherId_UpdatedAt",
                schema: "dbo",
                table: "LessonPlanTemplates",
                columns: new[] { "TeacherId", "UpdatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LessonPlanResources",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "LessonPlanTemplates",
                schema: "dbo");
        }
    }
}
