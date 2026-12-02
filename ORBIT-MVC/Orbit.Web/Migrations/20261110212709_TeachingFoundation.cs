using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class TeachingFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SchoolSubjects",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CatalogSubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    NormalizedName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, defaultValue: "Active", collation: "Latin1_General_100_BIN2"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchoolSubjects", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_SchoolSubjects_SchoolId_Id", x => new { x.SchoolId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.UniqueConstraint("AK_SchoolSubjects_SchoolId_NormalizedName", x => new { x.SchoolId, x.NormalizedName });
                    table.CheckConstraint("CK_SchoolSubjects_Name_Nonblank", "LEN(LTRIM(RTRIM([Name]))) > 0");
                    table.CheckConstraint("CK_SchoolSubjects_NormalizedName_Nonblank", "LEN(LTRIM(RTRIM([NormalizedName]))) > 0");
                    table.CheckConstraint("CK_SchoolSubjects_Status_Nonblank", "LEN(LTRIM(RTRIM([Status]))) > 0");
                    table.CheckConstraint("CK_SchoolSubjects_Status_Values", "[Status] IN ('Active', 'Archived')");
                    table.ForeignKey(
                        name: "FK_SchoolSubjects_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SchoolSubjects_SubjectCatalog_CatalogSubjectId",
                        column: x => x.CatalogSubjectId,
                        principalSchema: "dbo",
                        principalTable: "SubjectCatalog",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SchoolTeachers",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TeacherId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, defaultValue: "Active", collation: "Latin1_General_100_BIN2"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchoolTeachers", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_SchoolTeachers_SchoolId_Id", x => new { x.SchoolId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.UniqueConstraint("AK_SchoolTeachers_SchoolId_Id_TeacherId", x => new { x.SchoolId, x.Id, x.TeacherId });
                    table.UniqueConstraint("AK_SchoolTeachers_SchoolId_TeacherId", x => new { x.SchoolId, x.TeacherId });
                    table.CheckConstraint("CK_SchoolTeachers_Status_Nonblank", "LEN(LTRIM(RTRIM([Status]))) > 0");
                    table.CheckConstraint("CK_SchoolTeachers_Status_Values", "[Status] IN ('Active', 'Inactive')");
                    table.ForeignKey(
                        name: "FK_SchoolTeachers_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SchoolTeachers_Teachers_TeacherId",
                        column: x => x.TeacherId,
                        principalSchema: "dbo",
                        principalTable: "Teachers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "TeachingAssignments",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolTeacherId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, defaultValue: "Active", collation: "Latin1_General_100_BIN2"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeachingAssignments", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_TeachingAssignments_SchoolId_AcademicYearId_Id", x => new { x.SchoolId, x.AcademicYearId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.UniqueConstraint("AK_TeachingAssignments_SchoolId_AcademicYearId_Id_SectionId_SubjectId_SchoolTeacherId", x => new { x.SchoolId, x.AcademicYearId, x.Id, x.SectionId, x.SubjectId, x.SchoolTeacherId });
                    table.UniqueConstraint("AK_TeachingAssignments_SchoolId_Id", x => new { x.SchoolId, x.Id });
                    table.CheckConstraint("CK_TeachingAssignments_Status_Nonblank", "LEN(LTRIM(RTRIM([Status]))) > 0");
                    table.CheckConstraint("CK_TeachingAssignments_Status_Values", "[Status] IN ('Active', 'Retired')");
                    table.ForeignKey(
                        name: "FK_TeachingAssignments_AcademicYears_SchoolId_AcademicYearId",
                        columns: x => new { x.SchoolId, x.AcademicYearId },
                        principalSchema: "dbo",
                        principalTable: "AcademicYears",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_TeachingAssignments_SchoolSubjects_SchoolId_SubjectId",
                        columns: x => new { x.SchoolId, x.SubjectId },
                        principalSchema: "dbo",
                        principalTable: "SchoolSubjects",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_TeachingAssignments_SchoolTeachers_SchoolId_SchoolTeacherId",
                        columns: x => new { x.SchoolId, x.SchoolTeacherId },
                        principalSchema: "dbo",
                        principalTable: "SchoolTeachers",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_TeachingAssignments_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TeachingAssignments_Sections_SchoolId_AcademicYearId_SectionId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.SectionId },
                        principalSchema: "dbo",
                        principalTable: "Sections",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "TeachingAssignmentHistory",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssignmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReplacesAssignmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Action = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeachingAssignmentHistory", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_TeachingAssignmentHistory_SchoolId_AcademicYearId_Id", x => new { x.SchoolId, x.AcademicYearId, x.Id });
                    table.UniqueConstraint("AK_TeachingAssignmentHistory_SchoolId_Id", x => new { x.SchoolId, x.Id });
                    table.CheckConstraint("CK_TeachingAssignmentHistory_Action_Nonblank", "LEN(LTRIM(RTRIM([Action]))) > 0");
                    table.CheckConstraint("CK_TeachingAssignmentHistory_Action_Values", "[Action] IN ('Created', 'Retired')");
                    table.CheckConstraint("CK_TeachingAssignmentHistory_Reason", "([Action] <> 'Retired' AND [ReplacesAssignmentId] IS NULL) OR [Reason] IS NOT NULL");
                    table.CheckConstraint("CK_TeachingAssignmentHistory_Reason_Nonblank", "[Reason] IS NULL OR LEN(LTRIM(RTRIM([Reason]))) > 0");
                    table.ForeignKey(
                        name: "FK_TeachingAssignmentHistory_AcademicYears_SchoolId_AcademicYearId",
                        columns: x => new { x.SchoolId, x.AcademicYearId },
                        principalSchema: "dbo",
                        principalTable: "AcademicYears",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_TeachingAssignmentHistory_AspNetUsers_ActorId",
                        column: x => x.ActorId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TeachingAssignmentHistory_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TeachingAssignmentHistory_TeachingAssignments_SchoolId_AcademicYearId_AssignmentId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.AssignmentId },
                        principalSchema: "dbo",
                        principalTable: "TeachingAssignments",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "Id" });
                    table.ForeignKey(
                        name: "FK_TeachingAssignmentHistory_TeachingAssignments_SchoolId_AcademicYearId_ReplacesAssignmentId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.ReplacesAssignmentId },
                        principalSchema: "dbo",
                        principalTable: "TeachingAssignments",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_SchoolSubjects_CatalogSubjectId",
                schema: "dbo",
                table: "SchoolSubjects",
                column: "CatalogSubjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SchoolSubjects_SchoolId_CatalogSubjectId",
                schema: "dbo",
                table: "SchoolSubjects",
                columns: new[] { "SchoolId", "CatalogSubjectId" },
                unique: true,
                filter: "[CatalogSubjectId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SchoolTeachers_TeacherId",
                schema: "dbo",
                table: "SchoolTeachers",
                column: "TeacherId");

            migrationBuilder.CreateIndex(
                name: "IX_TeachingAssignmentHistory_ActorId",
                schema: "dbo",
                table: "TeachingAssignmentHistory",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_TeachingAssignmentHistory_SchoolId_AcademicYearId_AssignmentId_CreatedAt",
                schema: "dbo",
                table: "TeachingAssignmentHistory",
                columns: new[] { "SchoolId", "AcademicYearId", "AssignmentId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_TeachingAssignmentHistory_SchoolId_AcademicYearId_ReplacesAssignmentId",
                schema: "dbo",
                table: "TeachingAssignmentHistory",
                columns: new[] { "SchoolId", "AcademicYearId", "ReplacesAssignmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_TeachingAssignments_SchoolId_AcademicYearId_SchoolTeacherId_Status",
                schema: "dbo",
                table: "TeachingAssignments",
                columns: new[] { "SchoolId", "AcademicYearId", "SchoolTeacherId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_TeachingAssignments_SchoolId_AcademicYearId_SectionId",
                schema: "dbo",
                table: "TeachingAssignments",
                columns: new[] { "SchoolId", "AcademicYearId", "SectionId" });

            migrationBuilder.CreateIndex(
                name: "IX_TeachingAssignments_SchoolId_AcademicYearId_SectionId_SubjectId",
                schema: "dbo",
                table: "TeachingAssignments",
                columns: new[] { "SchoolId", "AcademicYearId", "SectionId", "SubjectId" },
                unique: true,
                filter: "[Status] = 'Active'");

            migrationBuilder.CreateIndex(
                name: "IX_TeachingAssignments_SchoolId_SchoolTeacherId",
                schema: "dbo",
                table: "TeachingAssignments",
                columns: new[] { "SchoolId", "SchoolTeacherId" });

            migrationBuilder.CreateIndex(
                name: "IX_TeachingAssignments_SchoolId_SubjectId",
                schema: "dbo",
                table: "TeachingAssignments",
                columns: new[] { "SchoolId", "SubjectId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TeachingAssignmentHistory",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "TeachingAssignments",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SchoolSubjects",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SchoolTeachers",
                schema: "dbo");
        }
    }
}
