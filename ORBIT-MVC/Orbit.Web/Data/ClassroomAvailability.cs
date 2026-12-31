using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

/// <summary>
/// Whether the classroom tables exist in this database. Until the migration is approved and applied, the channel and assignment pages keep working
/// as they did and the new parts stay hidden. A "yes" is remembered for each database, because tables do not disappear while the application runs.
/// </summary>
public static class ClassroomAvailability
{
    private static readonly ConcurrentDictionary<string, bool> Ready = new();

    public static async Task<bool> IsReadyAsync(OrbitIdentityContext db, CancellationToken ct)
    {
        var database = db.Database.GetConnectionString() ?? "";
        if (Ready.ContainsKey(database)) return true;
        // The migration runs in one transaction, so these tables stand for all of them.
        var found = await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] WHERE OBJECT_ID(N'dbo.ChannelPostSettings', N'U') IS NOT NULL
                AND OBJECT_ID(N'dbo.AssignmentSettings', N'U') IS NOT NULL
                AND OBJECT_ID(N'dbo.EducationalVideos', N'U') IS NOT NULL
                AND OBJECT_ID(N'ai.ContentEmbeddings', N'U') IS NOT NULL
            """).AnyAsync(ct);
        if (found) Ready[database] = true;
        return found;
    }
}
