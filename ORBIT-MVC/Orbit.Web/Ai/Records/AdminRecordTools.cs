using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Data;
using Orbit.Web.Routing;

namespace Orbit.Web.Ai.Records;

/// <summary>
/// Platform Admin tools. Every call re-checks the active-admin rule the admin pages use (<see cref="AiAdminAccess"/>). Statistics are
/// computed by the queries; account details are limited to what the admin account pages already show, minus contact data: name, roles,
/// status and registration date (no e-mail, phone or address).
/// </summary>
internal static class AdminLabels
{
    public static readonly (string Code, string Ar, string En)[] Roles =
        [("Admin", "مسؤول المنصة", "Platform admin"), ("School", "إدارة مدرسة", "School admin"), ("Teacher", "معلم", "Teacher"), ("Student", "طالب", "Student")];
    public static readonly (string Code, string Ar, string En)[] AccountStatuses =
        [("Active", "نشط", "Active"), ("Suspended", "موقوف", "Suspended"), ("Archived", "مؤرشف", "Archived")];
    public static readonly (string Code, string Ar, string En)[] SchoolStatuses =
        [("Approved", "معتمدة", "Approved"), ("Pending", "قيد المراجعة", "Pending"), ("Rejected", "مرفوضة", "Rejected"), ("Suspended", "موقوفة", "Suspended"), ("Archived", "مؤرشفة", "Archived")];

    public static string Show((string Code, string Ar, string En)[] list, string? code, bool arabic) =>
        list.Any(x => x.Code == code) ? (arabic ? list.First(x => x.Code == code).Ar : list.First(x => x.Code == code).En) : code ?? "";

    /// <summary>A code chosen from the person's words ("teachers", "المعلمين", "suspended"), or null when none was asked for.</summary>
    public static (string? Code, RecordOutcome? Ask) Pick(RecordContext c, (string Code, string Ar, string En)[] list, string? words, string whatAr, string whatEn)
    {
        if (words is null) return (null, null);
        var options = list.Select(x => new Option(x.Code, $"{x.Code} {x.Ar} {x.En}")).ToList();
        var (match, candidates) = RecordArgs.Resolve(words, options, o => o.Label);
        if (match is null)
        {
            // Plural or partial words ("teachers", "المعلمين") still choose one value when only one label starts with them.
            var key = RecordArgs.Key(words);
            bool Starts(string l) { var k = RecordArgs.Key(l); return k.Length >= 3 && key.StartsWith(k[..Math.Min(k.Length, 4)], StringComparison.Ordinal); }
            bool Inside(string l) { var k = RecordArgs.Key(l); return k.Length >= 3 && key.Contains(k[..Math.Min(k.Length, 4)], StringComparison.Ordinal); }
            foreach (var rule in new Func<string, bool>[] { Starts, Inside })
            {
                var loose = list.Where(x => new[] { x.Code, x.Ar, x.En }.Any(rule)).ToList();
                if (loose.Count == 1) return (loose[0].Code, null);
            }
            return (null, RecordArgs.AskChoice(c, whatAr, whatEn, list.Select(x => c.Arabic ? x.Ar : x.En), words));
        }
        return (match.Code, null);
    }

    private sealed record Option(string Code, string Label);
}

public sealed class PlatformOverviewTool(RecordScopes scopes) : RecordTool("platform.overview", AiRole.PlatformAdmin,
    "Platform statistics: number of accounts by role, schools by status, pending school reviews and recent registrations.")
{
    private sealed record Count(string Key, int Value);

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (!await scopes.AdminAsync(c, ct)) return NoAccess(c);
        var db = scopes.Db;
        var since = c.UtcNow.AddDays(-30);
        var roles = await (from member in db.UserRoles.AsNoTracking() join role in db.Roles.AsNoTracking() on member.RoleId equals role.Id
                           group member by role.Name into g select new Count(g.Key ?? "", g.Count())).ToListAsync(ct);
        var schools = await db.Set<School>().AsNoTracking().GroupBy(s => s.Status).Select(g => new Count(g.Key, g.Count())).ToListAsync(ct);
        var pending = await (from review in db.Set<SchoolRegistrationReview>().AsNoTracking() join school in db.Set<School>().AsNoTracking() on review.SchoolId equals school.Id
                             where review.Status == "Pending" && school.Status == "Pending" select review.Id).CountAsync(ct);
        var users = await db.Users.AsNoTracking().CountAsync(ct);
        var recent = await db.Users.AsNoTracking().CountAsync(u => u.CreatedAt >= since, ct);
        int Of(List<Count> list, string key) => list.FirstOrDefault(x => x.Key == key)?.Value ?? 0;
        var facts = new List<RecordFact> { new("accounts", "إجمالي الحسابات", "All accounts", RecordArgs.Number(users)) };
        facts.AddRange(AdminLabels.Roles.Select(r => new RecordFact("role_" + r.Code.ToLowerInvariant(), "حسابات: " + r.Ar, "Accounts: " + r.En, RecordArgs.Number(Of(roles, r.Code)))));
        facts.AddRange(AdminLabels.SchoolStatuses.Select(s => new RecordFact("schools_" + s.Code.ToLowerInvariant(), "مدارس " + s.Ar, s.En + " schools", RecordArgs.Number(Of(schools, s.Code)))));
        facts.Add(new("pending_reviews", "طلبات تسجيل مقدَّمة تنتظر قرارك", "Submitted registrations waiting for your decision", RecordArgs.Number(pending)));
        facts.Add(new("new_accounts_30d", "حسابات جديدة آخر ٣٠ يومًا", "New accounts in the last 30 days", RecordArgs.Number(recent)));
        return RecordOutcome.Ok(new RecordResult(Name, "إحصاءات المنصة", "Platform statistics", [], [], facts, 0, 1, 1,
            [new ChatLink(c.T("لوحة الإدارة", "Admin overview"), AppRoutes.AdminDashboard), new ChatLink(c.T("التقارير", "Reports"), "/admin/reports")]));
    }
}

public sealed class PlatformSchoolsTool(RecordScopes scopes, IOptions<RecordOptions> options) : RecordTool("platform.schools", AiRole.PlatformAdmin,
    "List of schools on the platform with status, location, enrolled students and active teachers; can filter by status or name.",
    new RecordParameter("status", "school status words, e.g. approved, pending (optional)"), new RecordParameter("search", "part of a school name (optional)"), RecordPeriod.Parameter)
{
    public override IReadOnlyList<string> Columns => ["name", "location", "status", "students", "teachers", "created"];

    private sealed record Row(Guid Id, string Name, string Location, string Status, DateTime CreatedAt, int Students, int Teachers);

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (!await scopes.AdminAsync(c, ct)) return NoAccess(c);
        var (status, ask) = AdminLabels.Pick(c, AdminLabels.SchoolStatuses, a["status"], "حالة المدرسة", "school status");
        if (ask is not null) return ask;
        var search = a["search"];
        var rows = await scopes.Db.Database.SqlQuery<Row>($"""
            SELECT s.Id, s.Name, s.Location, s.Status, s.CreatedAt,
                   (SELECT COUNT(*) FROM dbo.SchoolStudents m WHERE m.SchoolId = s.Id AND m.Status = 'Enrolled') AS Students,
                   (SELECT COUNT(*) FROM dbo.SchoolTeachers t WHERE t.SchoolId = s.Id AND t.Status = 'Active') AS Teachers
            FROM dbo.Schools s
            WHERE ({status} IS NULL OR s.Status = {status})
            ORDER BY s.Name, s.Id
            """).ToListAsync(ct);
        var (period, askPeriod) = RecordPeriod.Read(c, a);
        if (askPeriod is not null) return askPeriod;
        if (period is not null) rows = rows.Where(r => period.Holds(RecordPeriod.LocalDay(r.CreatedAt))).ToList();
        if (search is not null) rows = rows.Where(r => RecordTable.Contains(r.Name, search)).ToList();
        var (page, total, number) = RecordArgs.Page(rows, a, options.Value.PageSize);
        return RecordOutcome.Ok(new RecordResult(Name, "المدارس", "Schools",
            [new("name", "المدرسة", "School", RecordValueKind.Text), new("location", "الموقع", "Location"), new("status", "الحالة", "Status", RecordValueKind.Status),
             new("students", "الطلبة المسجلون", "Enrolled students", RecordValueKind.Number), new("teachers", "المعلمون النشطون", "Active teachers", RecordValueKind.Number),
             new("created", "تاريخ التسجيل", "Registered", RecordValueKind.Date)],
            page.Select(r => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>
            {
                ["name"] = r.Name, ["location"] = r.Location, ["status"] = AdminLabels.Show(AdminLabels.SchoolStatuses, r.Status, c.Arabic),
                ["students"] = RecordArgs.Number(r.Students), ["teachers"] = RecordArgs.Number(r.Teachers), ["created"] = RecordArgs.Date(r.CreatedAt)
            }).ToList(),
            [new("schools", "عدد المدارس", "Schools", RecordArgs.Number(total))], total, number, options.Value.PageSize,
            [new ChatLink(c.T("دليل المدارس", "School directory"), "/admin/schools"), .. page.Take(3).Select(r => new ChatLink(r.Name, $"/admin/schools/{r.Id}"))],
            period is null ? null : "سُجّلت " + period.Text, period is null ? null : "Registered " + period.Text));
    }
}

public sealed class PlatformSchoolSummaryTool(RecordScopes scopes) : RecordTool("platform.school_summary", AiRole.PlatformAdmin,
    "Summary of one school: status, location, registration date, grades, classes, enrolled students, active teachers and managers.",
    new RecordParameter("school", "the school name as the user wrote it"))
{
    private sealed record Option(Guid Id, string Name);
    private sealed record Summary(string Name, string Location, string Status, DateTime CreatedAt, int Grades, int Sections, int Students, int Teachers, int Managers);

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (!await scopes.AdminAsync(c, ct)) return NoAccess(c);
        var options = await scopes.Db.Set<School>().AsNoTracking().OrderBy(s => s.Name).Select(s => new Option(s.Id, s.Name)).ToListAsync(ct);
        var (school, candidates) = RecordArgs.Resolve(a["school"], options, o => o.Name);
        if (school is null) return RecordArgs.AskChoice(c, "المدرسة", "school", (candidates.Count > 0 ? candidates : options).Select(o => o.Name), candidates.Count > 0 ? null : a["school"]);
        var s = (await scopes.Db.Database.SqlQuery<Summary>($"""
            SELECT s.Name, s.Location, s.Status, s.CreatedAt,
                   (SELECT COUNT(*) FROM dbo.Grades g WHERE g.SchoolId = s.Id AND g.Status = 'Active') AS Grades,
                   (SELECT COUNT(*) FROM dbo.Sections x JOIN dbo.AcademicYears y ON y.Id = x.AcademicYearId AND y.Status = 'Active'
                     WHERE x.SchoolId = s.Id AND x.Status = 'Active') AS Sections,
                   (SELECT COUNT(*) FROM dbo.SchoolStudents m WHERE m.SchoolId = s.Id AND m.Status = 'Enrolled') AS Students,
                   (SELECT COUNT(*) FROM dbo.SchoolTeachers t WHERE t.SchoolId = s.Id AND t.Status = 'Active') AS Teachers,
                   (SELECT COUNT(*) FROM dbo.SchoolMemberships m WHERE m.SchoolId = s.Id AND m.MembershipRole = 'Manager'
                     AND m.Status = 'Active' AND m.EndedAt IS NULL) AS Managers
            FROM dbo.Schools s WHERE s.Id = {school.Id}
            """).ToListAsync(ct)).Single();
        return RecordOutcome.Ok(new RecordResult(Name, "ملخص المدرسة: " + s.Name, "School summary: " + s.Name, [], [],
        [
            new("status", "الحالة", "Status", AdminLabels.Show(AdminLabels.SchoolStatuses, s.Status, c.Arabic), RecordValueKind.Status),
            new("location", "الموقع", "Location", s.Location, RecordValueKind.Text),
            new("registered", "تاريخ التسجيل", "Registered", RecordArgs.Date(s.CreatedAt), RecordValueKind.Date),
            new("grades", "الصفوف", "Grades", RecordArgs.Number(s.Grades)), new("sections", "الشعب في السنة الحالية", "Classes this year", RecordArgs.Number(s.Sections)),
            new("students", "الطلبة المسجلون", "Enrolled students", RecordArgs.Number(s.Students)), new("teachers", "المعلمون النشطون", "Active teachers", RecordArgs.Number(s.Teachers)),
            new("managers", "المديرون", "Managers", RecordArgs.Number(s.Managers))
        ], 0, 1, 1, [new ChatLink(s.Name, $"/admin/schools/{school.Id}")]));
    }
}

public sealed class PlatformAccountsTool(RecordScopes scopes, IOptions<RecordOptions> options) : RecordTool("platform.accounts", AiRole.PlatformAdmin,
    "Find user accounts and their role, status and registration date; filter by role, status or part of a name. No contact details.",
    new RecordParameter("role", "role words, e.g. teacher, student, school admin (optional)"), new RecordParameter("status", "account status words, e.g. active, suspended (optional)"),
    new RecordParameter("search", "part of a person's name (optional)"), RecordPeriod.Parameter)
{
    public override IReadOnlyList<string> Columns => ["name", "roles", "status", "created"];

    private sealed record Row(Guid Id, string Name, string Status, DateTime CreatedAt, string? Roles);

    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (!await scopes.AdminAsync(c, ct)) return NoAccess(c);
        var (role, askRole) = AdminLabels.Pick(c, AdminLabels.Roles, a["role"], "الدور", "role");
        if (askRole is not null) return askRole;
        var (status, askStatus) = AdminLabels.Pick(c, AdminLabels.AccountStatuses, a["status"], "حالة الحساب", "account status");
        if (askStatus is not null) return askStatus;
        var rows = await scopes.Db.Database.SqlQuery<Row>($"""
            SELECT u.Id, u.DisplayName AS Name, u.AccountStatus AS Status, u.CreatedAt,
                   (SELECT STRING_AGG(r.Name, ',') FROM dbo.AspNetUserRoles ur JOIN dbo.AspNetRoles r ON r.Id = ur.RoleId WHERE ur.UserId = u.Id) AS Roles
            FROM dbo.AspNetUsers u
            WHERE ({status} IS NULL OR u.AccountStatus = {status})
              AND ({role} IS NULL OR EXISTS (SELECT 1 FROM dbo.AspNetUserRoles ur JOIN dbo.AspNetRoles r ON r.Id = ur.RoleId WHERE ur.UserId = u.Id AND r.Name = {role}))
            ORDER BY u.DisplayName, u.CreatedAt, u.Id
            """).ToListAsync(ct);
        var (period, askPeriod) = RecordPeriod.Read(c, a);
        if (askPeriod is not null) return askPeriod;
        if (period is not null) rows = rows.Where(r => period.Holds(RecordPeriod.LocalDay(r.CreatedAt))).ToList();
        if (a["search"] is { } search) rows = rows.Where(r => RecordTable.Contains(r.Name, search)).ToList();
        var (page, total, number) = RecordArgs.Page(rows, a, options.Value.PageSize);
        return RecordOutcome.Ok(new RecordResult(Name, "الحسابات", "Accounts",
            [new("name", "الاسم", "Name", RecordValueKind.Person), new("roles", "الدور", "Role", RecordValueKind.Status),
             new("status", "الحالة", "Status", RecordValueKind.Status), new("created", "تاريخ التسجيل", "Registered", RecordValueKind.Date)],
            page.Select(r => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>
            {
                ["name"] = r.Name,
                ["roles"] = string.Join(c.Arabic ? "، " : ", ", (r.Roles ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => AdminLabels.Show(AdminLabels.Roles, x, c.Arabic))),
                ["status"] = AdminLabels.Show(AdminLabels.AccountStatuses, r.Status, c.Arabic), ["created"] = RecordArgs.Date(r.CreatedAt)
            }).ToList(),
            [new("accounts", "عدد الحسابات المطابقة", "Matching accounts", RecordArgs.Number(total))], total, number, options.Value.PageSize,
            [new ChatLink(c.T("الحسابات", "Accounts"), "/admin/users"), .. page.Take(3).Select(r => new ChatLink(r.Name, $"/admin/users/{r.Id}"))],
            period is null ? null : "سُجّلت " + period.Text, period is null ? null : "Registered " + period.Text));
    }
}

public sealed class PlatformSystemTool(RecordScopes scopes, AiFeatureService features, IOptions<AiOptions> ai, IOptions<AiFeatureOptions> master,
    IOptions<RecordOptions> records, IWebHostEnvironment environment) : RecordTool("platform.system", AiRole.PlatformAdmin,
    "System settings: application version, environment, and whether AI and each AI feature are switched on. Not the health of the services.")
{
    public override async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        if (!await scopes.AdminAsync(c, ct)) return NoAccess(c);
        string OnOff(bool on) => on ? c.T("مفعّل", "On") : c.T("متوقف", "Off");
        var version = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "-";
        var o = ai.Value;
        var locality = ProviderLocality.Describe(o.Ollama.BaseUrl, o.Ollama.TrustedLocalHosts);
        var rows = new List<(string Ar, string En, string Value)>
        {
            ("إصدار التطبيق", "Application version", version),
            ("البيئة", "Environment", environment.EnvironmentName),
            ("الذكاء الاصطناعي", "AI", OnOff(master.Value.Enabled)),
            ("إجابات السجلات", "Records answers", OnOff(records.Value.Enabled)),
            ("خادم الذكاء الاصطناعي محلي وموثوق", "AI server trusted local", OnOff(locality.Trusted)),
            ("المزودات الخارجية مسموحة", "Hosted providers allowed", OnOff(o.Providers.HostedAllowed))
        };
        foreach (var feature in await features.ListAsync(ct)) rows.Add(("ميزة: " + feature.Feature, "Feature: " + feature.Feature, OnOff(feature.IsEffectivelyOn)));
        return RecordOutcome.Ok(new RecordResult(Name, "معلومات النظام", "System information",
            [new("setting", "البند", "Setting"), new("value", "القيمة", "Value", RecordValueKind.Status)],
            rows.Select(r => (IReadOnlyDictionary<string, string>)new Dictionary<string, string> { ["setting"] = c.T(r.Ar, r.En), ["value"] = r.Value }).ToList(),
            [], rows.Count, 1, Math.Max(1, rows.Count), [new ChatLink(c.T("إدارة الذكاء الاصطناعي", "AI management"), "/admin/ai")]));
    }
}
