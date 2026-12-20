using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Jobs;

/// <summary>
/// A background job has no signed-in user. Before it runs, this rebuilds the owner's identity from the database AS IT IS NOW: the
/// account must still be Active, and its roles are read from ASP.NET Identity. The result goes through the same checks as a web request
/// (IAiPrincipalResolver, the feature switches, the studio access check), so a person who lost their role, their school or their account
/// after submitting gets nothing. Nothing is taken from what the job row remembers about them.
/// </summary>
public sealed class AiJobIdentity(OrbitIdentityContext db)
{
    public async Task<ClaimsPrincipal?> CurrentAsync(Guid userId, CancellationToken ct)
    {
        var active = await db.Users.AsNoTracking().AnyAsync(x => x.Id == userId && x.AccountStatus == "Active", ct);
        if (!active) return null;
        var roles = await (from link in db.UserRoles
                           join role in db.Roles on link.RoleId equals role.Id
                           where link.UserId == userId
                           select role.Name).ToListAsync(ct);
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId.ToString()) };
        claims.AddRange(roles.Where(name => name is not null).Select(name => new Claim(ClaimTypes.Role, name!)));
        // The authentication type only marks the identity as authenticated; it grants nothing by itself.
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "OrbitAiJob"));
    }
}
