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
    public async Task<AiPrincipal?> EnterAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        if (!await features.IsEnabledAsync(AiFeature.TeacherLessonStudio, ct)) return null;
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
