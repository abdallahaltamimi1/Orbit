using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class JopaccPaymentSupport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "ChargedAmount",
                schema: "dbo",
                table: "CommercialPayments",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ChargedCurrency",
                schema: "dbo",
                table: "CommercialPayments",
                type: "varchar(3)",
                unicode: false,
                maxLength: 3,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<decimal>(
                name: "ExchangeRateApplied",
                schema: "dbo",
                table: "CommercialPayments",
                type: "decimal(18,6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastObservedAt",
                schema: "dbo",
                table: "CommercialPayments",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastObservedProviderStatus",
                schema: "dbo",
                table: "CommercialPayments",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CommercialCurrencyRates",
                schema: "dbo",
                columns: table => new
                {
                    FromCurrency = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ToCurrency = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Rate = table.Column<decimal>(type: "decimal(18,6)", nullable: false),
                    UpdatedByAdminId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommercialCurrencyRates", x => new { x.FromCurrency, x.ToCurrency });
                    table.CheckConstraint("CK_CommercialCurrencyRates_Positive", "[Rate] > 0");
                    table.ForeignKey(
                        name: "FK_CommercialCurrencyRates_AspNetUsers_UpdatedByAdminId",
                        column: x => x.UpdatedByAdminId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_CommercialCurrencyRates_UpdatedByAdminId",
                schema: "dbo",
                table: "CommercialCurrencyRates",
                column: "UpdatedByAdminId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CommercialCurrencyRates",
                schema: "dbo");

            migrationBuilder.DropColumn(
                name: "ChargedAmount",
                schema: "dbo",
                table: "CommercialPayments");

            migrationBuilder.DropColumn(
                name: "ChargedCurrency",
                schema: "dbo",
                table: "CommercialPayments");

            migrationBuilder.DropColumn(
                name: "ExchangeRateApplied",
                schema: "dbo",
                table: "CommercialPayments");

            migrationBuilder.DropColumn(
                name: "LastObservedAt",
                schema: "dbo",
                table: "CommercialPayments");

            migrationBuilder.DropColumn(
                name: "LastObservedProviderStatus",
                schema: "dbo",
                table: "CommercialPayments");
        }
    }
}
