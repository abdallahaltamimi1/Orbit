using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class SchoolLearningMaterials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SchoolMaterials",
                schema: "ai",
                columns: table => new
                {
                    SourceId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolSubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GradeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchoolMaterials", x => x.SourceId);
                    table.ForeignKey(
                        name: "FK_SchoolMaterials_AcademicYears_SchoolId_AcademicYearId",
                        columns: x => new { x.SchoolId, x.AcademicYearId },
                        principalSchema: "dbo",
                        principalTable: "AcademicYears",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_SchoolMaterials_Grades_SchoolId_GradeId",
                        columns: x => new { x.SchoolId, x.GradeId },
                        principalSchema: "dbo",
                        principalTable: "Grades",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_SchoolMaterials_KnowledgeSources_SourceId",
                        column: x => x.SourceId,
                        principalSchema: "ai",
                        principalTable: "KnowledgeSources",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SchoolMaterials_SchoolSubjects_SchoolId_SchoolSubjectId",
                        columns: x => new { x.SchoolId, x.SchoolSubjectId },
                        principalSchema: "dbo",
                        principalTable: "SchoolSubjects",
                        principalColumns: new[] { "SchoolId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "SchoolMaterialSettings",
                schema: "ai",
                columns: table => new
                {
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceMode = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    HostedAllowed = table.Column<bool>(type: "bit", nullable: false),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchoolMaterialSettings", x => x.SchoolId);
                    table.CheckConstraint("CK_SchoolMaterialSettings_SourceMode", "[SourceMode] IN ('SchoolOnly', 'SchoolThenOrbit')");
                    table.ForeignKey(
                        name: "FK_SchoolMaterialSettings_AspNetUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SchoolMaterialSettings_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SchoolMaterialSections",
                schema: "ai",
                columns: table => new
                {
                    SourceId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GradeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchoolMaterialSections", x => new { x.SourceId, x.SectionId });
                    table.ForeignKey(
                        name: "FK_SchoolMaterialSections_SchoolMaterials_SourceId",
                        column: x => x.SourceId,
                        principalSchema: "ai",
                        principalTable: "SchoolMaterials",
                        principalColumn: "SourceId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SchoolMaterialSections_Sections_SchoolId_AcademicYearId_SectionId_GradeId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.SectionId, x.GradeId },
                        principalSchema: "dbo",
                        principalTable: "Sections",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "Id", "GradeId" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_SchoolMaterials_SchoolId_AcademicYearId_GradeId_SchoolSubjectId",
                schema: "ai",
                table: "SchoolMaterials",
                columns: new[] { "SchoolId", "AcademicYearId", "GradeId", "SchoolSubjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_SchoolMaterials_SchoolId_GradeId",
                schema: "ai",
                table: "SchoolMaterials",
                columns: new[] { "SchoolId", "GradeId" });

            migrationBuilder.CreateIndex(
                name: "IX_SchoolMaterials_SchoolId_SchoolSubjectId",
                schema: "ai",
                table: "SchoolMaterials",
                columns: new[] { "SchoolId", "SchoolSubjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_SchoolMaterialSections_SchoolId_AcademicYearId_SectionId_GradeId",
                schema: "ai",
                table: "SchoolMaterialSections",
                columns: new[] { "SchoolId", "AcademicYearId", "SectionId", "GradeId" });

            migrationBuilder.CreateIndex(
                name: "IX_SchoolMaterialSettings_UpdatedByUserId",
                schema: "ai",
                table: "SchoolMaterialSettings",
                column: "UpdatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SchoolMaterialSections",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "SchoolMaterialSettings",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "SchoolMaterials",
                schema: "ai");
        }
    }
}
