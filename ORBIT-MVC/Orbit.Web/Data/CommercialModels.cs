using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

// ------------------------------------------------------------------------------------------------------------------
// Phase 4 - commercial system foundation: server-authoritative prices, extension packages, orders, a simulated
// payment provider, invoices and refunds. Every table here is new and additive - nothing in SubscriptionFoundation
// (dbo.Subscriptions and friends) is altered. Money is stored as whole cents (int) to avoid floating-point drift.
// All owner-facing identifiers reuse the existing "Teacher"/"School"/"Student" OwnerKind convention and its
// varchar(7) Latin1_General_100_BIN2 shape, so this schema composes with the existing Subscriptions table without
// needing to touch its CHECK constraints.
// ------------------------------------------------------------------------------------------------------------------

/// <summary>The admin-configurable current price for a paid plan. Historical invoices never read this table -
/// they store their own frozen snapshot - so changing a row here only affects future orders.</summary>
public sealed class CommercialPlanPrice
{
    public string PlanId { get; set; } = "";
    public int MonthlyPriceCents { get; set; }
    public int AnnualPriceCents { get; set; }
    public string Currency { get; set; } = "USD";
    public Guid UpdatedByAdminId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

/// <summary>One purchasable add-on package (e.g. "+100 students"). Admin-configurable; existing packages are never
/// deleted, only deactivated, so a historical purchase can still be explained.</summary>
public sealed class CommercialExtensionPackageDef
{
    public Guid Id { get; set; }
    /// <summary>Students, Teachers or Storage.</summary>
    public string Kind { get; set; } = "";
    /// <summary>Which owner kind may buy this package: School (Students/Teachers packages) or Any (Storage, buyable by Teacher/School/Student).</summary>
    public string AppliesToOwnerKind { get; set; } = "";
    public int Quantity { get; set; }
    public int MonthlyPriceCents { get; set; }
    public int AnnualPriceCents { get; set; }
    public int MaxPerOwner { get; set; }
    public bool IsActive { get; set; } = true;
    public Guid UpdatedByAdminId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

/// <summary>A recurring extension an owner actually bought. Adds on top of the base plan's limits.</summary>
public sealed class CommercialPurchasedExtension
{
    public Guid Id { get; set; }
    public string OwnerKind { get; set; } = "";
    public Guid OwnerId { get; set; }
    public Guid PackageDefId { get; set; }
    /// <summary>The order that purchased this grant - lets a refund on that exact order find and cancel this
    /// exact grant, never a different purchase of the same package by the same owner.</summary>
    public Guid OrderId { get; set; }
    public int QuantityPurchased { get; set; }
    public string BillingInterval { get; set; } = "";
    public DateTimeOffset PurchasedAt { get; set; }
    public bool AutoRenew { get; set; } = true;
    public DateTimeOffset? CancelledAt { get; set; }
}

/// <summary>A cart. Lines freeze nothing yet - the order can still be abandoned; only a successful payment produces
/// an invoice, which does freeze prices.</summary>
public sealed class CommercialOrder
{
    public Guid Id { get; set; }
    public string OwnerKind { get; set; } = "";
    public Guid OwnerId { get; set; }
    public Guid CreatedByUserId { get; set; }
    /// <summary>Draft, PendingPayment, Paid, Failed or Cancelled.</summary>
    public string Status { get; set; } = "Draft";
    public string Currency { get; set; } = "USD";
    public int TotalCents { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class CommercialOrderLine
{
    public Guid Id { get; set; }
    public Guid OrderId { get; set; }
    /// <summary>PlanUpgrade, ExtensionPackage or AiCreditPackage.</summary>
    public string Kind { get; set; } = "";
    /// <summary>The plan id, extension package def id, or AI credit package id this line resolves to - always
    /// re-read from its own current admin table at order-creation time, never taken from client input.</summary>
    public string ReferenceId { get; set; } = "";
    public string Description { get; set; } = "";
    public int Quantity { get; set; } = 1;
    public int UnitPriceCents { get; set; }
    public int LineTotalCents { get; set; }
    public string BillingInterval { get; set; } = "";
}

/// <summary>A simulated charge attempt. Never holds card data - there is none to hold, because the simulated
/// provider never collects any.</summary>
public sealed class CommercialPayment
{
    public Guid Id { get; set; }
    public Guid OrderId { get; set; }
    public string Provider { get; set; } = "Simulated";
    /// <summary>Pending, Succeeded, Failed or Cancelled.</summary>
    public string Status { get; set; } = "Pending";
    public string ProviderReference { get; set; } = "";
    public string? FailureReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }

    // --- JoPACC (or any future non-USD provider) support. All four stay null for a same-currency provider like
    // Simulated. Set once, at ChargeAsync time, and never recomputed later - a refund or reconciliation check
    // reads these back instead of converting again, so the amount actually sent to the provider can never drift
    // from what is recorded here.
    /// <summary>The exact amount actually sent to the provider, in <see cref="ChargedCurrency"/>, rounded the
    /// way that currency requires (e.g. JOD to 3 decimal places, its fils subunit) - not ORBIT's own USD price.</summary>
    public decimal? ChargedAmount { get; set; }
    public string? ChargedCurrency { get; set; }
    /// <summary>The CommercialCurrencyRate.Rate value used for this conversion, frozen at charge time (the admin-
    /// configurable rate itself can change later; this column is the historical record of what rate this
    /// particular payment actually used).</summary>
    public decimal? ExchangeRateApplied { get; set; }

    // --- Pending-payment reconciliation (JoPACC's CliQ push payment settles asynchronously; see
    // JopaccPendingPaymentReconciler). These two columns only ever record what the provider's own status
    // endpoint most recently reported - they are never used, by themselves, to decide Succeeded/Failed, because
    // JoPACC's real status vocabulary is not yet documented. An Admin reviews this text directly (Admin >
    // Commercial > Payments) and decides manually; only that manual decision calls ConfirmPendingAsync/
    // FailPendingAsync, so a subscription is never activated from a guessed status mapping.
    public string? LastObservedProviderStatus { get; set; }
    public DateTimeOffset? LastObservedAt { get; set; }
}

/// <summary>Issued once a payment succeeds. Its lines are a frozen copy of the order's lines at that moment, so a
/// later price change never rewrites history.</summary>
public sealed class CommercialInvoice
{
    public Guid Id { get; set; }
    public Guid OrderId { get; set; }
    public string OwnerKind { get; set; } = "";
    public Guid OwnerId { get; set; }
    public string InvoiceNumber { get; set; } = "";
    public DateTimeOffset IssuedAt { get; set; }
    public string Currency { get; set; } = "USD";
    public int TotalCents { get; set; }
}

public sealed class CommercialInvoiceLine
{
    public Guid Id { get; set; }
    public Guid InvoiceId { get; set; }
    public string Description { get; set; } = "";
    public int Quantity { get; set; }
    public int UnitPriceCents { get; set; }
    public int LineTotalCents { get; set; }
}

public sealed class CommercialRefundRequest
{
    public Guid Id { get; set; }
    public Guid InvoiceId { get; set; }
    public Guid RequestedByUserId { get; set; }
    public string Reason { get; set; } = "";
    /// <summary>SevenDayWindow or DuplicatePayment.</summary>
    public string Kind { get; set; } = "";
    /// <summary>Pending, Approved or Denied.</summary>
    public string Status { get; set; } = "Pending";
    public DateTimeOffset RequestedAt { get; set; }
    public Guid? ReviewedByAdminId { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public int? RefundAmountCents { get; set; }
    /// <summary>Set only once the simulated/real provider's RefundAsync has actually run for this approval - an
    /// approved request with this still null means the money-movement step has not executed yet.</summary>
    public string? RefundProviderReference { get; set; }
    public DateTimeOffset? RefundExecutedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

/// <summary>Whether a Teacher/School Pro plan renews automatically. Kept as its own additive table rather than a
/// new column on the already-tested Subscriptions table - "Cancel renewal" sets this to false (access continues
/// until ProExpiresAt, per policy; no refund), it never touches PlanId/ProExpiresAt directly.</summary>
public sealed class CommercialAutoRenewPreference
{
    public string OwnerKind { get; set; } = "";
    public Guid OwnerId { get; set; }
    public bool AutoRenew { get; set; } = true;
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>The admin-configurable exchange rate used to convert an ORBIT USD order total into the currency a
/// non-USD provider (JoPACC: JOD) actually charges. Same shape and audit pattern as <see cref="CommercialPlanPrice"/>
/// - an admin changes it the same way they change a plan price, and it is fully audited via CommercialAdminAudits.
/// Changing this row only affects orders charged after the change; see CommercialPayment.ExchangeRateApplied for
/// what a specific past payment actually used.</summary>
public sealed class CommercialCurrencyRate
{
    public string FromCurrency { get; set; } = "";
    public string ToCurrency { get; set; } = "";
    /// <summary>Multiply an amount in FromCurrency by this to get ToCurrency (e.g. 1 USD * 0.708m = 0.708 JOD).</summary>
    public decimal Rate { get; set; }
    public Guid UpdatedByAdminId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

/// <summary>Append-only audit of every admin commercial-configuration change and refund decision - the same
/// pattern as SubscriptionAdminAudit, extended to the new commercial surfaces.</summary>
public sealed class CommercialAdminAudit
{
    public Guid Id { get; set; }
    public Guid AdminId { get; set; }
    public string Action { get; set; } = "";
    public string EntityKind { get; set; } = "";
    public string EntityId { get; set; } = "";
    public string Reason { get; set; } = "";
    public string? Details { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}

internal static class CommercialModelConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<CommercialPlanPrice>(row =>
        {
            row.ToTable("CommercialPlanPrices");
            row.HasKey(x => x.PlanId);
            row.Property(x => x.PlanId).HasMaxLength(20).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Currency).HasMaxLength(3).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UpdatedByAdminId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<CommercialExtensionPackageDef>(row =>
        {
            row.ToTable("CommercialExtensionPackageDefs", table =>
            {
                table.HasCheckConstraint("CK_CommercialExtensionPackageDefs_Kind", "[Kind] IN ('Students','Teachers','Storage')");
                table.HasCheckConstraint("CK_CommercialExtensionPackageDefs_Applies", "[AppliesToOwnerKind] IN ('School','Any')");
                table.HasCheckConstraint("CK_CommercialExtensionPackageDefs_Positive", "[Quantity] > 0 AND [MaxPerOwner] > 0");
            });
            row.HasKey(x => x.Id);
            // Only one active storage package may sell a given capacity to the same owner audience.
            // The filtered index keeps historical and deactivated definitions intact.
            row.HasIndex(x => new { x.Kind, x.AppliesToOwnerKind, x.Quantity })
                .HasDatabaseName("UX_CommercialExtensionPackageDefs_ActiveStorage")
                .IsUnique()
                .HasFilter("[Kind] = 'Storage' AND [IsActive] = 1");
            row.Property(x => x.Kind).HasMaxLength(8).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.AppliesToOwnerKind).HasMaxLength(6).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UpdatedByAdminId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<CommercialPurchasedExtension>(row =>
        {
            row.ToTable("CommercialPurchasedExtensions", table =>
            {
                table.HasCheckConstraint("CK_CommercialPurchasedExtensions_Owner", "[OwnerKind] IN ('Teacher','School','Student')");
                table.HasCheckConstraint("CK_CommercialPurchasedExtensions_Interval", "[BillingInterval] IN ('Monthly','Annual')");
                table.HasCheckConstraint("CK_CommercialPurchasedExtensions_Qty", "[QuantityPurchased] > 0");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.OwnerKind, x.OwnerId, x.PackageDefId });
            row.HasIndex(x => x.OrderId).IsUnique();
            row.Property(x => x.OwnerKind).HasMaxLength(7).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.BillingInterval).HasMaxLength(7).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.HasOne<CommercialExtensionPackageDef>().WithMany().HasForeignKey(x => x.PackageDefId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<CommercialOrder>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<CommercialOrder>(row =>
        {
            row.ToTable("CommercialOrders", table =>
            {
                table.HasCheckConstraint("CK_CommercialOrders_Owner", "[OwnerKind] IN ('Teacher','School','Student')");
                table.HasCheckConstraint("CK_CommercialOrders_Status", "[Status] IN ('Draft','PendingPayment','Paid','Failed','Cancelled')");
                table.HasCheckConstraint("CK_CommercialOrders_Total", "[TotalCents] >= 0");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.OwnerKind, x.OwnerId, x.Status });
            row.Property(x => x.OwnerKind).HasMaxLength(7).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Status).HasMaxLength(14).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Currency).HasMaxLength(3).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<CommercialOrderLine>(row =>
        {
            row.ToTable("CommercialOrderLines", table =>
            {
                table.HasCheckConstraint("CK_CommercialOrderLines_Kind", "[Kind] IN ('PlanUpgrade','ExtensionPackage','AiCreditPackage')");
                table.HasCheckConstraint("CK_CommercialOrderLines_Interval", "[BillingInterval] IN ('Monthly','Annual','OneTime')");
                table.HasCheckConstraint("CK_CommercialOrderLines_Math", "[LineTotalCents] = [Quantity] * [UnitPriceCents]");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => x.OrderId);
            row.Property(x => x.Kind).HasMaxLength(16).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.ReferenceId).HasMaxLength(36).IsUnicode(false);
            row.Property(x => x.Description).HasMaxLength(200).IsRequired();
            row.Property(x => x.BillingInterval).HasMaxLength(7).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.HasOne<CommercialOrder>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<CommercialPayment>(row =>
        {
            row.ToTable("CommercialPayments", table =>
                table.HasCheckConstraint("CK_CommercialPayments_Status", "[Status] IN ('Pending','Succeeded','Failed','Cancelled')"));
            row.HasKey(x => x.Id);
            row.HasIndex(x => x.OrderId).IsUnique();
            row.Property(x => x.Provider).HasMaxLength(20).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Status).HasMaxLength(10).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.ProviderReference).HasMaxLength(64).IsRequired();
            // JOD (JoPACC's only currency) needs 3 decimal places (its subunit is the fils, 1/1000 JOD) - wider
            // than USD's 2, so this is decimal(18,3), not the (18,2) a USD-only amount would need.
            row.Property(x => x.ChargedAmount).HasColumnType("decimal(18,3)");
            row.Property(x => x.ChargedCurrency).HasMaxLength(3).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.ExchangeRateApplied).HasColumnType("decimal(18,6)");
            row.Property(x => x.LastObservedProviderStatus).HasMaxLength(200);
            row.HasOne<CommercialOrder>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<CommercialCurrencyRate>(row =>
        {
            row.ToTable("CommercialCurrencyRates", table =>
                table.HasCheckConstraint("CK_CommercialCurrencyRates_Positive", "[Rate] > 0"));
            row.HasKey(x => new { x.FromCurrency, x.ToCurrency });
            row.Property(x => x.FromCurrency).HasMaxLength(3).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.ToCurrency).HasMaxLength(3).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Rate).HasColumnType("decimal(18,6)");
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UpdatedByAdminId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<CommercialInvoice>(row =>
        {
            row.ToTable("CommercialInvoices", table =>
                table.HasCheckConstraint("CK_CommercialInvoices_Owner", "[OwnerKind] IN ('Teacher','School','Student')"));
            row.HasKey(x => x.Id);
            row.HasIndex(x => x.OrderId).IsUnique();
            row.HasIndex(x => x.InvoiceNumber).IsUnique();
            row.HasIndex(x => new { x.OwnerKind, x.OwnerId, x.IssuedAt });
            row.Property(x => x.OwnerKind).HasMaxLength(7).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.InvoiceNumber).HasMaxLength(24).IsUnicode(false);
            row.Property(x => x.Currency).HasMaxLength(3).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.HasOne<CommercialOrder>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<CommercialInvoiceLine>(row =>
        {
            row.ToTable("CommercialInvoiceLines", table =>
                table.HasCheckConstraint("CK_CommercialInvoiceLines_Math", "[LineTotalCents] = [Quantity] * [UnitPriceCents]"));
            row.HasKey(x => x.Id);
            row.HasIndex(x => x.InvoiceId);
            row.Property(x => x.Description).HasMaxLength(200).IsRequired();
            row.HasOne<CommercialInvoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<CommercialRefundRequest>(row =>
        {
            row.ToTable("CommercialRefundRequests", table =>
            {
                table.HasCheckConstraint("CK_CommercialRefundRequests_Kind", "[Kind] IN ('SevenDayWindow','DuplicatePayment')");
                table.HasCheckConstraint("CK_CommercialRefundRequests_Status", "[Status] IN ('Pending','Approved','Denied')");
                table.HasCheckConstraint("CK_CommercialRefundRequests_Reason", "LEN(LTRIM(RTRIM([Reason]))) > 0");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => x.InvoiceId);
            row.Property(x => x.Kind).HasMaxLength(14).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Status).HasMaxLength(8).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Reason).HasMaxLength(500).IsRequired();
            row.Property(x => x.RefundProviderReference).HasMaxLength(64);
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<CommercialInvoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.NoAction);
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.RequestedByUserId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<CommercialAutoRenewPreference>(row =>
        {
            row.ToTable("CommercialAutoRenewPreferences", table =>
                table.HasCheckConstraint("CK_CommercialAutoRenewPreferences_Owner", "[OwnerKind] IN ('Teacher','School')"));
            row.HasKey(x => new { x.OwnerKind, x.OwnerId });
            row.Property(x => x.OwnerKind).HasMaxLength(7).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
        });

        builder.Entity<CommercialAdminAudit>(row =>
        {
            row.ToTable("CommercialAdminAudits", table =>
                table.HasCheckConstraint("CK_CommercialAdminAudits_Reason", "LEN(LTRIM(RTRIM([Reason]))) > 0"));
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.EntityKind, x.EntityId, x.OccurredAt });
            // 40, not 20: "SetServiceCreditsCost"/"SetCreditPackagePrice" are 21 chars - the original 20-char
            // limit truncated silently in SQL Server's default mode, or (with ANSI_WARNINGS on, as here) threw
            // on every AI-pricing admin save. Found live via browser verification, not by any prior automated
            // check, since none of them had exercised this exact save path.
            row.Property(x => x.Action).HasMaxLength(40).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.EntityKind).HasMaxLength(32).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.EntityId).HasMaxLength(36).IsUnicode(false);
            row.Property(x => x.Reason).HasMaxLength(500).IsRequired();
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.AdminId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
