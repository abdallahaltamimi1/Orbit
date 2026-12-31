using System.Globalization;
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Security;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis;
using Orbit.Web.Reports.Analysis.Smart;
using static TeacherStudioChecks;

/// <summary>AI Reports of the teacher and the platform admin: who gets what, and what a model outside ORBIT is sent. Stand-in models only.</summary>
internal static partial class ReportFigureChecks
{
    public static async Task SmartRolesAsync(TestWorld world)
    {
        await world.ResetAiTablesAsync();
        await SeedAsync(world);
        await ExamsAsync(world);
        await TeacherDataAsync(world);
        Users["admin"] = world.PlatformAdmin;
        await SmartTeacherAsync(world);
        await SmartAdminAsync(world);
        await SmartOutsideAsync();
        await SmartPlansAsync();
    }

    private static AiPrincipal TeacherOf(string key) => new(Users[key].ToString(), AiRole.Teacher, Id["school"].ToString());
    private static AiPrincipal PlatformAdmin => new(Users["admin"].ToString(), AiRole.PlatformAdmin);

    private static Task<SmartEvent> RoleAsync(ServiceProvider provider, AiPrincipal who, ReportAudience audience, string text, Action<SmartReportRequest>? set = null) => Run(provider, async s =>
    {
        CultureInfo.CurrentUICulture = new(Orbit.Ai.Text.ArabicText.ContainsArabic(text) ? "ar" : "en");
        var request = new SmartReportRequest { Text = text };
        set?.Invoke(request);
        return await s.GetRequiredService<SmartReports>().CreateAsync(who, request, _ => Task.CompletedTask, default, audience);
    });
    private static SmartReport Made(SmartEvent e) => e.Report ?? throw new InvalidOperationException($"no report: {e.Kind} {e.Message} {e.Clarification?.Question}");
    private static Task<SmartReport?> KeptAsync(AiPrincipal who, ReportAudience audience, Guid id) => Run(smart!, s => s.GetRequiredService<SmartReports>().FindAsync(who, id, default, audience));
    private static Task<SmartHistoryPage> ListedAsync(AiPrincipal who, ReportAudience audience) => Run(smart!, s => s.GetRequiredService<SmartReports>().HistoryAsync(who, default, audience));

    private static async Task SmartTeacherAsync(TestWorld world)
    {
        Verify.Section("AI Reports of a teacher: the own classes and subjects only");
        services = smart = AssistantServices(new ScriptedModel(false), more: new() { ["Orbit:Reports:Analysis:Enabled"] = "false" });
        async Task<SmartReport> Teacher(string text, Action<SmartReportRequest>? set = null, string who = "T1") => Made(await RoleAsync(smart!, TeacherOf(who), ReportAudience.Teacher, text, set));

        var sections = await Teacher("Submission rate by section");
        Same("T1 by hand: 5 of 13 in 9 A without the mathematics of a colleague, 2 of 6 in 9 B, and no 10 A", string.Join("; ", SmartRows(sections.Tables[0], "name", "rate", "rateCount", "rateTotal").Split("; ").Order()), "Grade 9 A|38.5|5|13; Grade 9 B|33.3|2|6");
        Same("the same submission rate as the teacher's standard report", SmartFacts(sections, "rate").Replace("rate=", ""), Text((await TeacherAsync("T1", "assignments")).View.Facts.Single(f => f.Key == "rate").Value));
        Same("T2 sees mathematics of 9 A only", SmartRows((await Teacher("Submission rate by section", who: "T2")).Tables[0], "name", "rateCount", "rateTotal"), "Grade 9 A|0|6");
        var subjects = await Teacher("Submission rate by subject");
        Same("no subject of a colleague", SmartRows(subjects.Tables[0], "name"), "Physics");
        var follow = await Teacher("Identify students with repeated missing assignments");
        Verify.That(follow.Tables[0].Rows.Count > 0 && follow.Tables[0].Rows.All(r => r.Url!.StartsWith("/teacher/reports/student?school=", StringComparison.Ordinal)), "a student in the list links to the teacher's own student report");
        var whole = await Teacher("Prepare a comprehensive performance report");
        Verify.That(whole.Title == "Summary of my classes" && whole.Tables.Count >= 4 && !whole.Tables.Any(t => t.Rows.Any(r => Equals(r.Values.GetValueOrDefault("name"), "Dana Karam"))), "the whole report has several tables and no colleague");
        var exams = await Teacher("Analyze assessment completion rates across subjects", who: "T2");
        Verify.That(exams.Tables[0].Rows.All(r => r.Values.GetValueOrDefault("completionCount") is null or 0), "the physics assessments are not in the report of the mathematics teacher");
        foreach (var text in new[] { "Which teachers published the most educational content?", "Compare all schools by submission rate", "أي المعلمين نشر أكثر محتوى؟" })
            Same($"refused: {text}", (await RoleAsync(smart!, TeacherOf("T1"), ReportAudience.Teacher, text)).Kind.ToString(), "NotAvailable");
        Same("a class of another teacher in the filters", (await RoleAsync(smart!, TeacherOf("T1"), ReportAudience.Teacher, "Submission rate", r => r.Section = Id["10A"])).Kind.ToString(), "Failed");
        Same("another school", (await RoleAsync(smart!, TeacherOf("T1"), ReportAudience.Teacher, "Submission rate", r => r.School = world.SchoolA)).Kind.ToString(), "Failed");
        Same("an inactive teacher", (await RoleAsync(smart!, TeacherOf("T4"), ReportAudience.Teacher, "Submission rate")).Kind.ToString(), "Failed");
        Same("a teacher at the page of the school, a manager at the page of teachers, somebody who claims to be a teacher",
            $"{(await RoleAsync(smart!, TeacherOf("T1"), ReportAudience.School, "Submission rate")).Kind} {(await RoleAsync(smart!, Manager, ReportAudience.Teacher, "Submission rate")).Kind} {(await RoleAsync(smart!, new(Users["a1"].ToString(), AiRole.Teacher, null), ReportAudience.Teacher, "Submission rate")).Kind}", "Failed Failed Failed");
        var filters = await Run(smart!, s => s.GetRequiredService<SmartReports>().FiltersAsync(TeacherOf("T1"), new ReportQuery(), default, ReportAudience.Teacher));
        Verify.That(filters!.All(f => f.Type != ReportFilterType.Teacher) && filters!.Single(f => f.Type == ReportFilterType.Subject).Options.Select(o => o.Label).SequenceEqual(["Physics"]), "the filters offer the own subject and no list of teachers");

        Verify.Section("AI Reports of a teacher: history");
        var narrow = await Teacher("Only show Grade 9", r => r.Refines = sections.Id);
        Verify.That(narrow.Tables[0].Rows.Count == 2, "a kept report can be changed");
        var history = await ListedAsync(TeacherOf("T1"), ReportAudience.Teacher);
        Verify.That(history.Permanent && history.Items.Any(i => i.Id == sections.Id) && await KeptAsync(TeacherOf("T1"), ReportAudience.Teacher, sections.Id) is not null, "the report is kept in the same table and opens again");
        Verify.That(await KeptAsync(TeacherOf("T2"), ReportAudience.Teacher, sections.Id) is null && await KeptAsync(Manager, ReportAudience.School, sections.Id) is null && await KeptAsync(PlatformAdmin, ReportAudience.Admin, sections.Id) is null, "no other teacher, manager or admin opens it");
        await Run(world.Services, async s => { await s.GetRequiredService<OrbitIdentityContext>().Database.ExecuteSqlAsync($"UPDATE dbo.TeachingAssignments SET Status = 'Retired' WHERE SchoolTeacherId = {Id["T1"]} AND SectionId = {Id["9B"]}"); return true; });
        Verify.That(await KeptAsync(TeacherOf("T1"), ReportAudience.Teacher, sections.Id) is null && (await ListedAsync(TeacherOf("T1"), ReportAudience.Teacher)).Items.All(i => i.Id != sections.Id), "after the class is given to somebody else, old reports with it are closed and not listed");
        await Run(world.Services, async s => { await s.GetRequiredService<OrbitIdentityContext>().Database.ExecuteSqlAsync($"UPDATE dbo.TeachingAssignments SET Status = 'Active' WHERE SchoolTeacherId = {Id["T1"]} AND SectionId = {Id["9B"]}"); return true; });
        var english = ReadExcel(ReportExport.Excel(sections));
        Verify.That(english.Sheets.Count > 0 && ReportExport.Word(sections, null).Length > 1000, "the files are made by the same export");
    }

    private static async Task SmartAdminAsync(TestWorld world)
    {
        Verify.Section("AI Reports of the platform admin");
        await Run(world.Services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            for (var i = 0; i < 12; i++) db.Add(new AiUsageRecord { Id = Guid.NewGuid(), UserId = Users[i % 2 == 0 ? "T1" : "a1"], SchoolId = Id["school"], Role = i % 2 == 0 ? "Teacher" : "Student", Task = i < 8 ? "Chat" : "Tutor", Status = i == 0 ? "Timeout" : "Grounded", ElapsedMilliseconds = 2000, At = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            return true;
        });
        Task<SmartEvent> Ask(string text, Action<SmartReportRequest>? set = null) => RoleAsync(smart!, PlatformAdmin, ReportAudience.Admin, text, set);
        static string Keys(SmartReport r) => string.Join(" ", r.Tables.Select(t => t.Id));

        foreach (var (text, expected) in new[]
                 {
                     ("Show the schools on the platform with their activity", "schools academic-activity"), ("Show the user accounts created this month", "accounts"), ("Analyze the subscriptions by plan and status", "subscriptions"),
                     ("Show payments and revenue", "payments"), ("Show the monthly academic activity of the platform", "academic-activity"), ("Show AI usage by service and role", "ai-usage"),
                     ("Compare the platform growth of this month with last month", "platform-growth"), ("Prepare a comprehensive platform report", "schools accounts subscriptions payments academic-activity ai-usage"),
                     ("اعرض المدفوعات والإيرادات", "payments"), ("حلل الاشتراكات حسب الباقة والحالة", "subscriptions"), ("اعرض استخدام الذكاء الاصطناعي حسب الخدمة والدور", "ai-usage"), ("إعداد تقرير شامل عن المنصة", "schools accounts subscriptions payments academic-activity ai-usage")
                 })
            Same($"the words lead to: {text}", (await Ask(text)) is { Report: { } r } e ? Keys(r) : "none", expected);

        var usage = Made(await Ask("Show AI usage by service and role"));
        Same("AI usage by hand: 12 requests of 2 people, 11 answered, 2 seconds each", SmartFacts(usage, "ai-usage:requests", "ai-usage:people", "ai-usage:rate", "ai-usage:seconds"), "ai-usage:requests=12 ai-usage:people=2 ai-usage:rate=91.7 ai-usage:seconds=2");
        Same("by service", SmartRows(usage.Tables[0], "service", "requests", "answered", "people"), "Assistant|8|7|2; AI tutor|4|4|2");
        var accounts = Made(await Ask("Show the user accounts"));
        Same("the same figures as the standard admin report", string.Join(" ", accounts.Facts.Select(f => $"{f.Key["accounts:".Length..]}={Text(f.Value)}")), string.Join(" ", (await AdminAsync("accounts", new())).View.Facts.Select(f => $"{f.Key}={Text(f.Value)}")));
        Verify.That(accounts.Tables[0].Rows.Count <= 50 && accounts.Period.StartsWith("From the beginning", StringComparison.Ordinal), "at most 50 rows are shown, and without dates everything counts");
        var changed = Made(await Ask("Also show subscriptions", r => r.Refines = accounts.Id));
        Same("a change adds a part", string.Join(" ", changed.Tables.Select(t => t.Id).Order()), "accounts subscriptions");
        var one = Made(await Ask("Show the academic activity", r => r.School = Id["school"]));
        Verify.That(one.Filters.Any(f => f.Value == "Figures School"), "one school can be chosen");
        Same("a school that does not exist; words without a measure", $"{(await Ask("Show the academic activity", r => r.School = Guid.NewGuid())).Kind} {(await Ask("What is the weather like?")).Kind}", "Failed NotAvailable");

        var history = await ListedAsync(PlatformAdmin, ReportAudience.Admin);
        Verify.That(!history.Permanent && history.Items.Any(i => i.Id == accounts.Id) && await KeptAsync(PlatformAdmin, ReportAudience.Admin, accounts.Id) is not null, "reports of the platform are kept for a few hours, and the page is told so");
        Verify.That(await KeptAsync(TeacherOf("T1"), ReportAudience.Teacher, accounts.Id) is null && await KeptAsync(Manager, ReportAudience.School, accounts.Id) is null, "nobody else opens them");
        Same("a manager, a teacher and somebody who claims to be an admin get nothing", $"{(await RoleAsync(smart!, Manager, ReportAudience.Admin, "Show the user accounts")).Kind} {(await RoleAsync(smart!, TeacherOf("T1"), ReportAudience.Admin, "Show the user accounts")).Kind} {(await RoleAsync(smart!, new(Users["manager"].ToString(), AiRole.PlatformAdmin), ReportAudience.Admin, "Show the user accounts")).Kind}", "Failed Failed Failed");
        Verify.That(ReportExport.Word(accounts, null).Length > 1000 && ReportExport.Excel(accounts).Length > 1000, "the files are made by the same export");
        foreach (var (controller, role, route) in new[] { (typeof(TeacherSmartReportsController), "Teacher", "teacher/reports/ai"), (typeof(AdminSmartReportsController), "Admin", "admin/reports/ai") })
            Verify.That(controller.GetCustomAttributes<AuthorizeAttribute>(true).Select(a => a.Roles).SequenceEqual([role]) && controller.GetCustomAttribute<RouteAttribute>()!.Template == route && controller.IsDefined(typeof(AutoValidateAntiforgeryTokenAttribute), true) &&
                !controller.GetMethods().Any(m => m.IsDefined(typeof(AllowAnonymousAttribute), true)), $"/{route} is open to the {role} role only and checks the page's token");
    }

    /// <summary>The stand-in model says that it is outside this computer, and its answer is accepted, so everything it was sent can be read here.</summary>
    /// <summary>
    /// The rows that answer the request include a group of one to four, so they stay in ORBIT: no model outside writes the text, no figure and none of the names is sent, the
    /// page still shows every row, and the rules of ORBIT tell the highest and the lowest row with the right figures.
    /// </summary>
    /// <param name="small">Whether a row rests on one to four records. Without such a row the check would prove nothing.</param>
    /// <param name="names">Words of the rows and the school that may not be in anything that was sent.</param>
    private static void StaysInside(string name, SmartReport report, ScriptedModel model, Func<ReportRow, bool> small, params string[] names)
    {
        var (table, text) = (report.Tables[0], All(report.Narrative));
        Verify.That(table.Rows.Any(small), $"{name}: a row of the answer rests on one to four records, so the privacy rule applies");
        Verify.That(model.Readings.Count > 0 && model.Requests.Count == 0 && report.Narrative.Writing == SmartWriting.Private, $"{name}: the model outside may read the request and is never asked for a text about the withheld rows ({model.Readings.Count} readings, {model.Requests.Count} texts, {report.Narrative.Writing})");
        Verify.That(!System.Text.RegularExpressions.Regex.IsMatch(model.Sent, @"(?m)^\W*E\d+:") && !names.Any(model.Sent.Contains), $"{name}: no figure and no name was sent");

        var column = table.Columns.Single(c => c.Key == table.Measure);
        var ranked = table.Rows.Where(r => r.Values[column.Key] is not null).OrderByDescending(r => AsNumber(r.Values[column.Key])).ToList();
        string Shown(ReportRow r) => ReportExport.Text(r.Values[column.Key], column.Kind);
        var told = report.Narrative.Findings.FirstOrDefault(f => f.Text.StartsWith("The highest", StringComparison.Ordinal))?.Text ?? "";
        Verify.That(told.Contains($"is {Shown(ranked[0])}, for {ranked[0].Values["name"]}") && told.Contains($"the lowest is {Shown(ranked[^1])}, for ") && told.Contains($"{ranked[^1].Values["name"]}"), $"{name}: ORBIT itself names the highest and the lowest row with their figures: {told}");
        // The only percentages in the text are those of the page, shares of its rows, and the two limits of the follow-up rule.
        var sum = ranked.Sum(r => AsNumber(r.Values[column.Key])) ?? 0;
        var limits = new FollowUpOptions();
        var known = report.Facts.Where(f => f.Kind == ReportValueKind.Percent).Select(f => ReportExport.Text(f.Value, f.Kind)).Concat(ranked.Select(Shown)).Concat(sum == 0 ? [] : ranked.Select(r => ReportExport.Text(Math.Round(AsNumber(r.Values[column.Key])!.Value * 100 / sum, 1, MidpointRounding.AwayFromZero), ReportValueKind.Percent)))
            .Append($"{limits.SubmissionRateBelow}%").Append($"{limits.LateRateFrom}%").ToHashSet();
        var foreign = System.Text.RegularExpressions.Regex.Matches(text, @"\d+(\.\d+)?%").Select(m => m.Value).Where(p => !known.Contains(p)).ToList();
        Verify.That(foreign.Count == 0, $"{name}: every percentage of the text stands on the page: {string.Join(" ", foreign)}");
    }

    private static async Task SmartOutsideAsync()
    {
        Verify.Section("AI Reports: what a model outside ORBIT gets");
        async Task<(SmartReport Report, ScriptedModel Model)> Outside(AiPrincipal who, ReportAudience audience, string text, bool synthetic = true, bool listed = true, bool whole = false)
        {
            var model = new ScriptedModel(false, local: false);
            await using var provider = AssistantServices(model, more: new()
            {
                ["Orbit:Ai:Providers:HostedAllowed"] = "true", ["Orbit:Ai:Providers:HostedTestUserIds:0"] = listed ? who.UserId : Guid.NewGuid().ToString(), ["Orbit:Reports:Analysis:SyntheticDataOnly"] = synthetic ? "true" : "false",
                ["Orbit:Reports:Analysis:AllReportAccounts"] = whole ? "true" : "false"
            });
            await Run(provider, s => s.GetRequiredService<OrbitIdentityContext>().Set<SavedSmartReport>().ExecuteDeleteAsync());
            return (Made(await RoleAsync(provider, who, audience, text)), model);
        }
        static string Figures(ScriptedModel model) => model.Requests.Count == 0 ? "" : model.Requests[0].Messages[^1].Content;

        foreach (var (who, audience) in new[] { (Manager, ReportAudience.School), (TeacherOf("T1"), ReportAudience.Teacher) })
        {
            var (report, model) = await Outside(who, audience, "Submission rate by section and students with missing assignments");
            var (_, students) = await Outside(who, audience, "Show the five most engaged students of the academic year");
            var sent = Figures(model) + Figures(students);
            Verify.That(report.Tables.Sum(t => t.Rows.Count) > 0 && !new[] { "Student 1", "Ahmad", "أحمد", "Basma", "Figures School", "Grade 9 A" }.Any(sent.Contains), $"{audience}: no row of a student and no name is sent, and the page still shows them");
        }
        var (whole, sum) = await Outside(Manager, ReportAudience.School, "Submission rate by section");
        // 10 A has one student. Until 2026-12-29 the rate of the whole school was sent alone, and a model wrote about sections it could not see.
        StaysInside("School, submission rate by section", whole, sum, r => Equals(r.Values["name"], "Grade 10 A") && Equals(r.Values["rateTotal"], 1), "30.8", "Grade 9 A", "Grade 10 A", "Section 1", "(1/1)", "Figures School");
        Same("the page still shows all sections, by hand", SmartRows(whole.Tables[0], "name", "rate", "rateCount", "rateTotal"), "Grade 9 A|26.3|5|19; Grade 9 B|33.3|2|6; Grade 9 C|-|0|0; Grade 10 A|100|1|1");
        Verify.That(whole.Narrative.Summary.Contains("8 of the 26") && whole.Narrative.Summary.Contains("30.8%"), "the rate of the whole school is told by ORBIT itself");
        var (small, few) = await Outside(TeacherOf("T1"), ReportAudience.Teacher, "Show the five most engaged students of the academic year");
        Verify.That(few.Requests.Count == 0 || !Figures(few).Contains("Student 1"), $"students only: {small.Narrative.Writing}");

        var (platform, admin) = await Outside(PlatformAdmin, ReportAudience.Admin, "Prepare a comprehensive platform report");
        var lines = Figures(admin).Split('\n').Where(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^\W*E\d+")).ToList();
        Verify.That(lines.Count > 0 && platform.Tables.Count == 6 && !lines.Any(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"[:=] ?-?[1-4]\s*$")), $"admin: {lines.Count} figures are sent and none of them counts one to four");
        Verify.That(!new[] { "Figures School", "Ahmad", "@", Users["admin"].ToString() }.Any(admin.Sent.Contains), "admin: no school, person or address is sent");
        if (Environment.GetEnvironmentVariable("ORBIT_SMART_FILES") is { } folder) await File.WriteAllTextAsync(Path.Combine(folder, "admin-sent.txt"), admin.Sent);
        foreach (var (who, audience, text) in new[] { (TeacherOf("T1"), ReportAudience.Teacher, "Submission rate by section"), (PlatformAdmin, ReportAudience.Admin, "Show the user accounts") })
        {
            var (off, none) = await Outside(who, audience, text, synthetic: false);
            Verify.That(off.Narrative.Writing == SmartWriting.Off && none.Requests.Count + none.Readings.Count == 0, $"{audience}: without SyntheticDataOnly nothing is sent outside");
        }
        // The whole database declared invented: every account with AI Reports, none by name. Published assignments count no people, so their rows may leave and a text is asked for.
        foreach (var (who, audience, text) in new[] { (Manager, ReportAudience.School, "Published assignments by section"), (TeacherOf("T1"), ReportAudience.Teacher, "Published assignments by section"), (PlatformAdmin, ReportAudience.Admin, "Show the user accounts") })
        {
            var (_, open) = await Outside(who, audience, text, listed: false, whole: true);
            var (_, closed) = await Outside(who, audience, text, listed: false);
            var (_, real) = await Outside(who, audience, text, synthetic: false, listed: false, whole: true);
            Verify.That(open.Requests.Count > 0 && closed.Requests.Count + closed.Readings.Count + real.Requests.Count + real.Readings.Count == 0, $"{audience}: an account that is not listed uses the model only while the whole database is declared invented");
        }
        // The declaration opens the model and not the privacy rule: the same accounts still send nothing about small groups.
        foreach (var (who, audience, expected) in new[] { (Manager, ReportAudience.School, 4), (TeacherOf("T1"), ReportAudience.Teacher, 2) })
        {
            var (report, open) = await Outside(who, audience, "Submission rate by section", listed: false, whole: true);
            StaysInside($"{audience}, database declared invented", report, open, r => AsNumber(r.Values["lateRateTotal"]) is > 0 and < 5, "Grade 9 A", "Grade 9 B", "Figures School");
            Same($"{audience}: the page shows every section", report.Tables[0].Rows.Count.ToString(), expected.ToString());
        }
        var file = Path.Combine(Path.GetTempPath(), $"orbit-approvals-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(file, """{"testUserIds":[],"syntheticDatabase":"ORBIT_Development"}""");
            string? All(string environment, string database)
            {
                var settings = new Microsoft.Extensions.Configuration.ConfigurationManager();
                (settings["Orbit:Ai:HostedTrial:ApprovalsFile"], settings["Orbit:Ai:HostedTrial:KeyFile"], settings["Orbit:DevelopmentDatabase"], settings["Orbit:Reports:Analysis:AllReportAccounts"]) = (file, "made-up", database, "true");
                Orbit.Web.Ai.HostedTrialSettings.Apply(settings, new TrialHost(environment), _ => "made-up-key");
                return settings["Orbit:Reports:Analysis:AllReportAccounts"];
            }
            Same("the statement counts in Development and for its own database only", $"{All("Development", "ORBIT_Development")} {All("Development", "Another")} {All("Production", "ORBIT_Development")}", "true false false");
        }
        finally { File.Delete(file); }
    }
}
