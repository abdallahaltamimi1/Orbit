using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class StudentPromotionAndGraduation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PromotionBatches",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TargetYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PromotionBatches", x => x.Id);
                    table.UniqueConstraint("AK_PromotionBatches_Id_SchoolId_SourceYearId_TargetYearId", x => new { x.Id, x.SchoolId, x.SourceYearId, x.TargetYearId });
                    table.CheckConstraint("CK_PromotionBatches_Years", "[SourceYearId] <> [TargetYearId]");
                    table.ForeignKey(
                        name: "FK_PromotionBatches_AcademicYears_SchoolId_SourceYearId",
                        columns: x => new { x.SchoolId, x.SourceYearId },
                        principalSchema: "dbo",
                        principalTable: "AcademicYears",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_PromotionBatches_AcademicYears_SchoolId_TargetYearId",
                        columns: x => new { x.SchoolId, x.TargetYearId },
                        principalSchema: "dbo",
                        principalTable: "AcademicYears",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_PromotionBatches_AspNetUsers_ExecutedById",
                        column: x => x.ExecutedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "PromotionDecisions",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TargetYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceEnrollmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourcePlacementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TargetEnrollmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TargetPlacementId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Outcome = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PromotionDecisions", x => x.Id);
                    table.CheckConstraint("CK_PromotionDecisions_Outcome", "([Outcome] IN ('Promote','Repeat') AND [TargetEnrollmentId] IS NOT NULL AND [TargetPlacementId] IS NOT NULL)\nOR ([Outcome] IN ('Graduate','Exclude') AND [TargetEnrollmentId] IS NULL AND [TargetPlacementId] IS NULL)");
                    table.ForeignKey(
                        name: "FK_PromotionDecisions_EnrollmentPlacements_SchoolId_SourceYearId_SourceEnrollmentId_SourcePlacementId",
                        columns: x => new { x.SchoolId, x.SourceYearId, x.SourceEnrollmentId, x.SourcePlacementId },
                        principalSchema: "dbo",
                        principalTable: "EnrollmentPlacements",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "EnrollmentId", "Id" });
                    table.ForeignKey(
                        name: "FK_PromotionDecisions_EnrollmentPlacements_SchoolId_TargetYearId_TargetEnrollmentId_TargetPlacementId",
                        columns: x => new { x.SchoolId, x.TargetYearId, x.TargetEnrollmentId, x.TargetPlacementId },
                        principalSchema: "dbo",
                        principalTable: "EnrollmentPlacements",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "EnrollmentId", "Id" });
                    table.ForeignKey(
                        name: "FK_PromotionDecisions_PromotionBatches_BatchId_SchoolId_SourceYearId_TargetYearId",
                        columns: x => new { x.BatchId, x.SchoolId, x.SourceYearId, x.TargetYearId },
                        principalSchema: "dbo",
                        principalTable: "PromotionBatches",
                        principalColumns: new[] { "Id", "SchoolId", "SourceYearId", "TargetYearId" });
                });

            migrationBuilder.CreateTable(
                name: "PromotionCorrections",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DecisionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    CorrectedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PromotionCorrections", x => x.Id);
                    table.CheckConstraint("CK_PromotionCorrections_Reason", "LEN(LTRIM(RTRIM([Reason]))) > 0");
                    table.ForeignKey(
                        name: "FK_PromotionCorrections_AspNetUsers_ActorId",
                        column: x => x.ActorId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PromotionCorrections_PromotionDecisions_DecisionId",
                        column: x => x.DecisionId,
                        principalSchema: "dbo",
                        principalTable: "PromotionDecisions",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_PromotionBatches_ExecutedById",
                schema: "dbo",
                table: "PromotionBatches",
                column: "ExecutedById");

            migrationBuilder.CreateIndex(
                name: "IX_PromotionBatches_SchoolId_ExecutedAt",
                schema: "dbo",
                table: "PromotionBatches",
                columns: new[] { "SchoolId", "ExecutedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PromotionBatches_SchoolId_SourceYearId",
                schema: "dbo",
                table: "PromotionBatches",
                columns: new[] { "SchoolId", "SourceYearId" });

            migrationBuilder.CreateIndex(
                name: "IX_PromotionBatches_SchoolId_TargetYearId",
                schema: "dbo",
                table: "PromotionBatches",
                columns: new[] { "SchoolId", "TargetYearId" });

            migrationBuilder.CreateIndex(
                name: "IX_PromotionCorrections_ActorId",
                schema: "dbo",
                table: "PromotionCorrections",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_PromotionCorrections_DecisionId",
                schema: "dbo",
                table: "PromotionCorrections",
                column: "DecisionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PromotionDecisions_BatchId_SchoolId_SourceYearId_TargetYearId",
                schema: "dbo",
                table: "PromotionDecisions",
                columns: new[] { "BatchId", "SchoolId", "SourceYearId", "TargetYearId" });

            migrationBuilder.CreateIndex(
                name: "IX_PromotionDecisions_SchoolId_SourceYearId_SourceEnrollmentId_SourcePlacementId",
                schema: "dbo",
                table: "PromotionDecisions",
                columns: new[] { "SchoolId", "SourceYearId", "SourceEnrollmentId", "SourcePlacementId" });

            migrationBuilder.CreateIndex(
                name: "IX_PromotionDecisions_SchoolId_TargetYearId_TargetEnrollmentId_TargetPlacementId",
                schema: "dbo",
                table: "PromotionDecisions",
                columns: new[] { "SchoolId", "TargetYearId", "TargetEnrollmentId", "TargetPlacementId" });

            migrationBuilder.CreateIndex(
                name: "IX_PromotionDecisions_SourceEnrollmentId",
                schema: "dbo",
                table: "PromotionDecisions",
                column: "SourceEnrollmentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PromotionDecisions_TargetEnrollmentId",
                schema: "dbo",
                table: "PromotionDecisions",
                column: "TargetEnrollmentId",
                unique: true,
                filter: "[TargetEnrollmentId] IS NOT NULL");
            migrationBuilder.Sql("""
                DENY UPDATE, DELETE ON OBJECT::[dbo].[PromotionBatches] TO [public];
                DENY UPDATE, DELETE ON OBJECT::[dbo].[PromotionDecisions] TO [public];
                DENY UPDATE, DELETE ON OBJECT::[dbo].[PromotionCorrections] TO [public];
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PromotionCorrections",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "PromotionDecisions",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "PromotionBatches",
                schema: "dbo");
        }
    }
}
