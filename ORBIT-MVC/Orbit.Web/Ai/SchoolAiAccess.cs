using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Security;
using Orbit.Web.Data;

namespace Orbit.Web.Ai;

/// <summary>
/// Answers "may this person manage the AI knowledge of THIS school right now?" - the school-side twin of
/// <see cref="Admin.AiAdminAccess"/>. The school id in a URL is only a request; this class decides, from the database:
///  * the signed-in account is active and holds the School role;
///  * <see cref="IAiPrincipalResolver"/> (the single place that maps an account to an AI identity) says they are a school
///    admin of exactly ONE approved school, and that school is the one in the URL. A manager of several schools gets no
///    school there, so the pages fail closed until an "active school" choice exists (see AGENTS.md);
///  * they still hold an active Manager membership of that school.
/// </summary>
public sealed class SchoolAiAccess(OrbitIdentityContext db, SchoolAccess schools, IAiPrincipalResolver principals)
{
    /// <summary>
    /// The school admin's engine identity for the requested school, or null when anything above is not true.
    /// Callers answer 403 for null, so a wrong or foreign school id reveals nothing.
    /// </summary>
    public async Task<AiPrincipal?> GetManagerAsync(ClaimsPrincipal user, Guid schoolId, CancellationToken ct)
    {
        var principal = await principals.ResolveAsync(user, ct);
        if (principal.Role != AiRole.SchoolAdmin || principal.SchoolId != schoolId.ToString()) return null;
        return await IsActiveManagerAsync(Guid.Parse(principal.UserId), schoolId, ct) ? principal : null;
    }

    /// <summary>
    /// The same check without a web request (the background worker uses it before running a job): an active School
    /// account that still manages the school. Rechecking at run time means a manager who was removed, or a school
    /// that was suspended, since the upload can no longer get that upload processed.
    /// </summary>
    public async Task<bool> IsActiveManagerAsync(Guid userId, Guid schoolId, CancellationToken ct)
    {
        var hasSchoolRole = await (from account in db.Users.AsNoTracking()
                                   join grant in db.UserRoles.AsNoTracking() on account.Id equals grant.UserId
                                   join role in db.Roles.AsNoTracking() on grant.RoleId equals role.Id
                                   where account.Id == userId && account.AccountStatus == "Active" && !account.MustChangePassword &&
                                         role.NormalizedName == "SCHOOL"
                                   select account.Id).AnyAsync(ct);
        return hasSchoolRole && await schools.IsManagerAsync(schoolId, userId, ct);
    }
}
