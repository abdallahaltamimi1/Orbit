using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public static class LessonPlannerPhaseTwoAvailability
{
    private const string MigrationId = "20261123071505_LessonPlannerTemplatesAndResources";

    public static async Task<bool> IsReady(OrbitIdentityContext db, CancellationToken ct)
    {
        if (!(await db.Database.GetAppliedMigrationsAsync(ct)).Contains(MigrationId)) return false;
        return await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] WHERE OBJECT_ID(N'dbo.LessonPlanTemplates', N'U') IS NOT NULL
                AND OBJECT_ID(N'dbo.LessonPlanResources', N'U') IS NOT NULL
            """).AnyAsync(ct);
    }
}
