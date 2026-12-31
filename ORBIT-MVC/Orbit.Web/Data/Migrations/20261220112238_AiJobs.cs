using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AiJobs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AiJobs",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OwnerUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerRole = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    SchoolId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IdempotencyKey = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    InputHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    InputJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ResultId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Outcome = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: true),
                    ErrorCode = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: true),
                    Progress = table.Column<int>(type: "int", nullable: false),
                    Stage = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    Attempt = table.Column<int>(type: "int", nullable: false),
                    MaxAttempts = table.Column<int>(type: "int", nullable: false),
                    CancelRequested = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    HeartbeatAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    FinishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiJobs", x => x.Id);
                    table.CheckConstraint("CK_AiJobs_Attempts", "[Attempt] >= 0 AND [MaxAttempts] BETWEEN 1 AND 10 AND [Attempt] <= [MaxAttempts]");
                    table.CheckConstraint("CK_AiJobs_InputSize", "DATALENGTH([InputJson]) <= 32768");
                    table.CheckConstraint("CK_AiJobs_Key", "LEN([IdempotencyKey]) BETWEEN 8 AND 64");
                    table.CheckConstraint("CK_AiJobs_Progress", "[Progress] BETWEEN 0 AND 100");
                    table.CheckConstraint("CK_AiJobs_Status", "[Status] IN ('Queued','Running','Completed','Failed','Cancelled')");
                    table.ForeignKey(
                        name: "FK_AiJobs_AspNetUsers_OwnerUserId",
                        column: x => x.OwnerUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AiJobs_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalSchema: "dbo",
                        principalTable: "Schools",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AiJobs_Kind_ResultId",
                schema: "ai",
                table: "AiJobs",
                columns: new[] { "Kind", "ResultId" },
                unique: true,
                filter: "[Status] IN ('Queued','Running')");

            migrationBuilder.CreateIndex(
                name: "IX_AiJobs_OwnerUserId_CreatedAt",
                schema: "ai",
                table: "AiJobs",
                columns: new[] { "OwnerUserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AiJobs_OwnerUserId_IdempotencyKey",
                schema: "ai",
                table: "AiJobs",
                columns: new[] { "OwnerUserId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AiJobs_SchoolId",
                schema: "ai",
                table: "AiJobs",
                column: "SchoolId");

            migrationBuilder.CreateIndex(
                name: "IX_AiJobs_Status_CreatedAt",
                schema: "ai",
                table: "AiJobs",
                columns: new[] { "Status", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AiJobs",
                schema: "ai");
        }
    }
}
