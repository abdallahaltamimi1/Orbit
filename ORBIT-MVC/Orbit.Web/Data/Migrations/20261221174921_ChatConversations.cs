using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class ChatConversations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChatConversations",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OwnerUserId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Role = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    SchoolId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true, collation: "Latin1_General_100_BIN2"),
                    KnowledgeRevision = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    LastUsedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", nullable: false),
                    TurnsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    LastRecordQueryJson = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatConversations", x => x.Id);
                    table.CheckConstraint("CK_ChatConversations_Dates", "[LastUsedAt] >= [CreatedAt]");
                    table.CheckConstraint("CK_ChatConversations_TurnsSize", "DATALENGTH([TurnsJson]) <= 4194304");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChatConversations_LastUsed",
                schema: "ai",
                table: "ChatConversations",
                column: "LastUsedAt");

            migrationBuilder.CreateIndex(
                name: "IX_ChatConversations_Owner_LastUsed",
                schema: "ai",
                table: "ChatConversations",
                columns: new[] { "OwnerUserId", "LastUsedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChatConversations",
                schema: "ai");
        }
    }
}
