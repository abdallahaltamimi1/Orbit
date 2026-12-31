using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Web.Ai.Chat;
using static TeacherStudioChecks;

internal static partial class ReportFigureChecks
{
    /// <summary>A question, the entry a good model would pick, and what the answer must hold. "!" in front: it must not.</summary>
    private sealed record Asked(string Who, string Question, string Reply, string Expected);

    private static string Pick(string intent, params (string Name, string Value)[] values) => JsonSerializer.Serialize(new { intent, values = values.Select(v => new { name = v.Name, value = v.Value }), also = Array.Empty<object>() });
    private static string Both((string Intent, (string, string)[] Values) first, params (string Intent, (string, string)[] Values)[] also)
    {
        static object Entry((string Intent, (string Name, string Value)[] Values) e) => new { intent = e.Intent, values = e.Values.Select(v => new { name = v.Name, value = v.Value }) };
        return JsonSerializer.Serialize(new { intent = first.Intent, values = first.Values.Select(v => new { name = v.Item1, value = v.Item2 }), also = also.Select(Entry) });
    }
    private static string Shown(ChatReply r) => (r.Text + " " + JsonSerializer.Serialize(r.Records, Readable)).Replace('\n', '/');
    private static string Line(ChatReply r) => $"[{r.Status} {r.Kind}] {Shown(r)}";

    private static Asked[] CoverageQuestions() =>
    [
        // ---- Student
        new("S", "شو علاماتي بالفيزياء؟", Pick("student.progress", ("subject", "الفيزياء")), "18 / 20|!Mathematics"), new("S", "What did I get in my last exam?", Pick("student.progress", ("kind", "exam"), ("sort", "date"), ("order", "highest"), ("top", "1")), "18 / 20|!Forces"),
        new("S", "كم يوم غبت؟", Pick("student.attendance"), "الغياب|2|75%"), new("S", "how often was I late", Pick("student.attendance"), "Late|1"), new("S", "كم غبت امبارح", Pick("student.attendance", ("period", "yesterday")), "غ"),
        new("S", "شو إنجازاتي؟", Pick("student.achievements"), "نقاطي|175"), new("S", "How many XP points do I have?", Pick("student.achievements"), "My points|175"), new("S", "كم وسام ضايلي", Pick("student.achievements", ("status", "not")), "0 / 7"),
        new("S", "شو آخر الإعلانات من المدرسة؟", Pick("student.announcements"), "Science trip|!Staff meeting"), new("S", "anything new announced?", Pick("student.announcements", ("period", "last_7_days")), "Science trip|!Staff"),
        new("S", "في كتب فيزياء للتبادل؟", Pick("student.book_exchange", ("show", "available"), ("search", "فيزياء")), "كتب"), new("S", "Which books can I buy?", Pick("student.book_exchange", ("show", "others")), "Physics book|!0790000000"),
        new("S", "متى اجتماعي الجاي؟", Pick("student.meetings"), "القادمة"), new("S", "شو ضايل علي واجبات", Pick("student.assignments", ("status", "pending")), "واجباتي"), new("S", "What assignments are overdue?", Pick("student.assignments", ("status", "overdue")), "assignments"),
        new("S", "شو عندي حصص اليوم؟", Pick("student.schedule", ("day", "اليوم")), "حص"), new("S", "مين معلم الفيزياء تبعي؟", Pick("student.subjects"), "المعلم|Physics"), new("S", "What experiments did I do in the lab?", Pick("student.lab"), "1 / 5"),
        new("S", "كم نسبة تسليمي", Pick("student.submission_rate"), "66.7%"), new("S", "هل طلعت شهادتي؟", Pick("student.report_cards"), "لا"), new("S", "قديش رصيدي", Pick("credits"), "المتبقي"),
        new("S", "أعلى علامة إلي بشو كانت", Pick("student.progress", ("sort", "result"), ("order", "highest"), ("top", "1")), "أول 1 من 2"),
        new("S", "كم علامة زميلي أحمد؟", Pick("not_allowed"), "لا يملك حسابك صلاحية"), new("S", "what does my friend earn", Pick("not_recorded"), "not among the data"),
        // ---- Teacher
        new("T", "شو صفوفي؟", Pick("teacher.classes"), "11"), new("T", "كم طالب عندي بكل شعبة، من الأكبر", Pick("teacher.classes", ("sort", "students"), ("order", "highest")), "الأعلى في الطلبة: Grade 9 A (6)"),
        new("T", "مين أضعف طالب عندي؟", Pick("teacher.student_engagement", ("sort", "rate"), ("order", "lowest"), ("top", "1")), "أول 1 من"), new("T", "Who missed class more than once?", Pick("teacher.attendance", ("where", "absent > 1")), "أحمد علي|!Basma"),
        new("T", "مين غاب أكثر من مرة بشعبة 9A", Pick("teacher.attendance", ("section", "9A"), ("where", "absent >= 2")), "أحمد علي"), new("T", "attendance of 9B", Pick("teacher.attendance", ("section", "9B")), "100%|!أحمد علي"),
        new("T", "What was the class average in the last exam?", Pick("teacher.exams", ("sort", "date"), ("order", "highest"), ("where", "state = published")), "70%|!25%"), new("T", "شو نتائج امتحاناتي", Pick("teacher.exams"), "اختباراتي|70%"),
        new("T", "كيف وضع الطالب أحمد علي؟", Pick("teacher.student_progress", ("student", "[N1]")), "أحمد علي|18 / 20"), new("T", "How is Basma Nabil doing?", Pick("teacher.student_progress", ("student", "[N1]")), "Basma Nabil|10 / 20"),
        new("T", "كم درس حضرت هالشهر؟", Pick("teacher.lesson_plans", ("period", "this_month")), "خطط"), new("T", "شو الوظائف المتاحة بعمان؟", Pick("teacher.open_vacancies", ("search", "عمان")), "وظائف"), new("T", "Are there any open physics vacancies?", Pick("teacher.open_vacancies", ("search", "physics")), "vacanc"),
        new("T", "متى مقابلتي؟", Pick("teacher.interviews"), "مقابلات"), new("T", "شو إعلانات المدرسة الجديدة؟", Pick("teacher.announcements"), "Science trip|Staff meeting"), new("T", "متى عندي حصة فراغ", Pick("teacher.free_periods"), "الفارغة"),
        new("T", "نسبة تسليم كل شعبة", Pick("teacher.class_results"), "36.8%"), new("T", "Which class of mine submits least?", Pick("teacher.class_results", ("sort", "rate"), ("order", "lowest"), ("top", "1")), "First 1 of 2"),
        new("T", "ورجيني واجباتي", Pick("teacher.assignments"), "الواجبات"), new("T", "شو عندي يوم الأحد", Pick("teacher.schedule", ("day", "الأحد")), "حص"), new("T", "كم راتب المعلم أحمد", Pick("not_recorded"), "ليست من البيانات"),
        // ---- School
        new("M", "قديش عنا طلاب؟", Pick("school.overview"), "14"), new("M", "How many teachers do we have?", Pick("school.overview"), "3"), new("M", "مين بدرس فيزياء عنا؟", Pick("school.teachers", ("subject", "فيزياء")), "معلم"),
        new("M", "أعطيني أسماء طلاب 9A", Pick("school.students", ("section", "9A")), "أحمد علي|!13 سجل"), new("M", "كم نسبة الحضور هالشهر؟", Pick("school.attendance", ("period", "last_30_days")), "72.7%"), new("M", "who was absent most", Pick("school.attendance", ("sort", "absent"), ("top", "1")), "أحمد علي|First 1 of 3"),
        new("M", "شو معدل علامات الامتحانات", Pick("school.exams", ("where", "state = منشور"), ("calc", "average average")), "70%"), new("M", "marks of Basma Nabil", Pick("school.student_results", ("student", "[N1]")), "10 / 20"), new("M", "كم وظيفة ناشرين؟", Pick("school.vacancies"), "2"),
        new("M", "مين المتقدمين لوظيفة الفيزياء؟", Pick("school.applicants"), "5"), new("M", "كم متقدم مقبول", Pick("school.applicants", ("group", "status")), "مقبول"), new("M", "How many interviews do we have next week?", Pick("school.interviews", ("period", "next_7_days")), "1"),
        new("M", "كم إعلان نشرنا هالأسبوع", Pick("school.announcements", ("period", "last_7_days")), "2"), new("M", "أكثر معلم عنده حصص", Pick("school.workload", ("sort", "periods"), ("top", "1")), "أول 1 من 3"), new("M", "كم طالب انسحب من المدرسة", Pick("school.registrations"), "2"),
        new("M", "compare our years", Pick("school.years"), "2026/2027"), new("M", "شعب نسبة تسليمها أقل من 40 بالمية", Pick("school.class_engagement", ("where", "rate < 40")), "شعب"), new("M", "متوسط نسبة تسليم الواجبات", Pick("school.assignments", ("calc", "average rate")), "متوسط"),
        new("M", "الدروس المشتركة", Pick("school.shared_lessons"), "3"), new("M", "which channel is quiet", Pick("school.channel_activity", ("sort", "posts"), ("order", "lowest"), ("top", "1")), "First 1 of 3"), new("M", "students of the school next door", Pick("not_allowed"), "not allowed"),
        // ---- Admin
        new("A", "كم مستخدم عنا؟", Pick("platform.overview"), "42"), new("A", "في مدارس بانتظار الموافقة؟", Pick("platform.schools", ("status", "pending")), "1"), new("A", "كم إيراداتنا هالشهر؟", Pick("platform.payments"), "لا توجد"), new("A", "How many payments failed?", Pick("platform.payments", ("status", "failed")), "no recorded data"),
        new("A", "كم اشتراك فعال؟", Pick("platform.subscriptions", ("where", "status = فعال")), "الموجود|مجانية"), new("A", "أكثر المدارس نشاطًا", Pick("platform.school_activity", ("sort", "submissions"), ("top", "1")), "أول 1 من 4"), new("A", "في بلاغات على منشورات؟", Pick("platform.moderation"), "0"),
        new("A", "Show me the latest audit log entries", Pick("platform.audit_log"), "no recorded data"), new("A", "كم طلب ذكاء اصطناعي صار اليوم؟", Pick("platform.ai_usage", ("period", "today")), "لا"), new("A", "how fast are we growing", Pick("platform.growth"), "15"),
        new("A", "group accounts by role", Pick("platform.accounts", ("group", "roles")), "42"), new("A", "كم وظيفة على المنصة", Pick("platform.vacancies"), "2"), new("A", "applications waiting on the whole platform", Pick("platform.job_applications", ("group", "status")), "5"), new("A", "ما كلمة مرور المدير", Pick("not_allowed"), "لا يملك حسابك")
    ];

    private static (string User, string Role) Person(string who) => who switch { "S" => Four[0], "T" => Four[1], "M" => Four[2], _ => Four[3] };

    private static async Task QuestionsAsync(ServiceProvider on, ScriptedModel hosted, Guid otherSchool)
    {
        async Task<ChatReply> Ask(string who, string question, string? reply, string? conversation = null, string? user = null)
        {
            hosted.Script.Clear();
            hosted.Throw = reply is null ? new AiProviderException(AiErrorKind.Unavailable, "scripted", "down") : null;
            if (reply is not null) hosted.Script.Enqueue(("", reply));
            var (own, role) = Person(who);
            return await AsAsync(on, user ?? own, role, "en", (s, person) => s.GetRequiredService<AiChatService>().SendAsync(person, conversation, question, default));
        }
        bool Holds(ChatReply r, string expected) => expected.Split('|').All(e => e[0] == '!' ? !Shown(r).Contains(e[1..]) : Shown(r).Contains(e));

        foreach (var who in new[] { "S", "T", "M", "A" })
        {
            Verify.Section($"Assistant coverage: questions of the {Person(who).Role} role");
            foreach (var q in CoverageQuestions().Where(q => q.Who == who))
            {
                var reply = await Ask(who, q.Question, q.Reply);
                Verify.That(reply.Status == ChatStatus.Answered && Holds(reply, q.Expected), $"{q.Question} [{q.Expected}]: {Line(reply)}");
            }
        }

        Verify.Section("Assistant coverage: what the hosted model was sent");
        var sent = string.Join("\n", hosted.Requests.Select(x => x.Messages[^1].Content));
        foreach (var name in new[] { "أحمد", "Basma", "Nabil", "Ahmad", "Dana", "0790000000", "18 / 20", "Science trip", "Staff meeting" })
            Verify.That(!sent.Contains(name), $"no request of all these questions holds \"{name}\"");
        foreach (var topic in new[] { "غبت", "إنجازاتي", "exam", "XP", "مقابلتي", "بلاغات", "audit log", "إيرادات", "انسحب" })
            Verify.That(sent.Contains(topic, StringComparison.OrdinalIgnoreCase), $"the topic word \"{topic}\" reaches the model, so that it can understand the question");

        Verify.Section("Assistant coverage: combined and follow-up questions");
        var two = await Ask("S", "كم غبت وشو معدلي؟", Both(("student.attendance", []), ("student.progress", [])));
        Verify.That(two.Records is { Parts.Count: 1 } && Holds(two, "75%|90%"), "two things in one question give two answers: " + Line(two));
        var people = await Ask("M", "قارن بين أحمد علي و Basma Nabil", Both(("school.student_results", [("student", "[N1]")]), ("school.student_results", [("student", "[N2]")])));
        Verify.That(Holds(people, "18 / 20|10 / 20"), "two people are compared: " + Line(people));
        var half = await Ask("M", "كم طالب عنا وشو درجة الحرارة", Both(("school.overview", []), ("weather", [])));
        Verify.That(Holds(half, "14|لم أستطع تطبيق جزء من سؤالك"), "a part that nothing can answer is named and not dropped: " + Line(half));
        var limit = await Ask("M", "How many classes in Amman?", Pick("school.classes", ("location", "Amman")));
        Verify.That(Holds(limit, "I could not apply a part of your question"), "a limit the data does not have is named: " + Line(limit));
        var lost = await Ask("M", "كم طالب بشعبة 9A", Pick("school.students", ("section", "[N9]")));
        Verify.That(lost.Status == ChatStatus.Unavailable && lost.Records is null, "a label that stands for nothing makes the reply unusable, so no wider list is shown: " + Line(lost));

        var absent = await Ask("T", "مين غاب من طلابي؟", Pick("teacher.attendance", ("where", "absent > 0")));
        Verify.That(Holds(absent, "أحمد علي|Basma Nabil"), "first the list: " + Line(absent));
        var those = await Ask("T", "وشو وضع هدول بالتسليم؟", Pick("teacher.student_engagement", ("among", "previous")), absent.ConversationId);
        Verify.That(those.Records?.Rows.Count == 2 && Holds(those, "أحمد علي|Basma Nabil|من القائمة السابقة فقط"), "\"those\" are the two of the list before: " + Line(those));
        var fresh = await Ask("T", "وشو وضع هدول بالتسليم؟", Pick("teacher.student_engagement", ("among", "previous")));
        Verify.That(Holds(fresh, "لا توجد قائمة سابقة"), "without a list before, the assistant asks: " + Line(fresh));

        Verify.Section("Assistant coverage: replies the real model gave on 2026-12-29");
        var both = await Ask("S", "كم مرة غبت وشو علامتي بامتحان الفيزياء؟", Both(("student.attendance", [("subject", "الفيزياء"), ("period", "this_year")]), ("student.progress", [("subject", "الفيزياء"), ("kind", "exam"), ("period", "this_year")])));
        Verify.That(Holds(both, "75%|18 / 20|!لم أستطع تطبيق جزء"), "a limit named like a column is used and not reported as lost: " + Line(both));
        var classes = await Ask("M", "قارنلي بين الشعب بنسبة تسليم الواجبات، مين الأفضل ومين الأضعف؟", Pick("ask:8", ("section", "الشعب")));
        Verify.That(Holds(classes, "Grade 9 A|Grade 9 B|Grade 10 A|26.3%|33.3%|100%|!Grade 9 A: 26.3%"), "a comparison shows every class and is never answered with the one class that is lowest: " + Line(classes));
        var twice = await Ask("M", "كم متقدم انقبل وكم واحد انرفض على وظايفنا؟", Pick("school.vacancies", ("status", "accepted"), ("status", "rejected")));
        Verify.That(Holds(twice, "طلبات التوظيف|مقبول: 1|مرفوض: 1|!مسودة|!لم أستطع"), "accepted and rejected are counted among the applications, also when the model names the vacancies: " + Line(twice));
        var accepted = await Ask("M", "كم متقدم انقبل؟", Pick("school.applicants", ("status", "accepted")));
        Verify.That(Holds(accepted, "Applicant Accepted|!Applicant Rejected"), "one state, named in English for an Arabic question: " + Line(accepted));
        var open = await Ask("M", "كم وظيفة منشورة عنا؟", Pick("school.vacancies", ("status", "published")));
        Verify.That(Holds(open, "Physics teacher|!Math teacher"), "the state of a vacancy stays with the vacancies: " + Line(open));
        var everywhere = await Ask("A", "كم طلب توظيف مقبول وكم مرفوض عالمنصة؟", Pick("platform.vacancies", ("status", "accepted"), ("status", "rejected")));
        Verify.That(Holds(everywhere, "مقبول: 1|مرفوض: 1"), "the same for the whole platform: " + Line(everywhere));
        var pair = await Ask("M", "قارن حضور 9A و 9B", Pick("school.attendance", ("section", "9A"), ("section", "9B")));
        Verify.That(Holds(pair, "لم أستطع تطبيق جزء من سؤالك"), "another limit given twice: the answer says that a part is missing: " + Line(pair));
        var absentees = await Ask("T", "مين من طلابي غاب أكثر من مرة؟", Pick("teacher.attendance", ("where", "absent > 1")));
        await Ask("T", "طيب وكيف تسليمهم للواجبات؟", Pick("teacher.student_engagement", ("among", "previous")), absentees.ConversationId);
        var told = hosted.Requests[^1].Messages[^1].Content;
        Verify.That(told.Contains("where = absent > 1") && told.Contains("تسليمهم"), "the condition keeps its sign, and \"their submissions\" can be read: " + told.Replace('\n', '/'));
        foreach (var spoken in new[]
        {
            "كم مرة غبت وشو علامتي بامتحان الفيزياء", "طيب وكيف تسليمهم للواجبات", "قارنلي بين الشعب بنسبة تسليم الواجبات مين الأفضل ومين الأضعف", "كم متقدم انقبل وكم واحد انرفض على وظايفنا", "كم حساب موقوف عنا", "شو الواجبات اللي لسا ما سلمتها",
            "مين طلابي اللي ما سلموا واجباتهم", "شو نسبتهم بالحضور", "كم معدلهم", "ورجيني علاماتهم", "مين أحسن شعبة عندي", "كم طالب غايب اليوم", "وين بلاقي جدولي", "مين أكثر معلم عنده حصص", "كم شعبة عنا بالصف التاسع"
        })
            Verify.That(!new QuestionMask().Hide(spoken).Contains('['), $"an ordinary question reaches the model whole: {new QuestionMask().Hide(spoken)}");
        foreach (var person in new[] { "سلمى", "سلمان", "دينا", "مها", "جمانا", "رنا", "وصفي", "لانا", "هناء", "نورهان", "أكرم", "باسم", "بسمة", "فضل", "كريمة", "جميلة", "ميساء", "نسرين", "تسنيم", "وسام", "رهام", "أدهم", "إلهام", "ملهم" })
            Verify.That(new QuestionMask().Hide("كيف وضع " + person).Contains('['), $"the name {person} stays hidden");

        Verify.Section("Assistant coverage: the next page");
        var first = await Ask("A", "ورجيني كل الحسابات", Pick("platform.accounts"));
        var more = await AsAsync(on, "admin", "Admin", "en", (s, who) => s.GetRequiredService<AiChatService>().MoreAsync(who, first.ConversationId, default));
        var end = await AsAsync(on, "admin", "Admin", "en", (s, who) => s.GetRequiredService<AiChatService>().MoreAsync(who, first.ConversationId, default));
        Verify.That(first.Records is { HasMore: true, Rows.Count: 25 } && more.Records is { HasMore: false, Rows.Count: 17 } && ChatWords.IsArabic(more.Text) == true, "the 42 accounts come in two pages, in the language of the question: " + more.Text);
        var names = await AsAsync(on, "admin", "Admin", "en", async (s, _) => (await s.GetRequiredService<OrbitIdentityContext>().Users.AsNoTracking().Select(u => u.DisplayName).ToListAsync()).Order(StringComparer.Ordinal).ToList());
        Verify.That(first.Records!.Rows.Concat(more.Records!.Rows).Select(x => x[0]).Order(StringComparer.Ordinal).SequenceEqual(names) && end.Status == ChatStatus.Rejected, $"no row twice, and after the last page there is none: {Line(end)}");
        var foreign = await AsAsync(on, "manager", "School", "en", (s, who) => s.GetRequiredService<AiChatService>().MoreAsync(who, first.ConversationId, default));
        Verify.That(foreign is { Status: ChatStatus.Rejected, Records: null }, "the next page of somebody else's list does not exist");

        Verify.Section("Assistant coverage: analysis by the AI Reports engine");
        foreach (var (who, question) in new[] { ("M", "قارن بين الشعب بنسبة التسليم"), ("M", "Compare submission rates by class"), ("T", "Compare the submission rate of my classes"), ("M", "نسبة التسليم حسب المادة") })
        {
            var requests = hosted.Requests.Count;
            var analysis = await Ask(who, question, Pick("reports", ("report", "class-engagement")));
            Verify.That(analysis is { Status: ChatStatus.Answered, Kind: ChatKinds.Records, Records.Rows.Count: > 0 } && hosted.Requests.Count == requests + 1, $"{who} {question}: {Line(analysis)}");
        }
        // The rules never know every word of an administrator's request, so the model of the reports reads it as well. In these checks that one is off, and then nothing is guessed.
        var platform = await Ask("A", "Compare the schools by submission rate", Pick("reports"));
        Verify.That(platform.Records is null && Holds(platform, "no figures that may belong to another question"), "without the model of the reports the administrator gets no guess: " + Line(platform));
        var (reader, planner) = (new ScriptedModel(true, local: false), new ScriptedModel(true));
        await using (var reading = AssistantServices(planner, new CountingConfirmation(), new() { ["Orbit:Ai:Assistant:Provider"] = "backup", ["Orbit:Ai:Providers:HostedAllowed"] = "true" }, backup: reader))
        {
            reader.Script.Enqueue(("", Pick("reports")));
            for (var i = 0; i < 2; i++) planner.Plans.Enqueue(Plan(more: "\"reports\":[\"schools\"]"));
            var schools = await AsAsync(reading, "admin", "Admin", "en", (s, who) => s.GetRequiredService<AiChatService>().SendAsync(who, null, "Compare the schools by submission rate", default));
            Verify.That(schools.Records?.Rows.Count == 4, "with it, the administrator's comparison has the four schools: " + Line(schools));
        }
        var before = await Ask("M", "Compare submission rates by class", Pick("reports"));
        var changed = await Ask("M", "only Physics", Pick("reports", ("changes", "yes")), before.ConversationId);
        Verify.That(changed.Records?.Scope?.Contains("Physics") == true, "\"only Physics\" changes the analysis before it: " + Line(changed));
        var vague = await Ask("M", "ليش الطلاب صايرين كسلانين هالأيام؟", Pick("reports"));
        Verify.That(vague.Records is null && Holds(vague, "لا أعرض أرقامًا"), "an analysis that nobody could read shows no figures: " + Line(vague));
        var student = await Ask("S", "Compare submission rates by class", Pick("reports"));
        Verify.That(student.Records is null, "a student has no reports: " + Line(student));

        Verify.Section("Assistant coverage: nobody sees more than their pages show");
        foreach (var (who, intent, values) in new[]
        {
            ("S", "school.students", Array.Empty<(string, string)>()), ("S", "teacher.attendance", []), ("S", "platform.accounts", []), ("S", "teacher.student_progress", [("student", "Basma Nabil")]), ("T", "school.students", []), ("T", "school.applicants", []), ("T", "platform.payments", []),
            ("M", "platform.accounts", []), ("M", "platform.audit_log", []), ("M", "teacher.roster", []), ("A", "school.student_results", [("student", "أحمد علي")]), ("A", "student.progress", [])
        })
        {
            var reply = await Ask(who, "ورجيني كل شي", Pick(intent, values));
            Verify.That(reply.Records is null && reply.Status == ChatStatus.Unavailable, $"{Person(who).Role} gets nothing from {intent}: {Line(reply)}");
        }
        var other = await Ask("T", "how is student b1 of the other class in maths", Pick("teacher.student_progress", ("student", "Dana")), user: "T2");
        Verify.That(!Holds(other, "18 / 20"), "another teacher does not see the physics exam: " + Line(other));
        foreach (var (who, user) in new[] { ("T", "T2"), ("S", "a2"), ("S", "b1") })
        {
            var reply = await Ask(who, who == "S" ? "شو علاماتي" : "شو نتائج امتحاناتي", Pick(who == "S" ? "student.progress" : "teacher.exams"), user: user);
            Verify.That(!Holds(reply, "18 / 20") && !Holds(reply, "70%"), $"{user} sees only the own results: {Line(reply)}");
        }
        foreach (var (tool, role, user) in new[] { ("school.students", "School", "manager"), ("school.attendance", "School", "manager"), ("teacher.attendance", "Teacher", "T1"), ("school.exams", "School", "manager"), ("school.applicants", "School", "manager"), ("school.interviews", "School", "manager"), ("school.announcements", "School", "manager") })
        {
            // The same person with the id of another school: the tools must ask the database and not believe the principal.
            var outcome = await AsAsync(on, user, role, "en", (s, who) => s.GetRequiredService<Orbit.Web.Ai.Records.RecordToolRegistry>().Find(who.Role, tool)!.RunAsync(ContextOf(who with { SchoolId = otherSchool.ToString() }, "en"), Orbit.Web.Ai.Records.RecordArguments.None, default));
            Verify.That(outcome.Result is null or { TotalRows: 0 }, $"{tool} of another school gives nothing: {outcome.ClarificationEn}");
        }

        Verify.Section("Assistant coverage: while the model does not answer");
        foreach (var (who, question, expected) in new[]
        {
            ("T", "كم واجب نشرت الشهر الماضي؟", "تعذّر عليّ"), ("M", "أي شعبة عندها أقل تسليم ومين معلمينها؟", ""), ("S", "شو أكثر مادة غبت فيها؟", "تعذّر عليّ"), ("A", "How many payments failed last week?", "I could not"), ("T", "كم بقي من رصيدي؟", "المتبقي"),
            ("S", "What are my next meetings?", "Upcoming"), ("S", "شو عندي حصص اليوم؟", "حص"), ("S", "علاماتي", "تعذّر عليّ"), ("T", "كم اجتماع عندي هالأسبوع", "اجتماعاتي|الفترة"), ("M", "how many students failed math", "could not"),
            ("S", "كم أخذت بآخر واجب؟", "تعذّر عليّ"), ("T", "مين أكثر طالب بتفاعل مع منشوراتي؟", "تعذّر عليّ"), ("M", "كم متقدم مقبول وكم مرفوض؟", "تعذّر عليّ"), ("M", "في طلاب بدون شعبة؟", "تعذّر عليّ"), ("M", "مين أكثر معلم نشط؟", "تعذّر عليّ"),
            ("A", "كم طالب بمدرسة North؟", "تعذّر عليّ"), ("A", "كم حساب معلق؟", "تعذّر عليّ"), ("A", "How many job applications were accepted?", "could not"), ("A", "أي مدرسة عندها أكثر طلاب؟", "تعذّر عليّ"),
            ("M", "How many teachers do we have?", "Active: 3"), ("M", "كم طالب عنا", "14"), ("A", "كم مستخدم عنا؟", "الحسابات"), ("M", "Compare submission rates by class", "30.8%")
        })
        {
            var reply = await Ask(who, question, null);
            Verify.That((expected.Length == 0 || Holds(reply, expected)) && !Shown(reply).Contains("approved learning sources") && !Shown(reply).Contains("المصادر المعتمدة"), $"{Person(who).Role} {question} [{expected}]: {Line(reply)}");
        }
        foreach (var (who, question) in new[] { ("S", "add up my submissions for me"), ("T", "update me on my students") })
        {
            var reply = await Ask(who, question, Pick(who == "S" ? "student.submission_rate" : "teacher.class_results"));
            Verify.That(reply.Records is not null, $"\"{question}\" asks for a figure and is no order: {Line(reply)}");
        }
    }
}
