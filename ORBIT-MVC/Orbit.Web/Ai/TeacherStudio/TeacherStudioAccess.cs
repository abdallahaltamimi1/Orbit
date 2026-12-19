using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// The one entry check for every Teacher AI Studio route (the original studio and the Create Lesson pages): the AI feature gate is open,
/// the signed-in user is an active teacher, and the school is unambiguous. Returns null when any check fails, and the caller answers as if
/// the page did not exist. The role and school come only from the server (IAiPrincipalResolver), never from the request.
/// </summary>
public sealed class TeacherStudioAccess(AiFeatureService features, IAiPrincipalResolver principals, OrbitIdentityContext db)
{
    /// <summary>The newest migration the studio's draft rows depend on (archive date and teacher questions).</summary>
    public const string RequiredMigration = "20261219211738_TeacherStudioDraftArchiveAndAssessment";
    private static volatile bool schemaReady;

    /// <summary>True once the database has the draft migration; remembered after the first success (migrations are never rolled back live).</summary>
    public static async Task<bool> SchemaReadyAsync(OrbitIdentityContext db, CancellationToken ct)
    {
        if (schemaReady) return true;
        schemaReady = await db.Database.SqlQueryRaw<int>(
            "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = {0}) THEN 1 ELSE 0 END AS [Value]",
            RequiredMigration).SingleAsync(ct) == 1;
        return schemaReady;
    }

    public async Task<AiPrincipal?> EnterAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        if (!await features.IsEnabledAsync(AiFeature.TeacherLessonStudio, ct)) return null;
        // A database that has not received the migration yet keeps the studio closed (as if the page did not exist) instead of failing.
        if (!await SchemaReadyAsync(db, ct)) return null;
        var who = await principals.ResolveAsync(user, ct);
        if (who.Role != AiRole.Teacher || !Guid.TryParse(who.UserId, out var owner)) return null;
        if (!await db.Users.AsNoTracking().AnyAsync(x => x.Id == owner && x.AccountStatus == "Active", ct)) return null;
        // One active approved school is allowed; multiple memberships are ambiguous and fail closed.
        var schools = await (from member in db.Set<SchoolTeacher>()
            join teacher in db.Set<TeacherRecord>() on member.TeacherId equals teacher.Id
            join school in db.Set<School>() on member.SchoolId equals school.Id
            where teacher.UserId == owner && member.Status == "Active" && school.Status == "Approved"
            select member.SchoolId).Distinct().Take(2).ToListAsync(ct);
        if (schools.Count > 1 || schools.Count == 1 && who.SchoolId != schools[0].ToString()) return null;
        return who;
    }
}
