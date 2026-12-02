using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class RegistrationFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Students",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    FullName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    EducationLevel = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Students", x => x.Id);
                    table.CheckConstraint("CK_Students_EducationLevel_Nonblank", "[EducationLevel] IS NULL OR LEN(LTRIM(RTRIM([EducationLevel]))) > 0");
                    table.CheckConstraint("CK_Students_FullName_Nonblank", "LEN(LTRIM(RTRIM([FullName]))) > 0");
                    table.ForeignKey(
                        name: "FK_Students_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SubjectCatalog",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    Code = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    NormalizedCode = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    NameEn = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubjectCatalog", x => x.Id);
                    table.UniqueConstraint("AK_SubjectCatalog_NormalizedCode", x => x.NormalizedCode);
                    table.CheckConstraint("CK_SubjectCatalog_Code_Nonblank", "LEN(LTRIM(RTRIM([Code]))) > 0");
                    table.CheckConstraint("CK_SubjectCatalog_NameAr_Nonblank", "[NameAr] IS NULL OR LEN(LTRIM(RTRIM([NameAr]))) > 0");
                    table.CheckConstraint("CK_SubjectCatalog_NameEn_Nonblank", "LEN(LTRIM(RTRIM([NameEn]))) > 0");
                    table.CheckConstraint("CK_SubjectCatalog_NormalizedCode_Nonblank", "LEN(LTRIM(RTRIM([NormalizedCode]))) > 0");
                });

            migrationBuilder.CreateTable(
                name: "UserProfiles",
                schema: "dbo",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Address = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Contact = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Location = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserProfiles", x => x.UserId);
                    table.CheckConstraint("CK_UserProfiles_Address_Nonblank", "[Address] IS NULL OR LEN(LTRIM(RTRIM([Address]))) > 0");
                    table.CheckConstraint("CK_UserProfiles_Contact_Nonblank", "[Contact] IS NULL OR LEN(LTRIM(RTRIM([Contact]))) > 0");
                    table.CheckConstraint("CK_UserProfiles_Location_Nonblank", "[Location] IS NULL OR LEN(LTRIM(RTRIM([Location]))) > 0");
                    table.ForeignKey(
                        name: "FK_UserProfiles_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Teachers",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    FullName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    PrimarySubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Qualification = table.Column<string>(type: "nvarchar(800)", maxLength: 800, nullable: true),
                    ExperienceYears = table.Column<byte>(type: "tinyint", nullable: true),
                    Bio = table.Column<string>(type: "nvarchar(3000)", maxLength: 3000, nullable: true),
                    Positions = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Available = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    ShareWithSchools = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    ShareCV = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    NotifyInterest = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Teachers", x => x.Id);
                    table.CheckConstraint("CK_Teachers_Bio_Nonblank", "[Bio] IS NULL OR LEN(LTRIM(RTRIM([Bio]))) > 0");
                    table.CheckConstraint("CK_Teachers_ExperienceYears", "[ExperienceYears] BETWEEN 0 AND 60");
                    table.CheckConstraint("CK_Teachers_FullName_Nonblank", "LEN(LTRIM(RTRIM([FullName]))) > 0");
                    table.CheckConstraint("CK_Teachers_Positions_Nonblank", "[Positions] IS NULL OR LEN(LTRIM(RTRIM([Positions]))) > 0");
                    table.CheckConstraint("CK_Teachers_Qualification_Nonblank", "[Qualification] IS NULL OR LEN(LTRIM(RTRIM([Qualification]))) > 0");
                    table.ForeignKey(
                        name: "FK_Teachers_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Teachers_SubjectCatalog_PrimarySubjectId",
                        column: x => x.PrimarySubjectId,
                        principalSchema: "dbo",
                        principalTable: "SubjectCatalog",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Students_UserId",
                schema: "dbo",
                table: "Students",
                column: "UserId",
                unique: true,
                filter: "[UserId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Teachers_Available_ShareWithSchools_PrimarySubjectId",
                schema: "dbo",
                table: "Teachers",
                columns: new[] { "Available", "ShareWithSchools", "PrimarySubjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_Teachers_PrimarySubjectId",
                schema: "dbo",
                table: "Teachers",
                column: "PrimarySubjectId");

            migrationBuilder.CreateIndex(
                name: "IX_Teachers_UserId",
                schema: "dbo",
                table: "Teachers",
                column: "UserId",
                unique: true,
                filter: "[UserId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Students",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "Teachers",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "UserProfiles",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SubjectCatalog",
                schema: "dbo");
        }
    }
}
