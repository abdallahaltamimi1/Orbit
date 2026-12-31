using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Actions;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Ai.Records;
using Orbit.Web.Models;
using Orbit.Web.PublicSite;
using Orbit.Web.Resources;

/// <summary>Offline: real chat, navigation, action cards and localization. No SQL, hosted models or user data.</summary>
internal static class NavigationChecks
{
    private sealed class Access : INavigationAccess
    {
        public bool Allow = true;
        public Task<bool> AllowsAsync(AiPrincipal who, string key, CancellationToken ct) => Task.FromResult(Allow);
        public Task<Guid?> ActiveYearAsync(AiPrincipal who, CancellationToken ct) => Task.FromResult<Guid?>(null);
    }

    private sealed class Preview : AssistantAction
    {
        public override string Id => "test.preview";
        public override AiRole Role => AiRole.Student;
        public override string Meaning => "Test action";
        public override IReadOnlyList<RecordParameter> Inputs => [];
        public override string Title => "Test preview";
        public override string Confirm => "Confirm";
        public override string[][] Cues => [["preview"]];
        public override Task FormAsync(ActionForm form, CancellationToken ct)
        {
            form.Fact("Title", Title);
            return Task.CompletedTask;
        }
        public override Task<ActionOutcome> RunAsync(ActionForm form, CancellationToken ct) =>
            throw new InvalidOperationException("No test message or stale confirmation should reach execution.");
    }

    public static async Task RunAsync()
    {
        var access = new Access();
        await using var root = TestWorld.BuildServices(true, new() { ["Orbit:Ai:Chat:PersistConversations"] = "false" }, services =>
        {
            services.AddSingleton<IKnowledgeStore>(_ => new SqliteKnowledgeStore(":memory:"));
            services.AddSingleton<INavigationAccess>(access);
            services.AddSingleton<AssistantAction, Preview>();
        });
        await using var scope = root.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var chat = services.GetRequiredService<AiChatService>();
        var nav = services.GetRequiredService<NavigationRegistry>();
        var store = services.GetRequiredService<ChatConversationStore>();
        var school = Guid.NewGuid().ToString();
        AiPrincipal Person(AiRole role) => new(Guid.NewGuid().ToString(), role, role == AiRole.PlatformAdmin ? null : school);
        var student = Person(AiRole.Student);
        var teacher = Person(AiRole.Teacher);
        var manager = Person(AiRole.SchoolAdmin);
        var admin = Person(AiRole.PlatformAdmin);
        Verify.Section("Authenticated navigation");
        async Task Move(AiPrincipal who, string question, string path, bool open = true)
        {
            var reply = await chat.SendAsync(who, null, question, default);
            Verify.That(reply.OpenPage == open && reply.Links.Count == 1 && reply.Links[0].Href == path &&
                !reply.Links[0].Label.StartsWith("Nav.") && reply.Card is null && reply.Status == ChatStatus.Answered, question);
        }
        await Move(student, "Open my schedule", "/student/timetable");
        await Move(student, "افْتَح جَدْوَلي", "/student/timetable");
        await Move(student, "وين بلاقي جدولي؟", "/student/timetable", false);
        await Move(student, "وديني عالجولة المدرسية", "/student/school-tour");
        await Move(teacher, "Where can I find my timetable?", "/teacher/timetable", false);
        await Move(teacher, "دخلني على صفحة إعداد الدروس", "/teacher/lessons/prepare");
        await Move(teacher, "Take me to the lesson studio", "/teacher/lessons/create");
        await Move(teacher, "ورجيني فرص التوظيف", "/jobs");
        await Move(manager, "افتح قائمة الطلاب", $"/schools/{school}/academic-years/roster");
        await Move(manager, "Open student list", $"/schools/{school}/academic-years/roster");
        // System Health is hidden for now (WorkspaceNavigation.ShowSystemHealth); its link comes back together with the page.
        if (WorkspaceNavigation.ShowSystemHealth) await Move(admin, "Open system health", "/admin/insights/health");
        else Verify.That(await nav.ResolveAsync(admin, "id", "Open system health", default) is { OpenPage: false, Links.Count: 0 }, "a hidden page is not opened");

        Verify.Section("Every way of asking to go somewhere: verb x page, in Arabic, dialect and English");
        string[] arabicVerbs = ["ادخل {0}", "ادخل على {0}", "أدخل على {0}", "ادخلي ع {0}", "دخلني على {0}", "ممكن تدخلني على {0}", "خش على {0}", "فوت على {0}", "افتحلي {0}", "ممكن تفتحلي {0} لو سمحت", "بدي افتح {0}", "روح على {0}",
            "خدني على {0}", "وديني ع صفحة {0}", "طيب افتح {0} هلا", "انتقل إلى {0}"];
        string[] englishVerbs = ["open {0}", "enter {0}", "go to {0}", "take me to {0}", "please open {0} now", "I want to go to {0}", "can you open the {0} page", "navigate to {0}"];
        foreach (var (who, arabic, english, path) in new[]
        {
            (student, "جدولي", "my schedule", "/student/timetable"), (teacher, "جدولي", "my timetable", "/teacher/timetable"),
            (student, "القنوات التعليمية", "educational channels", "/channel-workspace"), (teacher, "القنوات التعليمية", "educational channels", "/teacher/channels"),
            (manager, "القنوات التعليمية", "school channels", $"/school-channels?schoolId={school}"), (manager, "السنوات الدراسية", "academic years", $"/schools/{school}/academic-years"),
            (admin, "المستخدمين", "user management", "/admin/users")
        })
        {
            var wrong = new List<string>();
            foreach (var question in arabicVerbs.Select(v => string.Format(v, arabic)).Concat(englishVerbs.Select(v => string.Format(v, english))))
                if (await chat.SendAsync(who, null, question, default) is not { OpenPage: true, Links.Count: 1 } reply || reply.Links[0].Href != path) wrong.Add(question);
            Verify.That(wrong.Count == 0, $"{who.Role} {path}: {arabicVerbs.Length + englishVerbs.Length} wordings " + string.Join(" | ", wrong));
        }
        await Move(teacher, "ادخل عالقنوات", "/teacher/channels");
        await Move(student, "ادخل لجدولي", "/student/timetable");
        await Move(student, "روح للقنوات", "/channel-workspace");
        await Move(student, "افتح جدول الحصص تبعي", "/student/timetable", false);
        foreach (var (who, request) in new[] { (student, "ادخل على إدارة المستخدمين"), (teacher, "ادخل على قائمة الطلاب"), (admin, "ادخل جدولي"), (student, "enter user management") })
            Verify.That(await nav.ResolveAsync(who, "id", request, default) is { OpenPage: false, Links.Count: 0 }, "a page of another role is refused at once: " + request);
        // Questions and orders with the same words are not moves.
        foreach (var question in new[] { "شو جدولي اليوم؟", "شو الواجبات الموجودة بالقنوات؟", "What is my schedule today?", "كم قناة عندي؟", "أدخل علامة الطالب", "ادخل طالب جديد", "enter a new grade for the class", "تفتح المدرسة الساعة كم؟", "let me see who did not submit", "متى الدوام؟" })
            foreach (var who in new[] { student, teacher, manager })
                Verify.That(await nav.ResolveAsync(who, "id", question, default) is null, $"{who.Role}: not a move: {question}");

        Verify.Section("A clear question about the own timetable");
        ReadIntent? Timetable(AiRole role, string question, ReadIntent? last = null) => OwnTimetable.Read(role, new ChatWords(question), last);
        foreach (var question in new[] { "شو جدولي اليوم؟", "شو جدولي", "ايش حصصي بكرا", "ما جدولي يوم الأحد؟", "What is my schedule today?", "what's my timetable tomorrow" })
            Verify.That(Timetable(AiRole.Student, question)?.Id == "student.schedule" && Timetable(AiRole.Teacher, question)?.Id == "teacher.schedule" && Timetable(AiRole.SchoolAdmin, question) is null, question);
        foreach (var question in new[] { "في غلط بجدولي شو اعمل", "كيف أغير جدولي؟", "وين جدولي؟", "ما الواجبات اليوم؟", "شو الواجبات الموجودة بالقنوات؟", "اشرح الجدول الدوري" })
            Verify.That(Timetable(AiRole.Student, question) is null, "not only the timetable: " + question);
        var today = Timetable(AiRole.Student, "شو جدولي اليوم؟");
        Verify.That(Timetable(AiRole.Student, "طيب وبكرا؟", today) is { Id: "student.schedule" } && Timetable(AiRole.Student, "وبكرا؟") is null, "a follow-up keeps the subject");
        var evening = new DateTime(2026, 12, 29, 22, 30, 0, DateTimeKind.Utc);   // Tuesday in UTC, already Wednesday in Amman
        Verify.That(RecordScopes.DayNumber("شو جدولي اليوم", evening) == 3 && RecordScopes.DayNumber("tomorrow", evening) == 4 && RecordScopes.DayNumber("الأحد", evening) == 0 && RecordScopes.DayNumber("Friday", evening) == 5
            && RecordScopes.DayNumber("الاسبوع", evening) is null, "today and tomorrow are days in Amman");

        await MeaningChecks.RunAsync(chat, nav, student, teacher, manager, admin);

        Verify.Section("A question that names the school but asks for its records");
        foreach (var question in new[] { "مين المعلمين بالمدرسة؟", "شو المواد بالمدرسة", "Who are the teachers in my school?", "شو إعلانات المدرسة" })
            Verify.That(SchoolQuestions.AsksForRecords(new ChatWords(question)), question);
        foreach (var question in new[] { "هل مسموح للطلاب استخدام الهاتف بالمدرسة؟", "Can students bring phones to school?", "شو تعليمات المدرسة؟", "متى تبدأ المدرسة؟", "هل مسموح السباحة بالمدرسة؟" })
            Verify.That(!SchoolQuestions.AsksForRecords(new ChatWords(question)), "a school rule: " + question);

        foreach (var (who, request) in new[] { (student, "Open system health"), (teacher, "افتح قائمة الطلاب"),
            (manager with { SchoolId = null }, "Open student list"), (admin, "open my schedule"),
            (student, "open //example.test"), (teacher, "open https://example.test"), (teacher, "delete a lesson"),
            (student, "don't open my schedule"), (manager, "أضف طالبًا"), (student, "confirm") })
        {
            var result = await nav.ResolveAsync(who, "id", request, default);
            Verify.That(result is null or { OpenPage: false, Links.Count: 0 }, "no destination for " + request);
        }
        Verify.That(await chat.SendAsync(student, null, "open https://example.test", default) is { Kind: ChatKinds.Navigation, OpenPage: false, Links.Count: 0 }, "URL commands stop before the model");
        Verify.That(await nav.ResolveAsync(student, "id", "open schedule or profile", default) is { OpenPage: false, Links.Count: 2 }, "ambiguous request offers choices");
        access.Allow = false;
        Verify.That(await nav.ResolveAsync(teacher, "id", "open lesson studio", default) is { OpenPage: false, Links.Count: 0 }, "closed feature");
        Verify.That(await nav.LinkAsync(student, "Nav.AdminHealth", default) is null, "foreign model key is rejected");
        access.Allow = true;

        Verify.Section("A pending preview survives a move, and written confirmation cannot run it");
        var preview = await chat.OpenActionAsync(student, null, "test.preview", null, default);
        var card = preview!.Card!;
        Verify.That(card.State == ActionState.Ready, "card preview");
        var move = await chat.SendAsync(student, preview.ConversationId, "open schedule", default);
        Verify.That(move.OpenPage && move.ConversationId == preview.ConversationId && store.Find(move.ConversationId, teacher) is null, "owner-only history");
        Verify.That(store.Snapshot(store.Find(move.ConversationId, student)!).Last().Kind == "navigation", "navigation stored as a turn");
        var yes = await chat.SendAsync(student, move.ConversationId, "yes", default);
        Verify.That(!yes.OpenPage && yes.Card?.Id == card.Id && yes.Card.State == ActionState.Ready, "yes leaves the card ready");
        Verify.That(await chat.ConfirmActionAsync(teacher, card.Id, card.Revision, card.Step, default) is null, "another account cannot confirm");
        var stale = await chat.ConfirmActionAsync(student, card.Id, card.Revision - 1, card.Step, default);
        Verify.That(stale?.Card is { State: ActionState.Ready } && stale.Card.Revision > card.Revision, "stale confirmation shows an updated preview");

        Verify.Section("With an open card, a correction is not a cancellation");
        foreach (var message in new[] { "لا بدي قناة عامة", "لا، قصدي وحدة ثانية", "no, make it public", "لا هاي", "طيب شكرا", "ما بدي ألغيها", "don't cancel it" })
        {
            await chat.SendAsync(student, move.ConversationId, message, default);
            Verify.That(await chat.ViewActionAsync(student, card.Id, default) is { Card.State: ActionState.Ready }, "the card stays open: " + message);
        }
        foreach (var message in new[] { "لا", "خلص بطلت", "الغي الطلب", "ما بدي إياها", "لا شكرا", "cancel", "never mind", "no thanks", "forget it" })
        {
            var next = await chat.OpenActionAsync(student, null, "test.preview", null, default);
            await chat.SendAsync(student, next!.ConversationId, message, default);
            Verify.That(await chat.ViewActionAsync(student, next.Card!.Id, default) is not { Card.State: ActionState.Ready or ActionState.Asking }, "the card is closed: " + message);
        }

        Verify.Section("Every visible sidebar entry by its real name in each language");
        var labels = services.GetRequiredService<IStringLocalizer<SharedResource>>();
        foreach (var (who, role) in new[] { (student, "student"), (teacher, "teacher"), (manager, "school"), (admin, "admin") })
        {
            var groups = WorkspaceNavigation.For(role, Guid.Parse(school), schoolAiEnabled: true, learningMaterials: true).Groups;
            var items = groups.SelectMany(group => group.Items).ToList();
            if (who.Role == AiRole.Student) items.AddRange(WorkspaceNavigation.EnrolledStudentPages);
            foreach (var culture in new[] { "ar", "en" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                foreach (var item in items)
                {
                    var label = labels[item.Key];
                    var query = (culture == "ar" ? "افتح " : "open ") + label.Value;
                    var result = await nav.ResolveAsync(who, "id", query, default);
                    Verify.That(!label.ResourceNotFound && result is { OpenPage: true, Links.Count: 1 } && result.Links[0].Href == item.Href,
                        $"{role} {culture} {item.Key}");
                }
            }
        }
        var realAccess = ActivatorUtilities.CreateInstance<NavigationAccess>(services);
        var gated = new NavigationRegistry(services.GetRequiredService<ChatNavigator>(), realAccess);
        Verify.That(await gated.LinkAsync(teacher, "Lessons.Studio.Title", default) is null, "studio requires a current authorized request");
        Verify.That(await gated.LinkAsync(student, "Nav.SchoolAiKnowledge", default) is null, "student cannot open school management");
        Verify.That(await gated.LinkAsync(AiPrincipal.Anonymous, "Nav.Home", default) is null, "anonymous has no private workspace");

        Verify.Section("Public directions");
        var guide = new PublicAssistant(services.GetRequiredService<IStringLocalizer<PublicSiteResource>>());
        foreach (var culture in new[] { "ar", "en" })
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            foreach (var (message, path) in new[] { ("وديني على صفحة التسجيل", "/account/register"), ("بدي أتواصل معكم", "/contact"),
                ("افتح صفحة تسجيل الدخول", "/account/login"), ("بدي أعرف الأسعار", "/pricing"), ("Take me to the contact page", "/contact"),
                ("Open school registration", "/account/school-register"), ("about orbit", "/about"), ("features", "/features"), ("faq", "/#faq"), ("home", "/") })
            {
                var answer = guide.Answer(null, message);
                Verify.That(answer.Open && answer.Links.Single().Url == path && !answer.Text.Contains("Guide."), culture + " " + message);
            }
            foreach (var message in new[] { "open admin", "https://example.test", "وديني على حالة النظام", "explain physics", "delete my account", "open login or contact" })
                Verify.That(guide.Answer(null, message) is { Open: false, Links.Count: 0 }, "unsupported " + message);
            Verify.That(guide.Answer("contact", null) is { Open: false, Links.Count: 1 }, "quick reply stays in the chat");
        }
    }
}
