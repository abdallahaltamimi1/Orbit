using Orbit.Web.Data;

namespace Orbit.Web.Models;

/// <summary>Real, server-read commercial pricing for the public (anonymous) pricing page - every number here
/// comes from CommercialAdminConfigService/AiCreditLedgerService/SubscriptionCatalog, never hardcoded.</summary>
public sealed record PublicPricingViewModel(
    IReadOnlyDictionary<string, CommercialPlanPrice> PlanPrices,
    IReadOnlyList<CommercialExtensionPackageDef> ExtensionPackages,
    IReadOnlyList<AiCreditPackage> CreditPackages,
    IReadOnlyList<AiServicePricing> PurchasableAiServices);
