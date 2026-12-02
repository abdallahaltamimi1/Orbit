using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public static class LessonPlannerAvailability
{
    private const string MigrationId = "20261121211455_LessonPlannerFoundation";

    public static async Task<bool> IsReady(OrbitIdentityContext db,
        DbContextOptions<OrbitIdentityContext> options, CancellationToken ct)
    {
        if (!options.Extensions.Any(extension => extension.Info.IsDatabaseProvider)) return false;
        var applied = await db.Database.GetAppliedMigrationsAsync(ct);
        if (!applied.Contains(MigrationId)) return false;

        return await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] WHERE OBJECT_ID(N'dbo.LessonPlans', N'U') IS NOT NULL
                AND OBJECT_ID(N'dbo.LessonPlanShares', N'U') IS NOT NULL
            """).AnyAsync(ct);
    }
}
