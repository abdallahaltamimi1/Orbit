using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

// ------------------------------------------------------------------------------------------------------------------
// Phase 4 - AI credit ledger. Lives in the "ai" schema alongside the rest of the AI engine's storage (consistent
// with AiStorageModels.cs), but is deliberately independent of IAiQuotaPolicy: the production default stays
// ClosedAiQuotaPolicy (fail closed) until the owner decides to wire a credit-aware policy in. This phase only
// builds the ledger, the purchasable packages and the per-service price list - plus the one hard guardrail that
// a service with no row here (or IsAvailableForPurchase=false) can never be charged for or sold.
// ------------------------------------------------------------------------------------------------------------------

public sealed class AiCreditPackage
{
    public Guid Id { get; set; }
    public int Credits { get; set; }
    public int PriceCents { get; set; }
    public bool IsActive { get; set; } = true;
    public Guid UpdatedByAdminId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

/// <summary>The one place that decides whether an AI operation can be sold at all, and for how many credits.
/// A service key with no row here (or IsAvailableForPurchase=false) must never be charged or exposed as buyable -
/// this is the "no unfinished feature can be purchased" guardrail, enforced in <see cref="AiCreditLedgerService"/>,
/// not just in a view.</summary>
public sealed class AiServicePricing
{
    public Guid Id { get; set; }
    public string ServiceKey { get; set; } = "";
    public int CreditsCost { get; set; }
    public bool IsAvailableForPurchase { get; set; }
    public int? EstimatedCostCents { get; set; }
    public int? MarkupPercent { get; set; }
    public Guid UpdatedByAdminId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class AiCreditLedger
{
    public Guid Id { get; set; }
    public string OwnerKind { get; set; } = "";
    public Guid OwnerId { get; set; }
    public int IncludedPerPeriod { get; set; }
    public int IncludedRemaining { get; set; }
    public DateOnly IncludedPeriodStart { get; set; }
    public int PurchasedRemaining { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public byte[] Version { get; set; } = [];
}

public sealed class AiCreditTransaction
{
    public Guid Id { get; set; }
    public Guid LedgerId { get; set; }
    /// <summary>IncludedGrant, Purchase, Consume, PeriodReset or Refund.</summary>
    public string Kind { get; set; } = "";
    /// <summary>Positive for a grant/purchase, negative for a consumption.</summary>
    public int Amount { get; set; }
    public string? ServiceKey { get; set; }
    public Guid? OrderId { get; set; }
    public string Reason { get; set; } = "";
    public DateTimeOffset OccurredAt { get; set; }
}

internal static class CommercialAiCreditConfiguration
{
    public const string Schema = "ai";

    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<AiCreditPackage>(row =>
        {
            row.ToTable("CreditPackages", Schema, table =>
                table.HasCheckConstraint("CK_CreditPackages_Positive", "[Credits] > 0 AND [PriceCents] > 0"));
            row.HasKey(x => x.Id);
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UpdatedByAdminId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<AiServicePricing>(row =>
        {
            row.ToTable("ServicePricing", Schema, table =>
                table.HasCheckConstraint("CK_ServicePricing_Credits", "[CreditsCost] > 0"));
            row.HasKey(x => x.Id);
            row.HasIndex(x => x.ServiceKey).IsUnique();
            row.Property(x => x.ServiceKey).HasMaxLength(40).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.Version).IsRowVersion();
            row.HasOne<OrbitUser>().WithMany().HasForeignKey(x => x.UpdatedByAdminId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<AiCreditLedger>(row =>
        {
            row.ToTable("CreditLedgers", Schema, table =>
            {
                table.HasCheckConstraint("CK_CreditLedgers_Owner", "[OwnerKind] IN ('Teacher','School','Student')");
                table.HasCheckConstraint("CK_CreditLedgers_NonNegative", "[IncludedRemaining] >= 0 AND [PurchasedRemaining] >= 0 AND [IncludedPerPeriod] >= 0");
            });
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.OwnerKind, x.OwnerId }).IsUnique();
            row.Property(x => x.OwnerKind).HasMaxLength(7).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.IncludedPeriodStart).HasColumnType("date");
            row.Property(x => x.Version).IsRowVersion();
        });

        builder.Entity<AiCreditTransaction>(row =>
        {
            row.ToTable("CreditTransactions", Schema, table =>
                table.HasCheckConstraint("CK_CreditTransactions_Kind", "[Kind] IN ('IncludedGrant','Purchase','Consume','PeriodReset','Refund')"));
            row.HasKey(x => x.Id);
            row.HasIndex(x => new { x.LedgerId, x.OccurredAt });
            row.Property(x => x.Kind).HasMaxLength(13).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
            row.Property(x => x.ServiceKey).HasMaxLength(40).IsUnicode(false);
            row.Property(x => x.Reason).HasMaxLength(200).IsRequired();
            row.HasOne<AiCreditLedger>().WithMany().HasForeignKey(x => x.LedgerId).OnDelete(DeleteBehavior.Cascade);
            row.HasOne<CommercialOrder>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
