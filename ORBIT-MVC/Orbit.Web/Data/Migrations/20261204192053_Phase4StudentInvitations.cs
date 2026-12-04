using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase4StudentInvitations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "StudentLinkInvitations",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StudentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TargetUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    DecidedById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DecidedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentLinkInvitations", x => x.Id);
                    table.CheckConstraint("CK_StudentLinkInvitations_Consent", "[Status] NOT IN ('Approved','Declined') OR [DecidedById]=[TargetUserId]");
                    table.CheckConstraint("CK_StudentLinkInvitations_Decision", "([Status]='Pending' AND [DecidedById] IS NULL AND [DecidedAt] IS NULL) OR ([Status]<>'Pending' AND [DecidedById] IS NOT NULL AND [DecidedAt] IS NOT NULL)");
                    table.CheckConstraint("CK_StudentLinkInvitations_Status", "[Status] IN ('Pending','Approved','Declined','Cancelled')");
                    table.ForeignKey(
                        name: "FK_StudentLinkInvitations_AcademicYears_SchoolId_AcademicYearId",
                        columns: x => new { x.SchoolId, x.AcademicYearId },
                        principalSchema: "dbo",
                        principalTable: "AcademicYears",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_StudentLinkInvitations_AspNetUsers_DecidedById",
                        column: x => x.DecidedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StudentLinkInvitations_AspNetUsers_RequestedById",
                        column: x => x.RequestedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StudentLinkInvitations_AspNetUsers_TargetUserId",
                        column: x => x.TargetUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StudentLinkInvitations_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StudentLinkInvitations_Sections_SchoolId_AcademicYearId_SectionId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.SectionId },
                        principalSchema: "dbo",
                        principalTable: "Sections",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "Id" });
                    table.ForeignKey(
                        name: "FK_StudentLinkInvitations_Students_StudentId",
                        column: x => x.StudentId,
                        principalSchema: "dbo",
                        principalTable: "Students",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_StudentLinkInvitations_DecidedById",
                schema: "dbo",
                table: "StudentLinkInvitations",
                column: "DecidedById");

            migrationBuilder.CreateIndex(
                name: "IX_StudentLinkInvitations_RequestedById",
                schema: "dbo",
                table: "StudentLinkInvitations",
                column: "RequestedById");

            migrationBuilder.CreateIndex(
                name: "IX_StudentLinkInvitations_SchoolId_AcademicYearId_SectionId",
                schema: "dbo",
                table: "StudentLinkInvitations",
                columns: new[] { "SchoolId", "AcademicYearId", "SectionId" });

            migrationBuilder.CreateIndex(
                name: "IX_StudentLinkInvitations_SchoolId_TargetUserId",
                schema: "dbo",
                table: "StudentLinkInvitations",
                columns: new[] { "SchoolId", "TargetUserId" },
                unique: true,
                filter: "[Status]='Pending'");

            migrationBuilder.CreateIndex(
                name: "IX_StudentLinkInvitations_StudentId",
                schema: "dbo",
                table: "StudentLinkInvitations",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_StudentLinkInvitations_TargetUserId_CreatedAt",
                schema: "dbo",
                table: "StudentLinkInvitations",
                columns: new[] { "TargetUserId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM dbo.StudentLinkInvitations)
                    THROW 51006, 'Student invitation rollback would discard consent history.', 1;
                """);
            migrationBuilder.DropTable(
                name: "StudentLinkInvitations",
                schema: "dbo");
        }
    }
}
