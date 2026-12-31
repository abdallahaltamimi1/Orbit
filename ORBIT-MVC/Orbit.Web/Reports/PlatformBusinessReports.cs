using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Orbit.Web.Areas.Admin.Controllers;
using Orbit.Web.Commercial;
using Orbit.Web.Data;
using Orbit.Web.Resources;

namespace Orbit.Web.Reports;

/// <summary>The plan every school and teacher has now, and when a paid one ends.</summary>
public sealed class SubscriptionsReport(OrbitIdentityContext db, IStringLocalizer<PublicPagesResource> text) : PlatformReport(db, "subscriptions", ("الاشتراكات والباقات", "Subscriptions and plans"),
    ("باقة كل مدرسة ومعلم الآن، وموعد انتهائها وتجديدها.", "The current plan of each school and teacher, when it ends and whether it renews."),
    ReportFilterType.Search, ReportFilterType.Plan, ReportFilterType.Status)
{
    private const int EndingDays = 30;
    private sealed record Owner(Guid Id, string Kind, string Name);
    private sealed record Change(string Action, DateTimeOffset OccurredAt);

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        // Approved schools and active teachers, as on the subscriptions page, and everybody else who has a subscription record.
        var owners = await Db.Database.SqlQuery<Owner>($"""
            SELECT s.Id, 'School' AS Kind, s.Name FROM dbo.Schools s WHERE s.Status = 'Approved' OR EXISTS (SELECT 1 FROM dbo.Subscriptions x WHERE x.SchoolId = s.Id)
            UNION ALL
            SELECT u.Id, 'Teacher', u.DisplayName FROM dbo.AspNetUsers u
            WHERE EXISTS (SELECT 1 FROM dbo.Subscriptions x WHERE x.TeacherUserId = u.Id) OR u.AccountStatus = 'Active' AND
                  EXISTS (SELECT 1 FROM dbo.AspNetUserRoles r JOIN dbo.AspNetRoles role ON role.Id = r.RoleId WHERE r.UserId = u.Id AND role.NormalizedName = 'TEACHER')
            """).ToListAsync(ct);
        var subscriptions = (await Db.Set<OrbitSubscription>().AsNoTracking().ToListAsync(ct)).ToDictionary(s => s.SchoolId ?? s.TeacherUserId!.Value);
        var renewals = (await Db.Set<CommercialAutoRenewPreference>().AsNoTracking().ToListAsync(ct)).ToDictionary(p => (p.OwnerKind, p.OwnerId), p => p.AutoRenew);
        var changes = (await Db.Database.SqlQuery<Change>($"SELECT a.Action, a.OccurredAt FROM dbo.SubscriptionAdminAudits a").ToListAsync(ct)).Select(x => (x.Action, Day: ReportContext.LocalDate(x.OccurredAt))).ToList();

        var all = owners.Select(owner =>
        {
            var subscription = subscriptions.GetValueOrDefault(owner.Id);
            var plan = SubscriptionCatalog.Effective(subscription, owner.Kind, c.Now);
            var paid = plan.Id != SubscriptionCatalog.FreeId(owner.Kind);
            var ends = subscription?.ProExpiresAt;
            var state = paid ? ends is { } end && end <= c.Now.AddDays(EndingDays) ? "Expiring" : "Paid"
                : subscription is not null && subscription.PlanId != plan.Id && ends <= c.Now ? "Expired" : "Free";
            return (Owner: owner, Plan: plan, State: state, Paid: paid, Started: paid || state == "Expired" ? subscription!.ProActivatedAt : null, Ends: paid || state == "Expired" ? ends : null,
                Renews: paid && ends is not null ? renewals.GetValueOrDefault((owner.Kind, owner.Id), true) : (bool?)null);
        }).ToList();
        var rows = all.Where(o => (c.Query.Plan is null || o.Plan.Id == c.Query.Plan) && (c.Query.Status is null || o.State == c.Query.Status))
            .OrderBy(o => o.Ends is null).ThenBy(o => o.Ends).ThenBy(o => o.Owner.Name, StringComparer.CurrentCulture).ThenBy(o => o.Owner.Id).ToList();
        string Plan(SubscriptionPlan plan) => PlanNames.Display(text, plan.Id, plan.Name);
        string[] actions = ["Activate", "Extend", "Reactivate", "Downgrade"];
        var months = Months(changes.Select(x => x.Day));
        return new ReportData
        {
            Recorded = all.Count > 0,
            Statuses = Words(c, "Paid", "Expiring", "Expired", "Free"),
            Choices = new Dictionary<ReportFilterType, IReadOnlyList<ReportOption>> { [ReportFilterType.Plan] = SubscriptionCatalog.All.Select(p => new ReportOption(p.Id, Plan(p))).ToList() },
            Columns =
            [
                new("owner", c.T("المشترك", "Subscriber")), new("kind", c.T("النوع", "Type")), new("plan", c.T("الباقة الآن", "Plan now")), new("status", c.T("الحالة", "Status"), ReportValueKind.Status),
                new("started", c.T("بدأت في", "Started on"), ReportValueKind.Date), new("ends", c.T("تنتهي في", "Ends on"), ReportValueKind.Date),
                new("daysLeft", c.T("الأيام المتبقية", "Days left"), ReportValueKind.Number), new("renews", c.T("تجديد تلقائي", "Automatic renewal"))
            ],
            Rows = rows.Select(o => Row(null, ("owner", o.Owner.Name), ("kind", Word(c, o.Owner.Kind)), ("plan", Plan(o.Plan)), ("status", Word(c, o.State)), ("statusCode", o.State),
                ("started", o.Started is { } start ? ReportContext.LocalDate(start) : null), ("ends", o.Ends is { } end ? ReportContext.LocalDate(end) : null),
                ("daysLeft", o.Paid && o.Ends is { } last ? ReportContext.LocalDate(last).DayNumber - ReportContext.LocalDate(c.Now).DayNumber : null),
                ("renews", o.Renews is { } renews ? renews ? c.T("نعم", "Yes") : c.T("لا", "No") : null))).ToList(),
            Facts =
            [
                new("owners", c.T("المشتركون", "Subscribers"), rows.Count), new("paid", c.T("باقات مدفوعة", "Paid plans"), rows.Count(o => o.Paid)), new("expiring", Word(c, "Expiring"), rows.Count(o => o.State == "Expiring")),
                new("expired", Word(c, "Expired"), rows.Count(o => o.State == "Expired")), new("free", Word(c, "Free"), rows.Count(o => o.State == "Free")),
                new("notRenewing", c.T("أوقفوا التجديد", "Renewal switched off"), rows.Count(o => o.Renews == false))
            ],
            Charts =
            [
                .. rows.Count == 0 ? [] : Chart("plans", "donut", c.T("المشتركون حسب الباقة", "Subscribers by plan"), c.T("الباقة", "Plan"), c.T("المشتركون", "Subscribers"), c.T("مشترك", "subscribers"),
                    SubscriptionCatalog.All.Select(Plan).ToList(), new ReportSeries(c.T("المشتركون", "Subscribers"), SubscriptionCatalog.All.Select(p => (decimal?)rows.Count(o => o.Plan.Id == p.Id)).ToList())),
                .. Chart("changes", "bar", c.T("تغييرات الاشتراك شهريًا (كل المشتركين)", "Subscription changes per month (all subscribers)"), c.T("الشهر", "Month"), c.T("التغييرات", "Changes"), c.T("تغيير", "changes"), months,
                    actions.Select(action => new ReportSeries(Word(c, action), months.Select(m => (decimal?)changes.Count(x => x.Action == action && Month(x.Day) == m)).ToList())).ToArray())
            ],
            Notes = [c.T("التقرير يصف الوضع الآن. باقة مدفوعة بلا تاريخ انتهاء ليس لها موعد تجديد. التجديد التلقائي هو رغبة المشترك المسجلة، ولا يخصم ORBIT أي مبلغ تلقائيًا حتى الآن. قد تكون الباقة المدفوعة ممنوحة من الإدارة أو مشتراة بدفع تجريبي.",
                "The report describes the situation now. A paid plan without an end date has no renewal. Automatic renewal is the subscriber's recorded wish; ORBIT does not charge anybody automatically yet. A paid plan may have been given by an admin or bought with a test payment.")]
        };
    }
}

/// <summary>
/// Payments, invoices and refunds. Every payment provider ORBIT has today is a test, so test money is always shown as such and never as revenue.
/// No provider reference, failure text or payer detail is read.
/// </summary>
public sealed class PaymentsReport(OrbitIdentityContext db) : PlatformReport(db, "payments", ("المدفوعات والإيرادات", "Payments and revenue"),
    ("المعاملات والفواتير والمبالغ المستردة، مع فصل الدفع التجريبي عن الحقيقي.", "Transactions, invoices and refunds, with test payments kept apart from real ones."),
    ReportFilterType.Search, ReportFilterType.Provider, ReportFilterType.Status, ReportFilterType.DateRange)
{
    /// <summary>Providers that take real money. There is none yet. An unknown provider counts as a test, so nothing becomes revenue by mistake.</summary>
    private static readonly string[] LiveProviders = [];

    private sealed record Payment(Guid Id, string Buyer, string OwnerKind, string Purposes, string Provider, string Status, string? Invoice, int TotalCents, string Currency, DateTimeOffset At, int RefundedCents);
    private static bool Live(Payment p) => LiveProviders.Contains(p.Provider);

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        var all = (await Db.Database.SqlQuery<Payment>($"""
            SELECT p.Id, COALESCE(s.Name, u.DisplayName, N'-') AS Buyer, o.OwnerKind, p.Provider, p.Status, i.InvoiceNumber AS Invoice, COALESCE(i.TotalCents, o.TotalCents) AS TotalCents, o.Currency,
                   COALESCE(p.CompletedAt, p.CreatedAt) AS At,
                   COALESCE((SELECT STRING_AGG(line.Kind, ',') FROM (SELECT DISTINCT l.Kind FROM dbo.CommercialOrderLines l WHERE l.OrderId = o.Id) line), '') AS Purposes,
                   COALESCE((SELECT SUM(r.RefundAmountCents) FROM dbo.CommercialRefundRequests r WHERE r.InvoiceId = i.Id AND r.Status = 'Approved' AND r.RefundExecutedAt IS NOT NULL), 0) AS RefundedCents
            FROM dbo.CommercialPayments p JOIN dbo.CommercialOrders o ON o.Id = p.OrderId
            LEFT JOIN dbo.CommercialInvoices i ON i.OrderId = o.Id
            LEFT JOIN dbo.Schools s ON o.OwnerKind = 'School' AND s.Id = o.OwnerId
            LEFT JOIN dbo.AspNetUsers u ON o.OwnerKind <> 'School' AND u.Id = o.OwnerId
            """).ToListAsync(ct)).Select(p => (Payment: p, Day: ReportContext.LocalDate(p.At))).ToList();
        var chosen = all.Where(p => (c.Query.Provider is null || p.Payment.Provider == c.Query.Provider) && (c.Query.Status is null || p.Payment.Status == c.Query.Status)).ToList();
        var rows = chosen.Where(p => c.InRange(p.Day)).OrderByDescending(p => p.Payment.At).ThenBy(p => p.Payment.Id).ToList();
        string[] statuses = ["Succeeded", "Pending", "Failed", "Cancelled"];
        var taken = chosen.Where(p => p.Payment.Status == "Succeeded").ToList();

        // Amounts of different currencies are never added together.
        IEnumerable<ReportFact> Money(bool live) => taken.Where(p => Live(p.Payment) == live).GroupBy(p => p.Payment.Currency).OrderBy(g => g.Key).SelectMany(g =>
        {
            var (prefix, name) = live ? ("", "") : ("test", c.T(" (تجريبي)", " (test)"));
            string Code(string key) => live ? $"{key}-{g.Key}" : $"{prefix}{char.ToUpperInvariant(key[0])}{key[1..]}-{g.Key}";
            ReportFact Fact(string key, string label, Func<Payment, int> cents) => Compared(c, Code(key), $"{label}{name}, {g.Key}", inside => Amount(g.Where(p => inside(p.Day)).Sum(p => cents(p.Payment))));
            return new[]
            {
                Fact("collected", live ? c.T("الإيرادات", "Revenue") : c.T("المحصّل", "Collected"), p => p.TotalCents), Fact("refunded", c.T("المسترد", "Refunded"), p => p.RefundedCents),
                Fact("net", c.T("الصافي", "Net"), p => p.TotalCents - p.RefundedCents)
            };
        });
        var providers = new[] { "PayPalSandbox", "JopaccSandbox", "Simulated" }.Union(all.Select(p => p.Payment.Provider)).ToArray();
        var succeeded = rows.Where(p => p.Payment.Status == "Succeeded").ToList();
        return new ReportData
        {
            Recorded = all.Count > 0,
            Statuses = Words(c, statuses),
            Choices = new Dictionary<ReportFilterType, IReadOnlyList<ReportOption>> { [ReportFilterType.Provider] = Words(c, providers) },
            Columns =
            [
                new("date", c.T("التاريخ", "Date"), ReportValueKind.Date), new("invoice", c.T("رقم الفاتورة", "Invoice number")), new("buyer", c.T("المشتري", "Buyer")), new("kind", c.T("نوع المشتري", "Buyer type")),
                new("purpose", c.T("الغرض", "Purpose")), new("provider", c.T("طريقة الدفع", "Payment provider")), new("mode", c.T("حقيقي أم تجريبي", "Real or test")), new("status", c.T("الحالة", "Status"), ReportValueKind.Status),
                new("amount", c.T("المبلغ", "Amount"), ReportValueKind.Number), new("refunded", c.T("المسترد", "Refunded"), ReportValueKind.Number), new("currency", c.T("العملة", "Currency"))
            ],
            Rows = rows.Select(p => Row(null, ("date", p.Day), ("invoice", p.Payment.Invoice), ("buyer", p.Payment.Buyer), ("kind", Word(c, p.Payment.OwnerKind)),
                ("purpose", string.Join(c.T("، ", ", "), p.Payment.Purposes.Split(',', StringSplitOptions.RemoveEmptyEntries).Order().Select(code => Word(c, code)))), ("provider", Word(c, p.Payment.Provider)),
                ("mode", Live(p.Payment) ? c.T("حقيقي", "Real") : c.T("تجريبي", "Test")), ("status", Word(c, p.Payment.Status)), ("statusCode", p.Payment.Status), ("amount", Amount(p.Payment.TotalCents)),
                ("refunded", p.Payment.Status == "Succeeded" ? Amount(p.Payment.RefundedCents) : null), ("currency", p.Payment.Currency))).ToList(),
            Facts =
            [
                .. LiveProviders.Length == 0 ? [new ReportFact("revenue", c.T("الإيرادات الحقيقية", "Real revenue"), null, Note: c.T("لا يوجد بعد مزود دفع حقيقي في ORBIT", "ORBIT has no live payment provider yet"))] : Money(true),
                .. Money(false),
                Compared(c, "payments", c.T("المعاملات", "Transactions"), inside => chosen.Count(p => inside(p.Day))),
                .. statuses.Select(status => Compared(c, status.ToLowerInvariant(), Word(c, status), inside => chosen.Count(p => p.Payment.Status == status && inside(p.Day))))
            ],
            Charts =
            [
                .. rows.Count == 0 ? [] : Chart("statuses", "donut", c.T("المعاملات حسب الحالة", "Transactions by status"), c.T("الحالة", "Status"), c.T("المعاملات", "Transactions"), c.T("معاملة", "transactions"),
                    statuses.Select(s => Word(c, s)).ToList(), new ReportSeries(c.T("المعاملات", "Transactions"), statuses.Select(s => (decimal?)rows.Count(p => p.Payment.Status == s)).ToList())),
                .. succeeded.GroupBy(p => (p.Payment.Currency, Live: Live(p.Payment))).OrderBy(g => g.Key.Currency).SelectMany(g =>
                {
                    var months = Months(g.Select(p => p.Day));
                    return Chart($"money-{(g.Key.Live ? "real" : "test")}-{g.Key.Currency}", "bar", g.Key.Live ? c.T("الإيرادات شهريًا", "Revenue per month") : c.T("المدفوعات التجريبية شهريًا", "Test payments per month"),
                        c.T("الشهر", "Month"), c.T("المبلغ", "Amount"), g.Key.Currency, months,
                        new ReportSeries(c.T("المحصّل", "Collected"), months.Select(m => (decimal?)Amount(g.Where(p => Month(p.Day) == m).Sum(p => p.Payment.TotalCents))).ToList()),
                        new ReportSeries(c.T("المسترد", "Refunded"), months.Select(m => (decimal?)Amount(g.Where(p => Month(p.Day) == m).Sum(p => p.Payment.RefundedCents))).ToList()));
                })
            ],
            Notes =
            [
                c.T("كل طرق الدفع الحالية تجريبية: لم تنتقل أي أموال حقيقية، ولا تُحسب هذه المبالغ إيرادات. المبلغ هو سعر الطلب بعملته.", "All current payment providers are tests: no real money moved, and these amounts are not revenue. The amount is the price of the order in its own currency."),
                c.T("التاريخ هو يوم اكتمال الدفعة، أو يوم إنشائها إن لم تكتمل. المسترد يظهر مع دفعته الأصلية، حتى لو أعيد لاحقًا.", "The date is the day a payment was completed, or created if it is not completed. A refund is shown with its original payment, also when it was returned later."),
                PeriodNote(c)
            ]
        };
    }

    private static decimal Amount(int cents) => cents / 100m;
}

/// <summary>What admins did: accounts, content, schools, subscriptions, prices, refunds and AI administration. Extends the feed of /admin/insights/audit.</summary>
public sealed class AuditLogReport(OrbitIdentityContext db) : PlatformReport(db, "audit-log", ("سجل الإدارة والأمان", "Administration and security log"),
    ("الإجراءات الإدارية المسجلة: الحسابات والمحتوى والمدارس والاشتراكات والمدفوعات والذكاء الاصطناعي.", "Recorded administrative actions: accounts, content, schools, subscriptions, payments and AI."),
    ReportFilterType.Search, ReportFilterType.Category, ReportFilterType.DateRange)
{
    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        var events = await AdminInsightsController.AuditEvents(Db).ToListAsync(ct);
        // CommercialAdminAudits.Details can hold a provider's refund reference, so it is not read.
        events.AddRange(await Db.Database.SqlQuery<AdminInsightsController.AuditEvent>($"""
            SELECT a.Id, u.DisplayName AS Actor, N'Commercial' AS Category, CAST(a.Action AS nvarchar(50)) COLLATE DATABASE_DEFAULT AS Action,
                   CAST(a.EntityKind AS nvarchar(200)) COLLATE DATABASE_DEFAULT AS Entity, a.Reason COLLATE DATABASE_DEFAULT AS Reason, a.OccurredAt AS At
            FROM dbo.CommercialAdminAudits a JOIN dbo.AspNetUsers u ON u.Id = a.AdminId
            UNION ALL
            SELECT a.Id, u.DisplayName, N'Ai', CAST(a.Action AS nvarchar(50)) COLLATE DATABASE_DEFAULT, CAST(a.TargetKind AS nvarchar(200)) COLLATE DATABASE_DEFAULT, a.Detail COLLATE DATABASE_DEFAULT, a.At
            FROM ai.AdminAudit a JOIN dbo.AspNetUsers u ON u.Id = a.AdminUserId
            WHERE a.TargetKind <> N'AssistantAction'
            """).ToListAsync(ct));
        string[] categories = ["Account", "School", "Subscription", "Commercial", "Moderation", "Ai"];
        string Name(string category) => category == "School" ? c.T("المدارس", "Schools") : Word(c, category);
        var chosen = events.Where(e => c.Query.Category is null || e.Category == c.Query.Category).Select(e => (Event: e, Day: ReportContext.LocalDate(e.At))).ToList();
        var rows = chosen.Where(e => c.InRange(e.Day)).OrderByDescending(e => e.Event.At).ThenBy(e => e.Event.Id).ToList();
        var months = Months(rows.Select(e => e.Day));
        return new ReportData
        {
            Recorded = events.Count > 0,
            Choices = new Dictionary<ReportFilterType, IReadOnlyList<ReportOption>> { [ReportFilterType.Category] = categories.Select(x => new ReportOption(x, Name(x))).ToList() },
            Columns =
            [
                new("date", c.T("التاريخ", "Date"), ReportValueKind.Date, SortBy: "at"), new("time", c.T("الوقت", "Time")), new("actor", c.T("المنفذ", "Done by"), ReportValueKind.Person), new("category", c.T("النوع", "Category")),
                new("action", c.T("الإجراء", "Action")), new("entity", c.T("يخص", "About")), new("reason", c.T("السبب أو التفاصيل", "Reason or detail"))
            ],
            Rows = rows.Select(e => Row(null, ("date", e.Day), ("at", (decimal)e.Event.At.UtcTicks), ("time", LocalTime(e.Event.At)), ("actor", e.Event.Actor), ("category", Name(e.Event.Category)),
                ("action", Word(c, e.Event.Action)), ("entity", e.Event.Entity), ("reason", e.Event.Reason))).ToList(),
            Facts =
            [
                Compared(c, "events", c.T("الإجراءات", "Actions"), inside => chosen.Count(e => inside(e.Day))),
                .. categories.Select(category => Compared(c, category.ToLowerInvariant(), Name(category), inside => chosen.Count(e => e.Event.Category == category && inside(e.Day))))
            ],
            Charts = [.. Chart("actions", "bar", c.T("الإجراءات شهريًا", "Actions per month"), c.T("الشهر", "Month"), c.T("الإجراءات", "Actions"), c.T("إجراء", "actions"), months,
                categories.Select(category => new ReportSeries(Name(category), months.Select(m => (decimal?)rows.Count(e => e.Event.Category == category && Month(e.Day) == m)).ToList())).ToArray())],
            Notes =
            [
                c.T("أحداث الأمان المتاحة هي إيقاف الحسابات وإعادة تفعيلها وأرشفتها وتعديلها. لا يسجل ORBIT محاولات الدخول الناجحة أو الفاشلة، لذلك لا تظهر هنا كأنها صفر.",
                    "The security events ORBIT records are suspending, reactivating, archiving and editing accounts. Successful and failed sign-ins are not recorded, so their absence here does not mean there were none."),
                c.T("تغيير الاشتراك الذي سببه شراء من المشترك نفسه يظهر باسم المشترك.", "A subscription change caused by the subscriber's own purchase is shown under the subscriber's name."), PeriodNote(c)
            ]
        };
    }

    private static string LocalTime(DateTimeOffset at) => ReportContext.Local(at).ToString("HH:mm", CultureInfo.InvariantCulture);
}
