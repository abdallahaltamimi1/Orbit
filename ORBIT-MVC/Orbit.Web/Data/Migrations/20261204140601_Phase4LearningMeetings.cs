using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase4LearningMeetings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LearningMeetings",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ChannelId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    OrganizerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Title = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Subject = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(3000)", maxLength: 3000, nullable: false),
                    ExternalUrl = table.Column<string>(type: "varchar(1000)", unicode: false, maxLength: 1000, nullable: false),
                    StartAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EndAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LearningMeetings", x => x.Id);
                    table.CheckConstraint("CK_LearningMeetings_Kind", "([Kind]='TeacherStudent' AND [ChannelId] IS NOT NULL) OR ([Kind]='Classroom' AND [SchoolId] IS NOT NULL AND [ChannelId] IS NOT NULL) OR ([Kind]='Staff' AND [SchoolId] IS NOT NULL AND [ChannelId] IS NULL)");
                    table.CheckConstraint("CK_LearningMeetings_Status", "[Status] IN ('Scheduled','Cancelled')");
                    table.CheckConstraint("CK_LearningMeetings_Time", "[EndAt] > [StartAt] AND [EndAt] <= DATEADD(hour,24,[StartAt])");
                    table.ForeignKey(
                        name: "FK_LearningMeetings_AspNetUsers_OrganizerId",
                        column: x => x.OrganizerId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_LearningMeetings_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalSchema: "dbo",
                        principalTable: "Channels",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_LearningMeetings_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "MeetingRecipients",
                schema: "dbo",
                columns: table => new
                {
                    MeetingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MeetingRecipients", x => new { x.MeetingId, x.UserId });
                    table.ForeignKey(
                        name: "FK_MeetingRecipients_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_MeetingRecipients_LearningMeetings_MeetingId",
                        column: x => x.MeetingId,
                        principalSchema: "dbo",
                        principalTable: "LearningMeetings",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_LearningMeetings_ChannelId_StartAt",
                schema: "dbo",
                table: "LearningMeetings",
                columns: new[] { "ChannelId", "StartAt" });

            migrationBuilder.CreateIndex(
                name: "IX_LearningMeetings_OrganizerId_StartAt",
                schema: "dbo",
                table: "LearningMeetings",
                columns: new[] { "OrganizerId", "StartAt" });

            migrationBuilder.CreateIndex(
                name: "IX_LearningMeetings_SchoolId_StartAt",
                schema: "dbo",
                table: "LearningMeetings",
                columns: new[] { "SchoolId", "StartAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MeetingRecipients_UserId_MeetingId",
                schema: "dbo",
                table: "MeetingRecipients",
                columns: new[] { "UserId", "MeetingId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MeetingRecipients",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "LearningMeetings",
                schema: "dbo");
        }
    }
}
