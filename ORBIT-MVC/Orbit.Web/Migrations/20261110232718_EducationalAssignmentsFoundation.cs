using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class EducationalAssignmentsFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EducationalAssignments",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Instructions = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, collation: "Latin1_General_100_BIN2"),
                    DueAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EducationalAssignments", x => x.Id);
                    table.UniqueConstraint("AK_EducationalAssignments_Id_ChannelId", x => new { x.Id, x.ChannelId });
                    table.CheckConstraint("CK_EducationalAssignments_State", "([Status] = 'Draft' AND [PublishedAt] IS NULL AND [ClosedAt] IS NULL)\nOR ([Status] = 'Published' AND [PublishedAt] IS NOT NULL AND [ClosedAt] IS NULL)\nOR ([Status] = 'Closed' AND [PublishedAt] IS NOT NULL AND [ClosedAt] >= [PublishedAt])");
                    table.CheckConstraint("CK_EducationalAssignments_Text", "LEN(LTRIM(RTRIM([Title]))) > 0 AND LEN(LTRIM(RTRIM([Instructions]))) > 0");
                    table.ForeignKey(
                        name: "FK_EducationalAssignments_AspNetUsers_CreatedById",
                        column: x => x.CreatedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AssignmentSections",
                schema: "dbo",
                columns: table => new
                {
                    AssignmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssignmentSections", x => new { x.AssignmentId, x.SectionId });
                    table.ForeignKey(
                        name: "FK_AssignmentSections_ChannelSections_ChannelId_SectionId",
                        columns: x => new { x.ChannelId, x.SectionId },
                        principalSchema: "dbo",
                        principalTable: "ChannelSections",
                        principalColumns: new[] { "ChannelId", "SectionId" });
                    table.ForeignKey(
                        name: "FK_AssignmentSections_EducationalAssignments_AssignmentId_ChannelId",
                        columns: x => new { x.AssignmentId, x.ChannelId },
                        principalSchema: "dbo",
                        principalTable: "EducationalAssignments",
                        principalColumns: new[] { "Id", "ChannelId" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_AssignmentSections_AssignmentId_ChannelId",
                schema: "dbo",
                table: "AssignmentSections",
                columns: new[] { "AssignmentId", "ChannelId" });

            migrationBuilder.CreateIndex(
                name: "IX_AssignmentSections_ChannelId_SectionId",
                schema: "dbo",
                table: "AssignmentSections",
                columns: new[] { "ChannelId", "SectionId" });

            migrationBuilder.CreateIndex(
                name: "IX_EducationalAssignments_ChannelId_CreatedAt",
                schema: "dbo",
                table: "EducationalAssignments",
                columns: new[] { "ChannelId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_EducationalAssignments_CreatedById",
                schema: "dbo",
                table: "EducationalAssignments",
                column: "CreatedById");
            migrationBuilder.AddForeignKey(
                name: "FK_EducationalAssignments_Channels_Scope",
                schema: "dbo",
                table: "EducationalAssignments",
                columns: new[] { "SchoolId", "AcademicYearId", "ChannelId", "SubjectId" },
                principalSchema: "dbo",
                principalTable: "Channels",
                principalColumns: new[] { "SchoolId", "AcademicYearId", "Id", "SubjectId" },
                onDelete: ReferentialAction.NoAction);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AssignmentSections",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "EducationalAssignments",
                schema: "dbo");
        }
    }
}
