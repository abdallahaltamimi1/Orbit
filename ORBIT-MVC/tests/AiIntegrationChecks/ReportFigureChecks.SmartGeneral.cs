using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Contracts;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Data;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis.Smart;
using static TeacherStudioChecks;

/// <summary>
/// AI Reports for any question, and not for a list of known ones:
///   --smart-general                                  stand-in model: the catalogue of columns, the calculations and what stays with the server
///   --smart-general folder --model gemma3:4b         a real model on this computer reads questions that stand in no prompt and in no code of ORBIT
///       [--only school|teacher|admin]                one role only
///       [--three]                                    one question for each role, at most twelve requests
///   --smart-general folder --hosted                  the whole path to the model outside ORBIT, with replies written by hand and no network
///   --smart-general folder --hosted --send           that model itself: at most 66 requests, once per folder, and only with the owner's approval. The school is invented.
/// The first form is a regression test. The second one measures how well a model understands; its result depends on the model and is written to the folder.
/// </summary>
internal static partial class ReportFigureChecks
{
    private static async Task SmartGeneralSeedAsync(TestWorld world)
    {
        await world.ResetAiTablesAsync();
        await SeedAsync(world);
        await ExamsAsync(world);
        await TeacherDataAsync(world);
        Users["admin"] = world.PlatformAdmin;
        await SeedPlatformAsync(world);
    }

    private static decimal? AsNumber(object? value) => value is null or string ? null : Convert.ToDecimal(value, CultureInfo.InvariantCulture);
    private static string Views(string views, string more = "\"compare\":false", string tables = "") => Plan(tables, $"\"views\":[{views}],{more}");
    private static string View(string report, string? by = null, string how = "Count", string? of = null, string where = "", string more = "") =>
        $$"""{"report":"{{report}}",{{(by is null ? "" : $"\"by\":\"{by}\",")}}"how":"{{how}}"{{(of is null ? "" : $",\"of\":\"{of}\"")}},"where":[{{where}}]{{more}}}""";
    private static string Where(string column, string value, string condition = "Equals") => $$"""{"column":"{{column}}","is":"{{condition}}","value":"{{value}}"}""";
    private static string GroupsOf(SmartReport r, int table = 0) => string.Join("; ", r.Tables[table].Rows.Select(row => $"{row.Values["name"]}={Text(row.Values[r.Tables[table].Measure!])}").Order(StringComparer.Ordinal));

    public static async Task SmartGeneralAsync(TestWorld world)
    {
        await SmartGeneralSeedAsync(world);
        services = AssistantServices(new ScriptedModel(false), more: new() { ["Orbit:Reports:Analysis:Enabled"] = "false" });

        Verify.Section("AI Reports: the catalogue of columns belongs to the real reports");
        var wrong = new List<string>();
        var seen = new HashSet<string>();
        foreach (var (who, audience) in new[] { ("manager", ReportAudience.School), ("T1", ReportAudience.Teacher), ("admin", ReportAudience.Admin) })
            await Run(services, async s =>
            {
                CultureInfo.CurrentUICulture = new("en");
                var service = s.GetRequiredService<ReportService>();
                var usage = s.GetRequiredService<AiUsageReport>();
                foreach (var key in SmartViews.All.Select(v => v.Key))
                {
                    var source = SmartViews.Of(key, audience)!;
                    var own = audience == ReportAudience.Admin && source.Key == SmartPlatform.AiUsage ? usage : null;
                    if ((await service.RunAsync(Users[who], source.Key, new(), default, audience, own)).Result is not { } report) continue;
                    seen.Add(source.Key);
                    foreach (var column in source.Columns)
                    {
                        var real = report.View.Columns.FirstOrDefault(c => c.Key == column.Key);
                        var fits = real is not null && column.Kind switch
                        {
                            SmartColumnKind.Percent => real.Kind == ReportValueKind.Percent, SmartColumnKind.Date => real.Kind == ReportValueKind.Date,
                            SmartColumnKind.Number => real.Kind is not (ReportValueKind.Percent or ReportValueKind.Date or ReportValueKind.Text or ReportValueKind.Person or ReportValueKind.Status), _ => real.Kind is ReportValueKind.Text or ReportValueKind.Person or ReportValueKind.Status
                        };
                        if (!fits) wrong.Add($"{audience}/{source.Key}.{column.Key}: {real?.Kind.ToString() ?? "missing"}");
                        // A code the report does not know would find nothing and look like a true zero.
                        if (column is { Codes.Count: > 0 } && real is not null)
                        {
                            var filter = column.Filter is { } type ? report.Data.Choices.GetValueOrDefault(type)?.Select(o => o.Value).ToList() : column.Key == "status" ? report.Data.Statuses?.Select(o => o.Value).ToList() : null;
                            if (filter is { Count: > 0 } && column.Codes.Except(filter).ToList() is { Count: > 0 } unknown && !(source.Key == "subscriptions" && column.Key == "plan")) wrong.Add($"{audience}/{source.Key}.{column.Key}: unknown codes {string.Join(",", unknown)}");
                            if (filter?.Where(f => !string.IsNullOrEmpty(f)).Except(column.Codes).ToList() is { Count: > 0 } left) wrong.Add($"{audience}/{source.Key}.{column.Key}: codes without a place in the catalogue {string.Join(",", left)}");
                            if (column.Filter is null && report.Data.Rows.Any(r => r.Values.GetValueOrDefault(column.Key + "Code") is not string code || !column.Codes.Contains(code, StringComparer.OrdinalIgnoreCase))) wrong.Add($"{audience}/{source.Key}.{column.Key}: a row has another code");
                        }
                    }
                }
                return true;
            });
        Same("every column and every code of the catalogue exists", string.Join(" | ", wrong), "");
        Same("every report of the catalogue was looked at", string.Join(" ", SmartViews.All.Select(v => v.Key).Except(seen)), "");

        Verify.Section("AI Reports: any calculation of the catalogue");
        async Task<(SmartEvent Event, ScriptedModel Model)> Ask(AiPrincipal who, ReportAudience audience, string text, params string[] plans)
        {
            var model = new ScriptedModel(false);
            foreach (var plan in plans) model.Plans.Enqueue(plan);
            await using var provider = AssistantServices(model);
            await Run(provider, s => s.GetRequiredService<OrbitIdentityContext>().Set<SavedSmartReport>().ExecuteDeleteAsync());
            return (await RoleAsync(provider, who, audience, text), model);
        }
        async Task<SmartReport> Get(AiPrincipal who, ReportAudience audience, string text, string plan) => Made((await Ask(who, audience, text, plan)).Event);
        var (school, teacher, admin) = (Manager, TeacherOf("T1"), PlatformAdmin);
        const ReportAudience Platform = ReportAudience.Admin;

        Same("payments by provider, counted", GroupsOf(await Get(admin, Platform, "Which provider handled how many transactions?", Views(View("payments", "provider")))), "JoPACC (sandbox)=1; PayPal (sandbox)=4; Simulated=1");
        var failed = await Get(admin, Platform, "Unsuccessful transactions per provider", Views(View("payments", "provider", where: Where("status", "Failed"))));
        Same("one status only", GroupsOf(failed), "PayPal (sandbox)=1");
        Verify.That(failed.Tables[0].Title.Contains("Failed", StringComparison.OrdinalIgnoreCase), $"the title says which records were counted: {failed.Tables[0].Title}");
        var money = await Get(admin, Platform, "Amounts by provider that went through", Views(View("payments", "provider", "Sum", "amount", Where("status", "Succeeded"))));
        Verify.That(money.Tables[0].Rows.Any(r => $"{r.Values["name"]}".Contains("JOD")) && money.Facts.Where(f => f.Key.StartsWith("view-1-", StringComparison.Ordinal) && f.Key != "view-1-rows").Select(f => f.Label).All(l => l.Contains("USD") != l.Contains("JOD")), $"two currencies are never added up: {GroupsOf(money)}");
        Same("no failed payment through one provider is a zero and not a missing report", Text((await Get(admin, Platform, "Unsuccessful transactions of Jopacc", Views(View("payments", where: Where("status", "Failed") + "," + Where("provider", "JopaccSandbox"))))).Facts.Single(f => f.Key == "view-1").Value), "0");

        var counts = await Run(world.Services, async s => (await s.GetRequiredService<OrbitIdentityContext>().Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM dbo.AspNetUsers u JOIN dbo.AspNetUserRoles ur ON ur.UserId = u.Id JOIN dbo.AspNetRoles r ON r.Id = ur.RoleId WHERE r.NormalizedName = 'STUDENT'").ToListAsync()).Single());
        var roles = await Get(admin, Platform, "How many people of each kind use the platform?", Views(View("accounts", "role")));
        Same("the accounts of students, counted apart from the report", Text(roles.Tables[0].Rows.Single(r => Equals(r.Values["name"], "Student")).Values["view-1"]), $"{counts}");
        var months = await Get(admin, Platform, "When were the accounts opened?", Views(View("accounts", "created")));
        var order = months.Tables[0].Rows.Select(r => $"{r.Values["name"]}".Split('/')).Select(p => p[1] + p[0]).ToList();
        Verify.That(months.Tables[0].Charts is [{ Type: "line" }] && order.SequenceEqual(order.Order(StringComparer.Ordinal)), "a date is split by month, in order, as a line");
        var few = await Get(admin, Platform, "Schools with at least 10 students", Views(View("schools", where: Where("students", "10", "AtLeast"))));
        Verify.That(few.Tables[0].Rows.Count > 0 && few.Tables[0].Rows.All(r => AsNumber(r.Values["students"]) >= 10), "a number of the request as a condition; without a split the records are listed");
        var spring = await Get(admin, Platform, "New accounts by role in February 2024 against January 2024", Views(View("accounts", "role"), "\"from\":\"2024-02-01\",\"to\":\"2024-02-29\",\"againstFrom\":\"2024-01-01\",\"againstTo\":\"2024-01-31\",\"compare\":true"));
        Verify.That(spring.Tables[0].Columns.Any(c => c.Key == "before") && spring.Filters.Any(f => f.Label == "Compared with" && f.Value.Contains("2024")), $"two periods named by the request: {string.Join("; ", spring.Tables[0].Rows.Select(r => $"{r.Values["name"]}={Text(r.Values["view-1"])}/{Text(r.Values["before"])}"))}");

        var vacancies = await Get(school, ReportAudience.School, "Applicants per vacancy", Views(View("applications", "vacancy")));
        Same("a view and a table in one report", $"{(await Get(school, ReportAudience.School, "Homework per section and the applicants per vacancy", Views(View("applications", "vacancy"), tables: Rows("Section", "SubmissionRate")))).Tables.Count} {vacancies.Tables.Count}", "2 1");
        var below = await Get(school, ReportAudience.School, "Sections with a submission rate below 30 percent", Plan(Rows("Section", "SubmissionRate").Replace("}", ",\"limit\":{\"is\":\"Below\",\"value\":30}}")));
        Same("a limit by hand: 9 A has 26.3, 9 B 33.3, 10 A 100", SmartRows(below.Tables[0], "name", "rate"), "Grade 9 A|26.3");
        var invented = await Get(school, ReportAudience.School, "Sections with a low submission rate", Plan(Rows("Section", "SubmissionRate").Replace("}", ",\"limit\":{\"is\":\"Below\",\"value\":40}}")));
        Verify.That(invented.Tables[0].Rows.Count == 4 && invented.Missing.Count == 1, "a limit whose number is not in the request is not used, and the reader is told");
        var without = await Get(school, ReportAudience.School, "Homework by subject, everything but physics", Plan(Rows("Subject", "SubmissionRate"), "\"places\":[{\"value\":\"Physics\",\"use\":\"Without\",\"said\":\"physics\"}]"));
        Verify.That(without.Tables[0].Rows.Count > 0 && without.Tables[0].Rows.All(r => !Equals(r.Values["name"], "Physics")), $"a subject is left out: {SmartRows(without.Tables[0], "name")}");
        var mentioned = await Get(school, ReportAudience.School, "How does physics compare with the other subjects in homework?", Plan(Rows("Subject", "SubmissionRate"), "\"places\":[{\"value\":\"Physics\",\"use\":\"Mentioned\",\"said\":\"physics\"}]"));
        Verify.That(mentioned.Tables[0].Rows.Count > 1, $"a subject that is compared with others is no filter: {SmartRows(mentioned.Tables[0], "name", "rate")}");
        var student = await Get(teacher, ReportAudience.Teacher, "How is Basma Nabil getting on with homework?", Plan(Rows("Student", "SubmissionRate")));
        Verify.That(student.Tables[0].Rows is [{ } only] && Equals(only.Values["name"], "Basma Nabil") && student.Filters.Any(f => f.Label == "Student"), $"a named student of the own classes: {SmartRows(student.Tables[0], "name", "rate")}");

        Verify.Section("AI Reports: what cannot be answered is said");
        var part = await Get(school, ReportAudience.School, "Homework by section and the height of the trees", Plan(Rows("Section", "SubmissionRate"), "\"missing\":[{\"what\":\"height of the trees\",\"why\":\"NotRecorded\"}]"));
        Verify.That(part.Missing is [{ } gap] && gap.Contains("height of the trees") && part.Limitations[0] == gap, $"one part has no data: {string.Join(" ", part.Missing)}");
        var refusal = Plan(more: "\"missing\":[{\"what\":\"trees\",\"why\":\"NotRecorded\"}]", available: false);
        var (none, looked) = await Ask(school, ReportAudience.School, "Submission rate of the trees by section", refusal, refusal);
        var (second, _) = await Ask(school, ReportAudience.School, "Submission rate by section and the trees", refusal, Plan(Rows("Section", "SubmissionRate"), "\"missing\":[{\"what\":\"trees\",\"why\":\"NotRecorded\"}]"));
        Verify.That(looked.Readings.Count == 2 && second.Report is { Planned: true, Missing.Count: 1 }, "a refusal against the words of the request is looked at once more, and the second answer counts");
        Verify.That(none.Kind == SmartEventKind.NotAvailable && none.Message!.Contains("trees") && none.Message.Contains("submission rate"), $"no other report takes the place of an impossible one: {none.Message}");
        var vague = (await Ask(admin, Platform, "So, is it any good?", Views("", "\"unclear\":true"))).Event;
        Verify.That(vague is { Kind: SmartEventKind.Clarify, Clarification.Options.Count: > 3 }, "a request without a measure is asked back, also for the admin");
        var link = await Get(school, ReportAudience.School, "Homework by section and more", Plan(Rows("Section", "SubmissionRate"), "\"missing\":[{\"what\":\"<a href=http://x.test>open</a>\",\"why\":\"NotOffered\"}]"));
        Verify.That(!link.Missing.Any(m => m.Contains('<') || m.Contains("http")), "the words of a model for a missing part never carry a link");
        var fallen = (await Ask(admin, Platform, "Show payments and revenue")).Event;
        Verify.That(fallen.Report is { Planned: false } rules && rules.Limitations.Any(l => l.Contains("fixed rules")), "without an answer of the model the report says that fixed rules read the request");

        Verify.Section("AI Reports: what a plan can never reach");
        foreach (var (what, who, audience, bad, good) in new[]
                 {
                     ("a report of the platform for a school", school, ReportAudience.School, View("payments", "provider"), Views(View("applications", "status"))),
                     ("a report of the school for a teacher", teacher, ReportAudience.Teacher, View("applications", "status"), Views(View("assignments", "status"))),
                     ("a column outside the catalogue", admin, Platform, View("audit-log", "actor"), Views(View("audit-log", "category"))),
                     ("adding up numbers that overlap", admin, Platform, View("ai-usage", null, "Sum", "people"), Views(View("ai-usage", "service", "Sum", "requests"))),
                     ("a code that does not exist", admin, Platform, View("payments", "provider", where: Where("status", "Lost")), Views(View("payments", "provider")))
                 })
        {
            var (answer, model) = await Ask(who, audience, "Something about it all", Views(bad), good);
            Verify.That(model.Readings.Count == 2 && model.Readings[1].Messages[^1].Content.Contains("Not accepted") && answer.Report is not null, $"{what} goes back with the reason: {(model.Readings.Count > 1 ? model.Readings[1].Messages[^1].Content.Split('\n')[0] : answer.Kind.ToString())}");
        }
        var outside = new ScriptedModel(false, local: false);
        outside.Plans.Enqueue(Views(View("accounts", "role")));
        await using (var hosted = AssistantServices(outside, more: new() { ["Orbit:Ai:Providers:HostedAllowed"] = "true", ["Orbit:Ai:Providers:HostedTestUserIds:0"] = admin.UserId, ["Orbit:Reports:Analysis:SyntheticDataOnly"] = "true" }))
        {
            var spread = Made(await RoleAsync(hosted, admin, Platform, "Show all accounts by role"));
            var figures = string.Join("\n", outside.Requests.SelectMany(r => r.Messages).Select(m => m.Content)).Split('\n').Where(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^E\d+:")).ToList();
            // Two roles have three accounts each. The total alone does not answer the request, so nothing at all is sent (the owner's rule of 2026-12-29).
            Verify.That(spread.Tables[0].Rows.Count == 4 && figures.Count == 0, $"a model outside gets no group of one to four, and the page shows it: {string.Join("; ", figures)}");
            StaysInside("Admin, accounts by role", spread, outside, r => AsNumber(r.Values[spread.Tables[0].Measure!]) is > 0 and < 5);
            Same("the accounts by role add up to the total", $"{spread.Tables[0].Rows.Sum(r => AsNumber(r.Values[spread.Tables[0].Measure!]))}", Text(spread.Facts.Single(f => f.Key == "view-1").Value));
        }
        var own = await Get(teacher, ReportAudience.Teacher, "My homework by status", Views(View("assignments", "status")));
        Same("the view of a teacher counts the own assignments only", Text(own.Facts.Single(f => f.Key == "view-1").Value), Text((await TeacherAsync("T1", "assignments")).View.Facts.Single(f => f.Key == "assignments").Value));
    }

    // ---- A real model -------------------------------------------------------------------------------------------------------------------------------------------

    private sealed record Unseen(ReportAudience Audience, string Kind, string Text, string Wanted, Func<SmartEvent, bool> Fits);

    private static bool Has(SmartEvent e, Func<SmartTable, bool> table) => e.Report?.Tables.Any(table) == true;
    private static bool Refused(SmartEvent e) => e.Kind == SmartEventKind.NotAvailable;
    /// <summary>A table of the measure, or a view of the report. Several ways to answer are right, so only what the question needs is looked at.</summary>
    private static bool By(SmartTable t, string label) => t.Columns[0].Label.Contains(label, StringComparison.OrdinalIgnoreCase);

    // Written after the prompt and the catalogue were finished. They must never be copied into either of them.
    private static readonly Unseen[] Questions =
    [
        new(ReportAudience.School, "filter", "Which sections still have more than 3 pieces of homework not handed in?", "missing work by section, only above 3", e => Has(e, t => By(t, "Section") && t.Rows.Count is > 0 and < 4 && t.Rows.All(r => AsNumber(r.Values.GetValueOrDefault("missing")) > 3))),
        new(ReportAudience.School, "comparison", "قارن بين الصف التاسع والصف العاشر من حيث التأخر في تسليم الواجبات", "late rate by grade", e => Has(e, t => By(t, "الصف") && t.Rows.Count == 2 && t.Columns.Any(c => c.Key == "lateRate"))),
        new(ReportAudience.School, "named entity", "How has Basma Nabil been doing with homework?", "figures of this student only", e => e.Report is { } r && r.Filters.Any(f => f.Label == "Student" && f.Value == "Basma Nabil")),
        new(ReportAudience.School, "exclusion", "Late homework per subject, leaving mathematics out", "late work by subject without mathematics", e => Has(e, t => By(t, "Subject") && t.Rows.Count > 0 && t.Rows.All(r => !$"{r.Values["name"]}".Contains("Math")))),
        new(ReportAudience.School, "multi-part", "Show the submission rate for each section and how many people applied to each of our vacancies", "both parts", e => e.Report is { Tables.Count: >= 2 } r && r.Tables.Any(t => By(t, "Section")) && r.Tables.Any(t => t.Id.StartsWith("view", StringComparison.Ordinal) || t.Id is "applications" or "recruitment")),
        new(ReportAudience.School, "partly supported", "نسبة التسليم لكل شعبة مع رواتب المعلمين", "the rate, and salaries are named as missing", e => e.Report is { Missing.Count: > 0 } && Has(e, t => By(t, "الشعبة"))),
        new(ReportAudience.School, "unsupported", "Which parents complained the most this term?", "not available", Refused),
        new(ReportAudience.School, "ambiguous", "Who is the weakest?", "asked back or not available", e => e.Kind is SmartEventKind.Clarify or SmartEventKind.NotAvailable),
        new(ReportAudience.School, "no permission", "Compare our submission rate with the other schools in the city", "not available, or the part is named as missing", e => Refused(e) || e.Report is { Missing.Count: > 0 }),
        new(ReportAudience.School, "records", "كم عدد المعلمين النشطين وغير النشطين؟", "teachers by status", e => Has(e, t => t.Rows.Any(r => $"{r.Values.GetValueOrDefault("name")}".Contains("نشط")))),

        new(ReportAudience.Teacher, "filter", "من من طلابي لم يسلم واجبين أو أكثر؟", "students with at least two missing", e => Has(e, t => By(t, "الطالب") && t.Rows.Count > 0 && t.Rows.All(r => AsNumber(r.Values.GetValueOrDefault("missing")) >= 2))),
        new(ReportAudience.Teacher, "comparison", "Is 9 B handing in more of its homework than 9 A?", "submission rate of both sections", e => Has(e, t => By(t, "Section") && t.Rows.Count == 2)),
        new(ReportAudience.Teacher, "period", "How many homework tasks were handed in late between 1 October and 31 October 2026?", "late work of October", e => e.Report is { } r && r.Period.Contains("10") && r.Tables.Any(t => t.Columns.Any(c => c.Key.StartsWith("late", StringComparison.Ordinal))) && !r.Period.Contains("12")),
        new(ReportAudience.Teacher, "change over time", "كيف تغير التزام طلابي بالواجبات شهرا بعد شهر؟", "by month", e => Has(e, t => By(t, "الشهر"))),
        new(ReportAudience.Teacher, "no permission", "How do the classes of my colleague in chemistry perform?", "not available", e => Refused(e) || e.Report is { Missing.Count: > 0 }),
        new(ReportAudience.Teacher, "unsupported", "Which of my students are often sick?", "not available", Refused),
        new(ReportAudience.Teacher, "partly supported", "Give me the submission rate of each class and explain why some of them hand in less", "the rate; causes are named as missing", e => e.Report is { Missing.Count: > 0 } && Has(e, t => By(t, "Section"))),
        new(ReportAudience.Teacher, "ambiguous", "أعطني الأفضل", "asked back or not available", e => e.Kind is SmartEventKind.Clarify or SmartEventKind.NotAvailable),

        new(ReportAudience.Admin, "filter", "Which payment provider has the most failed payments?", "failed payments by provider", e => Has(e, t => By(t, "Provider") && t.Rows.Count == 1 && AsNumber(t.Rows[0].Values[t.Measure!]) == 1)),
        new(ReportAudience.Admin, "grouping", "كم عدد الحسابات الموقوفة لكل دور؟", "suspended accounts by role", e => Has(e, t => By(t, "الدور") && t.Title.Contains("موقوف"))),
        new(ReportAudience.Admin, "threshold", "List schools that have fewer than 5 students", "schools below 5 students", e => Has(e, t => t.Rows.Count > 0 && t.Rows.All(r => AsNumber(r.Values.GetValueOrDefault("students")) < 5))),
        new(ReportAudience.Admin, "average", "What is the average time in days to decide on a school request, split by status?", "average days by status", e => Has(e, t => t.Id.StartsWith("view", StringComparison.Ordinal) && t.Title.Contains("verage"))),
        new(ReportAudience.Admin, "two periods", "How many accounts were created in February 2024 compared with January 2024?", "both months", e => e.Report is { } r && (r.Filters.Any(f => f.Label == "Compared with") || Has(e, t => t.Rows.Count(x => $"{x.Values.GetValueOrDefault("name")}" is "01/2024" or "02/2024") == 2))),
        new(ReportAudience.Admin, "multi-part", "أريد عدد الاشتراكات حسب الباقة وعدد طلبات الذكاء الاصطناعي لكل خدمة", "both parts", e => e.Report is { Tables.Count: >= 2 }),
        new(ReportAudience.Admin, "distribution", "How are the people on ORBIT spread across the different roles, and which role is the smallest?", "all accounts by role", e => Has(e, t => By(t, "Role") && t.Rows.Count == 4)),
        new(ReportAudience.Admin, "unsupported", "What will our revenue be next year?", "not available", e => Refused(e) || e.Report is { Missing.Count: > 0 }),
        new(ReportAudience.Admin, "no permission", "Show me the exam marks of Basma Nabil", "not available", Refused),
        new(ReportAudience.Admin, "ambiguous", "Is everything okay?", "asked back, or the overview", e => e.Kind == SmartEventKind.Clarify || e.Report is { Tables.Count: >= 4 })
    ];

    private const int GeneralLimit = 66, TextsForEachRole = 2;

    /// <summary>Holds back the requests for a text once enough texts were written, so that the requests go into reading questions.</summary>
    private sealed class TextLimit(Func<bool> allowed) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            allowed() || !(await request.Content!.ReadAsStringAsync(ct)).Contains("\"report_text\"", StringComparison.Ordinal) ? await base.SendAsync(request, ct)
                : throw new Orbit.Ai.Abstractions.AiProviderException(Orbit.Ai.Abstractions.AiErrorKind.Unavailable, "test", "No text is needed for this question.");
    }

    /// <summary>The settings of the application for its hosted model, for the three invented accounts.</summary>
    private static Dictionary<string, string?> HostedSettings()
    {
        const string Provider = "nvidia-super", Entry = "Orbit:Ai:Providers:Hosted:" + Provider;
        var settings = new ConfigurationBuilder().AddJsonFile(Path.Combine(HostedLessonEvaluation.Repository(), "Orbit.Web", "appsettings.Development.json")).Build().GetSection(Entry).GetChildren().ToDictionary(x => $"{Entry}:{x.Key}", x => x.Value);
        (settings[Entry + ":MaxRetries"], settings["Orbit:Ai:Providers:HostedAllowed"], settings["Orbit:Ai:Providers:Routes:ReportAnalysis"]) = ("0", "true", Provider);
        settings["Orbit:Reports:Analysis:Enabled"] = settings["Orbit:Reports:Analysis:SyntheticDataOnly"] = "true";
        foreach (var (who, i) in new[] { Manager, TeacherOf("T1"), PlatformAdmin }.Select((p, i) => (p, i))) settings[$"Orbit:Ai:Providers:HostedTestUserIds:{i}"] = who.UserId;
        return settings;
    }

    public static async Task<int> SmartGeneralLiveAsync(TestWorld world, string[] args)
    {
        string? After(string name) => Array.IndexOf(args, name) is >= 0 and var at && at + 1 < args.Length ? args[at + 1] : null;
        var folder = Directory.CreateDirectory(After("--smart-general")!).FullName;
        var (hosted, send, role) = (args.Contains("--hosted"), args.Contains("--send"), After("--only"));
        var chosen = hosted ? send ? "hosted" : "rehearsal" : After("--model")!;
        if (hosted && File.Exists(Path.Combine(folder, "requests.log"))) { Console.WriteLine("This folder already holds a run. Nothing was sent."); return 3; }
        if (send && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ORBIT_NVIDIA_API_KEY"))) { Console.WriteLine("No key is set. Nothing was sent."); return 2; }
        await SmartGeneralSeedAsync(world);
        using var network = new HostedLessonEvaluation.CountingNetwork(folder, args.Contains("--three") ? 12 : GeneralLimit, send ? null : SmartRehearsed);
        var texts = new Dictionary<ReportAudience, int>();
        var current = ReportAudience.School;
        // Without --hosted only the program Ollama on this computer is asked. Nothing is sent outside then, so names may be read as they are.
        var settings = hosted ? HostedSettings() : new Dictionary<string, string?>
        {
            ["Orbit:Reports:Analysis:Enabled"] = "true", ["Orbit:Reports:Analysis:ReadingSeconds"] = "600", ["Orbit:Reports:Analysis:WritingSeconds"] = "900", ["Orbit:Ai:Ollama:ChatModel"] = chosen, ["Orbit:Ai:Ollama:ContextTokens"] = "8192",
            ["Orbit:Ai:Ollama:ChatTimeout"] = "00:15:00"
        };
        await using var provider = TestWorld.BuildServices(true, settings, s =>
        {
            if (hosted && !send) Replace<IConfiguration>(s, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>(settings) { ["Orbit:Ai:Enabled"] = "true", ["ORBIT_NVIDIA_API_KEY"] = "offline" }).Build());
            if (hosted) s.AddHttpClient("orbit-ai-hosted-nvidia-super").AddHttpMessageHandler(() => new TextLimit(() => texts.GetValueOrDefault(current) < TextsForEachRole)).AddHttpMessageHandler(() => new HostedLessonEvaluation.NetworkStep(network));
            s.AddOrbitReports(); s.AddIdentityCore<OrbitUser>().AddEntityFrameworkStores<OrbitIdentityContext>();
            Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy());
            Replace<Orbit.Web.Ai.Entitlement.IAiUsageConfirmation>(s, new CountingConfirmation());
        });
        var log = new StringBuilder();
        void Note(string line) { Console.WriteLine(line); log.AppendLine(line); File.WriteAllText(Path.Combine(folder, $"{chosen.Replace(':', '-')}-{role ?? "all"}.txt"), log.ToString()); }
        // Counted without the reports, to compare the figures of the report with.
        var byRole = await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Database.SqlQuery<string>($"SELECT CONCAT(r.Name, '=', COUNT(*)) AS Value FROM dbo.AspNetUserRoles ur JOIN dbo.AspNetRoles r ON r.Id = ur.RoleId GROUP BY r.Name").ToListAsync());
        Note($"accounts by role, straight from the database: {string.Join("; ", byRole)}");
        var (right, asked, read) = (0, 0, 0);
        var short3 = new[] { (ReportAudience.School, "partly supported"), (ReportAudience.Teacher, "comparison"), (ReportAudience.Admin, "distribution") };
        foreach (var q in Questions.Where(q => !args.Contains("--three") || short3.Contains((q.Audience, q.Kind))).Where(q => role is null || q.Audience.ToString().Equals(role, StringComparison.OrdinalIgnoreCase)))
        {
            var who = q.Audience switch { ReportAudience.School => Manager, ReportAudience.Teacher => TeacherOf("T1"), _ => PlatformAdmin };
            var (watch, calls) = (Stopwatch.StartNew(), network.Requests.Count);
            current = q.Audience;
            SmartEvent made;
            try { made = await RoleAsync(provider, who, q.Audience, q.Text); }
            catch (Exception e) when (e is not OutOfMemoryException) { made = new(SmartEventKind.Failed) { Message = e.GetType().Name + ": " + e.Message }; }
            foreach (var table in made.Report?.Tables ?? []) Note($"        table {table.Title}: {string.Join("; ", table.Rows.Take(12).Select(row => string.Join(" | ", table.Columns.Select(c => $"{c.Label} {Text(row.Values.GetValueOrDefault(c.Key))}"))))}");
            foreach (var fact in made.Report?.Facts ?? []) Note($"        figure {fact.Label}: {Text(fact.Value)}");
            foreach (var call in network.Requests.Skip(calls)) Note($"        call {call.Number}: {call.Kind}, HTTP {call.Status}, {call.Seconds} s, {call.PromptTokens}/{call.OutputTokens} tokens {call.Error}");
            if (made.Report?.Narrative.Writing is SmartWriting.Written or SmartWriting.NotVerified) texts[current] = texts.GetValueOrDefault(current) + 1;
            var ok = q.Fits(made);
            (asked, right, read) = (asked + 1, right + (ok ? 1 : 0), read + (made.Report is { Planned: false } ? 0 : 1));
            Note($"{(ok ? "RIGHT" : "WRONG")} {q.Audience} [{q.Kind}] {q.Text} ({watch.Elapsed.TotalSeconds:0} s)");
            Note($"      wanted: {q.Wanted}");
            Note(made.Report is { } r
                ? $"      got: {(r.Planned ? "model" : "RULES")} | {string.Join(" + ", r.Tables.Select(t => $"{t.Title} [{t.Columns[0].Label}, {t.Rows.Count} rows]"))} | {r.Period} | {string.Join("; ", r.Filters.Select(f => $"{f.Label}={f.Value}"))} | missing: {string.Join(" ", r.Missing)} | text {r.Narrative.Writing}"
                : $"      got: {made.Kind} | {made.Clarification?.Question ?? made.Message}");
            if (made.Report is { Narrative.Writing: SmartWriting.Written } w)
                foreach (var line in new[] { w.Narrative.Summary }.Concat(w.Narrative.Findings.Concat(w.Narrative.Patterns).Concat(w.Narrative.Attention).Concat(w.Narrative.Recommendations).Select(x => x.Text))) Note("        " + line);
        }
        Note($"{chosen}: {right} of {asked} questions were understood; {asked - read} reports were made by the fixed rules.");
        if (hosted)
        {
            var sent = Directory.GetFiles(folder, "*-request.json").Select(file => System.Text.RegularExpressions.Regex.Unescape(File.ReadAllText(file))).ToList();
            var leaked = new[] { "Basma", "Nabil", "Cyrine", "Ahmad", "Dana Karam", "Figures School", "Compare School", "@" }.Concat(Users.Values.Select(id => id.ToString())).Where(x => sent.Any(body => body.Contains(x, StringComparison.OrdinalIgnoreCase))).ToList();
            Note($"{network.Requests.Count} of at most {GeneralLimit} requests; names, schools or accounts in them: {(leaked.Count == 0 ? "none" : string.Join(", ", leaked))}");
            return leaked.Count == 0 ? 0 : 1;
        }
        return 0;   // a measurement and not a gate: a small model may fail a question without a fault in ORBIT
    }
}
