using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class SchoolApplicationVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SchoolApplications",
                schema: "dbo",
                columns: table => new
                {
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Governorate = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    EducationDirectorate = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    OfficialEmail = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    ApplicantName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    ApplicantJobTitle = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    LicenseNumber = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    NationalNumber = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                    IdentityKey = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    LegitimacyVerifiedById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    InformationVerifiedById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AuthorizationVerifiedById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AuthorizationNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    SubmittedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchoolApplications", x => x.SchoolId);
                    table.CheckConstraint("CK_SchoolApplications_ApplicantJobTitle_Nonblank", "LEN(LTRIM(RTRIM([ApplicantJobTitle]))) > 0");
                    table.CheckConstraint("CK_SchoolApplications_ApplicantName_Nonblank", "LEN(LTRIM(RTRIM([ApplicantName]))) > 0");
                    table.CheckConstraint("CK_SchoolApplications_EducationDirectorate_Nonblank", "LEN(LTRIM(RTRIM([EducationDirectorate]))) > 0");
                    table.CheckConstraint("CK_SchoolApplications_Governorate", "[Governorate] IN ('Amman', 'Irbid', 'Zarqa', 'Balqa', 'Mafraq', 'Karak', 'Madaba', 'Jerash', 'Ajloun', 'Aqaba', 'Maan', 'Tafilah')");
                    table.CheckConstraint("CK_SchoolApplications_IdentityKey_Nonblank", "LEN(LTRIM(RTRIM([IdentityKey]))) > 0");
                    table.CheckConstraint("CK_SchoolApplications_OfficialEmail_Nonblank", "LEN(LTRIM(RTRIM([OfficialEmail]))) > 0");
                    table.ForeignKey(
                        name: "FK_SchoolApplications_AspNetUsers_AuthorizationVerifiedById",
                        column: x => x.AuthorizationVerifiedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SchoolApplications_AspNetUsers_InformationVerifiedById",
                        column: x => x.InformationVerifiedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SchoolApplications_AspNetUsers_LegitimacyVerifiedById",
                        column: x => x.LegitimacyVerifiedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SchoolApplications_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SchoolInformationRequests",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReviewId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Message = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    RequestedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    AnsweredAt = table.Column<DateTime>(type: "datetime2(3)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchoolInformationRequests", x => x.Id);
                    table.CheckConstraint("CK_SchoolInformationRequests_Message_Nonblank", "LEN(LTRIM(RTRIM([Message]))) > 0");
                    table.ForeignKey(
                        name: "FK_SchoolInformationRequests_AspNetUsers_RequestedById",
                        column: x => x.RequestedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SchoolInformationRequests_SchoolRegistrationReviews_ReviewId",
                        column: x => x.ReviewId,
                        principalSchema: "dbo",
                        principalTable: "SchoolRegistrationReviews",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SchoolApplicationDocuments",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(180)", maxLength: 180, nullable: false),
                    ContentType = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    Size = table.Column<int>(type: "int", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    UploadedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchoolApplicationDocuments", x => x.Id);
                    table.CheckConstraint("CK_SchoolApplicationDocuments_ContentType", "[ContentType] IN ('application/pdf', 'image/png', 'image/jpeg', 'image/webp')");
                    table.CheckConstraint("CK_SchoolApplicationDocuments_Kind", "[Kind] IN ('Evidence', 'Authorization')");
                    table.CheckConstraint("CK_SchoolApplicationDocuments_Size", "[Size] BETWEEN 1 AND 5242880");
                    table.ForeignKey(
                        name: "FK_SchoolApplicationDocuments_SchoolApplications_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "SchoolApplications",
                        principalColumn: "SchoolId");
                });

            migrationBuilder.CreateIndex(
                name: "IX_SchoolApplicationDocuments_SchoolId_Kind",
                schema: "dbo",
                table: "SchoolApplicationDocuments",
                columns: new[] { "SchoolId", "Kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SchoolApplications_AuthorizationVerifiedById",
                schema: "dbo",
                table: "SchoolApplications",
                column: "AuthorizationVerifiedById");

            migrationBuilder.CreateIndex(
                name: "IX_SchoolApplications_IdentityKey",
                schema: "dbo",
                table: "SchoolApplications",
                column: "IdentityKey",
                unique: true,
                filter: "[IsActive] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_SchoolApplications_InformationVerifiedById",
                schema: "dbo",
                table: "SchoolApplications",
                column: "InformationVerifiedById");

            migrationBuilder.CreateIndex(
                name: "IX_SchoolApplications_LegitimacyVerifiedById",
                schema: "dbo",
                table: "SchoolApplications",
                column: "LegitimacyVerifiedById");

            migrationBuilder.CreateIndex(
                name: "IX_SchoolApplications_LicenseNumber",
                schema: "dbo",
                table: "SchoolApplications",
                column: "LicenseNumber",
                unique: true,
                filter: "[IsActive] = 1 AND [LicenseNumber] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SchoolApplications_NationalNumber",
                schema: "dbo",
                table: "SchoolApplications",
                column: "NationalNumber",
                unique: true,
                filter: "[IsActive] = 1 AND [NationalNumber] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SchoolInformationRequests_RequestedById",
                schema: "dbo",
                table: "SchoolInformationRequests",
                column: "RequestedById");

            migrationBuilder.CreateIndex(
                name: "IX_SchoolInformationRequests_ReviewId",
                schema: "dbo",
                table: "SchoolInformationRequests",
                column: "ReviewId",
                unique: true,
                filter: "[AnsweredAt] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SchoolApplicationDocuments",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SchoolInformationRequests",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SchoolApplications",
                schema: "dbo");
        }
    }
}
