using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Security;
using Orbit.Web.Data;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis.Smart;
using static TeacherStudioChecks;

/// <summary>AI Reports planned by a model: what it may decide for each role, what stays with the server, and what happens without an answer. Stand-in models only.</summary>
internal static partial class ReportFigureChecks
{
    private static string Plan(string tables = "", string more = "", bool available = true, bool comprehensive = false) =>
        $$"""{"available":{{(available ? "true" : "false")}},"comprehensive":{{(comprehensive ? "true" : "false")}},"tables":[{{tables}}]{{(more == "" ? "" : "," + more)}}}""";
    private static string Rows(string rows, string metric, string order = "None", string only = "All") => $$"""{"rows":"{{rows}}","metrics":["{{metric}}"],"order":"{{order}}","only":"{{only}}"}""";

    private static async Task SmartPlansAsync()
    {
        Verify.Section("AI Reports planned by a model");
        async Task<(SmartEvent Event, ScriptedModel Model)> Ask(AiPrincipal who, ReportAudience audience, string text, string[] plans, bool local = true, Action<ScriptedModel>? set = null)
        {
            var model = new ScriptedModel(false, local);
            foreach (var plan in plans) model.Plans.Enqueue(plan);
            set?.Invoke(model);
            await using var provider = AssistantServices(model, more: local ? null : new()
            {
                ["Orbit:Ai:Providers:HostedAllowed"] = "true", ["Orbit:Ai:Providers:HostedTestUserIds:0"] = who.UserId, ["Orbit:Reports:Analysis:SyntheticDataOnly"] = "true"
            });
            await Run(provider, s => s.GetRequiredService<OrbitIdentityContext>().Set<SavedSmartReport>().ExecuteDeleteAsync());
            return (await RoleAsync(provider, who, audience, text), model);
        }
        var (school, teacher, admin) = (Manager, TeacherOf("T1"), PlatformAdmin);
        static string Shown(SmartEvent e) => e.Report is { } r ? string.Join(" ", r.Tables.Select(t => $"{t.Columns[0].Label}/{t.Measure}")) : $"{e.Kind}";

        // The words alone would show submissions by subject and by section.
        var (planned, _) = await Ask(school, ReportAudience.School, "Tell me about homework", [Plan(Rows("Month", "LateRate"))]);
        Verify.That(planned.Report is { Planned: true, Tables: [{ Measure: "lateRate" }] }, $"the model decides the structure, also when the words would do: {Shown(planned)}");
        var (hidden, sent) = await Ask(school, ReportAudience.School, "Are Basma and the ninth graders of Zorblax falling behind in homework lately?", [Plan(Rows("Section", "Missing", "Highest"), "\"period\":\"LastDays\",\"days\":30,\"compare\":true,\"grades\":[9]")], local: false);
        var asked = sent.Readings.Count == 0 ? "" : sent.Readings[0].Messages[^1].Content;
        Verify.That(!new[] { "Basma", "Zorblax" }.Any(sent.Sent.Contains) && asked.Contains("falling behind in homework"), $"names and unknown words are hidden, the meaning stays: {asked}");
        Verify.That(hidden.Report is { } filtered && filtered.Tables[0].Rows.All(r => $"{r.Values["name"]}".StartsWith("Grade 9", StringComparison.Ordinal)) && filtered.Filters.Any(f => f.Label == "Compared with") && filtered.Limitations.Any(l => l.StartsWith("AI understood", StringComparison.Ordinal)), $"grade, period and comparison come from the plan, and the report says so: {Shown(hidden)} {hidden.Message}");
        var (all, _) = await Ask(school, ReportAudience.School, "Submission rate by section", [Plan(Rows("Section", "SubmissionRate").Replace("}", ",\"top\":0}"))]);
        Verify.That(all.Report!.Tables[0].Rows.Count == 4, $"\"top\": 0 means every row and not one: {all.Report.Tables[0].Rows.Count}");
        var (guessed, _) = await Ask(school, ReportAudience.School, "Submission rate by section", [Plan(Rows("Section", "SubmissionRate"), "\"grades\":[9],\"subjects\":[\"Physics\"]")]);
        Verify.That(guessed.Report!.Tables[0].Rows.Any(r => $"{r.Values["name"]}".StartsWith("Grade 10", StringComparison.Ordinal)), "a grade or subject the request does not name is not used as a filter");

        var (mine, _) = await Ask(teacher, ReportAudience.Teacher, "How is the homework going?", [Plan(Rows("Teacher", "SubmissionRate"))]);
        Verify.That(mine.Report is { } own && own.Tables[0].Rows.All(r => $"{r.Values["name"]}" == "Physics"), $"a plan for all teachers shows a teacher only the own subject: {Shown(mine)}");
        var (barred, unread) = await Ask(teacher, ReportAudience.Teacher, "Compare all schools by submission rate", [Plan(Rows("School", "SubmissionRate"))]);
        Verify.That(barred.Kind == SmartEventKind.NotAvailable && unread.Readings.Count == 0, "a request outside the own classes is refused before a model is asked");

        var (platform, _) = await Ask(admin, ReportAudience.Admin, "Are we earning more than before?", [Plan(more: "\"reports\":[\"payments\",\"subscriptions\"],\"compare\":true")]);
        Same("admin: the ready reports come from the plan, in its order", platform.Report is { } p ? string.Join(" ", p.Tables.Select(t => t.Id)) : $"{platform.Kind} {platform.Message}", "payments subscriptions");
        var (foreign, tried) = await Ask(admin, ReportAudience.Admin, "Show payments and revenue", [Plan(more: "\"reports\":[\"students\"]"), Plan(more: "\"reports\":[\"students\"]")]);
        Verify.That(tried.Readings.Count == 2 && foreign.Report!.Tables.Single().Id == "payments", "a report outside the list of the role is refused twice, then the rules go on");

        foreach (var (what, set) in new (string, Action<ScriptedModel>)[] { ("no usable answer", _ => { }), ("the service is down", m => m.Throw = new AiProviderException(AiErrorKind.Unavailable, "scripted", "down")) })
        {
            var (rules, _) = await Ask(school, ReportAudience.School, "Submission rate by section", [], set: set);
            Verify.That(rules.Report is { Planned: false, Tables: [{ Measure: "rate" }] }, $"{what}: the rules make the report");
        }
        var (nothing, _) = await Ask(school, ReportAudience.School, "How tall are the buildings?", [Plan(available: false)]);
        Same("nothing in ORBIT measures it", nothing.Kind.ToString(), "NotAvailable");
        var (best, none) = await Ask(school, ReportAudience.School, "Show the best students", [Plan(Rows("Student", "AssessmentAverage"))]);
        Verify.That(best.Kind == SmartEventKind.Clarify && none.Readings.Count == 0, "\"best\" without a measure is asked back and not guessed");

        // The answer to a question back must not cost a second reading.
        var twice = new ScriptedModel(false);
        twice.Plans.Enqueue(Plan(Rows("Section", "SubmissionRate"), "\"compare\":true"));
        await using var services = AssistantServices(twice);
        var question = await RoleAsync(services, school, ReportAudience.School, "Did homework get better?");
        var answered = await RoleAsync(services, school, ReportAudience.School, "Did homework get better?", r => r.Answers = new() { ["period"] = "month" });
        Verify.That(question.Clarification?.Key == "period" && answered.Report is { Planned: true } && twice.Readings.Count == 1, $"a comparison without a period is asked back, and the request is read once: {question.Kind} {answered.Kind} {twice.Readings.Count}");
    }
}
