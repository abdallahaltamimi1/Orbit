using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Data;
using Orbit.Web.Infrastructure;

namespace Orbit.Web.Ai.Records;

/// <summary>Reports about posts and books that wait for a decision. The names of the people who reported are not part of the answer.</summary>
public sealed class PlatformModerationTool(RecordScopes scopes, IOptions<RecordOptions> options) : RecordTool("platform.moderation", AiRole.PlatformAdmin,
    "Reported content: channel posts and exchange books that people reported, the reason, the date and whether the report is still open.", new RecordParameter("status", "open or resolved (optional)"), RecordPeriod.Parameter)
{
    public override IReadOnlyList<string> Columns => ["kind", "title", "reason", "date", "status"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (!await scopes.AdminAsync(c, ct)) return NoAccess(c);
        var (state, ask) = SharedTools.State(c, a["status"], ("resolved", "محلول", "Resolved", ["حل", "منته", "مغلق", "closed", "done"]), ("open", "مفتوح", "Open", ["معلق", "انتظار", "بلا قرار", "pending", "waiting", "unresolved"]));
        if (ask is not null) return ask;
        // "unresolved" also contains the word "resolved".
        if (a["status"]?.Contains("unres", StringComparison.OrdinalIgnoreCase) == true) state = "open";
        var (period, askPeriod) = RecordPeriod.Read(c, a);
        if (askPeriod is not null) return askPeriod;
        var db = scopes.Db;
        var posts = await (from report in db.Set<ChannelPostReport>().AsNoTracking() join post in db.Set<ChannelPost>().AsNoTracking() on report.PostId equals post.Id
                           select new { Book = false, post.Title, report.Reason, report.CreatedAt, Open = report.ResolvedAt == null }).ToListAsync(ct);
        var books = await (from report in db.Set<ExchangeReport>().AsNoTracking() join book in db.Set<ExchangeListing>().AsNoTracking() on report.ListingId equals book.Id
                           select new { Book = true, book.Title, report.Reason, report.CreatedAt, Open = report.ResolvedAt == null }).ToListAsync(ct);
        var all = posts.Concat(books).Where(x => period is null || period.Holds(x.CreatedAt)).OrderByDescending(x => x.Open).ThenByDescending(x => x.CreatedAt).ToList();
        var rows = all.Where(x => state is null || x.Open == (state == "open")).ToList();
        return RecordTable.Of(this, c, a, options.Value.PageSize, ("البلاغات على المحتوى", "Reported content"),
            [new("kind", "النوع", "Type", RecordValueKind.Status), new("title", "العنوان", "Title"), new("reason", "السبب", "Reason"), new("date", "التاريخ", "Date", RecordValueKind.Date), new("status", "الحالة", "Status", RecordValueKind.Status)],
            rows, x => [x.Book ? c.T("كتاب في التبادل", "Exchange book") : c.T("منشور", "Post"), x.Title.Length == 0 ? "-" : x.Title, x.Reason.Length == 0 ? "-" : x.Reason, SharedTools.When(x.CreatedAt), x.Open ? c.T("مفتوح", "Open") : c.T("محلول", "Resolved")],
            [new("open", "بلاغات مفتوحة", "Open reports", RecordArgs.Number(all.Count(x => x.Open))), new("reports", "كل البلاغات", "All reports", RecordArgs.Number(all.Count))],
            [new(c.T("مراقبة المحتوى", "Content moderation"), "/admin/moderation")], RecordTable.Scope(period));
    }
}

/// <summary>
/// Whether the parts of ORBIT work, from the reader of the health page. The names of AI services and models are not shown in the chat, and the owner took the health page out of
/// the navigation, so the answer has no link to it.
/// </summary>
public sealed class PlatformHealthTool(RecordScopes scopes, IServiceProvider services, IOptions<RecordOptions> options) : RecordTool("platform.health", AiRole.PlatformAdmin,
    "System health now: whether the AI services, AI jobs, mail and payments work, and the technical errors recorded lately.")
{
    public override IReadOnlyList<string> Columns => ["part", "status"];

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        // Read lazily: only this question needs it, and a small host may not have it.
        if (!await scopes.AdminAsync(c, ct) || services.GetService<SystemHealth>() is not { } health) return NoAccess(c);
        using var language = new RecordLanguage(c);
        var view = await health.ReadAsync(ct);
        string Part(ServiceHealth part) => part.Name switch { "Ollama" => c.T("خدمة الذكاء الاصطناعي الداخلية", "Internal AI service"), "NVIDIA" => c.T("خدمة الذكاء الاصطناعي الخارجية", "External AI service"), _ => part.Name };
        string State(string status) => status switch { SystemHealth.Healthy => c.T("يعمل", "Working"), SystemHealth.Unavailable => c.T("لا يعمل", "Not working"), _ => c.T("لم يُتحقَّق منه", "Not verified") };
        var parts = view.Ai.Concat(view.Services).ToList();
        return RecordTable.Of(this, c, a, options.Value.PageSize, ("حالة النظام", "System health"),
            [new("part", "الخدمة", "Service"), new("status", "الحالة", "Status", RecordValueKind.Status)], parts, x => [Part(x), State(x.Status)],
            [new("working", "تعمل", "Working", RecordArgs.Number(parts.Count(x => x.Status == SystemHealth.Healthy))), new("not_working", "لا تعمل", "Not working", RecordArgs.Number(parts.Count(x => x.Status == SystemHealth.Unavailable))),
             new("not_verified", "لم يُتحقَّق منها", "Not verified", RecordArgs.Number(parts.Count(x => x.Status is not (SystemHealth.Healthy or SystemHealth.Unavailable)))),
             new("errors", "أخطاء تقنية مسجلة", "Recorded technical errors", RecordArgs.Number(view.Errors.Count))], []);
    }
}
