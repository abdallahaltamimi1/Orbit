using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class ExamsAndGradesFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GradingPolicies",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SemesterNumber = table.Column<byte>(type: "tinyint", nullable: false),
                    VersionNumber = table.Column<int>(type: "int", nullable: false),
                    State = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ActivatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GradingPolicies", x => x.Id);
                    table.UniqueConstraint("AK_GradingPolicies_SchoolId_AcademicYearId_SemesterNumber_Id", x => new { x.SchoolId, x.AcademicYearId, x.SemesterNumber, x.Id });
                    table.CheckConstraint("CK_GradingPolicies_Semester", "[SemesterNumber] IN (1,2)");
                    table.CheckConstraint("CK_GradingPolicies_State", "([State] = 'Draft' AND [ActivatedAt] IS NULL) OR ([State] = 'Active' AND [ActivatedAt] IS NOT NULL)");
                    table.CheckConstraint("CK_GradingPolicies_Version", "[VersionNumber] > 0");
                    table.ForeignKey(
                        name: "FK_GradingPolicies_AcademicYears_SchoolId_AcademicYearId",
                        columns: x => new { x.SchoolId, x.AcademicYearId },
                        principalSchema: "dbo",
                        principalTable: "AcademicYears",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_GradingPolicies_AspNetUsers_CreatedById",
                        column: x => x.CreatedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SemesterReportCards",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SemesterNumber = table.Column<byte>(type: "tinyint", nullable: false),
                    EnrollmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VersionNumber = table.Column<int>(type: "int", nullable: false),
                    SupersedesId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PublishedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrectionReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SemesterReportCards", x => x.Id);
                    table.UniqueConstraint("AK_SemesterReportCards_SchoolId_AcademicYearId_SemesterNumber_Id", x => new { x.SchoolId, x.AcademicYearId, x.SemesterNumber, x.Id });
                    table.CheckConstraint("CK_SemesterReportCards_Semester", "[SemesterNumber] IN (1,2)");
                    table.CheckConstraint("CK_SemesterReportCards_Version", "[VersionNumber] > 0");
                    table.ForeignKey(
                        name: "FK_SemesterReportCards_AspNetUsers_PublishedById",
                        column: x => x.PublishedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SemesterReportCards_SemesterReportCards_SupersedesId",
                        column: x => x.SupersedesId,
                        principalSchema: "dbo",
                        principalTable: "SemesterReportCards",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SemesterReportCards_StudentEnrollments_SchoolId_AcademicYearId_EnrollmentId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId },
                        principalSchema: "dbo",
                        principalTable: "StudentEnrollments",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "GradingCategories",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PolicyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    NormalizedName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    WeightPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GradingCategories", x => x.Id);
                    table.UniqueConstraint("AK_GradingCategories_PolicyId_Id", x => new { x.PolicyId, x.Id });
                    table.CheckConstraint("CK_GradingCategories_Weight", "[WeightPercent] >= 0 AND [WeightPercent] <= 100");
                    table.ForeignKey(
                        name: "FK_GradingCategories_GradingPolicies_PolicyId",
                        column: x => x.PolicyId,
                        principalSchema: "dbo",
                        principalTable: "GradingPolicies",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SemesterReportSubjects",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SemesterNumber = table.Column<byte>(type: "tinyint", nullable: false),
                    ReportCardId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PolicyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Percentage = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SemesterReportSubjects", x => x.Id);
                    table.CheckConstraint("CK_SemesterReportSubjects_Percentage", "[Percentage] BETWEEN 0 AND 100");
                    table.CheckConstraint("CK_SemesterReportSubjects_Semester", "[SemesterNumber] IN (1,2)");
                    table.ForeignKey(
                        name: "FK_SemesterReportSubjects_GradingPolicies_SchoolId_AcademicYearId_SemesterNumber_PolicyId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.SemesterNumber, x.PolicyId },
                        principalSchema: "dbo",
                        principalTable: "GradingPolicies",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "SemesterNumber", "Id" });
                    table.ForeignKey(
                        name: "FK_SemesterReportSubjects_SchoolSubjects_SchoolId_SubjectId",
                        columns: x => new { x.SchoolId, x.SubjectId },
                        principalSchema: "dbo",
                        principalTable: "SchoolSubjects",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_SemesterReportSubjects_SemesterReportCards_SchoolId_AcademicYearId_SemesterNumber_ReportCardId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.SemesterNumber, x.ReportCardId },
                        principalSchema: "dbo",
                        principalTable: "SemesterReportCards",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "SemesterNumber", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "ExamAssessments",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SemesterNumber = table.Column<byte>(type: "tinyint", nullable: false),
                    SectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssignmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolTeacherId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PolicyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    MaximumScore = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: false),
                    ScheduledAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    State = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExamAssessments", x => x.Id);
                    table.UniqueConstraint("AK_ExamAssessments_SchoolId_AcademicYearId_Id_SectionId", x => new { x.SchoolId, x.AcademicYearId, x.Id, x.SectionId });
                    table.CheckConstraint("CK_ExamAssessments_Maximum", "[MaximumScore] > 0 AND [MaximumScore] <= 10000");
                    table.CheckConstraint("CK_ExamAssessments_Semester", "[SemesterNumber] IN (1,2)");
                    table.CheckConstraint("CK_ExamAssessments_State", "[State] IN ('Draft','Open','Submitted','Published')");
                    table.ForeignKey(
                        name: "FK_ExamAssessments_AspNetUsers_CreatedById",
                        column: x => x.CreatedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ExamAssessments_GradingCategories_PolicyId_CategoryId",
                        columns: x => new { x.PolicyId, x.CategoryId },
                        principalSchema: "dbo",
                        principalTable: "GradingCategories",
                        principalColumns: new[] { "PolicyId", "Id" });
                    table.ForeignKey(
                        name: "FK_ExamAssessments_GradingPolicies_SchoolId_AcademicYearId_SemesterNumber_PolicyId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.SemesterNumber, x.PolicyId },
                        principalSchema: "dbo",
                        principalTable: "GradingPolicies",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "SemesterNumber", "Id" });
                    table.ForeignKey(
                        name: "FK_ExamAssessments_TeachingAssignments_SchoolId_AcademicYearId_AssignmentId_SectionId_SubjectId_SchoolTeacherId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.AssignmentId, x.SectionId, x.SubjectId, x.SchoolTeacherId },
                        principalSchema: "dbo",
                        principalTable: "TeachingAssignments",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "Id", "SectionId", "SubjectId", "SchoolTeacherId" });
                });

            migrationBuilder.CreateTable(
                name: "ExamMarks",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssessmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EnrollmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlacementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    State = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Score = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: true),
                    UpdatedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExamMarks", x => x.Id);
                    table.CheckConstraint("CK_ExamMarks_StateScore", "([State] = 'Recorded' AND [Score] IS NOT NULL AND [Score] >= 0) OR ([State] IN ('Missing','Absent') AND [Score] IS NULL)");
                    table.ForeignKey(
                        name: "FK_ExamMarks_AspNetUsers_UpdatedById",
                        column: x => x.UpdatedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ExamMarks_EnrollmentPlacements_SchoolId_AcademicYearId_EnrollmentId_PlacementId_SectionId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId, x.PlacementId, x.SectionId },
                        principalSchema: "dbo",
                        principalTable: "EnrollmentPlacements",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "EnrollmentId", "Id", "SectionId" });
                    table.ForeignKey(
                        name: "FK_ExamMarks_ExamAssessments_SchoolId_AcademicYearId_AssessmentId_SectionId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.AssessmentId, x.SectionId },
                        principalSchema: "dbo",
                        principalTable: "ExamAssessments",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "Id", "SectionId" });
                    table.ForeignKey(
                        name: "FK_ExamMarks_StudentEnrollments_SchoolId_AcademicYearId_EnrollmentId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.EnrollmentId },
                        principalSchema: "dbo",
                        principalTable: "StudentEnrollments",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "ExamMarkAudits",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MarkId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChangedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Action = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    OldState = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: true),
                    OldScore = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: true),
                    NewState = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false),
                    NewScore = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExamMarkAudits", x => x.Id);
                    table.CheckConstraint("CK_ExamMarkAudits_Revision", "[Revision] > 0");
                    table.ForeignKey(
                        name: "FK_ExamMarkAudits_AspNetUsers_ActorId",
                        column: x => x.ActorId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ExamMarkAudits_ExamMarks_MarkId",
                        column: x => x.MarkId,
                        principalSchema: "dbo",
                        principalTable: "ExamMarks",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ExamMarkCorrections",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MarkId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ProposedState = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false),
                    ProposedScore = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    State = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false),
                    ReviewedById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExamMarkCorrections", x => x.Id);
                    table.CheckConstraint("CK_ExamMarkCorrections_Proposed", "([ProposedState] = 'Recorded' AND [ProposedScore] IS NOT NULL AND [ProposedScore] >= 0) OR ([ProposedState] IN ('Missing','Absent') AND [ProposedScore] IS NULL)");
                    table.CheckConstraint("CK_ExamMarkCorrections_State", "[State] IN ('Pending','Approved','Rejected')");
                    table.ForeignKey(
                        name: "FK_ExamMarkCorrections_AspNetUsers_RequestedById",
                        column: x => x.RequestedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ExamMarkCorrections_AspNetUsers_ReviewedById",
                        column: x => x.ReviewedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ExamMarkCorrections_ExamMarks_MarkId",
                        column: x => x.MarkId,
                        principalSchema: "dbo",
                        principalTable: "ExamMarks",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExamAssessments_CreatedById",
                schema: "dbo",
                table: "ExamAssessments",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_ExamAssessments_PolicyId_CategoryId",
                schema: "dbo",
                table: "ExamAssessments",
                columns: new[] { "PolicyId", "CategoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExamAssessments_SchoolId_AcademicYearId_AssignmentId_SectionId_SubjectId_SchoolTeacherId",
                schema: "dbo",
                table: "ExamAssessments",
                columns: new[] { "SchoolId", "AcademicYearId", "AssignmentId", "SectionId", "SubjectId", "SchoolTeacherId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExamAssessments_SchoolId_AcademicYearId_SemesterNumber_PolicyId",
                schema: "dbo",
                table: "ExamAssessments",
                columns: new[] { "SchoolId", "AcademicYearId", "SemesterNumber", "PolicyId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExamAssessments_SchoolId_AcademicYearId_SemesterNumber_SectionId_SubjectId",
                schema: "dbo",
                table: "ExamAssessments",
                columns: new[] { "SchoolId", "AcademicYearId", "SemesterNumber", "SectionId", "SubjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExamMarkAudits_ActorId",
                schema: "dbo",
                table: "ExamMarkAudits",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamMarkAudits_MarkId_Revision",
                schema: "dbo",
                table: "ExamMarkAudits",
                columns: new[] { "MarkId", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExamMarkCorrections_MarkId",
                schema: "dbo",
                table: "ExamMarkCorrections",
                column: "MarkId",
                unique: true,
                filter: "[State] = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "IX_ExamMarkCorrections_RequestedById",
                schema: "dbo",
                table: "ExamMarkCorrections",
                column: "RequestedById");

            migrationBuilder.CreateIndex(
                name: "IX_ExamMarkCorrections_ReviewedById",
                schema: "dbo",
                table: "ExamMarkCorrections",
                column: "ReviewedById");

            migrationBuilder.CreateIndex(
                name: "IX_ExamMarks_AssessmentId_EnrollmentId",
                schema: "dbo",
                table: "ExamMarks",
                columns: new[] { "AssessmentId", "EnrollmentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExamMarks_SchoolId_AcademicYearId_AssessmentId_SectionId",
                schema: "dbo",
                table: "ExamMarks",
                columns: new[] { "SchoolId", "AcademicYearId", "AssessmentId", "SectionId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExamMarks_SchoolId_AcademicYearId_EnrollmentId_PlacementId_SectionId",
                schema: "dbo",
                table: "ExamMarks",
                columns: new[] { "SchoolId", "AcademicYearId", "EnrollmentId", "PlacementId", "SectionId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExamMarks_UpdatedById",
                schema: "dbo",
                table: "ExamMarks",
                column: "UpdatedById");

            migrationBuilder.CreateIndex(
                name: "IX_GradingCategories_PolicyId_NormalizedName",
                schema: "dbo",
                table: "GradingCategories",
                columns: new[] { "PolicyId", "NormalizedName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GradingPolicies_CreatedById",
                schema: "dbo",
                table: "GradingPolicies",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_GradingPolicies_SchoolId_AcademicYearId_SemesterNumber",
                schema: "dbo",
                table: "GradingPolicies",
                columns: new[] { "SchoolId", "AcademicYearId", "SemesterNumber" },
                unique: true,
                filter: "[State] = 'Draft'");

            migrationBuilder.CreateIndex(
                name: "IX_GradingPolicies_SchoolId_AcademicYearId_SemesterNumber_VersionNumber",
                schema: "dbo",
                table: "GradingPolicies",
                columns: new[] { "SchoolId", "AcademicYearId", "SemesterNumber", "VersionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SemesterReportCards_PublishedById",
                schema: "dbo",
                table: "SemesterReportCards",
                column: "PublishedById");

            migrationBuilder.CreateIndex(
                name: "IX_SemesterReportCards_SchoolId_AcademicYearId_EnrollmentId",
                schema: "dbo",
                table: "SemesterReportCards",
                columns: new[] { "SchoolId", "AcademicYearId", "EnrollmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_SemesterReportCards_SchoolId_AcademicYearId_SemesterNumber_EnrollmentId_VersionNumber",
                schema: "dbo",
                table: "SemesterReportCards",
                columns: new[] { "SchoolId", "AcademicYearId", "SemesterNumber", "EnrollmentId", "VersionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SemesterReportCards_SupersedesId",
                schema: "dbo",
                table: "SemesterReportCards",
                column: "SupersedesId");

            migrationBuilder.CreateIndex(
                name: "IX_SemesterReportSubjects_ReportCardId_SubjectId",
                schema: "dbo",
                table: "SemesterReportSubjects",
                columns: new[] { "ReportCardId", "SubjectId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SemesterReportSubjects_SchoolId_AcademicYearId_SemesterNumber_PolicyId",
                schema: "dbo",
                table: "SemesterReportSubjects",
                columns: new[] { "SchoolId", "AcademicYearId", "SemesterNumber", "PolicyId" });

            migrationBuilder.CreateIndex(
                name: "IX_SemesterReportSubjects_SchoolId_AcademicYearId_SemesterNumber_ReportCardId",
                schema: "dbo",
                table: "SemesterReportSubjects",
                columns: new[] { "SchoolId", "AcademicYearId", "SemesterNumber", "ReportCardId" });

            migrationBuilder.CreateIndex(
                name: "IX_SemesterReportSubjects_SchoolId_SubjectId",
                schema: "dbo",
                table: "SemesterReportSubjects",
                columns: new[] { "SchoolId", "SubjectId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExamMarkAudits",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "ExamMarkCorrections",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SemesterReportSubjects",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "ExamMarks",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SemesterReportCards",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "ExamAssessments",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "GradingCategories",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "GradingPolicies",
                schema: "dbo");
        }
    }
}
