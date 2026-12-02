using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class EducationalChannelsFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Channels",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    OwnerUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, collation: "Latin1_General_100_BIN2"),
                    NameEn = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: true),
                    DescriptionEn = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    DescriptionAr = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    StandaloneSubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SchoolTargetKey = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    IsPrivate = table.Column<bool>(type: "bit", nullable: false),
                    Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Channels", x => x.Id);
                    table.CheckConstraint("CK_Channels_Name", "LEN(LTRIM(RTRIM([NameEn]))) > 0");
                    table.CheckConstraint("CK_Channels_Scope", "([Kind] = 'School' AND [SchoolId] IS NOT NULL AND [AcademicYearId] IS NOT NULL AND [SubjectId] IS NOT NULL\n    AND [IsPrivate] = 1 AND [StandaloneSubjectId] IS NULL AND [SchoolTargetKey] IS NOT NULL)\nOR ([Kind] = 'Independent' AND [SchoolId] IS NULL AND [AcademicYearId] IS NULL\n    AND [SubjectId] IS NULL AND [SchoolTargetKey] IS NULL)");
                    table.CheckConstraint("CK_Channels_Status", "[Status] IN ('Active','Archived')");
                    table.ForeignKey(
                        name: "FK_Channels_AcademicYears_SchoolId_AcademicYearId",
                        columns: x => new { x.SchoolId, x.AcademicYearId },
                        principalSchema: "dbo",
                        principalTable: "AcademicYears",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_Channels_AspNetUsers_OwnerUserId",
                        column: x => x.OwnerUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Channels_SchoolSubjects_SchoolId_SubjectId",
                        columns: x => new { x.SchoolId, x.SubjectId },
                        principalSchema: "dbo",
                        principalTable: "SchoolSubjects",
                        principalColumns: new[] { "SchoolId", "Id" });
                    table.ForeignKey(
                        name: "FK_Channels_SubjectCatalog_StandaloneSubjectId",
                        column: x => x.StandaloneSubjectId,
                        principalSchema: "dbo",
                        principalTable: "SubjectCatalog",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ChannelSections",
                schema: "dbo",
                columns: table => new
                {
                    ChannelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcademicYearId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChannelSections", x => new { x.ChannelId, x.SectionId });
                    table.ForeignKey(
                        name: "FK_ChannelSections_Sections_SchoolId_AcademicYearId_SectionId",
                        columns: x => new { x.SchoolId, x.AcademicYearId, x.SectionId },
                        principalSchema: "dbo",
                        principalTable: "Sections",
                        principalColumns: new[] { "SchoolId", "AcademicYearId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "ChannelMemberships",
                schema: "dbo",
                columns: table => new
                {
                    ChannelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, collation: "Latin1_General_100_BIN2"),
                    JoinedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LeftAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChannelMemberships", x => new { x.ChannelId, x.UserId });
                    table.CheckConstraint("CK_ChannelMemberships_LeftAt", "[LeftAt] IS NULL OR [LeftAt] >= [JoinedAt]");
                    table.CheckConstraint("CK_ChannelMemberships_Status", "[Status] IN ('Active','Left','Removed')");
                    table.ForeignKey(
                        name: "FK_ChannelMemberships_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChannelMemberships_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalSchema: "dbo",
                        principalTable: "Channels",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ChannelOwnershipHistory",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FromUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ToUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChannelOwnershipHistory", x => x.Id);
                    table.CheckConstraint("CK_ChannelOwnershipHistory_DistinctOwners", "[FromUserId] <> [ToUserId]");
                    table.CheckConstraint("CK_ChannelOwnershipHistory_Reason", "LEN(LTRIM(RTRIM([Reason]))) > 0");
                    table.ForeignKey(
                        name: "FK_ChannelOwnershipHistory_AspNetUsers_ActorId",
                        column: x => x.ActorId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChannelOwnershipHistory_AspNetUsers_FromUserId",
                        column: x => x.FromUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChannelOwnershipHistory_AspNetUsers_ToUserId",
                        column: x => x.ToUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChannelOwnershipHistory_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalSchema: "dbo",
                        principalTable: "Channels",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChannelMemberships_UserId",
                schema: "dbo",
                table: "ChannelMemberships",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelOwnershipHistory_ActorId",
                schema: "dbo",
                table: "ChannelOwnershipHistory",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelOwnershipHistory_ChannelId",
                schema: "dbo",
                table: "ChannelOwnershipHistory",
                column: "ChannelId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelOwnershipHistory_FromUserId",
                schema: "dbo",
                table: "ChannelOwnershipHistory",
                column: "FromUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelOwnershipHistory_ToUserId",
                schema: "dbo",
                table: "ChannelOwnershipHistory",
                column: "ToUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Channels_OwnerUserId",
                schema: "dbo",
                table: "Channels",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Channels_SchoolId_AcademicYearId_Id_SubjectId",
                schema: "dbo",
                table: "Channels",
                columns: new[] { "SchoolId", "AcademicYearId", "Id", "SubjectId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Channels_SchoolId_AcademicYearId_SubjectId_SchoolTargetKey",
                schema: "dbo",
                table: "Channels",
                columns: new[] { "SchoolId", "AcademicYearId", "SubjectId", "SchoolTargetKey" },
                unique: true,
                filter: "[Kind] = 'School' AND [Status] = 'Active'");

            migrationBuilder.CreateIndex(
                name: "IX_Channels_SchoolId_SubjectId",
                schema: "dbo",
                table: "Channels",
                columns: new[] { "SchoolId", "SubjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_Channels_StandaloneSubjectId",
                schema: "dbo",
                table: "Channels",
                column: "StandaloneSubjectId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelSections_SchoolId_AcademicYearId_SectionId_ChannelId",
                schema: "dbo",
                table: "ChannelSections",
                columns: new[] { "SchoolId", "AcademicYearId", "SectionId", "ChannelId" });
            migrationBuilder.AddForeignKey(
                name: "FK_ChannelSections_Channels_Scope",
                schema: "dbo",
                principalSchema: "dbo",
                table: "ChannelSections",
                columns: new[] { "SchoolId", "AcademicYearId", "ChannelId", "SubjectId" },
                principalTable: "Channels",
                principalColumns: new[] { "SchoolId", "AcademicYearId", "Id", "SubjectId" },
                onDelete: ReferentialAction.NoAction);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChannelMemberships",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "ChannelOwnershipHistory",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "ChannelSections",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "Channels",
                schema: "dbo");
        }
    }
}
