using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase4PaymentArchitecture : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CreditTransactions_Kind",
                schema: "ai",
                table: "CreditTransactions");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RefundExecutedAt",
                schema: "dbo",
                table: "CommercialRefundRequests",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RefundProviderReference",
                schema: "dbo",
                table: "CommercialRefundRequests",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OrderId",
                schema: "dbo",
                table: "CommercialPurchasedExtensions",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddCheckConstraint(
                name: "CK_CreditTransactions_Kind",
                schema: "ai",
                table: "CreditTransactions",
                sql: "[Kind] IN ('IncludedGrant','Purchase','Consume','PeriodReset','Refund')");

            migrationBuilder.CreateIndex(
                name: "IX_CommercialPurchasedExtensions_OrderId",
                schema: "dbo",
                table: "CommercialPurchasedExtensions",
                column: "OrderId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_CommercialPurchasedExtensions_CommercialOrders_OrderId",
                schema: "dbo",
                table: "CommercialPurchasedExtensions",
                column: "OrderId",
                principalSchema: "dbo",
                principalTable: "CommercialOrders",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CommercialPurchasedExtensions_CommercialOrders_OrderId",
                schema: "dbo",
                table: "CommercialPurchasedExtensions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CreditTransactions_Kind",
                schema: "ai",
                table: "CreditTransactions");

            migrationBuilder.DropIndex(
                name: "IX_CommercialPurchasedExtensions_OrderId",
                schema: "dbo",
                table: "CommercialPurchasedExtensions");

            migrationBuilder.DropColumn(
                name: "RefundExecutedAt",
                schema: "dbo",
                table: "CommercialRefundRequests");

            migrationBuilder.DropColumn(
                name: "RefundProviderReference",
                schema: "dbo",
                table: "CommercialRefundRequests");

            migrationBuilder.DropColumn(
                name: "OrderId",
                schema: "dbo",
                table: "CommercialPurchasedExtensions");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CreditTransactions_Kind",
                schema: "ai",
                table: "CreditTransactions",
                sql: "[Kind] IN ('IncludedGrant','Purchase','Consume','PeriodReset')");
        }
    }
}
