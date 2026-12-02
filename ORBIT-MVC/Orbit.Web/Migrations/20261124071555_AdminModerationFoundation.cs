using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class AdminModerationFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsHidden",
                schema: "dbo",
                table: "ChannelPosts",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "AdminModerationAudits",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AdminId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PostId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Action = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    PreviousState = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                    NewState = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdminModerationAudits", x => x.Id);
                    table.CheckConstraint("CK_AdminModerationAudits_Action", "[Action] IN ('Dismiss','Hide','Restore')");
                    table.ForeignKey(
                        name: "FK_AdminModerationAudits_AspNetUsers_AdminId",
                        column: x => x.AdminId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AdminModerationAudits_ChannelPosts_PostId",
                        column: x => x.PostId,
                        principalSchema: "dbo",
                        principalTable: "ChannelPosts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AdminModerationAudits_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalSchema: "dbo",
                        principalTable: "Channels",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AdminModerationAudits_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ChannelPostReports",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PostId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReporterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChannelPostReports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChannelPostReports_AspNetUsers_ReporterId",
                        column: x => x.ReporterId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChannelPostReports_ChannelPosts_PostId",
                        column: x => x.PostId,
                        principalSchema: "dbo",
                        principalTable: "ChannelPosts",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AdminModerationAudits_AdminId",
                schema: "dbo",
                table: "AdminModerationAudits",
                column: "AdminId");

            migrationBuilder.CreateIndex(
                name: "IX_AdminModerationAudits_ChannelId",
                schema: "dbo",
                table: "AdminModerationAudits",
                column: "ChannelId");

            migrationBuilder.CreateIndex(
                name: "IX_AdminModerationAudits_PostId_OccurredAt",
                schema: "dbo",
                table: "AdminModerationAudits",
                columns: new[] { "PostId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AdminModerationAudits_SchoolId",
                schema: "dbo",
                table: "AdminModerationAudits",
                column: "SchoolId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelPostReports_PostId_ReporterId",
                schema: "dbo",
                table: "ChannelPostReports",
                columns: new[] { "PostId", "ReporterId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChannelPostReports_PostId_ResolvedAt",
                schema: "dbo",
                table: "ChannelPostReports",
                columns: new[] { "PostId", "ResolvedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ChannelPostReports_ReporterId",
                schema: "dbo",
                table: "ChannelPostReports",
                column: "ReporterId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AdminModerationAudits",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "ChannelPostReports",
                schema: "dbo");

            migrationBuilder.DropColumn(
                name: "IsHidden",
                schema: "dbo",
                table: "ChannelPosts");
        }
    }
}
