using Microsoft.Extensions.Localization;
using Orbit.Web.Data;
using Orbit.Web.Resources;

namespace Orbit.Web.Commercial;

/// <summary>
/// The one place a subscription plan's customer-facing name is chosen, in the visitor's language.
///
/// Why: <see cref="SubscriptionCatalog"/> keeps English internal names ("Teacher Pro", "School Pro") on purpose, so
/// the internal ids never need a data migration. Anything a customer reads must go through here instead of using
/// <c>plan.Name</c> directly, otherwise an Arabic page shows an English plan name. The wording itself already lives
/// in <see cref="PublicPagesResource"/> (the public pricing page), so there is exactly one translation per plan.
/// Note "school-pro" is shown as "School Premium" (the approved customer-facing name).
/// </summary>
public static class PlanNames
{
    /// <summary>Returns the localized name for a known plan id, or <paramref name="fallback"/> for anything else.</summary>
    public static string Display(IStringLocalizer<PublicPagesResource> text, string planId, string fallback) => planId switch
    {
        SubscriptionCatalog.TeacherFreeId => text["Pricing.TeacherFree"].Value,
        SubscriptionCatalog.TeacherProId => text["Pricing.TeacherPro"].Value,
        SubscriptionCatalog.SchoolFreeId => text["Pricing.SchoolFree"].Value,
        SubscriptionCatalog.SchoolProId => text["Pricing.SchoolPremium"].Value,
        _ => fallback
    };
}
