using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Security;
using Orbit.Web.Data;

namespace Orbit.Web.Ai;

/// <summary>
/// Turns "the person who is signed in" into an <see cref="AiPrincipal"/>, the only thing the AI engine knows about a user.
/// </summary>
public interface IAiPrincipalResolver
{
    Task<AiPrincipal> ResolveAsync(ClaimsPrincipal user, CancellationToken ct = default);
}

/// <summary>
/// This is the ONLY class that knows how ORBIT's identity (role claims, school memberships) maps to the AI engine's roles
/// and school. Controllers must call it instead of reading ids from forms or query strings, so a user can never ask the
/// AI to act as another school.
///
/// Why not the synchronous IAiPrincipalFactory from Orbit.Ai? A student's school is not stored in the login cookie; it
/// has to be looked up in the database, and a database lookup should be asynchronous. The engine's own contract is left
/// untouched; this host-side resolver is the integration point.
///
/// Every doubtful case fails closed, which means the user receives LESS access, never more:
///  * not signed in, unknown role, or more than one ORBIT role  -> Anonymous (the engine refuses everything)
///  * no school found, or more than one possible school         -> no school (only national curriculum is visible)
/// </summary>
public sealed class AiPrincipalResolver(OrbitIdentityContext db) : IAiPrincipalResolver
{
    public async Task<AiPrincipal> ResolveAsync(ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (user.Identity?.IsAuthenticated != true) return AiPrincipal.Anonymous;
        if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return AiPrincipal.Anonymous;

        var role = ReadAiRole(user);
        if (role == AiRole.Anonymous) return AiPrincipal.Anonymous;

        var schoolId = await FindSchoolIdAsync(userId, role, ct);
        // Guid.ToString() is always lower-case with dashes. The store produces ids in the same format, so the engine's
        // plain string comparison between "my school" and "the source's school" is reliable.
        return new AiPrincipal(userId.ToString(), role, schoolId?.ToString());
    }

    /// <summary>ORBIT's four Identity roles mapped to the AI roles. A user with zero or several of them gets Anonymous.</summary>
    private static AiRole ReadAiRole(ClaimsPrincipal user)
    {
        var roles = user.FindAll(ClaimTypes.Role)
            .Select(claim => claim.Value switch
            {
                "Student" => AiRole.Student,
                "Teacher" => AiRole.Teacher,
                "School" => AiRole.SchoolAdmin,
                "Admin" => AiRole.PlatformAdmin,
                _ => AiRole.Anonymous
            })
            .Distinct()
            .ToList();
        return roles.Count == 1 ? roles[0] : AiRole.Anonymous;
    }

    /// <summary>Finds the one approved school the user currently belongs to, or null when there is none or it is ambiguous.</summary>
    private async Task<Guid?> FindSchoolIdAsync(Guid userId, AiRole role, CancellationToken ct)
    {
        var approvedSchools = db.Set<School>().Where(school => school.Status == "Approved");
        IQueryable<Guid> schoolIds;
        switch (role)
        {
            case AiRole.Student:
                schoolIds = from member in db.Set<SchoolStudent>()
                            join student in db.Set<StudentRecord>() on member.StudentId equals student.Id
                            join school in approvedSchools on member.SchoolId equals school.Id
                            where student.UserId == userId && member.Status == "Enrolled"
                            select member.SchoolId;
                break;
            case AiRole.Teacher:
                schoolIds = from member in db.Set<SchoolTeacher>()
                            join teacher in db.Set<TeacherRecord>() on member.TeacherId equals teacher.Id
                            join school in approvedSchools on member.SchoolId equals school.Id
                            where teacher.UserId == userId && member.Status == "Active"
                            select member.SchoolId;
                break;
            case AiRole.SchoolAdmin:
                schoolIds = from member in db.Set<SchoolMembership>()
                            join school in approvedSchools on member.SchoolId equals school.Id
                            where member.UserId == userId && member.MembershipRole == "Manager" &&
                                  member.Status == "Active" && member.EndedAt == null
                            select member.SchoolId;
                break;
            default:
                return null; // platform admins are not tied to one school
        }

        // Ask for at most two rows: one means "clear", two means "ambiguous".
        var found = await schoolIds.Distinct().Take(2).ToListAsync(ct);
        return found.Count == 1 ? found[0] : null;
    }
}
