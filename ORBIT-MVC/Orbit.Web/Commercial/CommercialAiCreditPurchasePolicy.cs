using Orbit.Web.Data;

namespace Orbit.Web.Commercial;

public static class CommercialAiCreditPurchasePolicy
{
    // Reopen sales only after real Student/Teacher consumption workflows pass their release gate.
    public static bool Enabled => false;

    public static bool HasUnavailableCredit(IReadOnlyList<CommercialOrderLine> lines) =>
        !Enabled && lines.Any(x => x.Kind == "AiCreditPackage");
}
