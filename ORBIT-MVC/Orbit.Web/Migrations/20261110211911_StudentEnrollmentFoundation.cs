using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class StudentEnrollmentFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SchoolStudents",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StudentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StudentCode = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    NormalizedCode = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Enrolled", collation: "Latin1_General_100_BIN2"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchoolStudents", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_SchoolStudents_SchoolId_Id", x => new { x.SchoolId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.UniqueConstraint("AK_SchoolStudents_SchoolId_Id_StudentId", x => new { x.SchoolId, x.Id, x.StudentId });
                    table.UniqueConstraint("AK_SchoolStudents_SchoolId_NormalizedCode", x => new { x.SchoolId, x.NormalizedCode });
                    table.UniqueConstraint("AK_SchoolStudents_SchoolId_StudentId", x => new { x.SchoolId, x.StudentId });
                    table.CheckConstraint("CK_SchoolStudents_NormalizedCode_Nonblank", "LEN(LTRIM(RTRIM([NormalizedCode]))) > 0");
                    table.CheckConstraint("CK_SchoolStudents_Status_Values", "[Status] IN ('Enrolled', 'Inactive', 'TransferredOut')");
                    table.CheckConstraint("CK_SchoolStudents_StudentCode_Nonblank", "LEN(LTRIM(RTRIM([StudentCode]))) > 0");
                    table.ForeignKey(
                        name: "FK_SchoolStudents_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SchoolStudents_Students_StudentId",
                        column: x => x.StudentId,
                        principalSchema: "dbo",
                        principalTable: "Students",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "StudentEnrollments",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolStudentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StudentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Enrolled", collation: "Latin1_General_100_BIN2"),
                    EnrolledAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    EndedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentEnrollments", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_StudentEnrollments_SchoolId_AcademicYearId_Id", x => new { x.SchoolId, x.AcademicYearId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.UniqueConstraint("AK_StudentEnrollments_SchoolId_AcademicYearId_Id_SchoolStudentId", x => new { x.SchoolId, x.AcademicYearId, x.Id, x.SchoolStudentId });
                    table.UniqueConstraint("AK_StudentEnrollments_SchoolId_AcademicYearId_SchoolStudentId", x => new { x.SchoolId, x.AcademicYearId, x.SchoolStudentId });
                    table.UniqueConstraint("AK_StudentEnrollments_SchoolId_AcademicYearId_StudentId", x => new { x.SchoolId, x.AcademicYearId, x.StudentId });
                    table.UniqueConstraint("AK_StudentEnrollments_SchoolId_Id", x => new { x.SchoolId, x.Id });
                    table.CheckConstraint("CK_StudentEnrollments_EndedAt", "[EndedAt] IS NULL OR [EndedAt] >= [EnrolledAt]");
                    table.CheckConstraint("CK_StudentEnrollments_Status_Values", "[Status] IN ('Enrolled', 'Withdrawn', 'TransferredOut', 'Completed')");
                    table.ForeignKey(
                        name: "FK_StudentEnrollments_AcademicYears_SchoolId_AcademicYearId",
                        columns: x => new { x.SchoolId, x.AcademicYearId },
                        principalSchema: "dbo",
                        principalTable: "AcademicYears",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_StudentEnrollments_SchoolStudents_SchoolId_SchoolStudentId_StudentId",
                        columns: x => new { x.SchoolId, x.SchoolStudentId, x.StudentId },
                        principalSchema: "dbo",
                        principalTable: "SchoolStudents",
                        principalColumns: new[] { "SchoolId", "Id", "StudentId" });
                    table.ForeignKey(
                        name: "FK_StudentEnrollments_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "EnrollmentPlacements",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EnrollmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EffectiveFrom = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    EffectiveTo = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    PreviousPlacementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    GradeNameSnapshot = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    SectionNameSnapshot = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EnrollmentPlacements", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_EnrollmentPlacements_SchoolId_AcademicYearId_EnrollmentId_Id", x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId, x.Id });
                    table.UniqueConstraint("AK_EnrollmentPlacements_SchoolId_AcademicYearId_Id", x => new { x.SchoolId, x.AcademicYearId, x.Id });
                    table.UniqueConstraint("AK_EnrollmentPlacements_SchoolId_AcademicYearId_Id_SectionId", x => new { x.SchoolId, x.AcademicYearId, x.Id, x.SectionId });
                    table.UniqueConstraint("AK_EnrollmentPlacements_SchoolId_Id", x => new { x.SchoolId, x.Id });
                    table.CheckConstraint("CK_EnrollmentPlacements_EffectiveTo", "[EffectiveTo] IS NULL OR [EffectiveTo] > [EffectiveFrom]");
                    table.CheckConstraint("CK_EnrollmentPlacements_GradeNameSnapshot_Nonblank", "LEN(LTRIM(RTRIM([GradeNameSnapshot]))) > 0");
                    table.CheckConstraint("CK_EnrollmentPlacements_Previous", "[PreviousPlacementId] IS NULL OR ([PreviousPlacementId] <> [Id] AND [Reason] IS NOT NULL)");
                    table.CheckConstraint("CK_EnrollmentPlacements_Reason_Nonblank", "[Reason] IS NULL OR LEN(LTRIM(RTRIM([Reason]))) > 0");
                    table.CheckConstraint("CK_EnrollmentPlacements_SectionNameSnapshot_Nonblank", "LEN(LTRIM(RTRIM([SectionNameSnapshot]))) > 0");
                    table.ForeignKey(
                        name: "FK_EnrollmentPlacements_AcademicYears_SchoolId_AcademicYearId",
                        columns: x => new { x.SchoolId, x.AcademicYearId },
                        principalSchema: "dbo",
                        principalTable: "AcademicYears",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_EnrollmentPlacements_AspNetUsers_ActorId",
                        column: x => x.ActorId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_EnrollmentPlacements_EnrollmentPlacements_SchoolId_AcademicYearId_EnrollmentId_PreviousPlacementId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId, x.PreviousPlacementId },
                        principalSchema: "dbo",
                        principalTable: "EnrollmentPlacements",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "EnrollmentId", "Id" });
                    table.ForeignKey(
                        name: "FK_EnrollmentPlacements_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_EnrollmentPlacements_Sections_SchoolId_AcademicYearId_SectionId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.SectionId },
                        principalSchema: "dbo",
                        principalTable: "Sections",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "Id" });
                    table.ForeignKey(
                        name: "FK_EnrollmentPlacements_StudentEnrollments_SchoolId_AcademicYearId_EnrollmentId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId },
                        principalSchema: "dbo",
                        principalTable: "StudentEnrollments",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_EnrollmentPlacements_ActorId",
                schema: "dbo",
                table: "EnrollmentPlacements",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_EnrollmentPlacements_SchoolId_AcademicYearId_EnrollmentId",
                schema: "dbo",
                table: "EnrollmentPlacements",
                columns: new[] { "SchoolId", "AcademicYearId", "EnrollmentId" },
                unique: true,
                filter: "[EffectiveTo] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EnrollmentPlacements_SchoolId_AcademicYearId_EnrollmentId_PreviousPlacementId",
                schema: "dbo",
                table: "EnrollmentPlacements",
                columns: new[] { "SchoolId", "AcademicYearId", "EnrollmentId", "PreviousPlacementId" });

            migrationBuilder.CreateIndex(
                name: "IX_EnrollmentPlacements_SchoolId_AcademicYearId_SectionId_EffectiveFrom_EffectiveTo",
                schema: "dbo",
                table: "EnrollmentPlacements",
                columns: new[] { "SchoolId", "AcademicYearId", "SectionId", "EffectiveFrom", "EffectiveTo" });

            migrationBuilder.CreateIndex(
                name: "IX_SchoolStudents_StudentId",
                schema: "dbo",
                table: "SchoolStudents",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_StudentEnrollments_SchoolId_AcademicYearId_Status",
                schema: "dbo",
                table: "StudentEnrollments",
                columns: new[] { "SchoolId", "AcademicYearId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_StudentEnrollments_SchoolId_SchoolStudentId_StudentId",
                schema: "dbo",
                table: "StudentEnrollments",
                columns: new[] { "SchoolId", "SchoolStudentId", "StudentId" });

            migrationBuilder.CreateIndex(
                name: "IX_StudentEnrollments_StudentId_AcademicYearId",
                schema: "dbo",
                table: "StudentEnrollments",
                columns: new[] { "StudentId", "AcademicYearId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EnrollmentPlacements",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "StudentEnrollments",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SchoolStudents",
                schema: "dbo");
        }
    }
}
