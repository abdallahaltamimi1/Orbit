using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class TimetableFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TimetableRevisions",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SavedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SavedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Published = table.Column<bool>(type: "bit", nullable: false),
                    Current = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TimetableRevisions", x => x.Id);
                    table.UniqueConstraint("AK_TimetableRevisions_SchoolId_AcademicYearId_SectionId_Id", x => new { x.SchoolId, x.AcademicYearId, x.SectionId, x.Id });
                    table.ForeignKey(
                        name: "FK_TimetableRevisions_AspNetUsers_SavedById",
                        column: x => x.SavedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TimetableRevisions_Sections_SchoolId_AcademicYearId_SectionId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.SectionId },
                        principalSchema: "dbo",
                        principalTable: "Sections",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "TimetableCells",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RevisionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssignmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolTeacherId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DayNumber = table.Column<byte>(type: "tinyint", nullable: false),
                    PeriodNumber = table.Column<byte>(type: "tinyint", nullable: false),
                    SubjectName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    TeacherName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TimetableCells", x => x.Id);
                    table.UniqueConstraint("AK_TimetableCells_SchoolId_AcademicYearId_SectionId_Id_SchoolTeacherId_DayNumber_PeriodNumber", x => new { x.SchoolId, x.AcademicYearId, x.SectionId, x.Id, x.SchoolTeacherId, x.DayNumber, x.PeriodNumber });
                    table.CheckConstraint("CK_TimetableCells_Day", "[DayNumber] BETWEEN 0 AND 4");
                    table.CheckConstraint("CK_TimetableCells_Period", "[PeriodNumber] BETWEEN 1 AND 7");
                    table.ForeignKey(
                        name: "FK_TimetableCells_TeachingAssignments_SchoolId_AcademicYearId_AssignmentId_SectionId_SubjectId_SchoolTeacherId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.AssignmentId, x.SectionId, x.SubjectId, x.SchoolTeacherId },
                        principalSchema: "dbo",
                        principalTable: "TeachingAssignments",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "Id", "SectionId", "SubjectId", "SchoolTeacherId" });
                    table.ForeignKey(
                        name: "FK_TimetableCells_TimetableRevisions_SchoolId_AcademicYearId_SectionId_RevisionId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.SectionId, x.RevisionId },
                        principalSchema: "dbo",
                        principalTable: "TimetableRevisions",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "SectionId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "PublishedTimetableOccupancy",
                schema: "dbo",
                columns: table => new
                {
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DayNumber = table.Column<byte>(type: "tinyint", nullable: false),
                    PeriodNumber = table.Column<byte>(type: "tinyint", nullable: false),
                    CellId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolTeacherId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PublishedTimetableOccupancy", x => new { x.SchoolId, x.AcademicYearId, x.SectionId, x.DayNumber, x.PeriodNumber });
                    table.ForeignKey(
                        name: "FK_PublishedTimetableOccupancy_TimetableCells_SchoolId_AcademicYearId_SectionId_CellId_SchoolTeacherId_DayNumber_PeriodNumber",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.SectionId, x.CellId, x.SchoolTeacherId, x.DayNumber, x.PeriodNumber },
                        principalSchema: "dbo",
                        principalTable: "TimetableCells",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "SectionId", "Id", "SchoolTeacherId", "DayNumber", "PeriodNumber" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_PublishedTimetableOccupancy_SchoolId_AcademicYearId_SchoolTeacherId_DayNumber_PeriodNumber",
                schema: "dbo",
                table: "PublishedTimetableOccupancy",
                columns: new[] { "SchoolId", "AcademicYearId", "SchoolTeacherId", "DayNumber", "PeriodNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PublishedTimetableOccupancy_SchoolId_AcademicYearId_SectionId_CellId_SchoolTeacherId_DayNumber_PeriodNumber",
                schema: "dbo",
                table: "PublishedTimetableOccupancy",
                columns: new[] { "SchoolId", "AcademicYearId", "SectionId", "CellId", "SchoolTeacherId", "DayNumber", "PeriodNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_TimetableCells_RevisionId_DayNumber_PeriodNumber",
                schema: "dbo",
                table: "TimetableCells",
                columns: new[] { "RevisionId", "DayNumber", "PeriodNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TimetableCells_SchoolId_AcademicYearId_AssignmentId_SectionId_SubjectId_SchoolTeacherId",
                schema: "dbo",
                table: "TimetableCells",
                columns: new[] { "SchoolId", "AcademicYearId", "AssignmentId", "SectionId", "SubjectId", "SchoolTeacherId" });

            migrationBuilder.CreateIndex(
                name: "IX_TimetableCells_SchoolId_AcademicYearId_SectionId_RevisionId",
                schema: "dbo",
                table: "TimetableCells",
                columns: new[] { "SchoolId", "AcademicYearId", "SectionId", "RevisionId" });

            migrationBuilder.CreateIndex(
                name: "IX_TimetableRevisions_SavedById",
                schema: "dbo",
                table: "TimetableRevisions",
                column: "SavedById");

            migrationBuilder.CreateIndex(
                name: "IX_TimetableRevisions_SchoolId_AcademicYearId_SectionId_Published",
                schema: "dbo",
                table: "TimetableRevisions",
                columns: new[] { "SchoolId", "AcademicYearId", "SectionId", "Published" },
                unique: true,
                filter: "[Current] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PublishedTimetableOccupancy",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "TimetableCells",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "TimetableRevisions",
                schema: "dbo");
        }
    }
}
