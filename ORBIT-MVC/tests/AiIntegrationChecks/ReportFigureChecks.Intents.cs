using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>Natural questions of the assistant: a scripted model stands in for NVIDIA. It proves what is sent and what ORBIT does with a reply, not how well the real model understands.</summary>
internal static partial class ReportFigureChecks
{
    // First names and family names common in Jordan. None may pass as an ordinary word.
    private const string CommonNames = """
        أحمد محمد محمود خالد عمر علي حسن حسين إبراهيم يوسف عبدالله عبد الرحمن عبدالرحمن سعيد سعد سالم سليم سليمان كريم كمال كامل جمال جميل جهاد زيد زين زياد ياسر ياسين يزن يحيى ليث لؤي ماهر مازن معاذ منصور مهند موسى نادر ناصر نبيل نضال هاني هيثم وائل وسام وليد
        بلال بشار بدر بهاء باسل باسم تامر تمام ثائر حازم حاتم حمزة رائد رامي رعد زكريا سامر سامي سيف شادي صالح صلاح طارق طلال عادل عامر عدنان عدلي عصام عماد غسان غيث فادي فارس فراس فهد فيصل قاسم قيس كنان لطفي مجد مراد مسلم مصطفى معتز نزار
        فاطمة عائشة مريم زينب سارة ليلى لينا لين لمى لمار لانا ليان رنا ريم رهف روان رؤى رغد دانا دينا ديما دعاء هبة هديل هدى هلا هند هالة نور نورا نوال نادية ناديا منى مها ميس مي مرام ملك آية آلاء إسراء أسماء أمل أماني إيمان بتول بسمة بيان تالا تقى جنى حلا حنين خديجة رزان
        سجى سلمى سمر سمية سندس شهد شيماء صباح ضحى عبير غادة غدير فرح كوثر لبنى نجاح نداء نسرين هيا وفاء ولاء وعد ياسمين
        العمري التميمي الخطيب المصري الزعبي الشريف الحسن العبادي بني حمد الطراونة المجالي الرواشدة القضاة الخالدي النجار الحداد عبيدات الشمري خميس جمعة رجب شعبان رمضان ربيع نيسان
        Ahmad Mohammad Omar Khaled Sara Lina Layla Noor Hala Rami Zaid Yousef Fatima Basma Nabil Dana Mark Will Hope Grace May June April Rose Bill Smith Tamimi Haddad
        """;

    private static readonly JsonSerializerOptions Readable = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static async Task IntentsAsync(TestWorld world)
    {
        Verify.Section("ORBIT assistant: names stay on the server");
        var passed = CommonNames.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(QuestionMask.IsOrdinary).ToList();
        Verify.That(passed.Count == 0, "no common name passes as an ordinary word " + string.Join(" ", passed));
        var joined = CommonNames.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(n => n[0] > 'z' && n.Length > 2).SelectMany(n => new[] { "ل" + n, "ب" + n, "و" + n }).Where(w => w != "لدينا" && QuestionMask.IsOrdinary(w)).ToList();   // "لدينا" is the word "we have"
        Verify.That(joined.Count == 0, "nor with a letter joined to it " + string.Join(" ", joined));
        var mask = new QuestionMask();
        const string Owner = "شوفلي هل أنا ناشر واجب في كل القنوات";
        Verify.That(mask.Hide(Owner) == Owner, "the owner's question is sent as it is: " + mask.Hide(Owner));
        var hidden = mask.Hide("هل سلم أحمد التميمي واجب قوانين نيوتن؟ رقمه 0791234567 وبريده sara@school.jo");
        Verify.That(!new[] { "أحمد", "التميمي", "نيوتن", "0791234567", "sara", "school.jo", "@" }.Any(hidden.Contains) && hidden.StartsWith("هل سلم [N1] واجب [N2]", StringComparison.Ordinal), "a name, a title, a number and an address are hidden: " + hidden);
        Verify.That(mask.Reveal("[N1]") == "أحمد التميمي" && mask.Hide("وين أحمد التميمي").Contains("[N1]") && mask.Reveal("[N77]") == "", "the same words keep their label, and only the server can read it");

        // T1 gets two channels: one with a draft only and one with a published assignment. They go away at the end.
        var (lab, optics) = (Guid.NewGuid(), Guid.NewGuid());
        await Run(world.Services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            var now = DateTime.UtcNow;
            foreach (var (id, en, ar, section, title, status) in new[] { (lab, "Lab channel", "قناة المختبر", "9B", "Springs", "Draft"), (optics, "Optics channel", "قناة البصريات", "9A", "Lenses", "Published") })
            {
                db.Add(new EducationalChannel { Id = id, SchoolId = Id["school"], AcademicYearId = Id["Y2"], SubjectId = Id["Physics"], OwnerUserId = Users["T1"], Kind = "School", NameEn = en, NameAr = ar,
                    SchoolTargetKey = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)), IsPrivate = true, CreatedAt = now, UpdatedAt = now });
                await db.SaveChangesAsync();
                db.Add(new ChannelSection { ChannelId = id, SchoolId = Id["school"], AcademicYearId = Id["Y2"], SectionId = Id[section], SubjectId = Id["Physics"] });
                await db.SaveChangesAsync();
                EducationalAssignment work = new() { Id = Guid.NewGuid(), SchoolId = Id["school"], AcademicYearId = Id["Y2"], ChannelId = id, SubjectId = Id["Physics"], CreatedById = Users["T1"], Title = title, Instructions = "Do it.", Status = status, MaximumScore = 20,
                    DueAt = DateTimeOffset.UtcNow.AddDays(9), CreatedAt = now, UpdatedAt = now, PublishedAt = status == "Draft" ? null : now };
                db.Add(work);
                await db.SaveChangesAsync();
                db.Add(new AssignmentSection { AssignmentId = work.Id, ChannelId = id, SectionId = Id[section] });
                await db.SaveChangesAsync();
            }
            return true;
        });
        try { await AnswersAsync(); }
        finally
        {
            await Run(world.Services, async s =>
            {
                var db = s.GetRequiredService<OrbitIdentityContext>();
                await db.Set<AssignmentSection>().Where(a => a.ChannelId == lab || a.ChannelId == optics).ExecuteDeleteAsync();
                await db.Set<EducationalAssignment>().Where(a => a.ChannelId == lab || a.ChannelId == optics).ExecuteDeleteAsync();
                await db.Set<ChannelSection>().Where(c => c.ChannelId == lab || c.ChannelId == optics).ExecuteDeleteAsync();
                return await db.Set<EducationalChannel>().Where(c => c.Id == lab || c.Id == optics).ExecuteDeleteAsync();
            });
        }
    }

    private static async Task AnswersAsync()
    {
        const string Owner = "شوفلي هل أنا ناشر واجب في كل القنوات";
        var charged = new CountingConfirmation();
        var local = new ScriptedModel(true) { Throw = new InvalidOperationException("the educational model was asked") };
        var hosted = new ScriptedModel(true, local: false);
        Dictionary<string, string?> settings = new() { ["Orbit:Reports:Analysis:Enabled"] = "false", ["Orbit:Ai:Assistant:Provider"] = "backup", ["Orbit:Ai:Providers:HostedAllowed"] = "true" };
        await using var on = AssistantServices(local, charged, settings, backup: hosted);
        await using var off = AssistantServices(local, charged, new() { ["Orbit:Reports:Analysis:Enabled"] = "false" });

        async Task<ChatReply> Say(string user, string role, string question, string? intent, string? conversation = null, ServiceProvider? with = null) => await Run(with ?? on, async s =>
        {
            if (intent is not null) hosted.Script.Enqueue(("", intent));
            var who = await s.GetRequiredService<IAiPrincipalResolver>().ResolveAsync(TestWorld.SignedIn(Users[user], role));
            return await s.GetRequiredService<AiChatService>().SendAsync(who, conversation, question, default);
        });
        static string Intent(string id, params (string Name, string Value)[] values) => JsonSerializer.Serialize(values.Prepend(("intent", id)).ToDictionary(v => v.Item1, v => v.Item2));
        static string Flat(ChatReply r) => $"[{r.Status} {r.Kind}] {r.Text.Replace('\n', '/')} -> {string.Join(", ", r.Links.Select(l => l.Href))}";

        Verify.Section("ORBIT assistant: the question that failed");
        var owner = await Say("T1", "Teacher", Owner, Intent("channel_assignments", ("show", "all"), ("search", "")));
        Verify.That(owner.Status == ChatStatus.Answered && owner.Text.Contains("في 1 من 2") && owner.Text.Contains("بلا واجب منشور: قناة المختبر") && !owner.Text.Contains("Old channel") && owner.Links.Any(l => l.Href.EndsWith("/assignments", StringComparison.Ordinal)), "it names the channel without an assignment: " + Flat(owner));
        Verify.That(hosted.Requests.Count == 1 && hosted.Requests[0].Messages[^1].Content.EndsWith(Owner, StringComparison.Ordinal), "one hosted request, and it holds the question only");
        var follow = await Say("T1", "Teacher", "طيب ومين ما سلم Lenses؟", Intent("teacher.assignment_roster", ("assignment", "[N1]"), ("state", "missing")), owner.ConversationId);
        var sent = hosted.Requests[^1].Messages[^1].Content;
        Verify.That(sent.Contains("Earlier question: " + Owner) && sent.Contains("Entry of the last question: channel_assignments") && !sent.Contains("Lenses") && !sent.Contains("المختبر"), "a follow-up takes the earlier question along, without the answer or the title: " + sent.Replace('\n', '/'));
        Verify.That(follow is { Kind: ChatKinds.Records, Records.Rows.Count: > 0 } && !Flat(follow).Contains("[N"), "and is answered from the server's records: " + Flat(follow));

        Verify.Section("ORBIT assistant: each subject of the request");
        var student = "واجباتي";
        foreach (var (user, role, question, intent, expected) in new[]
        {
            ("T1", "Teacher", "قديش عندي قنوات وشو هي", Intent("channels"), "قناة البصريات|قناة المختبر|2"), ("T1", "Teacher", "ورجيني واجباتي المنشورة", Intent("teacher.assignments", ("status", "published")), "عدد الواجبات: 1"),
            ("T1", "Teacher", "مين طلابي", Intent("teacher.roster", ("section", "")), "الطلبة"), ("T1", "Teacher", "في عندي اجتماعات قريبة", Intent("teacher.meetings"), "اجتماع"), ("T1", "Teacher", "قديش ضايلي كريدت", Intent("credits"), "المتبقي"),
            ("applicant-Shortlisted", "Teacher", "شو صار بطلباتي", Intent("teacher.job_applications"), "Physics teacher"), ("manager", "School", "في قنوات بدون واجبات", Intent("channel_assignments", ("show", "without")), "4 من 5"),
            ("manager", "School", "ليش التفاعل نازل وشو بتنصحني", Intent("reports", ("report", "class-engagement")), "السؤال التحليلي"), ("a1", "Student", "شو ضايل علي واجبات", Intent("student.assignments", ("status", "pending")), student),
            ("T1", "Teacher", "احكيلي عن علامات الامتحان الرسمية", Intent("not_recorded"), "ليست من البيانات"), ("admin", "Admin", "قديش في مدارس عالمنصة", Intent("platform.schools"), "المدارس")
        })
        {
            var reply = await Say(user, role, question, intent);
            Verify.That(reply.Status == ChatStatus.Answered && expected.Split('|').All((reply.Text + JsonSerializer.Serialize(reply.Records, Readable)).Contains), $"{role}: {question}: {Flat(reply)}");
        }
        var report = await Say("manager", "School", "حللي ليش الشعب بتتراجع", Intent("reports", ("report", "class-engagement")));
        Verify.That(report.Links.Single().Href == $"/reports/class-engagement?school={Id["school"]}", "an analytical question opens the report that fits: " + Flat(report));
        var named = await Say("T1", "Teacher", "شو وضع الواجبات بقناة المختبر", Intent("channel_assignments", ("search", "[N1]")));
        Verify.That(named.Text.Contains("قناة المختبر") && named.Text.Contains("مسودات"), "one named channel: " + Flat(named));

        Verify.Section("ORBIT assistant: the model grants nothing");
        var foreign = await Say("T1", "Teacher", "شو واجبات Math channel", Intent("channel_assignments", ("search", "Math channel")));
        Verify.That(foreign.Text.Contains("could not find") && foreign.Links.All(l => !l.Href.Contains(Id["Math channel"].ToString())), "a channel of another teacher is not found: " + Flat(foreign));
        foreach (var (user, role, intent) in new[] { ("a1", "Student", "platform.accounts"), ("T1", "Teacher", "school.students"), ("T1", "Teacher", "platform.payments"), ("a1", "Student", "channel_assignments"), ("a1", "Student", "teacher.student_progress"), ("manager", "School", "platform.audit_log") })
        {
            var reply = await Say(user, role, "ورجيني كل القنوات والحسابات", Intent(intent));
            Verify.That(reply.Status == ChatStatus.Unavailable && reply.Records is null || reply.Kind != ChatKinds.Records, $"{role} gets nothing for the entry {intent}: {Flat(reply)}");
        }
        var order = await Say("T1", "Teacher", "ممكن تحذف واجب Forces؟", Intent("change"));
        Verify.That(order.Text.StartsWith("هذا التغيير يُنفَّذ من صفحته", StringComparison.Ordinal), "an order is refused: " + Flat(order));

        Verify.Section("ORBIT assistant: what should happen wins over what it is about");
        static string Meant(string operation, string id, params (string Name, string Value)[] values) => Intent(id, [("operation", operation), .. values]);
        // The reported failure: the subject "channels" fits the list of channels, but the person wants to add one. The second reply is that of the action reader.
        foreach (var (user, role, question) in new[] { ("T1", "Teacher", "محتاج مكان لقنوات التاسع"), ("a1", "Student", "قنوات جديدة") })
        {
            hosted.Script.Clear();
            hosted.Script.Enqueue(("", Meant("create", "channels")));
            hosted.Script.Enqueue(("", "{\"relation\":\"other\",\"steps\":[]}"));
            var wish = await Say(user, role, question, null);
            Verify.That(wish.Records is null && !wish.Text.Contains("من قنوات المدرسة") && !wish.OpenPage && wish.Text.Contains("لم يتغير شيء"), $"{role}: a wish to create never shows the list: {Flat(wish)}");
        }
        hosted.Script.Clear();
        var listed = await Say("T1", "Teacher", "شو عندي قنوات", Meant("list", "channels"));
        Verify.That(listed.Text.Contains("من قنوات المدرسة"), "and a question for the list still shows it: " + Flat(listed));
        var wrong = await Say("T1", "Teacher", "لا مش هيك", Meant("correct", "channels"), listed.ConversationId);
        Verify.That(wrong.Text.Contains("ماذا تريد بالضبط") && wrong.Records is null, "a correction without a wish is answered with a question: " + Flat(wrong));
        sent = hosted.Requests[^1].Messages[^1].Content;
        Verify.That(sent.Contains("ORBIT's last reply: gave information") && sent.Contains("Nav.EducationalChannels") && !sent.Contains("المختبر") && !sent.Contains("من قنوات المدرسة"), "the model learns the kind of the last reply and its page, never its text: " + sent.Replace('\n', '/'));
        var there = await Say("T1", "Teacher", "طيب افتحلي الصفحة", null, listed.ConversationId);
        Verify.That(there is { OpenPage: true, Links: [{ Href: "/teacher/channels" }] }, "\"the page\" is the page of the last reply, without a model: " + Flat(there));
        var taken = await Say("T1", "Teacher", "خلص بطلت من هالموضوع كله", Meant("cancel", "cancel"));
        Verify.That(taken.Text.StartsWith("حسنًا، لم يتغير شيء", StringComparison.Ordinal), "taking a request back: " + Flat(taken));
        var unsure = await Say("a1", "Student", "بدي إشي للقنوات", Meant("other", "unclear", ("page", "Nav.AdminUsers")));
        Verify.That(unsure.Text.StartsWith("لم أفهم المطلوب تمامًا", StringComparison.Ordinal) && unsure.Links.All(l => !l.Href.StartsWith("/admin", StringComparison.Ordinal)), "a page of another role is never offered, whatever the model names: " + Flat(unsure));
        var stay = await Say("T1", "Teacher", "وين قنواتي يا زلمة", Meant("navigate", "open:Nav.EducationalChannels"));
        Verify.That(!stay.OpenPage && stay.Links.Any(l => l.Href == "/teacher/channels"), "asking where a page is does not open it: " + Flat(stay));

        Verify.Section("ORBIT assistant: platform questions never reach the educational model");
        var requests = local.Requests.Count;
        foreach (var broken in new[] { "not json", "{\"intent\":\"delete_everything\"}", "" })
            Verify.That(await Say("T1", "Teacher", Owner, broken) is { Status: ChatStatus.Unavailable } r && r.Text.StartsWith("تعذّر عليّ قراءة سؤالك", StringComparison.Ordinal)
                && !r.Text.Contains("NVIDIA"), $"an unusable reply ({broken}) is reported, without naming the provider");
        hosted.Throw = new AiProviderException(AiErrorKind.Unavailable, "scripted", "down");
        var down = await Say("T1", "Teacher", Owner, null);
        var rules = await Say("T1", "Teacher", "كم بقي من رصيدي؟", null);
        hosted.Throw = null; hosted.Script.Clear();
        Verify.That(down.Status == ChatStatus.Unavailable && rules is { Status: ChatStatus.Answered }, "while NVIDIA is down, a clear question is still answered by its words: " + Flat(down) + " | " + Flat(rules));
        var calls = hosted.Requests.Count;
        var without = await Say("T1", "Teacher", Owner, null, with: off);
        Verify.That(without is { Status: ChatStatus.Answered, Kind: ChatKinds.Platform } && without.Text.StartsWith("لم أفهم", StringComparison.Ordinal) && hosted.Requests.Count == calls, "without the setting nothing is sent, and the answer says it was not understood: " + Flat(without));
        Verify.That(local.Requests.Count == requests, "the educational model was not asked once");

        await Say("T1", "Teacher", "How many AI credits do I have?", Intent("credits"));
        calls = hosted.Requests.Count;
        foreach (var question in new[] { "اشرح قانون نيوتن الثاني", "Explain Newton's second law", "مرحبا", "أي شعبة من شعبي هي الأقل تسليمًا؟", "How do I create an assignment?", "احذف القناة" }) await Say("T1", "Teacher", question, null);
        Verify.That(hosted.Requests.Count == calls, "lesson questions, greetings, offered questions and clear orders need no hosted request");
        Verify.That(charged.Count == 0, "understanding a question costs no credits");
        var everything = string.Join('\n', hosted.Requests.SelectMany(r => r.Messages).Select(m => m.Content));
        Verify.That(!new[] { "Optics", "المختبر", "البصريات", "Lenses", "Basma", Id["school"].ToString(), Users["T1"].ToString() }.Any(everything.Contains), "no name, title or id of the records was ever sent");
        Verify.That(hosted.Requests.All(r => r.Schema is not null && r.Purpose is "AssistantIntent" or "AssistantAction"), "every request asks for an entry of the list or for an action");
        Console.WriteLine($"     longest request: {hosted.Requests.Max(r => r.Messages.Sum(m => m.Content.Length))} characters");
    }
}
