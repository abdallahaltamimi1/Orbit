using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orbit.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class CommercialSystemFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CommercialAdminAudits",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AdminId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false, collation: "Latin1_General_100_BIN2"),
                    EntityKind = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    EntityId = table.Column<string>(type: "varchar(36)", unicode: false, maxLength: 36, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Details = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommercialAdminAudits", x => x.Id);
                    table.CheckConstraint("CK_CommercialAdminAudits_Reason", "LEN(LTRIM(RTRIM([Reason]))) > 0");
                    table.ForeignKey(
                        name: "FK_CommercialAdminAudits_AspNetUsers_AdminId",
                        column: x => x.AdminId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "CommercialAutoRenewPreferences",
                schema: "dbo",
                columns: table => new
                {
                    OwnerKind = table.Column<string>(type: "varchar(7)", unicode: false, maxLength: 7, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OwnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AutoRenew = table.Column<bool>(type: "bit", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommercialAutoRenewPreferences", x => new { x.OwnerKind, x.OwnerId });
                    table.CheckConstraint("CK_CommercialAutoRenewPreferences_Owner", "[OwnerKind] IN ('Teacher','School')");
                });

            migrationBuilder.CreateTable(
                name: "CommercialExtensionPackageDefs",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    AppliesToOwnerKind = table.Column<string>(type: "varchar(6)", unicode: false, maxLength: 6, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    MonthlyPriceCents = table.Column<int>(type: "int", nullable: false),
                    AnnualPriceCents = table.Column<int>(type: "int", nullable: false),
                    MaxPerOwner = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    UpdatedByAdminId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommercialExtensionPackageDefs", x => x.Id);
                    table.CheckConstraint("CK_CommercialExtensionPackageDefs_Applies", "[AppliesToOwnerKind] IN ('School','Any')");
                    table.CheckConstraint("CK_CommercialExtensionPackageDefs_Kind", "[Kind] IN ('Students','Teachers','Storage')");
                    table.CheckConstraint("CK_CommercialExtensionPackageDefs_Positive", "[Quantity] > 0 AND [MaxPerOwner] > 0");
                    table.ForeignKey(
                        name: "FK_CommercialExtensionPackageDefs_AspNetUsers_UpdatedByAdminId",
                        column: x => x.UpdatedByAdminId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "CommercialOrders",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerKind = table.Column<string>(type: "varchar(7)", unicode: false, maxLength: 7, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OwnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "varchar(14)", unicode: false, maxLength: 14, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Currency = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: false, collation: "Latin1_General_100_BIN2"),
                    TotalCents = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommercialOrders", x => x.Id);
                    table.CheckConstraint("CK_CommercialOrders_Owner", "[OwnerKind] IN ('Teacher','School','Student')");
                    table.CheckConstraint("CK_CommercialOrders_Status", "[Status] IN ('Draft','PendingPayment','Paid','Failed','Cancelled')");
                    table.CheckConstraint("CK_CommercialOrders_Total", "[TotalCents] >= 0");
                    table.ForeignKey(
                        name: "FK_CommercialOrders_AspNetUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "CommercialPlanPrices",
                schema: "dbo",
                columns: table => new
                {
                    PlanId = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false, collation: "Latin1_General_100_BIN2"),
                    MonthlyPriceCents = table.Column<int>(type: "int", nullable: false),
                    AnnualPriceCents = table.Column<int>(type: "int", nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: false, collation: "Latin1_General_100_BIN2"),
                    UpdatedByAdminId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommercialPlanPrices", x => x.PlanId);
                    table.ForeignKey(
                        name: "FK_CommercialPlanPrices_AspNetUsers_UpdatedByAdminId",
                        column: x => x.UpdatedByAdminId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "CreditLedgers",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerKind = table.Column<string>(type: "varchar(7)", unicode: false, maxLength: 7, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OwnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IncludedPerPeriod = table.Column<int>(type: "int", nullable: false),
                    IncludedRemaining = table.Column<int>(type: "int", nullable: false),
                    IncludedPeriodStart = table.Column<DateOnly>(type: "date", nullable: false),
                    PurchasedRemaining = table.Column<int>(type: "int", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CreditLedgers", x => x.Id);
                    table.CheckConstraint("CK_CreditLedgers_NonNegative", "[IncludedRemaining] >= 0 AND [PurchasedRemaining] >= 0 AND [IncludedPerPeriod] >= 0");
                    table.CheckConstraint("CK_CreditLedgers_Owner", "[OwnerKind] IN ('Teacher','School','Student')");
                });

            migrationBuilder.CreateTable(
                name: "CreditPackages",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Credits = table.Column<int>(type: "int", nullable: false),
                    PriceCents = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    UpdatedByAdminId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CreditPackages", x => x.Id);
                    table.CheckConstraint("CK_CreditPackages_Positive", "[Credits] > 0 AND [PriceCents] > 0");
                    table.ForeignKey(
                        name: "FK_CreditPackages_AspNetUsers_UpdatedByAdminId",
                        column: x => x.UpdatedByAdminId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ServicePricing",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ServiceKey = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreditsCost = table.Column<int>(type: "int", nullable: false),
                    IsAvailableForPurchase = table.Column<bool>(type: "bit", nullable: false),
                    EstimatedCostCents = table.Column<int>(type: "int", nullable: true),
                    MarkupPercent = table.Column<int>(type: "int", nullable: true),
                    UpdatedByAdminId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServicePricing", x => x.Id);
                    table.CheckConstraint("CK_ServicePricing_Credits", "[CreditsCost] > 0");
                    table.ForeignKey(
                        name: "FK_ServicePricing_AspNetUsers_UpdatedByAdminId",
                        column: x => x.UpdatedByAdminId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "CommercialPurchasedExtensions",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerKind = table.Column<string>(type: "varchar(7)", unicode: false, maxLength: 7, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OwnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PackageDefId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    QuantityPurchased = table.Column<int>(type: "int", nullable: false),
                    BillingInterval = table.Column<string>(type: "varchar(7)", unicode: false, maxLength: 7, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PurchasedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    AutoRenew = table.Column<bool>(type: "bit", nullable: false),
                    CancelledAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommercialPurchasedExtensions", x => x.Id);
                    table.CheckConstraint("CK_CommercialPurchasedExtensions_Interval", "[BillingInterval] IN ('Monthly','Annual')");
                    table.CheckConstraint("CK_CommercialPurchasedExtensions_Owner", "[OwnerKind] IN ('Teacher','School','Student')");
                    table.CheckConstraint("CK_CommercialPurchasedExtensions_Qty", "[QuantityPurchased] > 0");
                    table.ForeignKey(
                        name: "FK_CommercialPurchasedExtensions_CommercialExtensionPackageDefs_PackageDefId",
                        column: x => x.PackageDefId,
                        principalSchema: "dbo",
                        principalTable: "CommercialExtensionPackageDefs",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "CommercialInvoices",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerKind = table.Column<string>(type: "varchar(7)", unicode: false, maxLength: 7, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OwnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceNumber = table.Column<string>(type: "varchar(24)", unicode: false, maxLength: 24, nullable: false),
                    IssuedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: false, collation: "Latin1_General_100_BIN2"),
                    TotalCents = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommercialInvoices", x => x.Id);
                    table.CheckConstraint("CK_CommercialInvoices_Owner", "[OwnerKind] IN ('Teacher','School','Student')");
                    table.ForeignKey(
                        name: "FK_CommercialInvoices_CommercialOrders_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "dbo",
                        principalTable: "CommercialOrders",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "CommercialOrderLines",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ReferenceId = table.Column<string>(type: "varchar(36)", unicode: false, maxLength: 36, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    UnitPriceCents = table.Column<int>(type: "int", nullable: false),
                    LineTotalCents = table.Column<int>(type: "int", nullable: false),
                    BillingInterval = table.Column<string>(type: "varchar(7)", unicode: false, maxLength: 7, nullable: false, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommercialOrderLines", x => x.Id);
                    table.CheckConstraint("CK_CommercialOrderLines_Interval", "[BillingInterval] IN ('Monthly','Annual','OneTime')");
                    table.CheckConstraint("CK_CommercialOrderLines_Kind", "[Kind] IN ('PlanUpgrade','ExtensionPackage','AiCreditPackage')");
                    table.CheckConstraint("CK_CommercialOrderLines_Math", "[LineTotalCents] = [Quantity] * [UnitPriceCents]");
                    table.ForeignKey(
                        name: "FK_CommercialOrderLines_CommercialOrders_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "dbo",
                        principalTable: "CommercialOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CommercialPayments",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Provider = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ProviderReference = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    FailureReason = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommercialPayments", x => x.Id);
                    table.CheckConstraint("CK_CommercialPayments_Status", "[Status] IN ('Pending','Succeeded','Failed','Cancelled')");
                    table.ForeignKey(
                        name: "FK_CommercialPayments_CommercialOrders_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "dbo",
                        principalTable: "CommercialOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CreditTransactions",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LedgerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "varchar(13)", unicode: false, maxLength: 13, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Amount = table.Column<int>(type: "int", nullable: false),
                    ServiceKey = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: true),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CreditTransactions", x => x.Id);
                    table.CheckConstraint("CK_CreditTransactions_Kind", "[Kind] IN ('IncludedGrant','Purchase','Consume','PeriodReset')");
                    table.ForeignKey(
                        name: "FK_CreditTransactions_CommercialOrders_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "dbo",
                        principalTable: "CommercialOrders",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CreditTransactions_CreditLedgers_LedgerId",
                        column: x => x.LedgerId,
                        principalSchema: "ai",
                        principalTable: "CreditLedgers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CommercialInvoiceLines",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    UnitPriceCents = table.Column<int>(type: "int", nullable: false),
                    LineTotalCents = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommercialInvoiceLines", x => x.Id);
                    table.CheckConstraint("CK_CommercialInvoiceLines_Math", "[LineTotalCents] = [Quantity] * [UnitPriceCents]");
                    table.ForeignKey(
                        name: "FK_CommercialInvoiceLines_CommercialInvoices_InvoiceId",
                        column: x => x.InvoiceId,
                        principalSchema: "dbo",
                        principalTable: "CommercialInvoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CommercialRefundRequests",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Kind = table.Column<string>(type: "varchar(14)", unicode: false, maxLength: 14, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Status = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ReviewedByAdminId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RefundAmountCents = table.Column<int>(type: "int", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommercialRefundRequests", x => x.Id);
                    table.CheckConstraint("CK_CommercialRefundRequests_Kind", "[Kind] IN ('SevenDayWindow','DuplicatePayment')");
                    table.CheckConstraint("CK_CommercialRefundRequests_Reason", "LEN(LTRIM(RTRIM([Reason]))) > 0");
                    table.CheckConstraint("CK_CommercialRefundRequests_Status", "[Status] IN ('Pending','Approved','Denied')");
                    table.ForeignKey(
                        name: "FK_CommercialRefundRequests_AspNetUsers_RequestedByUserId",
                        column: x => x.RequestedByUserId,
                        principalSchema: "dbo",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CommercialRefundRequests_CommercialInvoices_InvoiceId",
                        column: x => x.InvoiceId,
                        principalSchema: "dbo",
                        principalTable: "CommercialInvoices",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_CommercialAdminAudits_AdminId",
                schema: "dbo",
                table: "CommercialAdminAudits",
                column: "AdminId");

            migrationBuilder.CreateIndex(
                name: "IX_CommercialAdminAudits_EntityKind_EntityId_OccurredAt",
                schema: "dbo",
                table: "CommercialAdminAudits",
                columns: new[] { "EntityKind", "EntityId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CommercialExtensionPackageDefs_UpdatedByAdminId",
                schema: "dbo",
                table: "CommercialExtensionPackageDefs",
                column: "UpdatedByAdminId");

            migrationBuilder.CreateIndex(
                name: "IX_CommercialInvoiceLines_InvoiceId",
                schema: "dbo",
                table: "CommercialInvoiceLines",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_CommercialInvoices_InvoiceNumber",
                schema: "dbo",
                table: "CommercialInvoices",
                column: "InvoiceNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CommercialInvoices_OrderId",
                schema: "dbo",
                table: "CommercialInvoices",
                column: "OrderId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CommercialInvoices_OwnerKind_OwnerId_IssuedAt",
                schema: "dbo",
                table: "CommercialInvoices",
                columns: new[] { "OwnerKind", "OwnerId", "IssuedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CommercialOrderLines_OrderId",
                schema: "dbo",
                table: "CommercialOrderLines",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_CommercialOrders_CreatedByUserId",
                schema: "dbo",
                table: "CommercialOrders",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CommercialOrders_OwnerKind_OwnerId_Status",
                schema: "dbo",
                table: "CommercialOrders",
                columns: new[] { "OwnerKind", "OwnerId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CommercialPayments_OrderId",
                schema: "dbo",
                table: "CommercialPayments",
                column: "OrderId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CommercialPlanPrices_UpdatedByAdminId",
                schema: "dbo",
                table: "CommercialPlanPrices",
                column: "UpdatedByAdminId");

            migrationBuilder.CreateIndex(
                name: "IX_CommercialPurchasedExtensions_OwnerKind_OwnerId_PackageDefId",
                schema: "dbo",
                table: "CommercialPurchasedExtensions",
                columns: new[] { "OwnerKind", "OwnerId", "PackageDefId" });

            migrationBuilder.CreateIndex(
                name: "IX_CommercialPurchasedExtensions_PackageDefId",
                schema: "dbo",
                table: "CommercialPurchasedExtensions",
                column: "PackageDefId");

            migrationBuilder.CreateIndex(
                name: "IX_CommercialRefundRequests_InvoiceId",
                schema: "dbo",
                table: "CommercialRefundRequests",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_CommercialRefundRequests_RequestedByUserId",
                schema: "dbo",
                table: "CommercialRefundRequests",
                column: "RequestedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CreditLedgers_OwnerKind_OwnerId",
                schema: "ai",
                table: "CreditLedgers",
                columns: new[] { "OwnerKind", "OwnerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CreditPackages_UpdatedByAdminId",
                schema: "ai",
                table: "CreditPackages",
                column: "UpdatedByAdminId");

            migrationBuilder.CreateIndex(
                name: "IX_CreditTransactions_LedgerId_OccurredAt",
                schema: "ai",
                table: "CreditTransactions",
                columns: new[] { "LedgerId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CreditTransactions_OrderId",
                schema: "ai",
                table: "CreditTransactions",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_ServicePricing_ServiceKey",
                schema: "ai",
                table: "ServicePricing",
                column: "ServiceKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ServicePricing_UpdatedByAdminId",
                schema: "ai",
                table: "ServicePricing",
                column: "UpdatedByAdminId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CommercialAdminAudits",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "CommercialAutoRenewPreferences",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "CommercialInvoiceLines",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "CommercialOrderLines",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "CommercialPayments",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "CommercialPlanPrices",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "CommercialPurchasedExtensions",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "CommercialRefundRequests",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "CreditPackages",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "CreditTransactions",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "ServicePricing",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "CommercialExtensionPackageDefs",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "CommercialInvoices",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "CreditLedgers",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "CommercialOrders",
                schema: "dbo");
        }
    }
}
