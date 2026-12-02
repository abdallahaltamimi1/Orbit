using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class TeacherLinkInvitations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TeacherLinkInvitations",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TeacherId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TargetUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Pending", collation: "Latin1_General_100_BIN2"),
                    DecidedById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DecidedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeacherLinkInvitations", x => x.Id);
                    table.CheckConstraint("CK_TeacherLinkInvitations_Decision", "([Status] = 'Pending' AND [DecidedById] IS NULL AND [DecidedAt] IS NULL) OR ([Status] <> 'Pending' AND [DecidedById] IS NOT NULL AND [DecidedAt] IS NOT NULL)");
                    table.CheckConstraint("CK_TeacherLinkInvitations_RecipientDecision", "[Status] NOT IN ('Approved', 'Declined') OR [DecidedById] = [TargetUserId]");
                    table.CheckConstraint("CK_TeacherLinkInvitations_Status", "[Status] IN ('Pending', 'Approved', 'Declined', 'Cancelled')");
                    table.ForeignKey(
                        name: "FK_TeacherLinkInvitations_AcademicYears_SchoolId_AcademicYearId",
                        columns: x => new { x.SchoolId, x.AcademicYearId },
                        principalSchema: "dbo",
                        principalTable: "AcademicYears",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_TeacherLinkInvitations_AspNetUsers_DecidedById",
                        column: x => x.DecidedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TeacherLinkInvitations_AspNetUsers_RequestedById",
                        column: x => x.RequestedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TeacherLinkInvitations_AspNetUsers_TargetUserId",
                        column: x => x.TargetUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TeacherLinkInvitations_Teachers_TeacherId",
                        column: x => x.TeacherId,
                        principalSchema: "dbo",
                        principalTable: "Teachers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_TeacherLinkInvitations_DecidedById",
                schema: "dbo",
                table: "TeacherLinkInvitations",
                column: "DecidedById");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherLinkInvitations_RequestedById",
                schema: "dbo",
                table: "TeacherLinkInvitations",
                column: "RequestedById");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherLinkInvitations_SchoolId_AcademicYearId",
                schema: "dbo",
                table: "TeacherLinkInvitations",
                columns: new[] { "SchoolId", "AcademicYearId" });

            migrationBuilder.CreateIndex(
                name: "IX_TeacherLinkInvitations_SchoolId_TargetUserId",
                schema: "dbo",
                table: "TeacherLinkInvitations",
                columns: new[] { "SchoolId", "TargetUserId" },
                unique: true,
                filter: "[Status] = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherLinkInvitations_TargetUserId_CreatedAt",
                schema: "dbo",
                table: "TeacherLinkInvitations",
                columns: new[] { "TargetUserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_TeacherLinkInvitations_TeacherId",
                schema: "dbo",
                table: "TeacherLinkInvitations",
                column: "TeacherId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TeacherLinkInvitations",
                schema: "dbo");
        }
    }
}
