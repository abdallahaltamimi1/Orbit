using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase4SchoolAnnouncements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SchoolAnnouncements",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Content = table.Column<string>(type: "nvarchar(max)", maxLength: 10000, nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ScheduledAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Pinned = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchoolAnnouncements", x => x.Id);
                    table.CheckConstraint("CK_SchoolAnnouncements_Status", "[Status] IN ('Draft','Scheduled','Published','Archived')");
                    table.ForeignKey(
                        name: "FK_SchoolAnnouncements_AspNetUsers_CreatedById",
                        column: x => x.CreatedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SchoolAnnouncements_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SchoolAnnouncementAttachments",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AnnouncementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    ContentType = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    Size = table.Column<int>(type: "int", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchoolAnnouncementAttachments", x => x.Id);
                    table.CheckConstraint("CK_SchoolAnnouncementAttachments_Size", "[Size] > 0 AND [Size] <= 5242880");
                    table.ForeignKey(
                        name: "FK_SchoolAnnouncementAttachments_SchoolAnnouncements_AnnouncementId",
                        column: x => x.AnnouncementId,
                        principalSchema: "dbo",
                        principalTable: "SchoolAnnouncements",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SchoolAnnouncementRecipients",
                schema: "dbo",
                columns: table => new
                {
                    AnnouncementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchoolAnnouncementRecipients", x => new { x.AnnouncementId, x.UserId });
                    table.ForeignKey(
                        name: "FK_SchoolAnnouncementRecipients_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SchoolAnnouncementRecipients_SchoolAnnouncements_AnnouncementId",
                        column: x => x.AnnouncementId,
                        principalSchema: "dbo",
                        principalTable: "SchoolAnnouncements",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SchoolAnnouncementTargets",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AnnouncementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    TargetId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchoolAnnouncementTargets", x => x.Id);
                    table.CheckConstraint("CK_SchoolAnnouncementTargets_Kind", "([Kind] IN ('Teacher','Student') AND [TargetId] IS NULL) OR ([Kind] IN ('Grade','Section','Person') AND [TargetId] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_SchoolAnnouncementTargets_SchoolAnnouncements_AnnouncementId",
                        column: x => x.AnnouncementId,
                        principalSchema: "dbo",
                        principalTable: "SchoolAnnouncements",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_SchoolAnnouncementAttachments_AnnouncementId",
                schema: "dbo",
                table: "SchoolAnnouncementAttachments",
                column: "AnnouncementId");

            migrationBuilder.CreateIndex(
                name: "IX_SchoolAnnouncementRecipients_UserId_AnnouncementId",
                schema: "dbo",
                table: "SchoolAnnouncementRecipients",
                columns: new[] { "UserId", "AnnouncementId" });

            migrationBuilder.CreateIndex(
                name: "IX_SchoolAnnouncements_CreatedById",
                schema: "dbo",
                table: "SchoolAnnouncements",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_SchoolAnnouncements_SchoolId_Pinned_PublishedAt",
                schema: "dbo",
                table: "SchoolAnnouncements",
                columns: new[] { "SchoolId", "Pinned", "PublishedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SchoolAnnouncements_SchoolId_Status_ScheduledAt",
                schema: "dbo",
                table: "SchoolAnnouncements",
                columns: new[] { "SchoolId", "Status", "ScheduledAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SchoolAnnouncementTargets_AnnouncementId_Kind_TargetId",
                schema: "dbo",
                table: "SchoolAnnouncementTargets",
                columns: new[] { "AnnouncementId", "Kind", "TargetId" },
                unique: true,
                filter: "[TargetId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SchoolAnnouncementAttachments",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SchoolAnnouncementRecipients",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SchoolAnnouncementTargets",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SchoolAnnouncements",
                schema: "dbo");
        }
    }
}
