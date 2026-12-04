using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase52AiStorage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "ai");

            migrationBuilder.CreateTable(
                name: "KnowledgeSources",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Title = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Subject = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    GradeLevel = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Language = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false),
                    Publisher = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Edition = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Scope = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OwnerSchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    OwnerUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Authorization = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Unverified", collation: "Latin1_General_100_BIN2"),
                    LicenseNote = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    IsRetired = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnowledgeSources", x => x.Id);
                    table.CheckConstraint("CK_KnowledgeSources_Authorization_Values", "[Authorization] IN ('Unverified', 'Authorized')");
                    table.CheckConstraint("CK_KnowledgeSources_Id_Nonblank", "LEN(LTRIM(RTRIM([Id]))) > 0");
                    table.CheckConstraint("CK_KnowledgeSources_LicenseNote", "[Authorization] = 'Unverified' OR LEN(LTRIM(RTRIM(ISNULL([LicenseNote], '')))) > 0");
                    table.CheckConstraint("CK_KnowledgeSources_Owner", "([Scope] IN ('Curriculum', 'TeacherOnly') AND [OwnerSchoolId] IS NULL AND [OwnerUserId] IS NULL) OR ([Scope] = 'School' AND [OwnerSchoolId] IS NOT NULL) OR ([Scope] = 'TeacherPrivate' AND [OwnerUserId] IS NOT NULL)");
                    table.CheckConstraint("CK_KnowledgeSources_Scope_Values", "[Scope] IN ('Curriculum', 'TeacherOnly', 'School', 'TeacherPrivate')");
                    table.CheckConstraint("CK_KnowledgeSources_Title_Nonblank", "LEN(LTRIM(RTRIM([Title]))) > 0");
                    table.ForeignKey(
                        name: "FK_KnowledgeSources_AspNetUsers_OwnerUserId",
                        column: x => x.OwnerUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_KnowledgeSources_Schools_OwnerSchoolId",
                        column: x => x.OwnerSchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "StoreRevision",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoreRevision", x => x.Id);
                    table.CheckConstraint("CK_StoreRevision_SingleRow", "[Id] = 1");
                });

            migrationBuilder.CreateTable(
                name: "UsageLog",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWSEQUENTIALID()"),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Role = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Task = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Status = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Model = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: true),
                    ElapsedMilliseconds = table.Column<int>(type: "int", nullable: false),
                    SourceCount = table.Column<int>(type: "int", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UsageLog", x => x.Id);
                    table.CheckConstraint("CK_UsageLog_Counts", "[ElapsedMilliseconds] >= 0 AND [SourceCount] >= 0");
                    table.CheckConstraint("CK_UsageLog_Role_Values", "[Role] IN ('Student', 'Teacher', 'SchoolAdmin', 'PlatformAdmin')");
                    table.ForeignKey(
                        name: "FK_UsageLog_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_UsageLog_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SourceVersions",
                schema: "ai",
                columns: table => new
                {
                    SourceId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Number = table.Column<int>(type: "int", nullable: false),
                    ContentHash = table.Column<string>(type: "varchar(128)", unicode: false, maxLength: 128, nullable: false),
                    IngestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    PageCount = table.Column<int>(type: "int", nullable: false),
                    EmbeddingModel = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SourceVersions", x => new { x.SourceId, x.Number });
                    table.CheckConstraint("CK_SourceVersions_Number", "[Number] >= 1");
                    table.CheckConstraint("CK_SourceVersions_PageCount", "[PageCount] >= 0");
                    table.ForeignKey(
                        name: "FK_SourceVersions_KnowledgeSources_SourceId",
                        column: x => x.SourceId,
                        principalSchema: "ai",
                        principalTable: "KnowledgeSources",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "KnowledgeChunks",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(120)", unicode: false, maxLength: 120, nullable: false, collation: "Latin1_General_100_BIN2"),
                    SourceId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Version = table.Column<int>(type: "int", nullable: false),
                    Ordinal = table.Column<int>(type: "int", nullable: false),
                    PageStart = table.Column<int>(type: "int", nullable: false),
                    PageEnd = table.Column<int>(type: "int", nullable: false),
                    Heading = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    Text = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Embedding = table.Column<byte[]>(type: "varbinary(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnowledgeChunks", x => x.Id);
                    table.CheckConstraint("CK_KnowledgeChunks_Ordinal", "[Ordinal] >= 0");
                    table.CheckConstraint("CK_KnowledgeChunks_Pages", "[PageStart] >= 0 AND [PageEnd] >= [PageStart]");
                    table.CheckConstraint("CK_KnowledgeChunks_Text_Nonblank", "LEN(LTRIM(RTRIM([Text]))) > 0");
                    table.ForeignKey(
                        name: "FK_KnowledgeChunks_SourceVersions_SourceId_Version",
                        columns: x => new { x.SourceId, x.Version },
                        principalSchema: "ai",
                        principalTable: "SourceVersions",
                        principalColumns: new[] { "SourceId", "Number" });
                });

            migrationBuilder.InsertData(
                schema: "ai",
                table: "StoreRevision",
                columns: new[] { "Id", "Revision" },
                values: new object[] { 1, 0L });

            migrationBuilder.CreateIndex(
                name: "IX_KnowledgeChunks_SourceId_Version_Ordinal",
                schema: "ai",
                table: "KnowledgeChunks",
                columns: new[] { "SourceId", "Version", "Ordinal" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KnowledgeSources_OwnerSchoolId",
                schema: "ai",
                table: "KnowledgeSources",
                column: "OwnerSchoolId");

            migrationBuilder.CreateIndex(
                name: "IX_KnowledgeSources_OwnerUserId",
                schema: "ai",
                table: "KnowledgeSources",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "UX_SourceVersions_OneActive",
                schema: "ai",
                table: "SourceVersions",
                column: "SourceId",
                unique: true,
                filter: "[IsActive] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_UsageLog_SchoolId_At",
                schema: "ai",
                table: "UsageLog",
                columns: new[] { "SchoolId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_UsageLog_UserId_At",
                schema: "ai",
                table: "UsageLog",
                columns: new[] { "UserId", "At" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "KnowledgeChunks",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "StoreRevision",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "UsageLog",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "SourceVersions",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "KnowledgeSources",
                schema: "ai");
        }
    }
}
