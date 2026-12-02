using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class AnnualReportCardsFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AnnualReportCards",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EnrollmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VersionNumber = table.Column<int>(type: "int", nullable: false),
                    Semester1CardId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Semester2CardId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SupersedesId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PublishedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrectionReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnnualReportCards", x => x.Id);
                    table.UniqueConstraint("AK_AnnualReportCards_SchoolId_AcademicYearId_Id", x => new { x.SchoolId, x.AcademicYearId, x.Id });
                    table.CheckConstraint("CK_AnnualReportCards_Version", "[VersionNumber] > 0");
                    table.ForeignKey(
                        name: "FK_AnnualReportCards_AnnualReportCards_SupersedesId",
                        column: x => x.SupersedesId,
                        principalSchema: "dbo",
                        principalTable: "AnnualReportCards",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AnnualReportCards_AspNetUsers_PublishedById",
                        column: x => x.PublishedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AnnualReportCards_SemesterReportCards_Semester1CardId",
                        column: x => x.Semester1CardId,
                        principalSchema: "dbo",
                        principalTable: "SemesterReportCards",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AnnualReportCards_SemesterReportCards_Semester2CardId",
                        column: x => x.Semester2CardId,
                        principalSchema: "dbo",
                        principalTable: "SemesterReportCards",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AnnualReportCards_StudentEnrollments_SchoolId_AcademicYearId_EnrollmentId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId },
                        principalSchema: "dbo",
                        principalTable: "StudentEnrollments",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "AnnualReportSubjects",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReportCardId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Semester1Percentage = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    Semester2Percentage = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    AnnualPercentage = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnnualReportSubjects", x => x.Id);
                    table.CheckConstraint("CK_AnnualReportSubjects_Annual", "[AnnualPercentage] BETWEEN 0 AND 100");
                    table.CheckConstraint("CK_AnnualReportSubjects_Semester1", "[Semester1Percentage] BETWEEN 0 AND 100");
                    table.CheckConstraint("CK_AnnualReportSubjects_Semester2", "[Semester2Percentage] BETWEEN 0 AND 100");
                    table.ForeignKey(
                        name: "FK_AnnualReportSubjects_AnnualReportCards_SchoolId_AcademicYearId_ReportCardId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.ReportCardId },
                        principalSchema: "dbo",
                        principalTable: "AnnualReportCards",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "Id" });
                    table.ForeignKey(
                        name: "FK_AnnualReportSubjects_SchoolSubjects_SchoolId_SubjectId",
                        columns: x => new { x.SchoolId, x.SubjectId },
                        principalSchema: "dbo",
                        principalTable: "SchoolSubjects",
                        principalColumns: new[] { "SchoolId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_AnnualReportCards_PublishedById",
                schema: "dbo",
                table: "AnnualReportCards",
                column: "PublishedById");

            migrationBuilder.CreateIndex(
                name: "IX_AnnualReportCards_SchoolId_AcademicYearId_EnrollmentId_VersionNumber",
                schema: "dbo",
                table: "AnnualReportCards",
                columns: new[] { "SchoolId", "AcademicYearId", "EnrollmentId", "VersionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AnnualReportCards_Semester1CardId",
                schema: "dbo",
                table: "AnnualReportCards",
                column: "Semester1CardId");

            migrationBuilder.CreateIndex(
                name: "IX_AnnualReportCards_Semester2CardId",
                schema: "dbo",
                table: "AnnualReportCards",
                column: "Semester2CardId");

            migrationBuilder.CreateIndex(
                name: "IX_AnnualReportCards_SupersedesId",
                schema: "dbo",
                table: "AnnualReportCards",
                column: "SupersedesId");

            migrationBuilder.CreateIndex(
                name: "IX_AnnualReportSubjects_ReportCardId_SubjectId",
                schema: "dbo",
                table: "AnnualReportSubjects",
                columns: new[] { "ReportCardId", "SubjectId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AnnualReportSubjects_SchoolId_AcademicYearId_ReportCardId",
                schema: "dbo",
                table: "AnnualReportSubjects",
                columns: new[] { "SchoolId", "AcademicYearId", "ReportCardId" });

            migrationBuilder.CreateIndex(
                name: "IX_AnnualReportSubjects_SchoolId_SubjectId",
                schema: "dbo",
                table: "AnnualReportSubjects",
                columns: new[] { "SchoolId", "SubjectId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AnnualReportSubjects",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "AnnualReportCards",
                schema: "dbo");
        }
    }
}
