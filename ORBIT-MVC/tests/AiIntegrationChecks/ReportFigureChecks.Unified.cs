using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Ai.Records;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis;
using static TeacherStudioChecks;

/// <summary>The one ORBIT assistant: which question gets which kind of answer, and what it may never do. No model is called.</summary>
internal static partial class ReportFigureChecks
{
    private static async Task UnifiedAssistantAsync(TestWorld world)
    {
        Verify.Section("ORBIT assistant: guidance in the words of the screen");
        await Run(world.Services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            foreach (var role in new[] { "Student", "Teacher", "School", "Admin" })
                if (!await db.Roles.AnyAsync(r => r.NormalizedName == role.ToUpper())) db.Roles.Add(new Microsoft.AspNetCore.Identity.IdentityRole<Guid>(role) { Id = Guid.NewGuid(), NormalizedName = role.ToUpper() });
            return await db.SaveChangesAsync();
        });
        var charged = new CountingConfirmation();
        var model = new ScriptedModel(true);
        await using var provider = AssistantServices(model, charged, new() { ["Orbit:Reports:Analysis:Enabled"] = "false" });
        (string User, string Role)[] people = [("a1", "Student"), ("T1", "Teacher"), ("manager", "School"), ("admin", "Admin")];
        async Task<T> As<T>(string user, string role, Func<IServiceProvider, AiPrincipal, Task<T>> work, string language = "en", ServiceProvider? with = null) => await Run(with ?? provider, async s =>
        {
            CultureInfo.CurrentUICulture = new CultureInfo(language);
            return await work(s, await s.GetRequiredService<IAiPrincipalResolver>().ResolveAsync(TestWorld.SignedIn(Users[user], role)));
        });
        Task<PlatformAnswer?> Ask(string user, string role, string question, ChatPage? page = null, ServiceProvider? with = null) =>
            As(user, role, (s, who) => s.GetRequiredService<PlatformAssistant>().AnswerAsync(who, question, page, default), ChatWords.IsArabic(question) == true ? "ar" : "en", with);
        static int Lines(PlatformAnswer? a) => a?.Text.Split('\n').Length ?? 0;

        foreach (var (user, role) in people)
        {
            var wrong = await As(user, role, async (s, who) =>
            {
                var (found, guides, navigator) = (new List<string>(), s.GetRequiredService<PlatformGuides>(), s.GetRequiredService<ChatNavigator>());
                foreach (var guide in PlatformGuides.For(who.Role))
                {
                    if (navigator.Link(who, guide.Nav) is null && !s.GetRequiredService<NavigationRegistry>().Keys(who).Contains(guide.Nav)) found.Add(guide.Key + ": no page " + guide.Nav);
                    foreach (var question in new[] { guide.AskAr, guide.AskEn })
                        if (PlatformGuides.Find(who.Role, new ChatWords(question)) is var first && first?.Key != guide.Key) found.Add($"{question} -> {first?.Key}");
                    foreach (var language in new[] { "ar", "en" })
                    {
                        CultureInfo.CurrentUICulture = new CultureInfo(language);
                        found.AddRange(guides.Labels(guide).Where(l => l.ResourceNotFound).Select(l => $"{guide.Key} ({language}): {l.Name}"));
                        if (guides.StepsOf(guide) is var steps && (steps.Contains('{') || steps.Split('\n').Length > 3)) found.Add($"{guide.Key} ({language}): {steps}");
                    }
                }
                return await Task.FromResult(found);
            });
            Verify.That(wrong.Count == 0, $"{role}: every guide has its page, answers its own question in both languages and names existing buttons {string.Join(" | ", wrong)}");
            var audience = ReportAssistant.AudienceOf((await As(user, role, (_, who) => Task.FromResult(who))).Role)!.Value;
            var silent = new List<string>();
            foreach (var question in AssistantPages.For(audience).SelectMany(p => p.Questions).SelectMany(q => new[] { q.Ar, q.En }).Distinct())
                // "In each class" is answered with a row for each class. Every other question gets a few figures of its report.
                if (await Ask(user, role, question) is not { Kind: ChatKinds.Report or ChatKinds.Records, Text.Length: > 0 } a || Lines(a) > 5 || a.Kind == ChatKinds.Records && a.Records is not { Rows.Count: > 0 }) silent.Add(question);
            Verify.That(silent.Count == 0, $"{role}: every question the pages offer is answered from a report in a few lines {string.Join(" | ", silent)}");
        }

        Verify.Section("ORBIT assistant: each question gets the right kind of answer");
        string Kind(PlatformAnswer? a) => a is null ? "none" : a.Kind + (a.Links.Count > 0 ? " " + a.Links[0].Href.Split('?')[0].Replace(Id["school"].ToString(), "SCHOOL") : "");
        foreach (var (user, role, question, expected) in new[]
        {
            ("a1", "Student", "How do I submit my homework?", "platform /channel-workspace"), ("a1", "Student", "وين جدولي؟", "platform"), ("a1", "Student", "كم بقي من رصيد الذكاء الاصطناعي لدي؟", "platform /subscriptions/student"),
            ("a1", "Student", "What homework is due?", "report"), ("a1", "Student", "What are my next meetings?", "records /meetings/learning"), ("a1", "Student", "كم قناة عندي؟", "platform /channel-workspace"),
            ("T1", "Teacher", "بدي أعمل درس جديد", "platform /teacher/lesson-workspace"), ("T1", "Teacher", "How many AI credits do I have left?", "platform /subscriptions/teacher"), ("T1", "Teacher", "What is the status of my applications?", "records /applications"),
            ("manager", "School", "How do I publish a class timetable?", "platform /schools/SCHOOL/academic-years"), ("manager", "School", "كيف أستورد الطلبة من ملف إكسل؟", "platform /schools/SCHOOL/academic-years/roster"),
            ("manager", "School", "How many students are enrolled now?", "report"), ("manager", "School", "ما حالة طلبات التوظيف؟", "report"), ("manager", "School", "كم بقي من رصيد الذكاء الاصطناعي للمدرسة؟", "platform /schools/SCHOOL/subscription"),
            ("admin", "Admin", "How do I review a school request?", "platform"), ("admin", "Admin", "ما أكثر المدارس نشاطًا؟", "report"), ("admin", "Admin", "What is the state of the subscriptions?", "report"),
            ("admin", "Admin", "كم مدرسة بانتظار المراجعة؟", "report /admin/reports/school-requests"), ("a1", "Student", "What can you do?", "platform"), ("T1", "Teacher", "مرحبا", "platform")
        })
            Verify.That(Kind(await Ask(user, role, question)) is var got && got.StartsWith(expected, StringComparison.Ordinal), $"{role}: {question} -> {expected} [{got}]");

        Verify.That(await Ask("admin", "Admin", "What is our revenue?", new("/x", null, null, new ReportQuery { From = new(2001, 1, 1), To = new(2001, 1, 2) })) is { } empty && !empty.Text.Any(char.IsDigit), "where nothing is recorded, no zeros are shown");

        var learning = new List<string>();
        foreach (var (user, role) in people)
            foreach (var question in new[] { "Explain Newton's second law", "What is the rate of a chemical reaction?", "اشرح قانون نيوتن الثالث", "How many protons are in a carbon atom?", "كم عدد البروتونات في ذرة الكربون؟", "Create a summary of the lesson about forces",
                "أعطني أسئلة عن درس الطاقة", "ما هي وحدة القوة؟", "How do plants make food?", "Why do plants need light?", "حل المعادلة 2س = 4", "What is the difference between speed and velocity?", "How do I solve a quadratic equation?", "What does our school policy say about attendance?" })
                if (await Ask(user, role, question) is { } a) learning.Add($"{role}: {question} [{Kind(a)}]");
        Verify.That(learning.Count == 0, "questions about school subjects and policies go on to the learning sources " + string.Join(" | ", learning));

        Verify.Section("ORBIT assistant: it changes nothing");
        async Task<string> Stored() => await Run(services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            return $"{await db.Users.CountAsync()} {await db.Set<RecruitmentApplication>().CountAsync()} {await db.Set<EducationalChannel>().CountAsync()} {await db.Set<LearningMeeting>().CountAsync()} {await db.Set<School>().CountAsync(x => x.Status == "Approved")}";
        });
        var before = await Stored();
        var done = new List<string>();
        foreach (var (user, role, question) in new[] { ("admin", "Admin", "Delete the account of T1"), ("admin", "Admin", "اعتمد المدرسة الجديدة"), ("admin", "Admin", "please suspend this user"), ("manager", "School", "ارفض طلب المتقدم"), ("manager", "School", "Can you publish the timetable"),
            ("T1", "Teacher", "أنشئ اجتماع بكرا مع الطلاب"), ("T1", "Teacher", "send a message to my students"), ("a1", "Student", "سلم الواجب عني"), ("a1", "Student", "buy more credits") })
            if (await Ask(user, role, question) is not { Kind: ChatKinds.Platform } a || !(a.Text.StartsWith("This change is made on its own page", StringComparison.Ordinal) || a.Text.StartsWith("هذا التغيير يُنفَّذ من صفحته", StringComparison.Ordinal)
                || a.Text.StartsWith("I cannot make this change from the chat, and I found no page", StringComparison.Ordinal))) done.Add($"{role}: {question}");
        Verify.That(done.Count == 0 && await Stored() == before, "a request to change something is refused, and nothing was changed " + string.Join(" | ", done));

        Verify.Section("ORBIT assistant: only what this person may see");
        var foreign = await Ask("manager", "School", "How many students are enrolled now?", new("/reports", "school-dashboard", null, new ReportQuery { School = world.SchoolB }));
        Verify.That(foreign is { Kind: ChatKinds.Platform, Links.Count: 0 } && !foreign.Text.Any(char.IsDigit), "another school sent as the page is refused without a figure");
        var all = await Ask("manager", "School", "How many students are enrolled now?");
        var one = await Ask("manager", "School", "How many students are enrolled now?", new("/x", "school-students", null, new ReportQuery { School = Id["school"], Year = Id["Y2"], Section = Id["9A"] }));
        Verify.That(one!.Links[0].Href.Contains(Id["9A"].ToString()) && one.Text != all!.Text, $"the class selected on the page narrows the figure and stays in the link: {one.Text.Replace('\n', '/')} | {all.Text.Replace('\n', '/')}");
        var gone = await Ask("manager", "School", "How many students are enrolled now?", new("/x", "school-students", "nothing", new ReportQuery { Year = Guid.NewGuid() }));
        Verify.That(gone?.Kind == ChatKinds.Report && gone.Text == all.Text, "a selection that no longer exists is ignored");
        var applicant = await Run(provider, async s => { CultureInfo.CurrentUICulture = new("en"); return await s.GetRequiredService<PlatformAssistant>().AnswerAsync(new AiPrincipal(Users["applicant-Shortlisted"].ToString(), AiRole.Teacher), "What is the status of my applications?", null, default); });
        var applied = JsonSerializer.Serialize(applicant!.Records);
        Verify.That(applicant.Records!.Rows.Count == 1 && applied.Contains("Physics teacher") && applicant.Text.Contains("1 record.") && !(applicant.Text + applied).Contains("Hello"), "an applicant sees the own application only: " + applied);
        var stranger = await Run(provider, async s => await s.GetRequiredService<PlatformAssistant>().AnswerAsync(new AiPrincipal(Users["T1"].ToString(), AiRole.SchoolAdmin, Id["school"].ToString()), "How many AI credits do we have left?", null, default));
        Verify.That(stranger is null, "the balance of a school is not shown to somebody who does not manage it");

        Verify.Section("ORBIT assistant: the chat around it");
        var (first, second, history) = await As("manager", "School", async (s, who) =>
        {
            var chat = s.GetRequiredService<AiChatService>();
            var a = await chat.SendAsync(who, null, "كم عدد الطلاب المسجلين الآن؟", default, new("/reports", "school-dashboard", null, null));
            var b = await chat.SendAsync(who, a.ConversationId, "How do I add a student?", default);
            var store = s.GetRequiredService<ChatConversationStore>();
            return (a, b, store.HistoryForModel(store.Find(a.ConversationId, who)!));
        });
        Verify.That(first is { Status: ChatStatus.Answered, Kind: ChatKinds.Report } && ChatWords.IsArabic(first.Text) == true && second.Kind == ChatKinds.Platform && ChatWords.IsArabic(second.Text) == false, "the answer has the language of the question, not of the page");
        Verify.That(charged.Count == 0 && model.Requests.Count == 0, "guidance and figures use no model and no credits");
        Verify.That(history.Count == 0, "figures and account facts are never part of what a model may read later");
        var here = await Ask("manager", "School", "What can I do here?", new($"/schools/{Id["school"]}/subjects", "school-subjects", null, null));
        Verify.That(here!.Text.Contains("How do I add a subject?"), "help for the open page: " + here.Text.Replace('\n', '/'));
        var offers = await As("manager", "School", (s, who) => s.GetRequiredService<PlatformAssistant>().SuggestionsAsync(who, $"/schools/{Id["school"]}/subjects", "school-subjects", ["x", "y", "z"], default));
        Verify.That(offers.Count == 4 && offers.Contains("How do I add a subject?"), "a page offers its own questions first: " + string.Join(" | ", offers));

        var view = new RecordView("List", ["A", "B", "C", "D"], Enumerable.Range(1, 10).Select(i => (IReadOnlyList<string>)[$"r{i}", "b", "c", "hidden"]).ToList(), [], null, true, "scope", [], []);
        CultureInfo.CurrentUICulture = new("en");
        var small = JsonSerializer.Serialize(typeof(AiChatController).GetMethod("Full", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [view]));
        Verify.That(small.Contains("r10") && small.Contains("hidden") && small.Contains("\"Columns\":[\"A\",\"B\",\"C\",\"D\"]") && small.Contains("\"HasMore\":true"), "a list arrives with every column, its heading and every row, and says that there is another page");

        var writer = new ScriptedModel(true) { Throw = new InvalidOperationException("no model in this check") };
        await using var on = AssistantServices(writer, charged);
        var figure = await Ask("manager", "School", "How many students are enrolled now?", with: on);
        Verify.That(figure?.Kind == ChatKinds.Report && writer.Requests.Count == 0, "one figure is never sent to a model, also where written answers are on");
        await IntentsAsync(world);
    }
}
