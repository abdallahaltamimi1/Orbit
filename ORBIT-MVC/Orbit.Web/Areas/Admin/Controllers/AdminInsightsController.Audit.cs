using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Areas.Admin.Controllers;

public sealed partial class AdminInsightsController
{
    /// <summary>The unified, read-only audit feed (accounts, moderation, school reviews, subscriptions). Also feeds the dashboard.</summary>
    internal static IQueryable<AuditEvent> AuditEvents(OrbitIdentityContext db) => db.Database.SqlQueryRaw<AuditEvent>("""
        SELECT audit.Id, actor.DisplayName COLLATE DATABASE_DEFAULT AS Actor,
               N'Account' COLLATE DATABASE_DEFAULT AS Category,
               CAST(audit.Action AS nvarchar(50)) COLLATE DATABASE_DEFAULT AS Action,
               target.DisplayName COLLATE DATABASE_DEFAULT AS Entity,
               audit.Reason COLLATE DATABASE_DEFAULT AS Reason, audit.OccurredAt AS At
        FROM dbo.AdminAccountAudits audit
        JOIN dbo.AspNetUsers actor ON actor.Id = audit.ActorId
        JOIN dbo.AspNetUsers target ON target.Id = audit.TargetId
        UNION ALL
        SELECT audit.Id, actor.DisplayName COLLATE DATABASE_DEFAULT AS Actor,
               N'Moderation' COLLATE DATABASE_DEFAULT AS Category,
               CAST(audit.Action AS nvarchar(50)) COLLATE DATABASE_DEFAULT AS Action,
               CONVERT(nvarchar(36), audit.PostId) COLLATE DATABASE_DEFAULT AS Entity,
               audit.Reason COLLATE DATABASE_DEFAULT AS Reason, audit.OccurredAt AS At
        FROM dbo.AdminModerationAudits audit
        JOIN dbo.AspNetUsers actor ON actor.Id = audit.AdminId
        UNION ALL
        SELECT review.Id, actor.DisplayName COLLATE DATABASE_DEFAULT AS Actor,
               N'School' COLLATE DATABASE_DEFAULT AS Category,
               CAST(review.Status AS nvarchar(50)) COLLATE DATABASE_DEFAULT AS Action,
               school.Name COLLATE DATABASE_DEFAULT AS Entity,
               review.Reason COLLATE DATABASE_DEFAULT AS Reason,
               CAST(review.DecidedAt AT TIME ZONE 'UTC' AS datetimeoffset) AS At
        FROM dbo.SchoolRegistrationReviews review
        JOIN dbo.AspNetUsers actor ON actor.Id = review.DecidedById
        JOIN dbo.Schools school ON school.Id = review.SchoolId
        WHERE review.DecidedAt IS NOT NULL
        UNION ALL
        SELECT audit.Id, actor.DisplayName COLLATE DATABASE_DEFAULT AS Actor,
               N'Subscription' COLLATE DATABASE_DEFAULT AS Category,
               CAST(audit.Action AS nvarchar(50)) COLLATE DATABASE_DEFAULT AS Action,
               COALESCE(school.Name, owner.DisplayName, CONVERT(nvarchar(36), audit.SubscriptionId)) COLLATE DATABASE_DEFAULT AS Entity,
               audit.Reason COLLATE DATABASE_DEFAULT AS Reason, audit.OccurredAt AS At
        FROM dbo.SubscriptionAdminAudits audit
        JOIN dbo.AspNetUsers actor ON actor.Id = audit.AdminId
        JOIN dbo.Subscriptions subscription ON subscription.Id = audit.SubscriptionId
        LEFT JOIN dbo.Schools school ON school.Id = subscription.SchoolId
        LEFT JOIN dbo.AspNetUsers owner ON owner.Id = subscription.TeacherUserId
        """);

    /// <summary>
    /// What people of every role confirmed in the ORBIT assistant: the last row of each action. The entity is the id of the action; what was typed is never stored.
    /// Kept apart from the administrative events, which the dashboard and the reports count.
    /// </summary>
    internal static IQueryable<AuditEvent> AssistantEvents(OrbitIdentityContext db) => db.Database.SqlQueryRaw<AuditEvent>("""
        SELECT audit.Id, actor.DisplayName COLLATE DATABASE_DEFAULT AS Actor,
               N'Assistant' COLLATE DATABASE_DEFAULT AS Category,
               CAST(audit.Action AS nvarchar(50)) COLLATE DATABASE_DEFAULT AS Action,
               COALESCE(audit.Detail, N'') COLLATE DATABASE_DEFAULT AS Entity,
               CAST(NULL AS nvarchar(1000)) COLLATE DATABASE_DEFAULT AS Reason, audit.At
        FROM ai.AdminAudit audit
        JOIN dbo.AspNetUsers actor ON actor.Id = audit.AdminUserId
        WHERE audit.TargetKind = N'AssistantAction'
          AND NOT EXISTS (SELECT 1 FROM ai.AdminAudit later WHERE later.TargetKind = audit.TargetKind AND later.TargetId = audit.TargetId AND later.At > audit.At)
        """);

    [HttpGet("audit")]
    public async Task<IActionResult> Audit(string? search, string category = "all", [FromQuery(Name = "action")] string? actionFilter = null,
        DateOnly? from = null, DateOnly? to = null, int page = 1, string? lang = null, CancellationToken ct = default)
    {
        if (!await ActiveAdmin(ct)) return Forbid();
        if (!UseLanguage(lang) || !ModelState.IsValid || !Dates(from, to, out var start, out var end) || search?.Length > 100 || actionFilter?.Length > 50 ||
            category is not ("all" or "Account" or "School" or "Moderation" or "Subscription" or "Assistant") || page is < 1 or > 1000)
            return BadRequest();
        var startOffset = new DateTimeOffset(start);
        var endOffset = new DateTimeOffset(end);
        var query = AuditEvents(db).Concat(AssistantEvents(db)).Where(x => x.At >= startOffset && x.At < endOffset);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.Actor.Contains(term) || x.Entity.Contains(term) ||
                (x.Reason != null && x.Reason.Contains(term)));
        }
        // The number on each category tab: the same dates and search, before a category or an action is chosen.
        var counts = await query.GroupBy(x => x.Category).Select(x => new { Category = x.Key, Count = x.Count() })
            .ToDictionaryAsync(x => x.Category, x => x.Count, ct);
        if (category != "all") query = query.Where(x => x.Category == category);
        if (!string.IsNullOrWhiteSpace(actionFilter)) { var term = actionFilter.Trim(); query = query.Where(x => x.Action == term); }
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.At).ThenByDescending(x => x.Id)
            .Skip((page - 1) * 20).Take(20).ToListAsync(ct);
        // For the account rows: whose account it is (to open its history) and how its status changed.
        var ids = rows.Where(x => x.Category == "Account").Select(x => x.Id).ToArray();
        var accounts = await db.Set<AdminAccountAudit>().AsNoTracking().Where(x => ids.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => new AccountChange(x.TargetId, x.PreviousStatus, x.NewStatus), ct);
        return View(new AuditPage(rows, accounts, counts, total, page, search, category, actionFilter,
            from ?? DateOnly.FromDateTime(start), to ?? DateOnly.FromDateTime(end.AddDays(-1))));
    }

    public sealed class AuditEvent
    {
        public Guid Id { get; set; }
        public string Actor { get; set; } = "";
        public string Category { get; set; } = "";
        public string Action { get; set; } = "";
        public string Entity { get; set; } = "";
        public string? Reason { get; set; }
        public DateTimeOffset At { get; set; }
    }
    public sealed record AccountChange(Guid AccountId, string Before, string After);
    public sealed record AuditPage(IReadOnlyList<AuditEvent> Rows, IReadOnlyDictionary<Guid, AccountChange> Accounts,
        IReadOnlyDictionary<string, int> Counts, int Total, int Page, string? Search, string Category, string? Action, DateOnly From, DateOnly To);
}
