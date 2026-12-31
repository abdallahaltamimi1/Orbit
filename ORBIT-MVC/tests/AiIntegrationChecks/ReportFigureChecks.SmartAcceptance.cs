using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Security;
using Orbit.Web.Data;
using Orbit.Web.Documents;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis;
using Orbit.Web.Reports.Analysis.Smart;
using static TeacherStudioChecks;

/// <summary>
/// The questions of the acceptance test of AI Reports that went wrong, the three admin questions, and requests nobody prepared for (--smart-acceptance).
/// The model is a stand-in: its answers are written here, also the wrong ones it gave in the real test. So this proves what the server does with an answer, and not
/// how well a real model understands a request. The school is the invented one of <see cref="FindingsSeedAsync"/>.
/// </summary>
internal static partial class ReportFigureChecks
{
    public static async Task SmartAcceptanceAsync(TestWorld world)
    {
        await SmartGeneralSeedAsync(world);
        services = AssistantServices(new ScriptedModel(false), more: new() { ["Orbit:Reports:Analysis:Enabled"] = "false" });
        await FindingsSeedAsync();
        async Task<(SmartEvent Event, ScriptedModel Model)> Ask(AiPrincipal who, ReportAudience audience, string text, string plan = "", string[]? texts = null)
        {
            var model = new ScriptedModel(false, local: false);
            if (plan.Length > 0) model.Plans.Enqueue(plan);
            foreach (var written in texts ?? []) model.Script.Enqueue(("", written));
            await using var hosted = AssistantServices(model, more: new() { ["Orbit:Ai:Providers:HostedAllowed"] = "true", ["Orbit:Ai:Providers:HostedTestUserIds:0"] = who.UserId, ["Orbit:Reports:Analysis:SyntheticDataOnly"] = "true" });
            await Run(hosted, s => s.GetRequiredService<OrbitIdentityContext>().Set<SavedSmartReport>().ExecuteDeleteAsync());
            return (await RoleAsync(hosted, who, audience, text), model);
        }
        static string Story(SmartReport r) => string.Join("\n", r.Narrative.Findings.Concat(r.Narrative.Attention).Concat(r.Narrative.Recommendations).Select(s => s.Text).Prepend(r.Narrative.Summary));
        static string Gap(string what, string why, string more = "") => $$"""{"what":"{{what}}","why":"{{why}}"{{more}}}""";
        static string Gaps(params string[] gaps) => $"\"missing\":[{string.Join(",", gaps)}]";
        static string Table(string rows, string metrics, string more = "") => $$"""{"rows":"{{rows}}","metrics":[{{string.Join(",", metrics.Split(' ').Select(m => $"\"{m}\""))}}],"order":"None","only":"All"{{more}}}""";
        static void Show(string name, SmartReport r) => Console.WriteLine($"--- {name}: {r.Title} | {r.Period} | {string.Join(" ", r.Filters.Select(f => f.Label + "=" + f.Value))} | {r.Narrative.Writing}\n{Story(r)}\nnotices: {string.Join(" | ", r.Missing)}\nlimits: {string.Join(" | ", r.Limitations)}\n"
            + string.Join("\n", r.Tables.Select(t => $"[{t.Title}] {string.Join(",", t.Columns.Select(x => x.Label))}\n" + string.Join("\n", t.Rows.Select(row => "  " + string.Join(" ; ", t.Columns.Select(x => ReportExport.Text(row.Values.GetValueOrDefault(x.Key), x.Kind))))))));
        var (school, admin, five, six) = (Manager, PlatformAdmin, TeacherOf("T5"), TeacherOf("T6"));
        const ReportAudience Teacher = ReportAudience.Teacher, School = ReportAudience.School, Admin = ReportAudience.Admin;

        Verify.Section("Acceptance: the teacher's three questions");
        const string T1 = "كم عدد التسليمات الناقصة في كل واجب من واجباتي، وأي واجب يحتاج متابعة عاجلة؟";
        foreach (var plan in new[] { Plan(Rows("Assignment", "Missing", "Highest", "Missing") + "," + Rows("Assignment", "Missing", "Highest", "FollowUp")), Plan(Rows("Assignment", "Missing", "Highest")), "" })
        {
            var (e, model) = await Ask(five, Teacher, T1, plan);
            var r = Made(e);
            Show("T1", r);
            Same("one table of assignments, by hand", $"{r.Tables.Count}: {SmartRows(r.Tables[0], "name", "missing").Replace("; Puzzle|-", "")}", "1: Units|4; Patterns|3");
            Verify.That(Story(r).Contains("Units") && r.Missing.Count == 0, "the most urgent assignment is named and nothing is called impossible");
            Verify.That(!r.Limitations.Any(l => l.Contains("عاجلة") || l.Contains("وأي")), "ordinary words are no names");
            Verify.That(model.Requests.Count == 0, "no figure of a class of four leaves ORBIT");
        }

        var t2 = Made((await Ask(five, Teacher, "What is the average assignment evaluation in each of my classes, and is there enough evidence to rely on it?", Plan(Rows("Section", "Evaluation"), Gaps(Gap("enough evidence", "NotOffered"))))).Event);
        Show("T2", t2);
        Verify.That(t2.Missing.Count == 0 && Story(t2).Contains("not enough evidence") && Story(t2).Contains("1 submission waits"), "the evidence is answered: nothing released, and one submission waits");
        Verify.That(!t2.Narrative.Recommendations.Any(a => a.Text.Contains("5 A") && (a.Text.Contains("nroll") || a.Text.Contains("ublish an"))), "a class with students and assignments is not told to get some");
        Verify.That(t2.Narrative.Recommendations.Any(a => a.Text.Contains("5 A") && a.Text.Contains("release")), "the advice fits what is missing");

        const string T3 = "For each of my assignments show the submission rate, missing submissions and late rate together, rank them from worst to best, and compare December with November.";
        foreach (var more in new[] { "\"comparing\":\"Periods\"", "\"comparing\":\"Periods\",\"from\":\"2026-12-01\",\"to\":\"2026-12-31\",\"againstFrom\":\"2026-11-01\",\"againstTo\":\"2026-11-30\"", "\"compare\":true,\"from\":\"2026-11-01\",\"to\":\"2026-11-30\",\"againstFrom\":\"2026-12-01\",\"againstTo\":\"2026-12-31\"" })
        {
            var t3 = Made((await Ask(five, Teacher, T3, Plan("""{"rows":"Assignment","metrics":["SubmissionRate","Missing","LateRate"],"order":"Lowest","only":"All"}""", more))).Event);
            Show("T3", t3);
            Verify.That(Story(t3).Contains("December 2026 and compares it with 1 to 30 November 2026"), "December against November, in the order of the calendar");
            Verify.That(t3.Tables.Count == 1 && new[] { "rate", "missing", "lateRate" }.All(k => t3.Tables[0].Columns.Any(x => x.Key == k)), "the three figures stand in one table");
            Same("worst first", string.Join(" ", t3.Tables[0].Rows.Select(x => x.Values["name"])), "Units Patterns Puzzle");
        }

        Verify.Section("Acceptance: the school's three questions");
        const string S1 = "رتّب صفوف المدرسة حسب عدد التسليمات الناقصة وبيّن نصيب كل صف من المجموع.";
        foreach (var plan in new[] { Plan(Rows("Section", "Missing", "Highest"), Gaps(Gap("نصيب كل صف", "NotOffered"))), Plan(Rows("Section", "Missing", "Highest").Replace("}", ",\"share\":true}")), "" })
        {
            var s1 = Made((await Ask(school, School, S1, plan)).Event);
            Show("S1", s1);
            var rows = s1.Tables[0].Rows.Where(x => x.Values["missing"] is not null).ToList();   // a class without data has no share
            Verify.That(s1.Missing.Count == 0 && s1.Tables[0].Columns.Any(x => x.Key == "share"), "the share is a column and not a refusal");
            var sum = rows.Sum(x => AsNumber(x.Values["missing"]));
            Verify.That(rows.All(x => AsNumber(x.Values["share"]) == Math.Round(AsNumber(x.Values["missing"])!.Value * 100 / sum!.Value, 1, MidpointRounding.AwayFromZero)), $"each share is count / total ({sum})");
            Verify.That(Story(s1).Contains("النصيب من المجموع"), "the text says the shares");
        }

        const string S2 = "Which teachers published the most assignments this academic year, and which assignments received no submissions at all?";
        var none = Table("Assignment", "SubmissionRate", ",\"limit\":{\"is\":\"AtMost\",\"value\":0}");
        const string Wrong = """{"summary":{"text":"{{E1}} published {{E1}} assignments.","evidence":["E1"]},"findings":[{"text":"No figures are given for which assignments received no submissions at all.","evidence":["E1"]}],"patterns":[],"attention":[],"recommendations":[{"text":"Ask teachers to report which assignments received no submissions.","evidence":["E1"]}]}""";
        var (s2e, s2m) = await Ask(school, School, S2, Plan(Rows("Teacher", "Assignments", "Highest") + "," + none), [Wrong, Wrong]);
        var s2 = Made(s2e);
        Show("S2", s2);
        Verify.That(s2.Tables.Count == 2 && s2.Tables[1].Rows.All(x => AsNumber(x.Values["rate"]) == 0) && s2.Tables[1].Rows.Any(x => Equals(x.Values["name"], "Units")), "both parts have a table");
        Verify.That(s2m.Requests.Count == 0 && s2.Narrative.Writing == SmartWriting.Private, "the answer may not leave ORBIT, so no model outside writes about it");
        Verify.That(Story(s2).Contains("Units") && !Story(s2).Contains("No figures are given") && !Story(s2).Contains("Ask teachers to report"), "the text answers the second part itself");

        const string S3 = "Compare Grade 5 A and Grade 6 B on submission rate, average assignment evaluation and active student rate, rank them, and also show how their attendance differs.";
        foreach (var more in new[] { "\"comparing\":\"Rows\"," + Gaps(Gap("attendance", "NotRecorded")), "\"compare\":true" })
        {
            var (e, _) = await Ask(school, School, S3, Plan(Table("Section", "SubmissionRate Evaluation ActiveRate"), more));
            Verify.That(e.Kind != SmartEventKind.Clarify, $"two sections are no two periods: {e.Clarification?.Question}");
            var s3 = Made(e);
            Show("S3", s3);
            Same("the two sections only", SmartRows(s3.Tables[0], "name", "rate", "activeRate"), "Grade 5 A|12.5|25; Grade 6 B|50|50");
            Verify.That(s3.Missing.Count == 1 && s3.Missing[0].Contains("attendance") && s3.Missing[0].Contains("does not record"), $"attendance is not recorded: {string.Join(" ", s3.Missing)}");
            Verify.That(Story(s3).Contains("12.5%") && Story(s3).Contains("25%") && Story(s3).Contains("no released") | Story(s3).Contains("no submissions") | Story(s3).Contains("submission waits"), "all three figures are answered");
        }

        Verify.Section("Acceptance: the admin's three questions");
        const string A1 = "كم مدرسة في كل حالة من حالات التسجيل، وما نسبة المدارس المرفوضة من جميع المدارس؟";
        foreach (var plan in new[] { Views(View("schools", "status", more: ",\"share\":true")), Views(View("schools", "status") + "," + View("schools", where: Where("status", "Rejected"), more: ",\"share\":true")), Views(View("schools", "status"), Gaps(Gap("نسبة المدارس المرفوضة", "NotOffered"))) })
        {
            var a1 = Made((await Ask(admin, Admin, A1, plan)).Event);
            Show("A1", a1);
            var all = a1.Tables[0].Rows.Sum(x => AsNumber(x.Values[a1.Tables[0].Measure!]));
            Verify.That(a1.Missing.Count == 0 && a1.Tables.Count == 1 && a1.Tables[0].Rows.All(x => AsNumber(x.Values["share"]) == Math.Round(AsNumber(x.Values[a1.Tables[0].Measure!])!.Value * 100 / all!.Value, 1, MidpointRounding.AwayFromZero)), "every status with its share of all schools");
        }
        var a2 = Made((await Ask(admin, Admin, "How many accounts were created in November compared with December 2026, split by role?", Views(View("accounts", "role"), "\"comparing\":\"Periods\""))).Event);
        Show("A2", a2);
        Verify.That(Story(a2).Contains("December 2026 and compares it with 1 to 30 November 2026") && a2.Tables[0].Columns.Any(x => x.Key == "before"), "December beside November for each role");
        var a3 = Made((await Ask(admin, Admin, "Rank the schools by number of enrolled students, show the number of teachers for each, compare the top three, and tell me each school's profit margin.",
            Views(View("schools", "school", "Sum", "students", more: ",\"order\":\"Highest\"") + "," + View("schools", "school", "Sum", "teachers"), "\"comparing\":\"Rows\"," + Gaps(Gap("profit margin", "NotRecorded"))))).Event);
        Show("A3", a3);
        Verify.That(a3.Tables.Count == 1 && a3.Tables[0].Columns.Any(x => x.Key.Contains("-also")) && a3.Missing.Count == 1 && a3.Missing[0].Contains("profit margin"), "students and teachers side by side, and the margin is named as missing");
        var counts = a3.Tables[0].Rows.Select(x => AsNumber(x.Values[a3.Tables[0].Measure!])).ToList();
        Verify.That(counts.SequenceEqual(counts.OrderByDescending(n => n)), "ranked by students");

        Verify.Section("Requests nobody prepared for");
        var ratio = Made((await Ask(admin, Admin, "How many learners are there for one instructor at every school?", Views(View("schools", "school", "Sum", "students", more: ",\"per\":\"teachers\"")))).Event);
        Show("ratio", ratio);
        Verify.That(ratio.Tables[0].Rows.Count > 0, "a ratio of two sums");
        var share = Made((await Ask(admin, Admin, "ما حصة كل دور من مجموع الحسابات؟", Views(View("accounts", "role", more: ",\"share\":true")))).Event);
        Verify.That(share.Tables[0].Columns.Any(x => x.Key == "share"), "الحصة لكل دور");
        var grades = Made((await Ask(school, School, "قارن الصف الخامس بالصف السادس من حيث نسبة التسليم والواجبات الناقصة", Plan(Table("Grade", "SubmissionRate Missing"), "\"comparing\":\"Rows\""))).Event);
        Same("two grades, side by side", string.Join(" ", grades.Tables[0].Rows.Select(x => $"{x.Values["rate"]}/{x.Values["missing"]}")), "12.5/7 50/6");
        var teachers = Made((await Ask(school, School, "Put the instructors next to each other: who lets the most work slip in late?", Plan(Rows("Teacher", "LateRate", "Highest"), "\"comparing\":\"Rows\""))).Event);
        Verify.That(teachers.Tables[0].Columns[0].Key == "name" && teachers.Tables[0].Rows.Count > 1, "teachers beside each other");
        var trend = await Ask(six, Teacher, "Did my learners hand in more than they used to?", Plan(Rows("Section", "SubmissionRate"), "\"comparing\":\"Periods\""));
        Same("a change over time without any period is the one case to ask", $"{trend.Event.Kind} {trend.Event.Clarification?.Key}", "Clarify period");
        var range = Made((await Ask(school, School, "Submission rate by section from October to December", Plan(Rows("Section", "SubmissionRate")))).Event);
        Verify.That(Story(range).Contains("1 October to 29 December 2026") || range.Period.Contains("2026-10-01"), $"\"from ... to\" stays one period: {range.Period}");
        var ahead = await Ask(school, School, "Submission rate by section from 2027-01-10 to 2027-01-20", Plan(Rows("Section", "SubmissionRate")));
        Verify.That(ahead.Event.Kind == SmartEventKind.NotAvailable && ahead.Event.Message!.Contains("not"), $"days to come have no data: {ahead.Event.Message}");

        Verify.Section("A text that says more than the data");
        const string Good = """{"text":"The submission rate is {{E1}}.","evidence":["E1"]}""";
        static string Reply(string finding) => $$"""{"summary":{{Good}},"findings":[{{Good}},{"text":"{{finding}}","evidence":["E1"]}],"patterns":[],"attention":[],"recommendations":[]}""";
        foreach (var bad in new[] { "No figures are given for the other sections.", "All students submitted their work, a rate of {{E1}}.", "No submissions arrived, although the rate is {{E1}}.", "{{E1}} reached {{E1}}." })
        {
            var (e, model) = await Ask(six, Teacher, "Submission rate by section", Plan(Rows("Section", "SubmissionRate")), [Reply(bad), Reply(bad)]);
            var r = Made(e);
            Verify.That(model.Requests.Count == 2 && !Story(r).Contains(string.Join(' ', bad.Replace("{{E1}}", "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2)), StringComparison.Ordinal), $"refused: {bad} [{r.Narrative.Writing}]");
        }
        var checkedText = Made((await Ask(six, Teacher, "Submission rate by section", Plan(Rows("Section", "SubmissionRate")), [Reply("The submission rate of the classes is {{E1}}.")])).Event);
        Show("text", checkedText);
        Verify.That(checkedText.Narrative.Writing == SmartWriting.Written && Story(checkedText).Contains("Grade 6 A"), "a checked text is completed with the server's findings about the rows");

        Verify.Section("The files: a name of the other language beside figures");
        var order = typeof(ReportExport).GetMethod("InOrder", BindingFlags.NonPublic | BindingFlags.Static)!;
        string InOrder(string text, bool arabic) => ((string)order.Invoke(null, [text, arabic])!).Replace('\u200E', '<').Replace('\u200F', '>');
        Same("Arabic names in English", InOrder("Start with واجب الوحدات 3 (0%, 0 of 4) and أنماط (25%, 1 of 4).", false), "Start with <واجب الوحدات 3< (0%, 0 of 4) and <أنماط< (25%, 1 of 4).");
        Same("English names in Arabic", InOrder("الأولوية لـ: Grade 5 A (12.5%، 1 من 8).", true), "الأولوية لـ: >Grade 5 A> (12.5%، 1 من 8).");
        Same("a date in Arabic", InOrder("الفترة: 2026-09-01 – 2026-12-29", true), "الفترة: <2026-09-01> – <2026-12-29>");
        Same("one language stays as it is", InOrder("Submission rate 12.5%", false), "Submission rate 12.5%");
        await Run(services, s => s.GetRequiredService<OrbitIdentityContext>().Set<EducationalAssignment>().Where(a => a.Id == Id["Units"]).ExecuteUpdateAsync(u => u.SetProperty(a => a.Title, "واجب الوحدات")));
        var mixed = Made((await Ask(five, Teacher, "Show the submission rate for each assignment", Plan(Rows("Assignment", "SubmissionRate", "Lowest")))).Event);
        if (Environment.GetEnvironmentVariable("ORBIT_SMART_FILES") is { } folder)
        {
            var word = ReportExport.Word(mixed, null);
            await File.WriteAllBytesAsync(Path.Combine(folder, "mixed-en.docx"), word);
            var arabic = Made((await Ask(five, Teacher, T1, Plan(Rows("Assignment", "Missing", "Highest")))).Event);
            await File.WriteAllBytesAsync(Path.Combine(folder, "mixed-ar.docx"), ReportExport.Word(arabic, null));
        }

        Verify.Section("The academic year that has not begun");
        await Run(services, async s =>
        {
            var years = s.GetRequiredService<OrbitIdentityContext>().Set<AcademicYear>();
            await years.Where(y => y.Id == Id["Y2"]).ExecuteUpdateAsync(u => u.SetProperty(y => y.Status, "Archived"));
            await years.Where(y => y.Id == Id["Y3"]).ExecuteUpdateAsync(u => u.SetProperty(y => y.Status, "Active"));
            return true;
        });
        var begun = Made((await Ask(school, School, "Submission rate by section", Plan(Rows("Section", "SubmissionRate")))).Event);
        Show("year", begun);
        Verify.That(begun.Limitations.Any(l => l.Contains("has not started yet")) && begun.Tables[0].Rows.Any(x => x.Values["rate"] is not null), "the latest year that has begun is taken, and the reader is told");
        await using (var plain = AssistantServices(new ScriptedModel(false)))
        {
            var chosen = await RoleAsync(plain, school, School, "Submission rate by section", r => r.Year = Id["Y3"]);
            Verify.That(chosen.Kind == SmartEventKind.NotAvailable && chosen.Message!.Contains("has not started yet"), $"a chosen year is never exchanged: {chosen.Kind} {chosen.Message}");
        }
    }
}
