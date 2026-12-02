using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Migrations
{
    /// <inheritdoc />
    public partial class SchoolRegistrationFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Schools",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    Name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    NormalizedName = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Type = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Location = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Address = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Phone = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    Contact = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Website = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Description = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Pending", collation: "Latin1_General_100_BIN2"),
                    TimeZoneId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, defaultValue: "Asia/Amman"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Schools", x => x.Id);
                    table.CheckConstraint("CK_Schools_Address_Nonblank", "[Address] IS NULL OR LEN(LTRIM(RTRIM([Address]))) > 0");
                    table.CheckConstraint("CK_Schools_Contact_Nonblank", "LEN(LTRIM(RTRIM([Contact]))) > 0");
                    table.CheckConstraint("CK_Schools_Description_Nonblank", "[Description] IS NULL OR LEN(LTRIM(RTRIM([Description]))) > 0");
                    table.CheckConstraint("CK_Schools_Location_Nonblank", "LEN(LTRIM(RTRIM([Location]))) > 0");
                    table.CheckConstraint("CK_Schools_Name_Nonblank", "LEN(LTRIM(RTRIM([Name]))) > 0");
                    table.CheckConstraint("CK_Schools_NormalizedName_Nonblank", "LEN(LTRIM(RTRIM([NormalizedName]))) > 0");
                    table.CheckConstraint("CK_Schools_Phone_Nonblank", "[Phone] IS NULL OR LEN(LTRIM(RTRIM([Phone]))) > 0");
                    table.CheckConstraint("CK_Schools_Status_Values", "[Status] IN ('Pending', 'Approved', 'Rejected', 'Suspended', 'Archived')");
                    table.CheckConstraint("CK_Schools_TimeZoneId_Nonblank", "LEN(LTRIM(RTRIM([TimeZoneId]))) > 0");
                    table.CheckConstraint("CK_Schools_Type_Values", "[Type] IN ('Private', 'Public', 'International')");
                    table.CheckConstraint("CK_Schools_Website_Nonblank", "[Website] IS NULL OR LEN(LTRIM(RTRIM([Website]))) > 0");
                });

            migrationBuilder.CreateTable(
                name: "SchoolLevels",
                schema: "dbo",
                columns: table => new
                {
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LevelCode = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchoolLevels", x => new { x.SchoolId, x.LevelCode });
                    table.CheckConstraint("CK_SchoolLevels_LevelCode_Nonblank", "LEN(LTRIM(RTRIM([LevelCode]))) > 0");
                    table.ForeignKey(
                        name: "FK_SchoolLevels_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SchoolMemberships",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MembershipRole = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, defaultValue: "Pending", collation: "Latin1_General_100_BIN2"),
                    JoinedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    EndedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchoolMemberships", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.UniqueConstraint("AK_SchoolMemberships_SchoolId_Id", x => new { x.SchoolId, x.Id })
                        .Annotation("SqlServer:Clustered", true);
                    table.UniqueConstraint("AK_SchoolMemberships_SchoolId_Id_UserId", x => new { x.SchoolId, x.Id, x.UserId });
                    table.CheckConstraint("CK_SchoolMemberships_EndedAt", "[EndedAt] IS NULL OR ([JoinedAt] IS NOT NULL AND [EndedAt] >= [JoinedAt])");
                    table.CheckConstraint("CK_SchoolMemberships_MembershipRole_Values", "[MembershipRole] IN ('Manager', 'Teacher', 'Student')");
                    table.CheckConstraint("CK_SchoolMemberships_Status_Values", "[Status] IN ('Pending', 'Active', 'Removed')");
                    table.ForeignKey(
                        name: "FK_SchoolMemberships_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SchoolMemberships_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SchoolRegistrationReviews",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false, defaultValue: "Pending", collation: "Latin1_General_100_BIN2"),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    DecidedById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DecidedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchoolRegistrationReviews", x => x.Id);
                    table.UniqueConstraint("AK_SchoolRegistrationReviews_SchoolId_Id", x => new { x.SchoolId, x.Id });
                    table.CheckConstraint("CK_SchoolRegistrationReviews_DecisionMetadata", "([Status] = 'Pending' AND [DecidedById] IS NULL AND [DecidedAt] IS NULL) OR ([Status] <> 'Pending' AND [DecidedById] IS NOT NULL AND [DecidedAt] IS NOT NULL)");
                    table.CheckConstraint("CK_SchoolRegistrationReviews_Reason_Nonblank", "[Reason] IS NULL OR LEN(LTRIM(RTRIM([Reason]))) > 0");
                    table.CheckConstraint("CK_SchoolRegistrationReviews_Status_Values", "[Status] IN ('Pending', 'Approved', 'Rejected')");
                    table.ForeignKey(
                        name: "FK_SchoolRegistrationReviews_AspNetUsers_DecidedById",
                        column: x => x.DecidedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SchoolRegistrationReviews_AspNetUsers_RequestedById",
                        column: x => x.RequestedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SchoolRegistrationReviews_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_SchoolMemberships_SchoolId_UserId_MembershipRole",
                schema: "dbo",
                table: "SchoolMemberships",
                columns: new[] { "SchoolId", "UserId", "MembershipRole" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SchoolMemberships_UserId_Status_SchoolId",
                schema: "dbo",
                table: "SchoolMemberships",
                columns: new[] { "UserId", "Status", "SchoolId" });

            migrationBuilder.CreateIndex(
                name: "IX_SchoolRegistrationReviews_DecidedById",
                schema: "dbo",
                table: "SchoolRegistrationReviews",
                column: "DecidedById");

            migrationBuilder.CreateIndex(
                name: "IX_SchoolRegistrationReviews_RequestedById",
                schema: "dbo",
                table: "SchoolRegistrationReviews",
                column: "RequestedById");

            migrationBuilder.CreateIndex(
                name: "IX_SchoolRegistrationReviews_SchoolId",
                schema: "dbo",
                table: "SchoolRegistrationReviews",
                column: "SchoolId",
                unique: true,
                filter: "[Status] = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "IX_SchoolRegistrationReviews_Status_CreatedAt",
                schema: "dbo",
                table: "SchoolRegistrationReviews",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Schools_NormalizedName",
                schema: "dbo",
                table: "Schools",
                column: "NormalizedName");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SchoolLevels",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SchoolMemberships",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "SchoolRegistrationReviews",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "Schools",
                schema: "dbo");
        }
    }
}
