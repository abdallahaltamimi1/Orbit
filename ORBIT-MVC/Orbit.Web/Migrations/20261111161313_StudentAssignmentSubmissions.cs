using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class StudentAssignmentSubmissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_EducationalAssignments_Id_SchoolId_AcademicYearId",
                schema: "dbo",
                table: "EducationalAssignments",
                columns: new[] { "Id", "SchoolId", "AcademicYearId" });

            migrationBuilder.CreateTable(
                name: "AssignmentSubmissions",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssignmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StudentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(max)", maxLength: 8000, nullable: false),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Late = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssignmentSubmissions", x => x.Id);
                    table.UniqueConstraint("AK_AssignmentSubmissions_Id_StudentId", x => new { x.Id, x.StudentId });
                    table.CheckConstraint("CK_AssignmentSubmissions_Text", "LEN(LTRIM(RTRIM([Text]))) > 0");
                    table.CheckConstraint("CK_AssignmentSubmissions_Timestamps", "[UpdatedAt] >= [SubmittedAt]");
                    table.ForeignKey(
                        name: "FK_AssignmentSubmissions_EducationalAssignments_AssignmentId_SchoolId_AcademicYearId",
                        columns: x => new { x.AssignmentId, x.SchoolId, x.AcademicYearId },
                        principalSchema: "dbo",
                        principalTable: "EducationalAssignments",
                        principalColumns: new[] { "Id", "SchoolId", "AcademicYearId" });
                    table.ForeignKey(
                        name: "FK_AssignmentSubmissions_StudentEnrollments_SchoolId_AcademicYearId_StudentId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.StudentId },
                        principalSchema: "dbo",
                        principalTable: "StudentEnrollments",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "StudentId" });
                });

            migrationBuilder.CreateTable(
                name: "SubmissionAttachments",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubmissionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StudentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    ContentType = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Size = table.Column<int>(type: "int", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubmissionAttachments", x => x.Id);
                    table.CheckConstraint("CK_SubmissionAttachments_Size", "[Size] > 0 AND [Size] = DATALENGTH([Content])");
                    table.CheckConstraint("CK_SubmissionAttachments_Type", "[ContentType] IN ('application/pdf', 'image/jpeg', 'image/png', 'image/webp')");
                    table.ForeignKey(
                        name: "FK_SubmissionAttachments_AssignmentSubmissions_SubmissionId_StudentId",
                        columns: x => new { x.SubmissionId, x.StudentId },
                        principalSchema: "dbo",
                        principalTable: "AssignmentSubmissions",
                        principalColumns: new[] { "Id", "StudentId" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_AssignmentSubmissions_AssignmentId_SchoolId_AcademicYearId",
                schema: "dbo",
                table: "AssignmentSubmissions",
                columns: new[] { "AssignmentId", "SchoolId", "AcademicYearId" });

            migrationBuilder.CreateIndex(
                name: "IX_AssignmentSubmissions_AssignmentId_StudentId",
                schema: "dbo",
                table: "AssignmentSubmissions",
                columns: new[] { "AssignmentId", "StudentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AssignmentSubmissions_SchoolId_AcademicYearId_StudentId",
                schema: "dbo",
                table: "AssignmentSubmissions",
                columns: new[] { "SchoolId", "AcademicYearId", "StudentId" });

            migrationBuilder.CreateIndex(
                name: "IX_SubmissionAttachments_SubmissionId_StudentId",
                schema: "dbo",
                table: "SubmissionAttachments",
                columns: new[] { "SubmissionId", "StudentId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SubmissionAttachments",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "AssignmentSubmissions",
                schema: "dbo");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_EducationalAssignments_Id_SchoolId_AcademicYearId",
                schema: "dbo",
                table: "EducationalAssignments");
        }
    }
}
