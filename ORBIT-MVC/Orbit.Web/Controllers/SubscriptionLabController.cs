using System.Data;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

[AllowAnonymous]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SubscriptionLabController(OrbitIdentityContext db, SubscriptionEntitlements entitlements,
    SchoolAccess schools, UserManager<OrbitUser> users) : Controller
{
    [HttpPost("/api/subscriptions/lab-session")]
    public async Task<IActionResult> Start([FromForm] Guid? schoolId, [FromForm] string? token, CancellationToken ct)
    {
        // The original simulations are free for visitors and students.
        if (User.Identity?.IsAuthenticated != true || User.IsInRole("Student") || User.IsInRole("Admin"))
            return Ok(new { allowed = true, free = true });
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return StatusCode(403);
        if (!User.IsInRole("Teacher") && !User.IsInRole("School")) return StatusCode(403);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var now = DateTimeOffset.UtcNow;
        SubscriptionEntitlement? entitlement;
        if (User.IsInRole("School"))
        {
            if (!schoolId.HasValue)
            {
                var managed = await schools.ManagedSchools(actor).Take(2).ToListAsync(ct);
                if (managed.Count != 1) return BadRequest(Orbit.Web.ServerText.Say("حدد المدرسة قبل تشغيل المختبر.", "Choose the school before running the lab."));
                schoolId = managed[0];
            }
            if (!await schools.IsManagerAsync(schoolId.Value, actor, ct)) return StatusCode(403);
            entitlement = await entitlements.School(schoolId.Value, now, ct);
        }
        else entitlement = schoolId.HasValue
            ? await entitlements.SchoolTeacher(actor, schoolId.Value, now, ct)
            : await entitlements.PersonalTeacher(actor, now, ct);
        if (entitlement is null) return StatusCode(403);
        var subscription = await entitlements.GetOrCreateForUpdate(entitlement.OwnerKind, entitlement.OwnerId, ct);
        now = DateTimeOffset.UtcNow;
        if (User.IsInRole("School") && !await schools.IsManagerAsync(schoolId!.Value, actor, ct))
            return StatusCode(403);
        entitlement = User.IsInRole("School")
            ? await entitlements.School(schoolId!.Value, now, ct)
            : schoolId.HasValue
                ? await entitlements.SchoolTeacher(actor, schoolId.Value, now, ct)
                : await entitlements.PersonalTeacher(actor, now, ct);
        if (entitlement is null || !entitlement.Allows(SubscriptionFeature.Labs)) return StatusCode(403);
        var used = await entitlements.MonthlyUsage(entitlement.OwnerKind, entitlement.OwnerId,
            SubscriptionResourceKind.Lab, now, ct);
        var limit = entitlement.Plan.Limits.Labs;
        byte[]? requestedSecret = null;
        if (!string.IsNullOrEmpty(token) && token.Length == 64 && token.All(Uri.IsHexDigit))
        {
            requestedSecret = Convert.FromHexString(token);
            var hash = SHA256.HashData(requestedSecret);
            var month = SubscriptionCatalog.UtcMonthBounds(now).Start;
            var prior = await db.Set<SubscriptionLabSession>().FromSqlInterpolated(
                $"SELECT * FROM dbo.SubscriptionLabSessions WHERE TokenHash = {hash}")
                .AsNoTracking().SingleOrDefaultAsync(ct);
            if (prior is not null)
            {
                if (prior.SubscriptionId == subscription.Id && prior.ActorUserId == actor &&
                    prior.ExpiresAt > now && prior.StartedAt >= month)
                    return used <= limit ? Ok(new { allowed = true, token, expiresAt = prior.ExpiresAt }) : StatusCode(403);
                requestedSecret = null;
            }
        }
        if (used >= limit) return StatusCode(403);

        var secret = requestedSecret ?? RandomNumberGenerator.GetBytes(32);
        var session = new SubscriptionLabSession
        {
            Id = Guid.NewGuid(), SubscriptionId = subscription.Id, ActorUserId = actor,
            TokenHash = SHA256.HashData(secret), StartedAt = now, ExpiresAt = now.AddMinutes(30)
        };
        db.Add(session);
        db.Add(new SubscriptionUsageEvent
        {
            Id = Guid.NewGuid(), SubscriptionId = subscription.Id, ActorUserId = actor,
            ResourceKind = SubscriptionResourceKind.Lab.ToString(), LabSessionId = session.Id,
            PeriodStart = SubscriptionCatalog.UtcMonth(now), CountedAt = now
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Ok(new { allowed = true, token = Convert.ToHexString(secret), expiresAt = session.ExpiresAt });
    }
}
