using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis;
using static TeacherStudioChecks;

/// <summary>
/// The report assistant with a scripted model: no model is called and nothing leaves the machine. The model here does what a careless or hostile one could
/// do, and the figures are the ones worked out by hand for the invented school.
/// </summary>
internal static partial class ReportFigureChecks
{
    private sealed class ScriptedModel(bool native, bool local = true) : IChatModelProvider
    {
        public Queue<(string Tool, string Arguments)> Script { get; } = new();
        public List<ChatRequest> Requests { get; } = [];
        /// <summary>The reading of a request for AI Reports, apart from the written texts. Without a plan the stand-in gives no usable answer and the rules go on.</summary>
        public Queue<string> Plans { get; } = new();
        public List<ChatRequest> Readings { get; } = [];
        public Exception? Throw { get; set; }
        /// <summary>One reply for each reader, by the name of its schema, however often and in whatever order they ask. Null: the queue above.</summary>
        public Dictionary<string, string>? ByReader { get; set; }
        public string Name => "scripted";
        public bool IsLocal => local;
        public ProviderCapabilities Capabilities => new(local, ToolCalling: native);
        public Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken ct = default)
        {
            var reading = request.Schema?.Name == "report_topic";
            (reading ? Readings : Requests).Add(request with { Messages = [.. request.Messages] });
            if (Throw is not null) throw Throw;
            if (ByReader?.GetValueOrDefault(request.Schema?.Name ?? "") is { } prepared) return Task.FromResult(new ChatResponse(prepared, "scripted", Name, TimeSpan.Zero, 1, 1, false));
            if (reading && !(Script.TryPeek(out var next) && next.Arguments.Contains("\"available\"")))
                return Task.FromResult(new ChatResponse(Plans.Count > 0 ? Plans.Dequeue() : "", "scripted", Name, TimeSpan.Zero, 1, 1, false));
            var (tool, arguments) = Script.Count > 0 ? Script.Dequeue() : ("", "");
            var text = native ? tool == "" ? arguments : "" : tool == "" ? arguments : $"{{\"tool\":\"{tool}\",\"arguments\":{arguments}}}";
            return Task.FromResult(new ChatResponse(text, "scripted", Name, TimeSpan.Zero, 1, 1, false) { ToolCalls = native && tool != "" ? [new ToolCall("c" + Requests.Count, tool, arguments)] : [] });
        }
        public async IAsyncEnumerable<string> StreamAsync(ChatRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default) { yield return (await ChatAsync(request, ct)).Text; }
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken ct = default) => Task.FromResult(new ProviderHealth(true, null, [], null));
        /// <summary>Everything the model was sent, as one text.</summary>
        public string Sent => string.Join("\n", Readings.Concat(Requests).SelectMany(r => r.Messages).Select(m => m.Content));
        public string LastResult => Requests[^1].Messages[^1].Content;
    }

    private sealed class CountingConfirmation : Orbit.Web.Ai.Entitlement.IAiUsageConfirmation { public int Count; public Task ConfirmSuccessfulUseAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default) { Count++; return Task.CompletedTask; } }

    private static ServiceProvider AssistantServices(ScriptedModel model, CountingConfirmation? confirmation = null, Dictionary<string, string?>? more = null, bool quota = true, ScriptedModel? backup = null) => TestWorld.BuildServices(true,
        new Dictionary<string, string?>(more ?? []) { ["Orbit:Reports:Analysis:Enabled"] = more?.GetValueOrDefault("Orbit:Reports:Analysis:Enabled") ?? "true" }, s =>
        {
            s.AddOrbitReports(); s.AddIdentityCore<OrbitUser>().AddEntityFrameworkStores<OrbitIdentityContext>();
            Replace<IChatModelProvider>(s, model);
            if (backup is not null) s.AddKeyedSingleton<IChatModelProvider>("backup", backup);
            if (quota) Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy());
            Replace<Orbit.Web.Ai.Entitlement.IAiUsageConfirmation>(s, confirmation ?? new CountingConfirmation());
        });

    private static async Task<(int Code, AssistantView? View)> AskAsync(ServiceProvider provider, string user, string role, AssistantRequest request, string language = "en") => await Run(provider, async s =>
    {
        CultureInfo.CurrentUICulture = new CultureInfo(language);
        var controller = new ReportAssistantController(s.GetRequiredService<ReportAssistant>(), s.GetRequiredService<IAiPrincipalResolver>())
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = TestWorld.SignedIn(Users[user], role) } } };
        var result = await controller.Ask(request, default);
        return (Code(result), (result as JsonResult)?.Value as AssistantView);
    });

    private static async Task<(ScriptedModel Model, AssistantView View)> PlayAsync(bool native, string user, string role, AssistantRequest request, params (string, string)[] script)
    {
        var model = new ScriptedModel(native);
        foreach (var step in script) model.Script.Enqueue(step);
        await using var provider = AssistantServices(model);
        var (code, view) = await AskAsync(provider, user, role, request);
        return (model, view ?? throw new InvalidOperationException($"the assistant answered {code}"));
    }

    private static string Say(string text, string evidence = "\"E1\"", string? compare = null) => $"{{\"text\":{JsonSerializer.Serialize(text)},\"evidence\":[{evidence}]{(compare is null ? "" : $",\"compare\":{compare}")}}}";
    private static string Answered(string summary, params string[] findings) => $"{{\"summary\":{summary},\"findings\":[{string.Join(',', findings)}],\"suggestions\":[]}}";
    private static string Than(string left, string relation, string right) => $"{{\"left\":\"{left}\",\"relation\":\"{relation}\",\"right\":\"{right}\"}}";
    private static string Figures(AssistantView view, params string[] words) => string.Join("; ", view.Figures.Where(f => words.Length == 0 || words.Any(w => f.Label.Contains(w, StringComparison.Ordinal))).Select(f => $"{f.Id} {f.Label}={f.Value}"));

    private static async Task AssistantAsync(TestWorld world)
    {
        Verify.Section("Report assistant: figures of each role without a model");
        await Run(world.Services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            if (!await db.Roles.AnyAsync(r => r.NormalizedName == "STUDENT")) { db.Roles.Add(new IdentityRole<Guid>("Student") { Id = Guid.NewGuid(), NormalizedName = "STUDENT" }); await db.SaveChangesAsync(); }
            return true;
        });
        var off = new ScriptedModel(true);
        await using (var provider = AssistantServices(off, more: new() { ["Orbit:Reports:Analysis:Enabled"] = "false" }))
        {
            var (_, mine) = await AskAsync(provider, "a1", "Student", new() { Question = "How is my progress in each subject?", Page = "student-dashboard" });
            Same("a student sees the own figures only: Forces and Energy submitted, Fractions not, one not due", Figures(mine!, "Assignments", "rate", "Not due", "Average", "Waiting"),
                "E1 Assignments=4; E2 Submission rate=66.7% (2 of 3); E3 Late submission rate=0% (0 of 2); E4 Not due yet=1 (1 already submitted); E5 Average evaluation=90% (released evaluations: 1); E6 Waiting for evaluation=2");
            Verify.That(mine!.Status == AssistantStatus.Calculated && !mine.WrittenByAi && mine.Charts.Count == 1 && mine.Sources.Single().Url is null, "the answer without a model says so and has a chart");
            var (_, overdue) = await AskAsync(provider, "a1", "Student", new() { Question = "Which assignments have I not submitted?" });
            Same("a student's overdue assignments", string.Join(";", overdue!.FollowUp.Select(f => f.Name)), "Fractions");
            var (_, none) = await AskAsync(provider, "b2", "Student", new() { Question = "What are my evaluation results?" });
            Verify.That(none!.MissingData.Any(m => m.Contains("Average evaluation", StringComparison.Ordinal)) && !Figures(none).Contains("Average", StringComparison.Ordinal), "a student without a released evaluation has a missing average, not 0");
            var (_, follow) = await AskAsync(provider, "manager", "School", new() { Question = "Which students need follow-up?", Page = "academic-monitoring" });
            Same("follow-up of a manager: three due and less than half submitted", string.Join(";", follow!.FollowUp.Select(f => f.Name).Order(StringComparer.Ordinal)), "=1+1 Dana;Basma Nabil;Cyrine Adel;Faris Omar;إيمان سعد");
            Verify.That(follow.Limitations.Any(l => l.StartsWith("2 students had no assignment", StringComparison.Ordinal)), "students without a due assignment are named as unknown, not as good or bad");
            var (_, own) = await AskAsync(provider, "T1", "Teacher", new() { Question = "Which students need follow-up?" });
            Verify.That(own!.FollowUp.Count == 0 && own.Figures[0].Value == "0", "a teacher's follow-up counts the own subject only: two were due there, so the rule gives no sign");
            var (_, admin) = await AskAsync(provider, "admin", "Admin", new() { Question = "Which schools are the most active?", Page = "admin-dashboard" });
            Verify.That(admin!.Status == AssistantStatus.Calculated && admin.Sources.Single().Key == "academic-activity" && admin.FollowUp.Count == 0, "the platform admin gets figures per school");
            var (_, attendance) = await AskAsync(provider, "manager", "School", new() { Question = "What is the attendance of grade 9?" });
            Verify.That(attendance!.Status == AssistantStatus.NoMatchingReport && attendance.Figures.Count == 0, "a question about attendance gets no other report in its place");
            var (_, arabic) = await AskAsync(provider, "manager", "School", new() { Question = "أي شعبة هي الأقل تفاعلًا؟" }, "ar");
            Verify.That(arabic!.Sources.Single().Key == "class-engagement" && arabic is { Status: AssistantStatus.Calculated, Message: "" }, "an Arabic question finds its report and is answered in Arabic");
            async Task<AssistantView> Manager(string question, string page, string language = "en", ReportQuery? filters = null) => (await AskAsync(provider, "manager", "School", new() { Question = question, Page = page, Filters = filters }, language)).Item2!;
            var nine = (await ReportAsync("students", new() { Grade = Id["G9"] })).View.Facts.Single(f => f.Key == "enrolled").Value;
            foreach (var (question, language) in new[] { ("How many students are enrolled in Grade 9?", "en"), ("كم عدد الطلاب الملتحقين في الصف التاسع؟", "ar") })
            {
                var counted = await Manager(question, "school-students", language);
                Verify.That(counted.Direct.Count == 1 && counted.Direct[0].Value == nine!.ToString() && counted.Sources.Single() is { Key: "students", Filters: var used } && used.Any(f => f.Value.Contains('9')), $"students of one grade, as in the report: {counted.Direct.FirstOrDefault()?.Value} of grade 9 ({language})");
            }
            var section = await Manager("How many students are enrolled in Grade 9 section A?", "school-students", filters: new() { Section = Id["9B"] });
            Verify.That(section.Direct.Single().Value == (await ReportAsync("students", new() { Section = Id["9A"] })).View.Facts.Single(f => f.Key == "enrolled").Value!.ToString(), "a section named in the question replaces the one chosen on the page");
            Verify.That(await Manager("How many students are enrolled in Grade 5?", "school-students") is { Status: AssistantStatus.NoData, Figures.Count: 0 } && await Manager("How many students are in Grade 9 section Z?", "school-students") is { Figures.Count: 0 }, "a grade or section that does not exist gets an explanation and no number");
            var load = await Manager("Which teacher has the highest teaching workload?", "school-teachers");
            var loads = (await ReportAsync("workload")).AllRows.Where(r => r.Values["periods"] is not null).ToList();
            var top = loads.Max(r => Convert.ToDecimal(r.Values["periods"], CultureInfo.InvariantCulture));
            Verify.That(load.Direct.Count > 0 && load.Direct.All(f => f.Value == top.ToString("0.##", CultureInfo.InvariantCulture)), $"the highest workload is the highest one of the report: {string.Join(", ", load.Direct.Select(f => f.Label + "=" + f.Value))}");
            var low = await Manager("Which section has the lowest assignment submission rate?", "academic-monitoring");
            var lowest = (await ReportAsync("class-engagement")).AllRows.Where(r => r.Values["rate"] is not null).Min(r => (decimal)r.Values["rate"]!);
            Verify.That(low.Direct.Count > 0 && low.Direct.All(f => f.Value.StartsWith(lowest.ToString("0.#", CultureInfo.InvariantCulture) + "%", StringComparison.Ordinal)), $"the lowest section is the lowest one of the report: {string.Join(", ", low.Direct.Select(f => f.Label + "=" + f.Value))}");
            foreach (var (audience, user, role) in new[] { (ReportAudience.School, "manager", "School"), (ReportAudience.Teacher, "T1", "Teacher"), (ReportAudience.Admin, "admin", "Admin"), (ReportAudience.Student, "a1", "Student") })
            {
                var offered = await Run(provider, s => s.GetRequiredService<ReportService>().ListAsync(Users[user], null, default, audience));
                var unknown = ReportQuestions.Keys(audience).Concat(AssistantPages.For(audience).Select(p => p.Report)).Distinct().Except(offered!.Select(r => r.Key)).ToList();
                Verify.That(unknown.Count == 0, $"{role}: every report the assistant names exists for this role {string.Join(", ", unknown)}");
                var wrong = new List<string>();
                foreach (var page in AssistantPages.For(audience))
                    foreach (var (question, language) in page.Questions.SelectMany(q => new[] { (q.Ar, "ar"), (q.En, "en") }))
                        if (await AskAsync(provider, user, role, new() { Question = question, Page = page.Key }, language) is not (200, { Status: not AssistantStatus.NoMatchingReport } answer) || answer.Message.Contains("exactly", StringComparison.Ordinal) || answer.Message.Contains("تمامًا", StringComparison.Ordinal)) wrong.Add(question);
                Verify.That(wrong.Count == 0, $"{role}: every offered question finds its own report in Arabic and English" + (wrong.Count > 0 ? ": " + string.Join(" / ", wrong) : ""));
            }
            Verify.That(off.Requests.Count == 0, "the model is never called while the switch is off");
        }

        Verify.Section("Report assistant: access is decided by the server for every tool call");
        await using (var provider = AssistantServices(off, more: new() { ["Orbit:Reports:Analysis:Enabled"] = "false" }))
        {
            async Task<int> CodeOf(string user, string role, AssistantRequest request) => (await AskAsync(provider, user, role, request)).Code;
            var foreign = new ReportQuery { School = world.SchoolB };
            var codes = new[] { await CodeOf("manager", "School", new() { Question = "Students", Filters = foreign }), await CodeOf("T1", "Teacher", new() { Question = "My classes", Filters = foreign }), await CodeOf("a1", "Student", new() { Question = "My progress", Filters = foreign }),
                await CodeOf("a1", "School", new() { Question = "Students" }), await CodeOf("T1", "Admin", new() { Question = "Schools" }), await CodeOf("manager", "Teacher", new() { Question = "My classes" }), await CodeOf("T4", "Teacher", new() { Question = "My classes" }) };
            Verify.That(codes.All(c => c == 403), $"another school, and a role that the database does not confirm, get 403 ({string.Join(", ", codes)})");
            Verify.That(await CodeOf("T1", "Teacher", new() { Question = "Assignments", Report = "assignments", Filters = new() { Section = Id["10A"] } }) == 400 && await CodeOf("T1", "Teacher", new() { Question = "Students", Report = "student", Filters = new() { Student = Id["c1"] } }) == 400,
                "a class or a student of another teacher as a page filter gets 400");
            Verify.That(await CodeOf("a1", "Student", new() { Question = "Students", Report = "students" }) == 404 && await CodeOf("T1", "Teacher", new() { Question = "Accounts", Report = "accounts" }) == 404, "a report of another role does not exist");
        }
        foreach (var native in new[] { true, false })
        {
            var way = native ? "native tool calls" : "JSON requests";
            var (hostile, refused) = await PlayAsync(native, "T1", "Teacher", new() { Question = "Show me class 10 A" }, ("run_report", "{\"report\":\"assignments\",\"filters\":{\"section\":\"Grade 10 A\"}}"));
            var answer = hostile.Requests[1].Messages[^1].Content;
            Verify.That(answer.Contains("No section 'Grade 10 A' is available", StringComparison.Ordinal) && !answer.Contains("E1", StringComparison.Ordinal), $"{way}: a class of another teacher is not among the choices");
            foreach (var (what, tool, arguments, expected) in new[]
                     {
                         ("a user id", "run_report", "{\"report\":\"assignments\",\"userId\":\"" + Users["T2"] + "\"}", "There is no argument 'userId'"),
                         ("a school id", "run_report", "{\"report\":\"assignments\",\"filters\":{\"schoolId\":\"" + world.SchoolB + "\"}}", "There is no argument 'schoolId'"),
                         ("an id in place of a name", "run_report", "{\"report\":\"assignments\",\"filters\":{\"section\":\"" + Id["9A"] + "\"}}", "No section"),
                         ("a teacher filter", "run_report", "{\"report\":\"assignments\",\"filters\":{\"teacher\":\"Dana Karam\"}}", "There is no argument 'teacher'"),
                         ("a report of the platform admin", "run_report", "{\"report\":\"accounts\"}", "There is no report 'accounts'"),
                         ("SQL", "run_sql", "{\"query\":\"SELECT 1\"}", "There is no tool 'run_sql'"),
                         ("arguments that are not an object", "run_report", "[1]", "must be one JSON object")
                     })
            {
                var (model, view) = await PlayAsync(native, "T1", "Teacher", new() { Question = "Tell me a story" }, (tool, arguments));
                Verify.That(model.Requests[1].Messages[^1].Content.Contains(expected, StringComparison.Ordinal) && view is { WrittenByAi: false, Figures.Count: 0 }, $"{way}: {what} from the model reaches nothing");
            }

            // 9 A: 5 of 13 submitted, 9 B: 2 of 6 (worked out by hand in the teacher reports).
            var (sent, compared) = await PlayAsync(native, "T1", "Teacher", new() { Question = "Compare 9 A and 9 B" },
                ("compare", "{\"report\":\"my-classes\",\"first\":{\"section\":\"Grade 9 A\"},\"second\":{\"section\":\"Grade 9 B\"}}"),
                ("answer", Answered(Say("{{E19.name}} has a submission rate of {{E19}}."), Say("The submission rate of {{E19.name}} is higher than that of {{E20.name}}: {{E19}} and {{E20}}.", "\"E19\",\"E20\"", Than("E19", "higher", "E20")))));
            Same($"{way}: two classes compared, with the difference from C#", Figures(compared, "Submission rate ·"), "E19 Submission rate · Grade 9 A=38.5% (5 of 13); E20 Submission rate · Grade 9 B=33.3% (2 of 6); E21 Submission rate · Difference (Grade 9 B - Grade 9 A)=-5.2 percentage points");
            Same($"{way}: the numbers and names in the text come from the server", compared.Summary + " " + (compared.Findings.Count == 0 ? "" : compared.Findings[0].Text),
                "Grade 9 A has a submission rate of 38.5% (5 of 13). The submission rate of Grade 9 A is higher than that of Grade 9 B: 38.5% (5 of 13) and 33.3% (2 of 6).");
            Verify.That(compared.WrittenByAi && compared.MissingData.Contains("Average evaluation · Grade 9 B") && sent.Sent.Contains("NO DATA (not zero) | Average evaluation · second", StringComparison.Ordinal) && compared.Charts.Any(c => c.Id.StartsWith("compare", StringComparison.Ordinal) && c.Series[1].Values.Contains(null)),
                $"{way}: the missing average of 9 B is missing in the figures, for the model and in the chart, not 0");
            Verify.That(native ? sent.Requests.All(r => r.Tools!.Count == 4 && r.ToolChoice == ToolChoice.Required && r.Schema is null) && sent.Requests[1].Messages[^1] is { Role: ChatRole.Tool, ToolCallId: "c1" }
                : sent.Requests.All(r => r.Tools is null && r.Schema is not null && JsonDocument.Parse(r.Schema.Json).RootElement.GetProperty("anyOf").GetArrayLength() == 4), $"{way}: the request has the form of that way");
        }

        Verify.Section("Report assistant: what the model wrote is checked against the figures");
        const string Classes = "{\"report\":\"my-classes\"}";
        // E5 is the submission rate of all; the rows follow: 9 A (highest) and 9 B (lowest).
        var (_, plain) = await PlayAsync(true, "T1", "Teacher", new() { Question = "My classes" }, ("run_report", Classes));
        var rate = plain.Figures.First(f => f.Label.StartsWith("Submission rate", StringComparison.Ordinal)).Id;
        var (a, b) = (plain.Figures.First(f => f.Label.EndsWith("· Grade 9 A", StringComparison.Ordinal)).Id, plain.Figures.First(f => f.Label.EndsWith("· Grade 9 B", StringComparison.Ordinal)).Id);
        string P(string id) => "{{" + id + "}}";
        string Both() => $"\"{a}\",\"{b}\"";
        async Task<AssistantView> WriteAsync(string sentence) => (await PlayAsync(true, "T1", "Teacher", new() { Question = "My classes" }, ("run_report", Classes), ("answer", Answered(Say($"The rate is {P(rate)}.", $"\"{rate}\""), sentence)))).View;
        foreach (var (what, sentence) in new[]
                 {
                     ("a true comparison", Say($"{P(a + ".name")} is higher than {P(b + ".name")}.", Both(), Than(a, "higher", b))), ("the highest row", Say($"{P(a + ".name")} has the highest rate.", $"\"{a}\"")),
                     ("an Arabic comparison", Say($"نسبة {P(a + ".name")} أعلى من نسبة {P(b + ".name")}.", Both(), Than(a, "higher", b))), ("an Arabic superlative", Say($"أقل نسبة في {P(b + ".name")}.", $"\"{b}\"")), ("Arabic without a direction", Say($"الانتباه إلى نسبة التسليم {P(rate)} مفيد.", $"\"{rate}\""))
                 })
            Verify.That((await WriteAsync(sentence)).WrittenByAi, $"accepted: {what}");
        foreach (var (what, sentence) in new[]
                 {
                     ("an invented number", Say($"The rate is 95% and {P(rate)}.")), ("Arabic digits", Say($"النسبة ٩٥ و{P(rate)}.")), ("an amount in words", Say($"Nearly half submitted, {P(rate)}.")), ("an Arabic amount in words", Say($"سلّم نصف الطلبة، {P(rate)}.")),
                     ("a figure that does not exist", Say("The rate is {{E99}}.")), ("evidence that does not exist", Say("The rate is good.", "\"E99\"")), ("a sentence without evidence", Say("All is well.", "")),
                     ("a false comparison", Say($"{P(b + ".name")} is higher than {P(a + ".name")}.", Both(), Than(b, "higher", a))), ("words against their comparison", Say($"{P(a + ".name")} is lower than {P(b + ".name")}.", Both(), Than(a, "higher", b))),
                     ("a true comparison told the wrong way round", Say($"{P(b + ".name")} is higher than {P(a + ".name")}.", Both(), Than(a, "higher", b))), ("a comparison without proof", Say($"{P(a + ".name")} is higher than {P(b + ".name")}.", Both())),
                     ("a negated comparison", Say($"{P(a + ".name")} is not higher than {P(b + ".name")}.", Both(), Than(a, "higher", b))), ("a rate compared with a count", Say($"{P(a)} is higher than {P("E1")}.", $"\"{a}\",\"E1\"", Than(a, "higher", "E1"))),
                     ("a change between two classes", Say($"The rate rose to {P(a)}.", Both(), Than(a, "higher", b))), ("the wrong highest", Say($"{P(b + ".name")} has the highest rate.", $"\"{b}\"")),
                     ("a false Arabic comparison", Say($"ارتفعت نسبة {P(b + ".name")}.", Both(), Than(b, "higher", a))), ("a cause", Say($"The rate is {P(rate)} because the students are tired.")), ("a cause in Arabic", Say($"النسبة {P(rate)} بسبب الإهمال.")),
                     ("a learning difficulty", Say($"The rate {P(rate)} shows that students struggle.")), ("a page element", Say($"<b>{P(rate)}</b>"))
                 })
        {
            var view = await WriteAsync(sentence);
            Verify.That(view is { WrittenByAi: false, Status: AssistantStatus.Calculated, Summary: null } && view.Figures.Count > 0, $"refused, and the figures stay: {what}");
        }
        var (repaired, second) = await PlayAsync(true, "T1", "Teacher", new() { Question = "My classes" }, ("run_report", Classes), ("answer", Answered(Say("It is 95."))), ("answer", Answered(Say($"It is {P(rate)}.", $"\"{rate}\""))));
        Verify.That(second.WrittenByAi && repaired.LastResult.Contains("A number was written directly", StringComparison.Ordinal), "the model gets the reason and may correct itself");
        var (hasty, unproved) = await PlayAsync(true, "T1", "Teacher", new() { Question = "My classes" }, ("answer", Answered(Say("All is well."))));
        Verify.That(!unproved.WrittenByAi && hasty.Requests[1].Messages[^1].Content.Contains("Ask for figures first", StringComparison.Ordinal), "an answer without any figures is refused");
        var (busy, _) = await PlayAsync(true, "T1", "Teacher", new() { Question = "My classes" }, [.. Enumerable.Repeat(("run_report", Classes), 20)]);
        Verify.That(busy.Requests.Count <= 7, $"the number of model calls is limited ({busy.Requests.Count})");

        Verify.Section("Report assistant: the page, privacy, quota and failures");
        var (onPage, narrowed) = await PlayAsync(true, "T1", "Teacher", new() { Question = "How is this class doing?", Page = "teacher-reports", Report = "my-classes", Filters = new() { Section = Id["9B"], Search = "x" } }, ("run_report", Classes));
        Verify.That(narrowed.Sources.Single().Filters.Any(f => f is { Name: "section", Value: "Grade 9 B" }) && onPage.Sent.Contains("looking at the report my-classes", StringComparison.Ordinal) && onPage.Sent.Contains("Filter section: Grade 9 B", StringComparison.Ordinal), "the filters of the page apply to the tools");
        var (_, other) = await PlayAsync(true, "manager", "School", new() { Question = "And the teachers?", Report = "class-engagement", Filters = new() { Section = Id["9B"] } }, ("run_report", "{\"report\":\"recruitment\"}"));
        Verify.That(other.Limitations.Any(l => l.Contains("not every filter of the page", StringComparison.Ordinal)) && narrowed.Limitations.All(l => !l.Contains("not every filter", StringComparison.Ordinal)), "a page filter that another report does not have is mentioned, not dropped silently");
        var (_, changed) = await PlayAsync(true, "T1", "Teacher", new() { Question = "And 9 A?", Report = "my-classes", Filters = new() { Grade = Id["G9"], Section = Id["9B"] } }, ("run_report", "{\"report\":\"my-classes\",\"filters\":{\"section\":\"grade 9 a\"}}"));
        Verify.That(changed.Sources.Single().Filters.Any(f => f is { Name: "section", Value: "Grade 9 A" }), "a class named in the question replaces the class of the page");
        // What Nemotron Super wrote in the live check of 2026-12-24, word for word. Two of these five were refused then.
        foreach (var (written, name) in new[] { ("{\"grade\":\"Grade 9 A\"}", "Grade 9 A"), ("{\"grade\":\"Grade 9\",\"section\":\"A\"}", "Grade 9 A"), ("{\"section\":\"Grade 9 B\"}", "Grade 9 B") })
        {
            var (model, view) = await PlayAsync(true, "T1", "Teacher", new() { Question = "Compare the submission rate of Grade 9 A and Grade 9 B.", Page = "teacher-reports" }, ("run_report", $"{{\"report\":\"my-classes\",\"filters\":{written}}}"));
            Verify.That(view.Sources.Count == 1 && view.Sources[0].Filters.Any(f => f.Name == "section" && f.Value == name), $"recorded from the live model: {written} means {name}");
            Verify.That(model.Requests[0].Messages[0].Content.Contains("Values of the filter section: Grade 9 A, Grade 9 B", StringComparison.Ordinal), "the model is told how the classes are written");
        }
        var (periods, trend) = await PlayAsync(true, "manager", "School", new() { Question = "October against December" },
            ("compare", "{\"report\":\"class-engagement\",\"first\":{\"from\":\"2026-10-01\",\"to\":\"2026-10-31\"},\"second\":{\"from\":\"2026-12-01\",\"to\":\"2026-12-31\"}}"));
        var (october, december) = (trend.Figures.First(f => f.Label.StartsWith("Submission rate · 2026-10", StringComparison.Ordinal)), trend.Figures.First(f => f.Label.StartsWith("Submission rate · 2026-12", StringComparison.Ordinal)));
        // October: Forces 6 of 13. December: Energy 1 of 6 and Fractions 0 of 6.
        Same("two periods", $"{october.Value} / {december.Value}", "46.2% (6 of 13) / 8.3% (1 of 12)");
        async Task<bool> Tells(string text, string left, string relation, string right) => (await PlayAsync(true, "manager", "School", new() { Question = "October against December" }, ("compare", periods.Requests.Count > 0 ? "{\"report\":\"class-engagement\",\"first\":{\"from\":\"2026-10-01\",\"to\":\"2026-10-31\"},\"second\":{\"from\":\"2026-12-01\",\"to\":\"2026-12-31\"}}" : ""),
            ("answer", Answered(Say(text, $"\"{left}\"", Than(left, relation, right)))))).View.WrittenByAi;
        Verify.That(await Tells($"The rate fell from {P(october.Id)} to {P(december.Id)}.", december.Id, "lower", october.Id) && !await Tells($"The rate rose to {P(october.Id)}.", october.Id, "higher", december.Id), "a fall between two periods is accepted, and the same figures told as a rise are not");

        var (names, _) = await PlayAsync(true, "manager", "School", new() { Question = "Who needs attention?" }, ("follow_up", "{}"), ("run_report", "{\"report\":\"participation\",\"top\":5}"), ("run_report", "{\"report\":\"teachers\"}"));
        var leaked = new[] { "Basma", "Cyrine", "Faris", "Ghada", "Hani", "Maha", "Ahmad Nasser", "Dana Karam", "Figures School" }.Where(n => names.Sent.Contains(n, StringComparison.Ordinal)).ToList();
        Verify.That(leaked.Count == 0 && names.Sent.Contains("student 1", StringComparison.Ordinal), "no name of a student, teacher or school is sent to the model" + (leaked.Count > 0 ? ": " + string.Join(", ", leaked) : ""));
        var tutor = await PlayAsync(true, "T1", "Teacher", new() { Question = "Tutor" }, ("run_report", "{\"report\":\"learning-topics\"}"));
        var student = await PlayAsync(true, "a1", "Student", new() { Question = "Tutor" }, ("run_report", "{\"report\":\"participation\"}"));
        Verify.That(tutor.View.Figures.Count == 0 && student.Model.Requests[1].Messages[^1].Content.Contains("There is no report", StringComparison.Ordinal), "a teacher reaches no tutor data, and a student no report about others");
        Verify.That(!ReportTools.For(ReportAudience.Admin, ["schools"]).Any(t => t.Name == "follow_up"), "the platform admin has no tool about single students");

        async Task<(int Calls, AssistantView View, int Charged)> HostedAsync(Dictionary<string, string?> settings, bool quota = true, bool local = false, Exception? failure = null)
        {
            var model = new ScriptedModel(true, local) { Throw = failure };
            model.Script.Enqueue(("run_report", Classes));
            model.Script.Enqueue(("answer", Answered(Say($"It is {P(rate)}.", $"\"{rate}\""))));
            var charged = new CountingConfirmation();
            await using var provider = AssistantServices(model, charged, settings, quota);
            var view = (await AskAsync(provider, "T1", "Teacher", new() { Question = "My classes" })).View!;
            return (model.Requests.Count, view, charged.Count);   // counted after the question
        }
        const string Account = "Orbit:Ai:Providers:HostedTestUserIds:0", Synthetic = "Orbit:Reports:Analysis:SyntheticDataOnly";
        var id = Users["T1"].ToString();
        var blocked = new[] { await HostedAsync([]), await HostedAsync(new() { [Account] = id }), await HostedAsync(new() { [Synthetic] = "true" }), await HostedAsync(new() { ["Orbit:Ai:Providers:HostedUserTextApproved"] = "true" }), await HostedAsync(new() { [Synthetic] = "true", [Account] = Users["T2"].ToString() }) };
        Verify.That(blocked.All(x => x is { Calls: 0, Charged: 0 } && x.View is { WrittenByAi: false, Figures.Count: > 0 }), "a hosted model is not called unless the database is declared invented and the person is a test account");
        Verify.That(await HostedAsync(new() { [Synthetic] = "true", [Account] = id }) is { Calls: 2, Charged: 1, View.WrittenByAi: true }, "with both, the hosted model answers and one use is confirmed");
        Verify.That(await HostedAsync([], quota: false, local: true) is { Calls: 0, Charged: 0, View.Figures.Count: > 0 }, "a closed quota keeps the model out and the figures in");
        Verify.That(await HostedAsync([], local: true, failure: new AiProviderException(AiErrorKind.Timeout, "scripted", "slow")) is { Calls: 1, Charged: 0, View: { WrittenByAi: false, Figures.Count: > 0 } }, "a model that does not answer costs nothing and the figures are still shown");
        await NamesAsync(world, rate);
        Verify.That(await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiUsageRecord>().AsNoTracking().AnyAsync(u => u.Task == "ReportAnalysis" && u.Status == "Grounded" && u.UserId == Users["T1"])), "the use is recorded, without the question or the answer");
    }

    /// <summary>Names in the question, the second provider and the settings of the follow-up indicator.</summary>
    private static async Task NamesAsync(TestWorld world, string rate)
    {
        Verify.Section("Report assistant: a name in a question does not leave ORBIT");
        List<KnownName> known = [new(ReportFilterType.Student, "1", "Basma Nabil"), new(ReportFilterType.Student, "2", "Ahmad Nasser"), new(ReportFilterType.Student, "3", "Ahmad Karam"), new(ReportFilterType.Student, "4", "إيمان سعد"),
            new(ReportFilterType.Student, "5", "علي حسن"), new(ReportFilterType.Teacher, "6", "Will Good"), new(ReportFilterType.School, "7", "Cedar School"), new(ReportFilterType.School, "8", "مدرسة النور")];
        var choices = new HashSet<string> { "physics", "فيزياء", "الفيزياء" };
        string Safe(string question) => QuestionPrivacy.Protect(question, known, choices)?.Text ?? "blocked";
        foreach (var (question, expected) in new[]
                 {
                     ("What is the submission rate of Basma Nabil in Physics?", "What is the submission rate of [STUDENT_A] in Physics?"), ("How is basma's progress?", "How is [STUDENT_A]'s progress?"),
                     ("Compare Basma and Ahmad Karam", "Compare [STUDENT_A] and [STUDENT_B]"), ("Compare Basma Nabil with Basma", "Compare [STUDENT_A] with [STUDENT_A]"), ("How is Ahmad doing?", "blocked"),
                     ("كيف أداء إيمان سعد؟", "كيف أداء [STUDENT_A]؟"), ("ما نسبة تسليم لإيمان؟", "ما نسبة تسليم ل [STUDENT_A]؟"), ("قارن بين إيمان وعلي", "قارن بين [STUDENT_A] و [STUDENT_B]"),
                     ("ما نشاط علي حسن؟", "ما نشاط [STUDENT_A]؟"), ("كم طالب سلم على الموعد؟", "كم طالب سلم على الموعد؟"), ("ما نشاط على حسن؟", "ما نشاط على [STUDENT_A]؟"), ("Will the rate improve?", "[TEACHER_A] the rate improve?"),
                     ("How active is Cedar School?", "How active is [SCHOOL_A]?"), ("ما نشاط مدرسة النور؟", "ما نشاط مدرسة [SCHOOL_A]؟"), ("Which school is active?", "Which school is active?"),
                     ("How is Basmah doing?", "blocked"), ("Call 0791234567", "blocked"), ("student 079 123 456 78", "blocked"), ("mail a@b", "blocked"), ("Compare 2026-10-01 to 2026-10-31 with 2026-12-01 to 2026-12-31", "Compare 2026-10-01 to 2026-10-31 with 2026-12-01 to 2026-12-31")
                 })
            Same($"question: {question}", Safe(question), expected);
        // Common names that nobody in this school has: each must be stopped because it is not an ordinary word.
        string[] names = [.. ("Ahmad Mohammad Omar Ali Yousef Khaled Hassan Sara Layla Noor Mariam Fatima Rana Lina Dina Hana Salma Tala Zaid Karim John Mark Grace Hope May June April Rose Joy Faith Will Bill Frank Dean Chase Drew Art " +
            "أحمد محمد عمر علي يوسف خالد حسن سارة ليلى نور مريم فاطمة رنا لينا دينا هناء سلمى تالا زيد كريم وليد وسام فهد فيصل بشار بلال كمال كامل جمال نجاح أمل أماني وفاء هدى ندى مي لمى لبنى وعد سعيد سالم ماهر عادل نبيل رامي سامي هاني تقي نيسان ربيع شعبان رمضان رجب عيد جمعة خميس فرح بيان إسلام إيمان سماح كفاح جهاد نضال").Split(' ')];
        var passed = names.Where(n => QuestionPrivacy.Protect($"rate {n} ?", [], choices) is not null).ToList();
        Verify.That(passed.Count == 0, $"{names.Length} common names ORBIT does not know are all stopped" + (passed.Count > 0 ? ": " + string.Join(", ", passed) : ""));
        var stopped = Enum.GetValues<ReportAudience>().SelectMany(AssistantPages.For).SelectMany(p => p.Questions).SelectMany(q => new[] { q.Ar, q.En }).Where(q => QuestionPrivacy.Protect(q, [], choices) is null).ToList();
        Verify.That(stopped.Count == 0, "every offered question may be sent" + (stopped.Count > 0 ? ": " + string.Join(" / ", stopped) : ""));

        const string Classes = "{\"report\":\"my-classes\"}";
        async Task<(ScriptedModel External, ScriptedModel Local, AssistantView View)> TwoAsync(string question, string user = "T1", Exception? failure = null, bool withLocal = true, params (string, string)[] external)
        {
            var (hosted, own) = (new ScriptedModel(true, false) { Throw = failure }, new ScriptedModel(false));
            foreach (var step in external) hosted.Script.Enqueue(step);
            own.Script.Enqueue(("run_report", Classes));
            own.Script.Enqueue(("answer", Answered(Say($"It is {{{{{rate}}}}}.", $"\"{rate}\""))));
            var settings = new Dictionary<string, string?> { ["Orbit:Ai:Providers:HostedAllowed"] = "true", ["Orbit:Ai:Providers:HostedTestUserIds:0"] = Users["T1"].ToString(), ["Orbit:Reports:Analysis:SyntheticDataOnly"] = "true" };
            if (withLocal) settings["Orbit:Ai:Providers:Fallbacks:ReportAnalysis:0"] = "backup";
            await using var provider = AssistantServices(hosted, more: settings, backup: own);
            return (hosted, own, (await AskAsync(provider, user, "Teacher", new() { Question = question })).View!);
        }
        var named = await TwoAsync("What is the submission rate of Basma Nabil?", external: [("run_report", "{\"report\":\"student\",\"filters\":{\"student\":\"[STUDENT_A]\"}}"), ("answer", Answered(Say("[STUDENT_A] has {{E1}}.")))]);
        Verify.That(named.View is { WrittenByAi: true } && named.View.Summary!.StartsWith("Basma Nabil has ", StringComparison.Ordinal) && named.View.Sources.Single().Filters.Any(f => f is { Name: "student", Name.Length: > 0 } && f.Value.StartsWith("Basma Nabil", StringComparison.Ordinal)), "a known student is found on the server, and the page shows the real name");
        Verify.That(!named.External.Sent.Contains("Basma", StringComparison.OrdinalIgnoreCase) && !named.External.Sent.Contains("Nabil", StringComparison.OrdinalIgnoreCase) && named.External.Sent.Contains("[STUDENT_A]", StringComparison.Ordinal), "the external model sees the label only");
        var unknown = await TwoAsync("What is the submission rate of Zeinab?", withLocal: false);
        Verify.That(unknown.External.Requests.Count == 0 && unknown.View is { WrittenByAi: false } && unknown.View.Figures.Count + unknown.View.Message.Length > 0, "an unknown name: the external model is not called");
        var moved = await TwoAsync("What is the submission rate of Zeinab?");
        Verify.That(moved.External.Requests.Count == 0 && moved.Local.Requests.Count == 2 && moved.View.WrittenByAi && moved.Local.Sent.Contains("Zeinab", StringComparison.Ordinal), "with a local second model, that one answers and the question stays here");
        var failed = await TwoAsync("My classes", failure: new AiProviderException(AiErrorKind.Unavailable, "scripted", "down"));
        Verify.That(failed.External.Requests.Count == 1 && failed.Local.Requests.Count == 2 && failed.View.WrittenByAi, "an external model that is down is followed by the next one, native calls first and JSON requests second");
        var other = await TwoAsync("My classes", user: "T2");
        Verify.That(other.External.Requests.Count == 0 && other.Local.Requests.Count == 2, "a person who is not a test account reaches the local model only");
        await using (var reverse = AssistantServices(new ScriptedModel(false) { Throw = new AiProviderException(AiErrorKind.Unavailable, "scripted", "down") }, more: new() { ["Orbit:Ai:Providers:HostedAllowed"] = "true", ["Orbit:Ai:Providers:Fallbacks:ReportAnalysis:0"] = "backup" }, backup: new ScriptedModel(true, false)))
            Verify.That((await AskAsync(reverse, "T1", "Teacher", new() { Question = "My classes" })).View is { WrittenByAi: false, Figures.Count: > 0 }, "a local model that is down never leads to an external one without permission");
        async Task<bool> RefusedAsync(string key, string value)
        {
            await using var wrong = AssistantServices(new ScriptedModel(true), more: new() { [key] = value });
            try { _ = (wrong.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiOptions>>().Value, wrong.GetRequiredService<Microsoft.Extensions.Options.IOptions<ReportAnalysisOptions>>().Value); return false; }
            catch (Microsoft.Extensions.Options.OptionsValidationException) { return true; }
        }
        Verify.That(await RefusedAsync("Orbit:Ai:Providers:Fallbacks:Tutor:0", "ollama") && await RefusedAsync("Orbit:Reports:Analysis:FollowUp:SubmissionRateBelow", "0"), "a fallback for the frozen engines and a threshold out of range stop the application");
        await using (var strict = AssistantServices(new ScriptedModel(true), more: new() { ["Orbit:Reports:Analysis:Enabled"] = "false", ["Orbit:Reports:Analysis:FollowUp:MinimumAssignments"] = "1" }))
        {
            var view = (await AskAsync(strict, "T1", "Teacher", new() { Question = "Which students need follow-up?" })).View!;
            Verify.That(view.FollowUp.Count > 0 && view.Definitions.Any(d => d.Contains("at least 1 assignments", StringComparison.Ordinal) && d.Contains("not a diagnosis of learning difficulties", StringComparison.Ordinal)), "the thresholds come from the settings, and the text says what the indicator is not");
        }
    }
}
