using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Security;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Admin;

/// <summary>
/// Answers "is this person an ACTIVE platform admin right now?". The [Authorize(Roles = "Admin")] attribute only reads the
/// login cookie; this class checks the database as well (the account is active, has no pending password change and still
/// holds the Admin role), the same rule the other Admin controllers apply. Every AI admin action asks it first.
/// </summary>
public sealed class AiAdminAccess(OrbitIdentityContext db)
{
    /// <summary>The admin's user id, or null when the signed-in user is not an active admin.</summary>
    public async Task<Guid?> GetActiveAdminIdAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return null;
        return await IsActiveAdminAsync(userId, ct) ? userId : null;
    }

    public async Task<bool> IsActiveAdminAsync(Guid userId, CancellationToken ct) =>
        await (from account in db.Users.AsNoTracking()
               join grant in db.UserRoles.AsNoTracking() on account.Id equals grant.UserId
               join role in db.Roles.AsNoTracking() on grant.RoleId equals role.Id
               where account.Id == userId && account.AccountStatus == "Active" && !account.MustChangePassword &&
                     role.NormalizedName == "ADMIN"
               select account.Id).AnyAsync(ct);

    /// <summary>The engine-side identity of an admin. Global sources can only be managed by a PlatformAdmin (AccessPolicy.CanManage).</summary>
    public static AiPrincipal PrincipalFor(Guid adminId) => new(adminId.ToString(), AiRole.PlatformAdmin);
}
