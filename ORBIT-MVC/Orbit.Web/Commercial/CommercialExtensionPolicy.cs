using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Commercial;

public static class CommercialExtensionPolicy
{
    // School growth is unrestricted. Only storage remains a purchasable extension.
    public static bool IsPurchasable(CommercialExtensionPackageDef package) =>
        package.IsActive && package.Kind == "Storage" && package.MonthlyPriceCents > 0 &&
        package.AnnualPriceCents > 0 && (long)package.MonthlyPriceCents * 10 == package.AnnualPriceCents;

    public static async Task<bool> HasUnavailableExtensionAsync(OrbitIdentityContext db,
        IReadOnlyList<CommercialOrderLine> lines, CancellationToken ct)
    {
        foreach (var line in lines.Where(x => x.Kind == "ExtensionPackage"))
        {
            if (!Guid.TryParse(line.ReferenceId, out var packageId)) return true;
            var package = await db.Set<CommercialExtensionPackageDef>().AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == packageId, ct);
            if (package is null || !IsPurchasable(package)) return true;
        }
        return false;
    }
}
