using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class RecruitmentAndInterviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Opportunities",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Location = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Employment = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Experience = table.Column<int>(type: "int", nullable: false),
                    Grades = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    Skills = table.Column<string>(type: "nvarchar(800)", maxLength: 800, nullable: false),
                    Qualifications = table.Column<string>(type: "nvarchar(800)", maxLength: 800, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(3000)", maxLength: 3000, nullable: false),
                    Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Opportunities", x => x.Id);
                    table.UniqueConstraint("AK_Opportunities_SchoolId_Id", x => new { x.SchoolId, x.Id });
                    table.CheckConstraint("CK_Opportunities_Employment", "[Employment] IN ('FullTime','PartTime')");
                    table.CheckConstraint("CK_Opportunities_Experience", "[Experience] BETWEEN 0 AND 60");
                    table.CheckConstraint("CK_Opportunities_Status", "[Status] IN ('Draft','Published','Closed')");
                    table.ForeignKey(
                        name: "FK_Opportunities_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Opportunities_SubjectCatalog_SubjectId",
                        column: x => x.SubjectId,
                        principalSchema: "dbo",
                        principalTable: "SubjectCatalog",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Applications",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OpportunityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TeacherId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TeacherName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Qualification = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    ExperienceYears = table.Column<byte>(type: "tinyint", nullable: true),
                    SubjectName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: true),
                    Message = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Applications", x => x.Id);
                    table.UniqueConstraint("AK_Applications_SchoolId_OpportunityId_Id", x => new { x.SchoolId, x.OpportunityId, x.Id });
                    table.CheckConstraint("CK_Applications_Status", "[Status] IN ('Pending','Review','Shortlisted','Accepted','Rejected')");
                    table.ForeignKey(
                        name: "FK_Applications_Opportunities_SchoolId_OpportunityId",
                        columns: x => new { x.SchoolId, x.OpportunityId },
                        principalSchema: "dbo",
                        principalTable: "Opportunities",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_Applications_Teachers_TeacherId",
                        column: x => x.TeacherId,
                        principalSchema: "dbo",
                        principalTable: "Teachers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "RecruitmentInterviews",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OpportunityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Mode = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Location = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    ExternalUrl = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(1500)", maxLength: 1500, nullable: false),
                    StartAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EndAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecruitmentInterviews", x => x.Id);
                    table.UniqueConstraint("AK_RecruitmentInterviews_SchoolId_OpportunityId_ApplicationId_Id", x => new { x.SchoolId, x.OpportunityId, x.ApplicationId, x.Id });
                    table.CheckConstraint("CK_RecruitmentInterviews_Mode", "([Mode]='Online' AND LEN([ExternalUrl])>0 AND [Location]='')\nOR ([Mode]='InPerson' AND LEN([Location])>0 AND [ExternalUrl]='')");
                    table.CheckConstraint("CK_RecruitmentInterviews_Status", "[Status] IN ('Scheduled','Completed','Cancelled')");
                    table.CheckConstraint("CK_RecruitmentInterviews_Time", "[EndAt] >= DATEADD(minute,15,[StartAt]) AND [EndAt] <= DATEADD(minute,180,[StartAt])");
                    table.ForeignKey(
                        name: "FK_RecruitmentInterviews_Applications_SchoolId_OpportunityId_ApplicationId",
                        columns: x => new { x.SchoolId, x.OpportunityId, x.ApplicationId },
                        principalSchema: "dbo",
                        principalTable: "Applications",
                        principalColumns: new[] { "SchoolId", "OpportunityId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "RecruitmentAudits",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OpportunityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    InterviewId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false),
                    Before = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    After = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecruitmentAudits", x => x.Id);
                    table.CheckConstraint("CK_RecruitmentAudits_Scope", "[InterviewId] IS NULL OR [ApplicationId] IS NOT NULL");
                    table.CheckConstraint("CK_RecruitmentAudits_Snapshots", "ISJSON([After])=1 AND ([Before] IS NULL OR ISJSON([Before])=1)");
                    table.ForeignKey(
                        name: "FK_RecruitmentAudits_Applications_SchoolId_OpportunityId_ApplicationId",
                        columns: x => new { x.SchoolId, x.OpportunityId, x.ApplicationId },
                        principalSchema: "dbo",
                        principalTable: "Applications",
                        principalColumns: new[] { "SchoolId", "OpportunityId", "Id" });
                    table.ForeignKey(
                        name: "FK_RecruitmentAudits_AspNetUsers_ActorId",
                        column: x => x.ActorId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_RecruitmentAudits_Opportunities_SchoolId_OpportunityId",
                        columns: x => new { x.SchoolId, x.OpportunityId },
                        principalSchema: "dbo",
                        principalTable: "Opportunities",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_RecruitmentAudits_RecruitmentInterviews_SchoolId_OpportunityId_ApplicationId_InterviewId",
                        columns: x => new { x.SchoolId, x.OpportunityId, x.ApplicationId, x.InterviewId },
                        principalSchema: "dbo",
                        principalTable: "RecruitmentInterviews",
                        principalColumns: new[] { "SchoolId", "OpportunityId", "ApplicationId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_Applications_OpportunityId_TeacherId",
                schema: "dbo",
                table: "Applications",
                columns: new[] { "OpportunityId", "TeacherId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Applications_TeacherId_CreatedAt",
                schema: "dbo",
                table: "Applications",
                columns: new[] { "TeacherId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Opportunities_SchoolId_CreatedAt",
                schema: "dbo",
                table: "Opportunities",
                columns: new[] { "SchoolId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Opportunities_Status_CreatedAt",
                schema: "dbo",
                table: "Opportunities",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Opportunities_SubjectId",
                schema: "dbo",
                table: "Opportunities",
                column: "SubjectId");

            migrationBuilder.CreateIndex(
                name: "IX_RecruitmentAudits_ActorId",
                schema: "dbo",
                table: "RecruitmentAudits",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_RecruitmentAudits_SchoolId_OpportunityId_ApplicationId_InterviewId",
                schema: "dbo",
                table: "RecruitmentAudits",
                columns: new[] { "SchoolId", "OpportunityId", "ApplicationId", "InterviewId" });

            migrationBuilder.CreateIndex(
                name: "IX_RecruitmentAudits_SchoolId_OpportunityId_OccurredAt",
                schema: "dbo",
                table: "RecruitmentAudits",
                columns: new[] { "SchoolId", "OpportunityId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_RecruitmentInterviews_ApplicationId_Status_StartAt",
                schema: "dbo",
                table: "RecruitmentInterviews",
                columns: new[] { "ApplicationId", "Status", "StartAt" });

            migrationBuilder.CreateIndex(
                name: "IX_RecruitmentInterviews_SchoolId_StartAt",
                schema: "dbo",
                table: "RecruitmentInterviews",
                columns: new[] { "SchoolId", "StartAt" });
            migrationBuilder.Sql("DENY UPDATE, DELETE ON OBJECT::[dbo].[RecruitmentAudits] TO [public];");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RecruitmentAudits",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "RecruitmentInterviews",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "Applications",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "Opportunities",
                schema: "dbo");
        }
    }
}
