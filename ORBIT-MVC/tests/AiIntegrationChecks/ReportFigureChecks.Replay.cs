using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Actions;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>
/// What ORBIT does with a reply of the model, also with a wrong one (part of --assistant-coverage). Nothing leaves this computer.
/// 1. <see cref="LiveReplies"/>: the replies that NVIDIA really gave on 2026-12-29, letter by letter.
/// 2. <see cref="UnseenMessages"/>: sentences nobody tested before, each with a reply invented here. Most replies are wrong on purpose, in the ways the real model was wrong.
/// 3. <see cref="HiddenAsync"/>: invented names, addresses and numbers never leave.
/// None of this proves that the real model understands a sentence. Only a live run does.
/// </summary>
internal static partial class ReportFigureChecks
{
    /// <param name="Intent">The reply of the first reader; null when it must not be asked.</param>
    /// <param name="Action">The reply of the action reader; null when it must not be asked.</param>
    /// <param name="Expected">Every part must hold. card=title, field:name=value (empty: not filled in), choices=ids, entry=id, op=operation, value:name=..., no value:name, link=address, opens, rows=number, text=...</param>
    private sealed record Replayed(string Who, string Text, string? Intent, string? Action, string Expected, string? Before = null, string? Card = null);

    private const string Other = """{"relation": "other", "steps": []}""";
    private static string Found(string operation, string entry, string values = "") => $$"""{"operation": "{{operation}}", "intent": "{{entry}}", "values": [{{values}}], "also": []}""";
    private static string Step(string relation, string action, params (string Name, string Value)[] values) =>
        JsonSerializer.Serialize(new { relation, steps = new[] { new { action, values = values.Select(v => new { name = v.Name, value = v.Value }) } } });
    private static string With(string name, string value) => $$"""{"name": "{{name}}", "value": "{{value}}"}""";

    /// <summary>The ten messages of the live run, with the replies as they came. Seven of them were wrong or incomplete.</summary>
    private static Replayed[] LiveReplies() =>
    [
        new("T", "اضف قنوات تعليميه", null, """{"relation": "other", "steps": []}""", "card=إنشاء قناة لشُعبي|field:name="),
        new("T", "لا، قصدي أضيف وحدة جديدة", """{"operation": "create", "intent": "change", "values": [], "also": []}""",
            """{"relation": "new", "steps": [{"action": "teacher.lesson", "values": [{"name": "subject", "value": ""}, {"name": "topic", "value": "وحدة جديدة"}, {"name": "minutes", "value": ""}, {"name": "language", "value": "ar"}, {"name": "wishes", "value": ""}]}]}""",
            "card=إنشاء قناة لشُعبي|field:name=", Before: "وديني عالقنوات"),
        new("T", "لا بدي قناة عامة", null, """{"relation": "update", "steps": [{"action": "teacher.channel", "values": [{"name": "name", "value": "لا بدي قناة عامة"}]}]}""",
            "card=إنشاء قناة عامة|field:name=", Card: "teacher.channel"),
        new("T", "محتاج مكان أنزل فيه دروس لطلاب التاسع", """{"operation": "navigate", "intent": "open:Lessons.Studio.Title", "values": [], "also": []}""", null,
            "entry=open:Lessons.Studio.Title|link=/teacher/lessons/create|choices=teacher.channel,teacher.lesson,teacher.public_channel|stays"),
        new("M", "خذني عالمكان اللي بنوزع فيه المعلمين", """{"operation": "navigate", "intent": "open:Nav.TeacherDistribution", "values": [], "also": []}""", null, "entry=open:Nav.TeacherDistribution|link=/teachers|opens|choices="),
        new("M", "كيف يمكنني توزيع المعلمين على الشعب؟", """{"operation": "explain", "intent": "how:distribute-teachers", "values": [], "also": []}""", null, "entry=how:distribute-teachers|text=1.|choices="),
        new("M", "قديش عدد المعلمين عنا", """{"operation": "count", "intent": "school.teachers", "values": [], "also": []}""", null, "entry=school.teachers|op=count|rows=3|no value:search|no value:status"),
        new("S", "شو ضايل علي واجبات", """{"operation": "count", "intent": "student.assignments", "values": [{"name": "status", "value": "pending"}, {"name": "search", "value": "[N1]"}], "also": []}""", null,
            "entry=student.assignments|value:status=pending|no value:search|rows=1|row=Fractions"),
        new("S", "ما بدي أحذف إشي، بس ورجيني قنواتي", """{"operation": "list", "intent": "channels", "values": [], "also": []}""", null, "entry=channels|op=list|link=/channel-workspace|choices="),
        new("A", "Which schools are still waiting for approval?", """{"operation": "list", "intent": "platform.school_requests", "values": [{"name": "status", "value": "[N1]"}], "also": []}""", null,
            "entry=platform.school_requests|op=list|value:status=pending|rows=1|row=Pending")
    ];

    /// <summary>Other words for other wishes. The comment says what is wrong with the reply; without a comment it is a fitting one and only the way through ORBIT is checked.</summary>
    private static Replayed[] UnseenMessages() =>
    [
        // ---- Teacher
        new("T", "ضيفلي قناة لو سمحت", null, Other, "card=إنشاء قناة لشُعبي"),                                                                        // the order is overlooked
        new("T", "أريد أن أضيف قناة عامة", null, Other, "card=إنشاء قناة عامة"),
        new("T", "add a new channel for my class", null, Step("new", "teacher.lesson", ("topic", "new channel")), "card=Create a class channel|field:name="),   // another thing than the one that was ordered
        new("T", "I meant add another one", null, Step("new", "teacher.lesson", ("topic", "another one")), "card=Create a class channel|field:name=", Before: "take me to my channels"),
        new("T", "قصدي أضيف واحد ثاني", null, Step("new", "teacher.lesson", ("topic", "واحد ثاني")), "card=جدولة اجتماع", Before: "وديني عالاجتماعات"),   // the subject is a meeting
        new("T", "مش هيك، بدي وحدة ثانية", Found("create", "change"), Step("new", "teacher.lesson", ("topic", "وحدة ثانية")), "choices=teacher.channel,teacher.public_channel|no card", Before: "وديني عالقنوات"),
        new("T", "بدي وحدة جديدة", Found("create", "change"), Step("new", "teacher.lesson", ("topic", "وحدة جديدة")), "card=إنشاء درس"),   // nothing came before, so the subject is open; that the title is refused is checked in ValuesOnly
        new("T", "no I want a public channel", null, Step("update", "teacher.channel", ("name", "no I want a public channel")), "card=Create a public channel|field:name=", Card: "teacher.channel"),
        new("T", "سميها القناة العامة للفيزياء", null, Step("update", "teacher.channel", ("name", "القناة العامة للفيزياء")), "card=إنشاء قناة لشُعبي|field:name=القناة العامة للفيزياء", Card: "teacher.channel"),   // a name, no other action
        new("T", "لا، خليها بعنوان جديد", null, Step("update", "teacher.channel", ("name", "لا، خليها بعنوان جديد")), "card=إنشاء قناة لشُعبي|field:name=", Card: "teacher.channel"),
        new("T", "I need somewhere to share homework with my students", Found("create", "change"), Step("new", "teacher.assignment"), "choices=teacher.assignment,teacher.channel,teacher.public_channel|no card"),
        new("T", "غير موعد الاجتماع", Found("edit", "change"), null, "no card|choices=|link=/meetings/learning"),   // no action changes a meeting, so the page is shown and no second request is sent
        new("T", "change the time of my meeting", Found("edit", "change"), null, "no card|choices=|link=/meetings/learning"),
        new("T", "احذف القناة", Found("delete", "change"), null, "no card|choices=|link=/teacher/channels"),
        new("T", "أرغب في إضافة قناة مستقلة", null, Other, "card=إنشاء قناة عامة"),
        new("T", "بدي غيرها", Found("create", "change"), Step("new", "teacher.lesson"), "choices=teacher.channel,teacher.public_channel|no card", Before: "وديني عالقنوات"),   // "another one", and not "change it"
        new("T", "اكتبلي أهم أفكار الدرس", Found("other", "learning"), Other, "no card"),                                                                // a question for the sources, no order for a lesson
        new("T", "لا تضيف قناة", Found("cancel", "cancel"), null, "no card"),
        new("T", "حضرلي درس عن الطاقة", null, Step("new", "teacher.lesson", ("topic", "الطاقة")), "card=إنشاء درس"),
        new("T", "كم قناة عندي", Found("count", "channels"), null, "entry=channels|no card|choices="),
        new("T", "اعمل امتحان ثاني", Found("create", "change"), Step("new", "teacher.assignment", ("title", "امتحان الوحدة الأولى")), "card=إنشاء واجب", Before: "وديني عالقنوات"),   // names another thing than the conversation; the title is invented
        new("T", "بدي زي هاي", Found("create", "change"), Step("new", "teacher.lesson"), "choices=teacher.channel,teacher.public_channel|no card", Before: "وديني عالقنوات"),
        new("T", "طيب افتح الصفحة", null, null, "link=/teacher/channels|opens|no card", Before: "كم قناة عندي"),
        new("T", "وين بلاقي قنواتي", Found("navigate", "open:Nav.EducationalChannels"), null, "link=/teacher/channels|choices=|no card"),   // asks where something is, and for nothing new
        new("T", "عدل اسم القناة", Found("edit", "change"), null, "no card|choices=|link=/teacher/channels"),
        // ---- School
        new("M", "لا، قصدي أضيف واحد جديد", Found("create", "change"), Other, "card=تسجيل طالب|field:name=", Before: "كم طالب عنا"),   // the subject is the students
        new("M", "ضيف طالب جديد", null, Other, "card=تسجيل طالب|field:name="),
        new("M", "سجل حضور الطالب", Found("other", "unclear"), Other, "no card"),                                                                        // the student is not what the order is about
        new("M", "أرغب في الاطلاع على قائمة المعلمين", Found("list", "school.teachers"), null, "entry=school.teachers|rows=3"),
        new("M", "وين بنوزع الأساتذة عالصفوف", Found("navigate", "open:Nav.TeacherDistribution"), null, "entry=open:Nav.TeacherDistribution|link=/teachers|choices="),
        new("M", "Is there a teacher called Zorblax here?", Found("list", "school.teachers", With("search", "[N1]")), null, "text=could not find \"Zorblax\"|rows=0"),   // a hidden word that no record has
        new("M", "أضف قناة تعليمية", null, Other, "no card|choices=|link=/school-channels"),   // a school makes channels on their page; the action for channels only hands one over
        new("M", "remove the section", null, null, "no card"),
        // ---- Student
        new("S", "شو باقي علي وظايف؟", Found("list", "student.assignments", With("status", "[N1]")), null, "entry=student.assignments|value:status=pending|rows=1|row=Fractions"),   // a label for a state
        new("S", "ما الواجبات التي لم أسلمها بعد؟", Found("list", "student.assignments", With("status", "pending")), null, "value:status=pending|rows=1|row=Fractions"),
        new("S", "what homework do I still have to hand in", Found("list", "student.assignments", With("status", "pending")), null, "value:status=pending|rows=1|row=Fractions"),
        new("S", "لا، قصدي أضيف واحد جديد", Found("create", "change"), Other, "choices=student.join|no card", Before: "ورجيني قنواتي"),   // the action reader is asked once, not twice
        new("S", "بدي أنضم لقناة", null, Step("new", "student.join"), "card=الانضمام إلى قناة عامة"),
        // ---- Admin
        new("A", "المدارس اللي لسا بانتظار الاعتماد", Found("list", "platform.schools", With("status", "[N1]")), null, "entry=platform.schools|value:status=pending|rows=1"),
        new("A", "ما هي المدارس قيد المراجعة؟", Found("list", "platform.schools", With("status", "pending")), null, "value:status=pending|rows=1"),
        new("A", "schools that nobody approved yet", Found("list", "platform.schools", With("status", "pending")), null, "value:status=pending|rows=1"),
        new("A", "افتح صفحة المدارس", null, null, "link=/admin/schools|opens")
    ];

    private static async Task ReplayAsync(ServiceProvider on, ScriptedModel hosted)
    {
        var sizes = new Dictionary<(string Role, string Reader), int>();
        // The lesson studio is a switch of the platform. It is on where the live run took place.
        await Run(on, s => s.GetRequiredService<Orbit.Web.Ai.Admin.AiFeatureService>().SetAsync(Users["admin"], Orbit.Web.Ai.Admin.AiFeature.TeacherLessonStudio, true, default));
        // One request that waits and one that is decided, so that a lost limit would show both.
        await Run(on, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            SchoolRegistrationReview Review(string status, DateTime? decided) => new() { Id = Guid.NewGuid(), SchoolId = Id["school"], RequestedById = Users["manager"], Status = status, CreatedAt = DateTime.UtcNow.AddDays(-3), DecidedAt = decided, DecidedById = decided is null ? null : Users["admin"] };
            db.AddRange(Review("Pending", null), Review("Approved", DateTime.UtcNow.AddDays(-1)));
            return await db.SaveChangesAsync();
        });
        Verify.Section("Assistant replay: the replies NVIDIA really gave on 2026-12-29");
        await PlayAllAsync(LiveReplies());
        Verify.Section("Assistant replay: unseen sentences with prepared, mostly wrong replies (this proves the server, not the model)");
        await PlayAllAsync(UnseenMessages());
        ValuesOnly();
        // The list of entries is most of what a question costs. In the live run it took 17,224 characters for a teacher, 21,665 for a school, 13,469 for a student and 15,984 for an administrator.
        // The rules must not hold the sentences that are used to test them. Otherwise a later live run would only show that the model can read its own instructions.
        var rules = string.Join('\n', hosted.Requests.Select(r => r.Messages[0].Content).Distinct().Select(text => new ChatWords(text).Text));
        var given = LiveReplies().Concat(UnseenMessages()).Where(one => new ChatWords(one.Text) is { Count: > 2 } words && rules.Contains(words.Text)).Select(one => one.Text).ToList();
        Verify.That(given.Count == 0, "no tested sentence stands in the rules of the model" + (given.Count == 0 ? "" : ": " + string.Join(" | ", given)));
        foreach (var (role, before) in new[] { ("Student", 13469), ("Teacher", 17224), ("School", 21665), ("Admin", 15984) })
            Verify.That(sizes[(role, "orbit_intent")] < before * 0.92, $"{role}: the rules of a question take {sizes[(role, "orbit_intent")]} characters instead of {before}, those of an action {sizes.GetValueOrDefault((role, "orbit_actions"))}");

        // How long the fixed part of a request is.
        async Task PlayAllAsync(Replayed[] all)
        {
            foreach (var one in all)
            {
                var (user, role) = Person(one.Who);
                Task<T> Do<T>(Func<IServiceProvider, AiPrincipal, Task<T>> work) => AsAsync(on, user, role, "ar", work);
                hosted.Script.Clear();
                hosted.Throw = null;
                hosted.ByReader = new() { ["orbit_intent"] = "", ["orbit_actions"] = "" };
                string? conversation = null;
                if (one.Before is { } before) conversation = (await Do((s, who) => s.GetRequiredService<AiChatService>().SendAsync(who, null, before, default))).ConversationId;
                if (one.Card is { } action) conversation = (await Do((s, who) => s.GetRequiredService<AiChatService>().OpenActionAsync(who, null, action, null, default)))!.ConversationId;
                hosted.ByReader = new() { ["orbit_intent"] = one.Intent ?? "", ["orbit_actions"] = one.Action ?? "" };
                var first = hosted.Requests.Count;
                var (reply, intent) = await Do(async (s, who) =>
                {
                    var answer = await s.GetRequiredService<AiChatService>().SendAsync(who, conversation, one.Text, default);
                    return (answer, s.GetRequiredService<ChatConversationStore>().Find(answer.ConversationId, who)?.LastIntent);
                });
                var asked = hosted.Requests.Skip(first).Select(r => r.Schema!.Name).ToList();
                hosted.ByReader = null;
                foreach (var request in hosted.Requests.Skip(first)) sizes[(role, request.Schema!.Name)] = request.Messages[0].Content.Length;
                var wrong = one.Expected.Split('|').Where(part => !Meets(reply, intent, part)).ToList();
                if (asked.Count != asked.Distinct().Count()) wrong.Add("the same reader was asked twice");
                if (one.Intent is null && asked.Contains("orbit_intent")) wrong.Add("the intent was asked for although the action is certain");
                if (one.Action is null && asked.Contains("orbit_actions")) wrong.Add("an action was looked for although none was wanted");
                Verify.That(wrong.Count == 0, $"{role}: {one.Text} ({string.Join(" + ", asked)}){(wrong.Count == 0 ? "" : " NOT " + string.Join(" | ", wrong) + " BUT " + Told(reply, intent))}");
            }
        }
    }

    /// <summary>Which free texts of the model may fill a card: words of the person, and never the order itself.</summary>
    private static void ValuesOnly()
    {
        Verify.Section("Assistant replay: the order is never a value");
        foreach (var (question, given, value, wanted) in new[]
        {
            ("لا، قصدي أضيف وحدة جديدة", "وحدة جديدة", "وحدة جديدة", false), ("لا بدي قناة عامة", "لا بدي قناة عامة", "لا بدي قناة عامة", false), ("add another channel", "another channel", "another channel", false),
            ("أريد إنشاء درس جديد", "درس جديد", "درس جديد", false), ("I want a new lesson please", "I want a new lesson please", "I want a new lesson please", false),
            ("حضرلي درس عن الطاقة", "الطاقة", "الطاقة", true), ("قوانين نيوتن", "قوانين نيوتن", "قوانين نيوتن", true), ("add a channel called My Channel", "My Channel", "My Channel", true),
            ("سميها قناة جديدة", "قناة جديدة", "قناة جديدة", true), ("prepare a lesson about electric units", "electric units", "electric units", true), ("أضف قناة \"قناة عامة\"", "[N1]", "قناة عامة", true)
        })
            Verify.That(Internal<bool>(typeof(ActionReader), "IsText", given, value, question) == wanted, $"\"{value}\" of \"{question}\" is {(wanted ? "a value" : "the order")}");
        foreach (var (said, given, value, invented) in new[]
        {
            ("اعمل امتحان ثاني", "الوحدة الأولى", "الوحدة الأولى", true), ("حضرلي درس عن طاقة الوضع", "الطاقة", "الطاقة", false), ("prepare a lesson about forces", "القوى", "القوى", false),
            ("make a meeting", "Weekly sync", "Weekly sync", true), ("make a meeting \"Weekly sync\"", "[N1]", "Weekly sync", false)
        })
            Verify.That(Internal<bool>(typeof(ActionReader), "IsInvented", given, value, said) == invented, $"\"{value}\" for \"{said}\" is {(invented ? "invented" : "the person's own or a translation")}");
    }

    private static bool Meets(ChatReply r, ReadIntent? intent, string part)
    {
        var (what, value) = part.Split('=', 2) is [var name, var rest] ? (name, rest) : (part, "");
        string Field(string field) => r.Card?.Fields.FirstOrDefault(f => f.Name == field) is { } found ? found.Shown : "(no such field)";
        return what switch
        {
            "card" => r.Card?.Title == value,
            "no card" => r.Card is null,
            "choices" => string.Join(',', (r.Choices ?? []).Select(c => c.Id).Order(StringComparer.Ordinal)) == value,
            "entry" => intent?.Id == value,
            "op" => intent?.Operation == value,
            "rows" => (r.Records?.Rows.Count ?? 0) == int.Parse(value),
            "row" => r.Records?.Rows.Any(row => row.Contains(value)) == true,
            "link" => r.Links.Any(l => l.Href.Split('?')[0].EndsWith(value, StringComparison.Ordinal)) || value == "/teachers" && r.Links.Any(l => l.Href.EndsWith("/academic-years", StringComparison.Ordinal)),
            "opens" => r.OpenPage || r.Links.Any(l => l.Href.EndsWith("/academic-years", StringComparison.Ordinal)),   // without an active year the way starts at the years, and nothing opens by itself
            "stays" => !r.OpenPage,
            "text" => r.Text.Contains(value, StringComparison.Ordinal),
            _ when what.StartsWith("field:", StringComparison.Ordinal) => Field(what[6..]) == value,
            _ when what.StartsWith("value:", StringComparison.Ordinal) => intent?[what[6..]] == value,
            _ when what.StartsWith("no value:", StringComparison.Ordinal) => intent?[what[9..]] is null,
            _ => throw new InvalidOperationException(part)
        };
    }

    private static string Told(ChatReply r, ReadIntent? intent) => $"{Line(r)} card={r.Card?.Title} {string.Join("; ", r.Card?.Fields.Select(f => f.Name + "=" + f.Shown) ?? [])} choices={string.Join(',', r.Choices?.Select(c => c.Id) ?? [])} "
        + $"links={string.Join(',', r.Links.Select(l => l.Href))} opens={r.OpenPage} entry={intent?.Id} {string.Join("; ", intent?.Values.Select(v => v.Key + "=" + v.Value) ?? [])}";

    /// <summary>Invented private values in all three ways of speaking. Everything that is sent, both readers and the earlier messages, is searched for them.</summary>
    private static async Task HiddenAsync(ServiceProvider on, ScriptedModel hosted)
    {
        Verify.Section("Assistant replay: private values never leave, the meaning does");
        string[] secrets = ["Zorblax", "Quillfeather", "زمردان", "قحطبان", "كمال", "علي حسن", "zorblax", "example.test", "0791112223", "9871234567", "2000112233", "secret-link"];
        (string Who, string Text, string[] Readable)[] messages =
        [
            ("M", "ضيفلي الطالب زمردان قحطبان، إيميله zorblax@example.test ورقمه 0791112223", ["ضيفلي", "الطالب"]),
            ("M", "لا تحذف المعلم كمال زمردان", ["لا", "تحذف", "المعلم"]),
            ("M", "Do not remove Zorblax Quillfeather, student number 9871234567", ["not", "remove", "student"]),
            ("M", "ضايل علي حسن شي؟", ["ضايل"]),
            ("T", "ما بدي أنشر واجب لقحطبان، رقمه الوطني 2000112233", ["ما", "بدي", "أنشر", "واجب"]),
            ("T", "انشر الرابط https://example.test/secret-link بالقناة", ["انشر", "بالقناة"]),
            ("S", "هل سلم علي حسن الواجب", ["هل", "سلم", "الواجب"]),
            ("S", "شو علي واجبات", ["علي", "واجبات"]),
            ("S", "لسا ضايل علي وظايف", ["ضايل", "علي"]),
            ("A", "Is the school of Zorblax still waiting for approval?", ["school", "still", "waiting", "approval"]),
            ("A", "مدرسة زمردان بانتظار الاعتماد", ["مدرسة", "بانتظار", "الاعتماد"]),
            ("A", "لا توافق على مدرسة قحطبان", ["لا", "توافق", "مدرسة"])
        ];
        foreach (var (who, text, readable) in messages)
        {
            var (user, role) = Person(who);
            hosted.Script.Clear();
            hosted.ByReader = new() { ["orbit_intent"] = Found("other", "unclear"), ["orbit_actions"] = Other };
            var first = hosted.Requests.Count;
            var reply = await AsAsync(on, user, role, "ar", (s, person) => s.GetRequiredService<AiChatService>().SendAsync(person, null, text, default));
            // The second message shows that the earlier one is hidden as well.
            await AsAsync(on, user, role, "ar", (s, person) => s.GetRequiredService<AiChatService>().SendAsync(person, reply.ConversationId, "شو قصدك؟", default));
            var sent = string.Join('\n', hosted.Requests.Skip(first).SelectMany(r => r.Messages.Skip(1)).Select(m => m.Content));
            var held = secrets.Where(s => sent.Contains(s, StringComparison.OrdinalIgnoreCase)).ToList();
            var missing = readable.Where(w => !ReadableIn(text, w)).ToList();
            Verify.That(sent.Length > 0 && held.Count == 0 && missing.Count == 0, $"{role}: {text} -> {ActionReaderHide(text)}{(held.Count > 0 ? " HOLDS " + string.Join(", ", held) : "")}{(missing.Count > 0 ? " HIDES " + string.Join(", ", missing) : "")}");
        }
        hosted.ByReader = null;
    }

    private static string ActionReaderHide(string text) => Internal<string>(typeof(ActionReader), "Hide", Internal<QuestionMask>(typeof(ActionReader), "Mask"), text);
    private static bool ReadableIn(string text, string word) => ActionReaderHide(text).Split(' ', '"').Contains(word);
}
