using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class AcademicMonitoring : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_EnrollmentPlacements_SchoolId_AcademicYearId_EnrollmentId_Id_SectionId",
                schema: "dbo",
                table: "EnrollmentPlacements",
                columns: new[] { "SchoolId", "AcademicYearId", "EnrollmentId", "Id", "SectionId" });

            migrationBuilder.CreateTable(
                name: "MonitoringRecords",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EnrollmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlacementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Classification = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: true, collation: "Latin1_General_100_BIN2"),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MonitoringRecords", x => x.Id);
                    table.CheckConstraint("CK_MonitoringRecords_Classification", "([Kind] = 'Attendance' AND [Classification] IS NOT NULL AND [Classification] IN ('Present','Absent','Late'))\nOR ([Kind] = 'Behavior' AND [Classification] IS NOT NULL AND [Classification] IN ('Positive','Concern','Neutral'))\nOR ([Kind] IN ('Performance','Note') AND [Classification] IS NULL AND LEN(LTRIM(RTRIM([Notes]))) > 0)");
                    table.CheckConstraint("CK_MonitoringRecords_Timestamps", "[UpdatedAt] >= [CreatedAt]");
                    table.ForeignKey(
                        name: "FK_MonitoringRecords_AspNetUsers_CreatedById",
                        column: x => x.CreatedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_MonitoringRecords_EnrollmentPlacements_SchoolId_AcademicYearId_EnrollmentId_PlacementId_SectionId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId, x.PlacementId, x.SectionId },
                        principalSchema: "dbo",
                        principalTable: "EnrollmentPlacements",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "EnrollmentId", "Id", "SectionId" });
                    table.ForeignKey(
                        name: "FK_MonitoringRecords_SchoolSubjects_SchoolId_SubjectId",
                        columns: x => new { x.SchoolId, x.SubjectId },
                        principalSchema: "dbo",
                        principalTable: "SchoolSubjects",
                        principalColumns: new[] { "SchoolId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "MonitoringAudits",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RecordId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Action = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OldClassification = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: true),
                    OldNotes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    NewClassification = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: true),
                    NewNotes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MonitoringAudits", x => x.Id);
                    table.CheckConstraint("CK_MonitoringAudits_Action", "[Action] IN ('Created','Edited')");
                    table.ForeignKey(
                        name: "FK_MonitoringAudits_AspNetUsers_ActorId",
                        column: x => x.ActorId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_MonitoringAudits_MonitoringRecords_RecordId",
                        column: x => x.RecordId,
                        principalSchema: "dbo",
                        principalTable: "MonitoringRecords",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_MonitoringAudits_ActorId",
                schema: "dbo",
                table: "MonitoringAudits",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_MonitoringAudits_RecordId_OccurredAt",
                schema: "dbo",
                table: "MonitoringAudits",
                columns: new[] { "RecordId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MonitoringRecords_CreatedById",
                schema: "dbo",
                table: "MonitoringRecords",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_MonitoringRecords_SchoolId_AcademicYearId_CreatedAt",
                schema: "dbo",
                table: "MonitoringRecords",
                columns: new[] { "SchoolId", "AcademicYearId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MonitoringRecords_SchoolId_AcademicYearId_EnrollmentId_PlacementId_SectionId",
                schema: "dbo",
                table: "MonitoringRecords",
                columns: new[] { "SchoolId", "AcademicYearId", "EnrollmentId", "PlacementId", "SectionId" });

            migrationBuilder.CreateIndex(
                name: "IX_MonitoringRecords_SchoolId_SubjectId",
                schema: "dbo",
                table: "MonitoringRecords",
                columns: new[] { "SchoolId", "SubjectId" });
            migrationBuilder.Sql("DENY UPDATE, DELETE ON OBJECT::[dbo].[MonitoringAudits] TO [public];");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MonitoringAudits",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "MonitoringRecords",
                schema: "dbo");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_EnrollmentPlacements_SchoolId_AcademicYearId_EnrollmentId_Id_SectionId",
                schema: "dbo",
                table: "EnrollmentPlacements");
        }
    }
}
