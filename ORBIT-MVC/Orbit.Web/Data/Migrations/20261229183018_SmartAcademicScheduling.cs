using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class SmartAcademicScheduling : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SchedulingPlans",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    ContentJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    DecidedById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DecidedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchedulingPlans", x => x.Id);
                    table.CheckConstraint("CK_SchedulingPlans_Json", "ISJSON([ContentJson]) = 1");
                    table.CheckConstraint("CK_SchedulingPlans_Kind", "[Kind] IN ('Assignments', 'Timetable')");
                    table.CheckConstraint("CK_SchedulingPlans_Status", "[Status] IN ('Draft', 'Applied', 'Published', 'Discarded')");
                    table.ForeignKey(
                        name: "FK_SchedulingPlans_AcademicYears_SchoolId_AcademicYearId",
                        columns: x => new { x.SchoolId, x.AcademicYearId },
                        principalSchema: "dbo",
                        principalTable: "AcademicYears",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_SchedulingPlans_AspNetUsers_CreatedById",
                        column: x => x.CreatedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SchedulingPlans_AspNetUsers_DecidedById",
                        column: x => x.DecidedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SchedulingResources",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Capacity = table.Column<byte>(type: "tinyint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchedulingResources", x => x.Id);
                    table.UniqueConstraint("AK_SchedulingResources_SchoolId_Id", x => new { x.SchoolId, x.Id });
                    table.CheckConstraint("CK_SchedulingResources_Capacity", "[Capacity] BETWEEN 1 AND 20");
                    table.ForeignKey(
                        name: "FK_SchedulingResources_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SchedulingRules",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false),
                    Required = table.Column<bool>(type: "bit", nullable: false),
                    Target = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false),
                    TargetId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Second = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: true),
                    SecondId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Days = table.Column<byte>(type: "tinyint", nullable: false),
                    Periods = table.Column<byte>(type: "tinyint", nullable: false),
                    Count = table.Column<byte>(type: "tinyint", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchedulingRules", x => x.Id);
                    table.CheckConstraint("CK_SchedulingRules_Bits", "[Days] <= 31 AND [Periods] <= 127");
                    table.ForeignKey(
                        name: "FK_SchedulingRules_AcademicYears_SchoolId_AcademicYearId",
                        columns: x => new { x.SchoolId, x.AcademicYearId },
                        principalSchema: "dbo",
                        principalTable: "AcademicYears",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_SchedulingRules_AspNetUsers_CreatedById",
                        column: x => x.CreatedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SchedulingTeachers",
                schema: "dbo",
                columns: table => new
                {
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolTeacherId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MaxPerWeek = table.Column<byte>(type: "tinyint", nullable: true),
                    MaxPerDay = table.Column<byte>(type: "tinyint", nullable: true),
                    UnavailablePeriods = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchedulingTeachers", x => new { x.SchoolId, x.AcademicYearId, x.SchoolTeacherId });
                    table.CheckConstraint("CK_SchedulingTeachers_Day", "[MaxPerDay] IS NULL OR [MaxPerDay] BETWEEN 1 AND 7");
                    table.CheckConstraint("CK_SchedulingTeachers_Unavailable", "[UnavailablePeriods] BETWEEN 0 AND 34359738367");
                    table.CheckConstraint("CK_SchedulingTeachers_Week", "[MaxPerWeek] IS NULL OR [MaxPerWeek] BETWEEN 1 AND 35");
                    table.ForeignKey(
                        name: "FK_SchedulingTeachers_AcademicYears_SchoolId_AcademicYearId",
                        columns: x => new { x.SchoolId, x.AcademicYearId },
                        principalSchema: "dbo",
                        principalTable: "AcademicYears",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_SchedulingTeachers_SchoolTeachers_SchoolId_SchoolTeacherId",
                        columns: x => new { x.SchoolId, x.SchoolTeacherId },
                        principalSchema: "dbo",
                        principalTable: "SchoolTeachers",
                        principalColumns: new[] { "SchoolId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "SchedulingTeacherSubjects",
                schema: "dbo",
                columns: table => new
                {
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolTeacherId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchedulingTeacherSubjects", x => new { x.SchoolId, x.SchoolTeacherId, x.SubjectId });
                    table.ForeignKey(
                        name: "FK_SchedulingTeacherSubjects_SchoolSubjects_SchoolId_SubjectId",
                        columns: x => new { x.SchoolId, x.SubjectId },
                        principalSchema: "dbo",
                        principalTable: "SchoolSubjects",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_SchedulingTeacherSubjects_SchoolTeachers_SchoolId_SchoolTeacherId",
                        columns: x => new { x.SchoolId, x.SchoolTeacherId },
                        principalSchema: "dbo",
                        principalTable: "SchoolTeachers",
                        principalColumns: new[] { "SchoolId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "SchedulingWeeks",
                schema: "dbo",
                columns: table => new
                {
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PeriodsPerDay = table.Column<string>(type: "char(5)", unicode: false, fixedLength: true, maxLength: 5, nullable: false),
                    BlockedPeriods = table.Column<long>(type: "bigint", nullable: false),
                    BreakAfter = table.Column<byte>(type: "tinyint", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchedulingWeeks", x => new { x.SchoolId, x.AcademicYearId });
                    table.CheckConstraint("CK_SchedulingWeeks_Blocked", "[BlockedPeriods] BETWEEN 0 AND 34359738367");
                    table.CheckConstraint("CK_SchedulingWeeks_Break", "[BreakAfter] IS NULL OR [BreakAfter] BETWEEN 1 AND 6");
                    table.CheckConstraint("CK_SchedulingWeeks_Days", "[PeriodsPerDay] LIKE '[0-7][0-7][0-7][0-7][0-7]'");
                    table.ForeignKey(
                        name: "FK_SchedulingWeeks_AcademicYears_SchoolId_AcademicYearId",
                        columns: x => new { x.SchoolId, x.AcademicYearId },
                        principalSchema: "dbo",
                        principalTable: "AcademicYears",
                        principalColumns: new[] { "SchoolId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "SchedulingRequirements",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GradeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Periods = table.Column<byte>(type: "tinyint", nullable: false),
                    MaxPerDay = table.Column<byte>(type: "tinyint", nullable: true),
                    ResourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ResourcePeriods = table.Column<byte>(type: "tinyint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchedulingRequirements", x => x.Id);
                    table.CheckConstraint("CK_SchedulingRequirements_MaxPerDay", "[MaxPerDay] IS NULL OR [MaxPerDay] BETWEEN 1 AND 7");
                    table.CheckConstraint("CK_SchedulingRequirements_Periods", "[Periods] BETWEEN 0 AND 35");
                    table.CheckConstraint("CK_SchedulingRequirements_Resource", "([ResourceId] IS NULL AND [ResourcePeriods] = 0) OR ([ResourceId] IS NOT NULL AND [ResourcePeriods] BETWEEN 1 AND [Periods])");
                    table.ForeignKey(
                        name: "FK_SchedulingRequirements_AcademicYears_SchoolId_AcademicYearId",
                        columns: x => new { x.SchoolId, x.AcademicYearId },
                        principalSchema: "dbo",
                        principalTable: "AcademicYears",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_SchedulingRequirements_Grades_SchoolId_GradeId",
                        columns: x => new { x.SchoolId, x.GradeId },
                        principalSchema: "dbo",
                        principalTable: "Grades",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_SchedulingRequirements_SchedulingResources_SchoolId_ResourceId",
                        columns: x => new { x.SchoolId, x.ResourceId },
                        principalSchema: "dbo",
                        principalTable: "SchedulingResources",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_SchedulingRequirements_SchoolSubjects_SchoolId_SubjectId",
                        columns: x => new { x.SchoolId, x.SubjectId },
                        principalSchema: "dbo",
                        principalTable: "SchoolSubjects",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_SchedulingRequirements_Sections_SchoolId_AcademicYearId_SectionId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.SectionId },
                        principalSchema: "dbo",
                        principalTable: "Sections",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "TimetableCellResources",
                schema: "dbo",
                columns: table => new
                {
                    CellId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ResourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TimetableCellResources", x => x.CellId);
                    table.ForeignKey(
                        name: "FK_TimetableCellResources_SchedulingResources_SchoolId_ResourceId",
                        columns: x => new { x.SchoolId, x.ResourceId },
                        principalSchema: "dbo",
                        principalTable: "SchedulingResources",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_TimetableCellResources_TimetableCells_CellId",
                        column: x => x.CellId,
                        principalSchema: "dbo",
                        principalTable: "TimetableCells",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_SchedulingPlans_CreatedById",
                schema: "dbo",
                table: "SchedulingPlans",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_SchedulingPlans_DecidedById",
                schema: "dbo",
                table: "SchedulingPlans",
                column: "DecidedById");

            migrationBuilder.CreateIndex(
                name: "IX_SchedulingPlans_SchoolId_AcademicYearId_Kind_CreatedAt",
                schema: "dbo",
                table: "SchedulingPlans",
                columns: new[] { "SchoolId", "AcademicYearId", "Kind", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SchedulingRequirements_SchoolId_GradeId",
                schema: "dbo",
                table: "SchedulingRequirements",
                columns: new[] { "SchoolId", "GradeId" });

            migrationBuilder.CreateIndex(
                name: "IX_SchedulingRequirements_SchoolId_ResourceId",
                schema: "dbo",
                table: "SchedulingRequirements",
                columns: new[] { "SchoolId", "ResourceId" });

            migrationBuilder.CreateIndex(
                name: "IX_SchedulingRequirements_SchoolId_SubjectId",
                schema: "dbo",
                table: "SchedulingRequirements",
                columns: new[] { "SchoolId", "SubjectId" });

            migrationBuilder.CreateIndex(
                name: "UX_SchedulingRequirements_Grade",
                schema: "dbo",
                table: "SchedulingRequirements",
                columns: new[] { "SchoolId", "AcademicYearId", "GradeId", "SubjectId" },
                unique: true,
                filter: "[SectionId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_SchedulingRequirements_Section",
                schema: "dbo",
                table: "SchedulingRequirements",
                columns: new[] { "SchoolId", "AcademicYearId", "SectionId", "SubjectId" },
                unique: true,
                filter: "[SectionId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SchedulingResources_SchoolId_Name",
                schema: "dbo",
                table: "SchedulingResources",
                columns: new[] { "SchoolId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SchedulingRules_CreatedById",
                schema: "dbo",
                table: "SchedulingRules",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_SchedulingRules_SchoolId_AcademicYearId",
                schema: "dbo",
                table: "SchedulingRules",
                columns: new[] { "SchoolId", "AcademicYearId" });

            migrationBuilder.CreateIndex(
                name: "IX_SchedulingTeachers_SchoolId_SchoolTeacherId",
                schema: "dbo",
                table: "SchedulingTeachers",
                columns: new[] { "SchoolId", "SchoolTeacherId" });

            migrationBuilder.CreateIndex(
                name: "IX_SchedulingTeacherSubjects_SchoolId_SubjectId",
                schema: "dbo",
                table: "SchedulingTeacherSubjects",
                columns: new[] { "SchoolId", "SubjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_TimetableCellResources_SchoolId_ResourceId",
                schema: "dbo",
                table: "TimetableCellResources",
                columns: new[] { "SchoolId", "ResourceId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SchedulingPlans",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SchedulingRequirements",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SchedulingRules",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SchedulingTeachers",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SchedulingTeacherSubjects",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SchedulingWeeks",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "TimetableCellResources",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SchedulingResources",
                schema: "dbo");
        }
    }
}
