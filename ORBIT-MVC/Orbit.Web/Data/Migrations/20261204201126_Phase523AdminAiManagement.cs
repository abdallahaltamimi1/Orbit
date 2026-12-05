using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase523AdminAiManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ApprovalStatus",
                schema: "ai",
                table: "SourceVersions",
                type: "varchar(10)",
                unicode: false,
                maxLength: 10,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "ReviewNote",
                schema: "ai",
                table: "SourceVersions",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReviewedAt",
                schema: "ai",
                table: "SourceVersions",
                type: "datetimeoffset(3)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReviewedByUserId",
                schema: "ai",
                table: "SourceVersions",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UploadedByUserId",
                schema: "ai",
                table: "SourceVersions",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CurriculumNodeId",
                schema: "ai",
                table: "KnowledgeSources",
                type: "uniqueidentifier",
                nullable: true);

            // Only a version that was already active under an authorized source with a written licence note has
            // evidence of prior authorization. All other historical versions need an explicit new review.
            migrationBuilder.Sql("""
                UPDATE version SET
                    [ApprovalStatus] = CASE WHEN source.[Authorization] = 'Authorized'
                        AND LEN(LTRIM(RTRIM(ISNULL(source.[LicenseNote], '')))) > 0
                        AND version.[IsActive] = 1 THEN 'Approved' ELSE 'Pending' END,
                    [ReviewedAt] = CASE WHEN source.[Authorization] = 'Authorized'
                        AND LEN(LTRIM(RTRIM(ISNULL(source.[LicenseNote], '')))) > 0
                        AND version.[IsActive] = 1 THEN version.[IngestedAt] ELSE NULL END
                FROM [ai].[SourceVersions] AS version
                JOIN [ai].[KnowledgeSources] AS source ON source.[Id] = version.[SourceId];
                UPDATE [ai].[SourceVersions] SET [IsActive] = 0 WHERE [ApprovalStatus] = 'Pending';
                """);

            migrationBuilder.AlterColumn<string>(
                name: "ApprovalStatus",
                schema: "ai",
                table: "SourceVersions",
                type: "varchar(10)",
                unicode: false,
                maxLength: 10,
                nullable: false,
                collation: "Latin1_General_100_BIN2",
                oldClrType: typeof(string),
                oldType: "varchar(10)",
                oldUnicode: false,
                oldMaxLength: 10,
                oldNullable: true,
                oldCollation: "Latin1_General_100_BIN2");

            migrationBuilder.CreateTable(
                name: "AdminAudit",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    AdminUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false),
                    TargetKind = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false),
                    TargetId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    Detail = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdminAudit", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AdminAudit_AspNetUsers_AdminUserId",
                        column: x => x.AdminUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "CurriculumNodes",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    ParentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Kind = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Code = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    NameEn = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CurriculumNodes", x => x.Id);
                    table.CheckConstraint("CK_CurriculumNodes_Code_Nonblank", "LEN(LTRIM(RTRIM([Code]))) > 0");
                    table.CheckConstraint("CK_CurriculumNodes_Kind", "[Kind] IN ('Grade', 'Subject', 'Unit', 'Lesson')");
                    table.CheckConstraint("CK_CurriculumNodes_Names_Nonblank", "LEN(LTRIM(RTRIM([NameAr]))) > 0 AND LEN(LTRIM(RTRIM([NameEn]))) > 0");
                    table.CheckConstraint("CK_CurriculumNodes_Parent", "([Kind] = 'Grade' AND [ParentId] IS NULL) OR ([Kind] <> 'Grade' AND [ParentId] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_CurriculumNodes_CurriculumNodes_ParentId",
                        column: x => x.ParentId,
                        principalSchema: "ai",
                        principalTable: "CurriculumNodes",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "FeatureSwitches",
                schema: "ai",
                columns: table => new
                {
                    Feature = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FeatureSwitches", x => x.Feature);
                    table.CheckConstraint("CK_FeatureSwitches_Feature", "[Feature] IN ('Chatbot', 'StudentLearning', 'TeacherLessonStudio', 'SchoolWorkspace')");
                    table.ForeignKey(
                        name: "FK_FeatureSwitches_AspNetUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "IngestionJobs",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    FileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: false),
                    FileSizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false, collation: "Latin1_General_100_BIN2"),
                    VersionNumber = table.Column<int>(type: "int", nullable: true),
                    ChunkCount = table.Column<int>(type: "int", nullable: true),
                    EmbeddedCount = table.Column<int>(type: "int", nullable: true),
                    Warnings = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    ErrorMessage = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    RequestedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    FinishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IngestionJobs", x => x.Id);
                    table.CheckConstraint("CK_IngestionJobs_FileSize", "[FileSizeBytes] >= 0");
                    table.CheckConstraint("CK_IngestionJobs_Status", "[Status] IN ('Queued', 'Running', 'Succeeded', 'Failed')");
                    table.ForeignKey(
                        name: "FK_IngestionJobs_AspNetUsers_RequestedByUserId",
                        column: x => x.RequestedByUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_IngestionJobs_KnowledgeSources_SourceId",
                        column: x => x.SourceId,
                        principalSchema: "ai",
                        principalTable: "KnowledgeSources",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "QuotaRules",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    Role = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Plan = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Feature = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Period = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    MaxRequests = table.Column<int>(type: "int", nullable: false),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuotaRules", x => x.Id);
                    table.CheckConstraint("CK_QuotaRules_Feature", "[Feature] IN ('Chatbot', 'StudentLearning', 'TeacherLessonStudio', 'SchoolWorkspace')");
                    table.CheckConstraint("CK_QuotaRules_MaxRequests", "[MaxRequests] BETWEEN 0 AND 1000000");
                    table.CheckConstraint("CK_QuotaRules_Period", "[Period] IN ('Day', 'Month')");
                    table.CheckConstraint("CK_QuotaRules_Plan", "[Plan] IN ('Any', 'Free', 'Pro')");
                    table.CheckConstraint("CK_QuotaRules_Role", "[Role] IN ('Student', 'Teacher', 'SchoolAdmin', 'PlatformAdmin')");
                    table.ForeignKey(
                        name: "FK_QuotaRules_AspNetUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.InsertData(
                schema: "ai",
                table: "FeatureSwitches",
                columns: new[] { "Feature", "IsEnabled", "UpdatedAt", "UpdatedByUserId" },
                values: new object[,]
                {
                    { "Chatbot", false, new DateTimeOffset(new DateTime(2026, 12, 4, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null },
                    { "SchoolWorkspace", false, new DateTimeOffset(new DateTime(2026, 12, 4, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null },
                    { "StudentLearning", false, new DateTimeOffset(new DateTime(2026, 12, 4, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null },
                    { "TeacherLessonStudio", false, new DateTimeOffset(new DateTime(2026, 12, 4, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null }
                });

            migrationBuilder.CreateIndex(
                name: "IX_SourceVersions_ReviewedByUserId",
                schema: "ai",
                table: "SourceVersions",
                column: "ReviewedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SourceVersions_UploadedByUserId",
                schema: "ai",
                table: "SourceVersions",
                column: "UploadedByUserId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SourceVersions_ActiveIsApproved",
                schema: "ai",
                table: "SourceVersions",
                sql: "[IsActive] = 0 OR [ApprovalStatus] = 'Approved'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SourceVersions_ApprovalStatus",
                schema: "ai",
                table: "SourceVersions",
                sql: "[ApprovalStatus] IN ('Pending', 'Approved', 'Rejected')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SourceVersions_ReviewedAt",
                schema: "ai",
                table: "SourceVersions",
                sql: "[ApprovalStatus] = 'Pending' OR [ReviewedAt] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_KnowledgeSources_CurriculumNodeId",
                schema: "ai",
                table: "KnowledgeSources",
                column: "CurriculumNodeId");

            migrationBuilder.CreateIndex(
                name: "IX_AdminAudit_AdminUserId",
                schema: "ai",
                table: "AdminAudit",
                column: "AdminUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AdminAudit_At",
                schema: "ai",
                table: "AdminAudit",
                column: "At");

            migrationBuilder.CreateIndex(
                name: "IX_CurriculumNodes_ParentId_Code",
                schema: "ai",
                table: "CurriculumNodes",
                columns: new[] { "ParentId", "Code" },
                unique: true,
                filter: "[ParentId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_FeatureSwitches_UpdatedByUserId",
                schema: "ai",
                table: "FeatureSwitches",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_IngestionJobs_RequestedByUserId",
                schema: "ai",
                table: "IngestionJobs",
                column: "RequestedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_IngestionJobs_SourceId_CreatedAt",
                schema: "ai",
                table: "IngestionJobs",
                columns: new[] { "SourceId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_IngestionJobs_Status_CreatedAt",
                schema: "ai",
                table: "IngestionJobs",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_QuotaRules_Role_Plan_Feature_Period",
                schema: "ai",
                table: "QuotaRules",
                columns: new[] { "Role", "Plan", "Feature", "Period" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_QuotaRules_UpdatedByUserId",
                schema: "ai",
                table: "QuotaRules",
                column: "UpdatedByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_KnowledgeSources_CurriculumNodes_CurriculumNodeId",
                schema: "ai",
                table: "KnowledgeSources",
                column: "CurriculumNodeId",
                principalSchema: "ai",
                principalTable: "CurriculumNodes",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_SourceVersions_AspNetUsers_ReviewedByUserId",
                schema: "ai",
                table: "SourceVersions",
                column: "ReviewedByUserId",
                principalSchema: "dbo",
                principalTable: "AspNetUsers",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_SourceVersions_AspNetUsers_UploadedByUserId",
                schema: "ai",
                table: "SourceVersions",
                column: "UploadedByUserId",
                principalSchema: "dbo",
                principalTable: "AspNetUsers",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_KnowledgeSources_CurriculumNodes_CurriculumNodeId",
                schema: "ai",
                table: "KnowledgeSources");

            migrationBuilder.DropForeignKey(
                name: "FK_SourceVersions_AspNetUsers_ReviewedByUserId",
                schema: "ai",
                table: "SourceVersions");

            migrationBuilder.DropForeignKey(
                name: "FK_SourceVersions_AspNetUsers_UploadedByUserId",
                schema: "ai",
                table: "SourceVersions");

            migrationBuilder.DropTable(
                name: "AdminAudit",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "CurriculumNodes",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "FeatureSwitches",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "IngestionJobs",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "QuotaRules",
                schema: "ai");

            migrationBuilder.DropIndex(
                name: "IX_SourceVersions_ReviewedByUserId",
                schema: "ai",
                table: "SourceVersions");

            migrationBuilder.DropIndex(
                name: "IX_SourceVersions_UploadedByUserId",
                schema: "ai",
                table: "SourceVersions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SourceVersions_ActiveIsApproved",
                schema: "ai",
                table: "SourceVersions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SourceVersions_ApprovalStatus",
                schema: "ai",
                table: "SourceVersions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SourceVersions_ReviewedAt",
                schema: "ai",
                table: "SourceVersions");

            migrationBuilder.DropIndex(
                name: "IX_KnowledgeSources_CurriculumNodeId",
                schema: "ai",
                table: "KnowledgeSources");

            migrationBuilder.DropColumn(
                name: "ApprovalStatus",
                schema: "ai",
                table: "SourceVersions");

            migrationBuilder.DropColumn(
                name: "ReviewNote",
                schema: "ai",
                table: "SourceVersions");

            migrationBuilder.DropColumn(
                name: "ReviewedAt",
                schema: "ai",
                table: "SourceVersions");

            migrationBuilder.DropColumn(
                name: "ReviewedByUserId",
                schema: "ai",
                table: "SourceVersions");

            migrationBuilder.DropColumn(
                name: "UploadedByUserId",
                schema: "ai",
                table: "SourceVersions");

            migrationBuilder.DropColumn(
                name: "CurriculumNodeId",
                schema: "ai",
                table: "KnowledgeSources");
        }
    }
}
