using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase4BookExchangeReports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExchangeReports",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReporterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ResolvedById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Resolution = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExchangeReports", x => x.Id);
                    table.CheckConstraint("CK_ExchangeReports_Reason", "LEN(LTRIM(RTRIM([Reason]))) > 0");
                    table.ForeignKey(
                        name: "FK_ExchangeReports_AspNetUsers_ReporterId",
                        column: x => x.ReporterId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ExchangeReports_AspNetUsers_ResolvedById",
                        column: x => x.ResolvedById,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ExchangeReports_ExchangeListings_ListingId",
                        column: x => x.ListingId,
                        principalSchema: "dbo",
                        principalTable: "ExchangeListings",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeReports_ListingId_ReporterId",
                schema: "dbo",
                table: "ExchangeReports",
                columns: new[] { "ListingId", "ReporterId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeReports_ReporterId",
                schema: "dbo",
                table: "ExchangeReports",
                column: "ReporterId");

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeReports_ResolvedAt_CreatedAt",
                schema: "dbo",
                table: "ExchangeReports",
                columns: new[] { "ResolvedAt", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeReports_ResolvedById",
                schema: "dbo",
                table: "ExchangeReports",
                column: "ResolvedById");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM dbo.ExchangeReports)
                    THROW 51005, 'Book Exchange rollback would discard reports.', 1;
                """);
            migrationBuilder.DropTable(
                name: "ExchangeReports",
                schema: "dbo");
        }
    }
}
