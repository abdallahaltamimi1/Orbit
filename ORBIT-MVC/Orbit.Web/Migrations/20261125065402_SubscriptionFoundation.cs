using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class SubscriptionFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SchoolTeacherSubscriptionPermissions",
                schema: "dbo",
                columns: table => new
                {
                    SchoolTeacherId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Publishing = table.Column<bool>(type: "bit", nullable: false),
                    Assignments = table.Column<bool>(type: "bit", nullable: false),
                    LessonPublishing = table.Column<bool>(type: "bit", nullable: false),
                    Planning = table.Column<bool>(type: "bit", nullable: false),
                    Labs = table.Column<bool>(type: "bit", nullable: false),
                    Classes = table.Column<bool>(type: "bit", nullable: false),
                    BasicReports = table.Column<bool>(type: "bit", nullable: false),
                    AdvancedReports = table.Column<bool>(type: "bit", nullable: false),
                    Productivity = table.Column<bool>(type: "bit", nullable: false),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchoolTeacherSubscriptionPermissions", x => x.SchoolTeacherId);
                    table.ForeignKey(
                        name: "FK_SchoolTeacherSubscriptionPermissions_AspNetUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SchoolTeacherSubscriptionPermissions_SchoolTeachers_SchoolTeacherId",
                        column: x => x.SchoolTeacherId,
                        principalSchema: "dbo",
                        principalTable: "SchoolTeachers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Subscriptions",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerKind = table.Column<string>(type: "varchar(7)", unicode: false, maxLength: 7, nullable: false, collation: "Latin1_General_100_BIN2"),
                    TeacherUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PlanId = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ProActivatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ProExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Subscriptions", x => x.Id);
                    table.CheckConstraint("CK_Subscriptions_Owner", "([OwnerKind]='Teacher' AND [TeacherUserId] IS NOT NULL AND [SchoolId] IS NULL AND [PlanId] IN ('teacher-free','teacher-pro')) OR ([OwnerKind]='School' AND [TeacherUserId] IS NULL AND [SchoolId] IS NOT NULL AND [PlanId] IN ('school-starter','school-pro'))");
                    table.CheckConstraint("CK_Subscriptions_ProDates", "([PlanId] IN ('teacher-free','school-starter') AND [ProActivatedAt] IS NULL AND [ProExpiresAt] IS NULL) OR ([PlanId] IN ('teacher-pro','school-pro') AND [ProActivatedAt] IS NOT NULL AND ([ProExpiresAt] IS NULL OR [ProExpiresAt] > [ProActivatedAt]))");
                    table.ForeignKey(
                        name: "FK_Subscriptions_AspNetUsers_TeacherUserId",
                        column: x => x.TeacherUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Subscriptions_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SubscriptionAdminAudits",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubscriptionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AdminId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    PreviousPlanId = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    NewPlanId = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    PreviousProExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    NewProExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubscriptionAdminAudits", x => x.Id);
                    table.CheckConstraint("CK_SubscriptionAdminAudits_Action", "[Action] IN ('Activate','Extend','Reactivate','Downgrade')");
                    table.CheckConstraint("CK_SubscriptionAdminAudits_Reason", "LEN(LTRIM(RTRIM([Reason]))) > 0");
                    table.ForeignKey(
                        name: "FK_SubscriptionAdminAudits_AspNetUsers_AdminId",
                        column: x => x.AdminId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SubscriptionAdminAudits_Subscriptions_SubscriptionId",
                        column: x => x.SubscriptionId,
                        principalSchema: "dbo",
                        principalTable: "Subscriptions",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SubscriptionLabSessions",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubscriptionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TokenHash = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubscriptionLabSessions", x => x.Id);
                    table.UniqueConstraint("AK_SubscriptionLabSessions_Id_SubscriptionId_ActorUserId", x => new { x.Id, x.SubscriptionId, x.ActorUserId });
                    table.CheckConstraint("CK_SubscriptionLabSessions_Duration", "[ExpiresAt] = DATEADD(minute, 30, [StartedAt])");
                    table.ForeignKey(
                        name: "FK_SubscriptionLabSessions_AspNetUsers_ActorUserId",
                        column: x => x.ActorUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SubscriptionLabSessions_Subscriptions_SubscriptionId",
                        column: x => x.SubscriptionId,
                        principalSchema: "dbo",
                        principalTable: "Subscriptions",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SubscriptionUsageEvents",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubscriptionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ResourceKind = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ResourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LabSessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PeriodStart = table.Column<DateOnly>(type: "date", nullable: false),
                    CountedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubscriptionUsageEvents", x => x.Id);
                    table.CheckConstraint("CK_SubscriptionUsageEvents_Period", "[PeriodStart] = DATEFROMPARTS(YEAR(SWITCHOFFSET([CountedAt], '+00:00')), MONTH(SWITCHOFFSET([CountedAt], '+00:00')), 1)");
                    table.CheckConstraint("CK_SubscriptionUsageEvents_Resource", "([ResourceKind]='Lab' AND [ResourceId] IS NULL AND [LabSessionId] IS NOT NULL) OR ([ResourceKind] IN ('Lesson','Assignment','Job') AND [ResourceId] IS NOT NULL AND [LabSessionId] IS NULL)");
                    table.ForeignKey(
                        name: "FK_SubscriptionUsageEvents_AspNetUsers_ActorUserId",
                        column: x => x.ActorUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SubscriptionUsageEvents_SubscriptionLabSessions_LabSessionId_SubscriptionId_ActorUserId",
                        columns: x => new { x.LabSessionId, x.SubscriptionId, x.ActorUserId },
                        principalSchema: "dbo",
                        principalTable: "SubscriptionLabSessions",
                        principalColumns: new[] { "Id", "SubscriptionId", "ActorUserId" });
                    table.ForeignKey(
                        name: "FK_SubscriptionUsageEvents_Subscriptions_SubscriptionId",
                        column: x => x.SubscriptionId,
                        principalSchema: "dbo",
                        principalTable: "Subscriptions",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_SchoolTeacherSubscriptionPermissions_UpdatedByUserId",
                schema: "dbo",
                table: "SchoolTeacherSubscriptionPermissions",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionAdminAudits_AdminId",
                schema: "dbo",
                table: "SubscriptionAdminAudits",
                column: "AdminId");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionAdminAudits_SubscriptionId_OccurredAt_Id",
                schema: "dbo",
                table: "SubscriptionAdminAudits",
                columns: new[] { "SubscriptionId", "OccurredAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionLabSessions_ActorUserId",
                schema: "dbo",
                table: "SubscriptionLabSessions",
                column: "ActorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionLabSessions_SubscriptionId_ActorUserId_ExpiresAt",
                schema: "dbo",
                table: "SubscriptionLabSessions",
                columns: new[] { "SubscriptionId", "ActorUserId", "ExpiresAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionLabSessions_TokenHash",
                schema: "dbo",
                table: "SubscriptionLabSessions",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Subscriptions_SchoolId",
                schema: "dbo",
                table: "Subscriptions",
                column: "SchoolId",
                unique: true,
                filter: "[SchoolId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Subscriptions_TeacherUserId",
                schema: "dbo",
                table: "Subscriptions",
                column: "TeacherUserId",
                unique: true,
                filter: "[TeacherUserId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionUsageEvents_ActorUserId",
                schema: "dbo",
                table: "SubscriptionUsageEvents",
                column: "ActorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionUsageEvents_LabSessionId",
                schema: "dbo",
                table: "SubscriptionUsageEvents",
                column: "LabSessionId",
                unique: true,
                filter: "[LabSessionId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionUsageEvents_LabSessionId_SubscriptionId_ActorUserId",
                schema: "dbo",
                table: "SubscriptionUsageEvents",
                columns: new[] { "LabSessionId", "SubscriptionId", "ActorUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionUsageEvents_ResourceKind_ResourceId",
                schema: "dbo",
                table: "SubscriptionUsageEvents",
                columns: new[] { "ResourceKind", "ResourceId" },
                unique: true,
                filter: "[ResourceId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionUsageEvents_SubscriptionId_ResourceKind_PeriodStart",
                schema: "dbo",
                table: "SubscriptionUsageEvents",
                columns: new[] { "SubscriptionId", "ResourceKind", "PeriodStart" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SchoolTeacherSubscriptionPermissions",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SubscriptionAdminAudits",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SubscriptionUsageEvents",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SubscriptionLabSessions",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "Subscriptions",
                schema: "dbo");
        }
    }
}
