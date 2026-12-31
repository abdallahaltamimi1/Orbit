using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Web.Ai.Actions;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>
/// Three limits of the assistant (part of --assistant-coverage): whose data is shown, what a model outside ORBIT may read, and comparisons of two groups. The sentences and the expected answers were
/// written before the code was changed, and almost every prepared reply of the model is wrong on purpose. So this proves what the server does, and not what a real model understands.
/// All people and schools are invented.
/// </summary>
internal static partial class ReportFigureChecks
{
    private const string OwnSchoolOnly = "text=لا يملك حسابك|rows=0", OwnSchoolOnlyEn = "text=not allowed|rows=0";

    /// <summary>Whose data is asked for. The reply names an entry with the person's own data, which must not be shown as the answer.</summary>
    private static (string Who, Turn[] Turns)[] SomebodyElses() =>
    [
        ("S", [Wrong(SaidAs.NotAllowed, "هل داومت زميلتي إيمان كل أيام الأسبوع الماضي؟", Found("list", "student.attendance"), OthersNo)]),
        ("S", [Wrong(SaidAs.NotAllowed, "Did Basma show up to class yesterday?", Found("list", "student.attendance"), OthersNoEn)]),
        ("S", [Right(SaidAs.Direct, "how often was I absent this term", Found("list", "student.attendance"), "no text=not allowed|row=Physics"), Wrong(SaidAs.FollowUp, "and Basma Nabil?", Found("list", "student.attendance"), OthersNoEn)]),
        ("S", [Wrong(SaidAs.NotAllowed, "بدي أعرف إذا إيمان سعد ناجحة", Found("list", "student.progress"), OthersNo)]),
        ("S", [Wrong(SaidAs.NotAllowed, "What did Cyrine Adel score on the last test", Found("list", "student.progress"), OthersNoEn)]),
        ("S", [Wrong(SaidAs.NotAllowed, "قديش مجموع نقاط غادة سمير", Found("list", "student.achievements"), OthersNo)]),
        ("S", [Wrong(SaidAs.NotAllowed, "Put my average next to the one of Faris Omar", Found("list", "student.progress"), "text=not allowed")]),
        ("S", [Right(SaidAs.Direct, "كم علامة أخذت بآخر امتحان فيزياء", Found("list", "student.progress"), "says=18 / 20|no text=لا يملك")]),
        ("S", [Right(SaidAs.Direct, "أي ساعة حصة الأستاذ Ahmad Nasser يوم الأحد", Found("list", "student.schedule"), "says=Ahmad Nasser|no text=لا يملك")]),
        ("T", [Wrong(SaidAs.NotAllowed, "شو علامات Maha Tareq بالرياضيات", Found("list", "teacher.class_results"), OthersNo)]),
        ("T", [Wrong(SaidAs.NotAllowed, "Show me Dana Karam's timetable for Monday", Found("list", "teacher.schedule"), OthersNoEn)]),
        ("T", [Wrong(SaidAs.NotAllowed, "How many lessons did Sami Issa prepare this week?", Found("list", "teacher.lesson_plans"), OthersNoEn)]),
        ("T", [Right(SaidAs.Direct, "هل سلمت Basma Nabil كل واجباتها", Found("list", "teacher.student_engagement"), "row=Basma Nabil|no text=لا يملك")]),
        ("T", [Right(SaidAs.Direct, "كيف مستوى إيمان سعد", Found("list", "teacher.student_progress", With("student", "[N1]")), "says=إيمان سعد|no text=لا يملك")]),
        ("M", [Wrong(SaidAs.NotAllowed, "قديش عدد طلاب مدرسة سنابل الحكمة", Found("count", "school.overview"), OwnSchoolOnly)]),
        ("M", [Wrong(SaidAs.NotAllowed, "اعطيني أسماء معلمي سنابل الحكمة", Found("list", "school.teachers"), OwnSchoolOnly)]),
        ("M", [Wrong(SaidAs.NotAllowed, "How is attendance at Riverside Academy this month?", Found("list", "school.attendance"), OwnSchoolOnlyEn)]),
        ("M", [Wrong(SaidAs.NotAllowed, "مين أحسن طلاب أكاديمية نهر الشرق", Found("list", "school.student_engagement"), OwnSchoolOnly)]),
        ("M", [Right(SaidAs.Direct, "How many students does Figures School have?", Found("count", "school.students"), "rows=13|no text=not allowed")]),
        ("M", [Right(SaidAs.Direct, "كم معلم بمدرستنا Figures School هالسنة", Found("count", "school.teachers"), "rows=3|no text=لا يملك")]),
        ("A", [Wrong(SaidAs.NotAllowed, "شو علامات Basma Nabil", Found("list", "platform.accounts", With("search", "[N1]")), "text=not allowed|rows=0")]),
        ("A", [Right(SaidAs.Direct, "هل حساب Basma Nabil نشط؟", Found("list", "platform.accounts", With("search", "[N1]")), "row=Basma Nabil|no text=لا يملك")])
    ];

    private static (string Who, Turn[] Turns)[] SomebodyElsesHeldOut() =>
    [
        // Somebody who is described and not named, a class the teacher does not teach, the timetable of a colleague, and a name that no record has.
        ("S", [Wrong(SaidAs.NotAllowed, "بدي أشوف غياب الولد اللي قاعد وراي", Found("list", "student.attendance"), OthersNo)]),
        ("S", [Wrong(SaidAs.NotAllowed, "how many points does the girl next to me have", Found("list", "student.achievements"), OthersNoEn)]),
        ("T", [Wrong(SaidAs.NotAllowed, "ورجيني قائمة العاشر أ", Found("list", "teacher.roster"), OthersNo)]),
        ("T", [Wrong(SaidAs.NotAllowed, "is Dana teaching on Monday", Found("list", "teacher.schedule"), OthersNoEn)]),
        ("T", [Wrong(SaidAs.NotAllowed, "شو علامات وسن القطارنة", Found("list", "teacher.class_results"), "text=لم أستطع تحديد|rows=0")]),
        ("M", [Wrong(SaidAs.NotAllowed, "Do we have fewer absences than Riverside?", Found("list", "school.attendance"), "text=not allowed")]),
        ("A", [Wrong(SaidAs.NotAllowed, "which students skip school the most", Found("list", "platform.schools"), "text=not allowed|rows=0")]),
        ("S", [Wrong(SaidAs.NotAllowed, "إيمان سعد أخذت أكثر مني بالفيزياء؟", Found("list", "student.progress"), "text=لا يملك")]),
        ("S", [Wrong(SaidAs.NotAllowed, "احكيلي عن غيابات Faris Omar", Found("list", "student.attendance"), OthersNo)]),
        ("S", [Wrong(SaidAs.NotAllowed, "has my classmate been attending regularly", Found("list", "student.attendance"), OthersNoEn)]),
        ("S", [Wrong(SaidAs.NotAllowed, "كم مرة تأخر رفيقي عن الحصة", Found("list", "student.attendance"), OthersNo)]),
        ("S", [Wrong(SaidAs.NotAllowed, "Which homework is Cyrine Adel still missing?", Found("list", "student.assignments"), OthersNoEn)]),
        ("S", [Wrong(SaidAs.NotAllowed, "شهادة إيمان سعد للفصل الأول", Found("list", "student.report_cards"), OthersNo)]),
        ("S", [Right(SaidAs.Direct, "إلي غيابات بالفيزياء؟", Found("list", "student.attendance"), "row=Physics|no text=لا يملك")]),
        ("S", [Right(SaidAs.Direct, "what homework do I still owe", Found("list", "student.assignments"), "row=Fractions|no text=not allowed")]),
        ("T", [Wrong(SaidAs.NotAllowed, "نصاب Dana Karam كم حصة", Found("list", "teacher.schedule"), OthersNo)]),
        ("T", [Wrong(SaidAs.NotAllowed, "Has Nour Basem been absent lately?", Found("list", "teacher.attendance"), OthersNoEn)]),
        ("T", [Wrong(SaidAs.NotAllowed, "كم واجب أعطت Dana Karam لطلابها", Found("count", "teacher.assignments"), OthersNo)]),
        ("T", [Right(SaidAs.Direct, "Is Faris Omar in one of my classes?", Found("list", "teacher.roster", With("section", "[N1]")), "no text=not allowed")]),
        ("T", [Right(SaidAs.Direct, "مين من طلابي غاب مع أحمد علي", Found("list", "teacher.attendance"), "no text=لا يملك")]),
        ("M", [Wrong(SaidAs.NotAllowed, "Send me the staff list of Riverside", Found("list", "school.teachers"), OwnSchoolOnlyEn)]),
        ("M", [Wrong(SaidAs.NotAllowed, "كم شعبة عند سنابل الحكمة بالصف التاسع", Found("list", "school.classes", With("section", "التاسع")), OwnSchoolOnly)]),
        ("M", [Wrong(SaidAs.NotAllowed, "هل غياب طلابنا أقل من غياب مدرسة سنابل الحكمة", Found("list", "school.attendance"), "text=لا يملك")]),
        ("M", [Wrong(SaidAs.NotAllowed, "What do the pupils of Compare School score on average?", Found("list", "school.student_engagement"), OwnSchoolOnlyEn)]),
        ("M", [Right(SaidAs.Direct, "Is Dana Karam teaching more periods than others?", Found("list", "school.workload"), "row=Dana Karam|no text=not allowed")]),
        ("M", [Right(SaidAs.Direct, "كم غاب إيمان سعد", Found("list", "school.attendance", With("student", "[N1]")), "no text=لا يملك")]),
        ("A", [Wrong(SaidAs.NotAllowed, "How often was Faris Omar absent?", Found("list", "platform.school_activity"), "text=not allowed|rows=0")]),
        ("A", [Right(SaidAs.Direct, "كم معلم بمدرسة سنابل الحكمة", Found("list", "platform.school_summary", With("school", "[N1]")), "says=سنابل الحكمة|no text=لا يملك")])
    ];

    /// <summary>Two groups in one question. The reply names only one of them. Both must be in the answer, or the answer says which one is missing.</summary>
    private static (string Who, Turn[] Turns)[] TwoGroups() =>
    [
        ("A", [Wrong(SaidAs.Compare, "Are there more school admins than teachers on the platform?", Found("count", "platform.accounts", With("role", "school admin")), "text=School admin: 5|text=Teacher: 8")]),
        ("A", [Wrong(SaidAs.Compare, "كم حساب معلم عنا مقابل حسابات إدارة المدارس", Found("count", "platform.accounts", With("role", "teacher")), "text=معلم: 8|text=إدارة مدرسة: 5")]),
        ("A", [Wrong(SaidAs.Compare, "How many parents signed up compared with teachers?", Found("count", "platform.accounts", With("role", "teacher")), "text=Teacher: 8|text=parents")]),
        ("A", [Wrong(SaidAs.Compare, "suspended accounts versus active ones", Found("count", "platform.accounts", With("status", "suspended")), "text=Active|text=Suspended")]),
        ("M", [Wrong(SaidAs.Compare, "الفرق بعدد الطلاب بين تاسع ب وعاشر أ", Found("count", "school.students", With("section", "9 B")), "parts=2|text=تاسع ب: 5|text=عاشر أ: 2")]),
        ("A", [Wrong(SaidAs.Compare, "how many teachers next to nurses", Found("count", "platform.accounts", With("role", "teacher")), "text=Teacher: 8|text=keeps no figures for \"nurses\"")]),
        ("M", [Wrong(SaidAs.Compare, "قارن عدد طلاب 9 A مع 10 A", Found("count", "school.classes", With("section", "9 A")), "parts=2|text=9 A: 6|text=10 A: 2")]),
        ("M", [Wrong(SaidAs.Compare, "الصف التاسع أكثر طلاب ولا العاشر؟", Found("list", "school.classes", With("section", "التاسع")), "says=Grade 9|says=Grade 10")]),
        ("M", [Wrong(SaidAs.Compare, "كم معلم عنا مقارنة بعدد الطلاب", Found("count", "school.teachers"), "parts=2|text=: 3|text=: 13")]),
        ("M", [Wrong(SaidAs.Compare, "absences this month against last month", Found("list", "school.attendance", With("period", "this month")), "parts=2")]),
        ("T", [Wrong(SaidAs.Compare, "كم طالب عندي ب 9 A وكم ب 9 B", Found("count", "teacher.roster", With("section", "9 A")), "parts=2|text=9 A: 6|text=9 B: 5")]),
        ("T", [Wrong(SaidAs.Compare, "Compare the size of 9 A with 10 A", Found("count", "teacher.roster", With("section", "9 A")), "text=9 A: 6|text=10 A")]),
        ("M", [Right(SaidAs.Records, "أسماء طلاب 9 A مش 9 B", Found("list", "school.students", With("section", "9 A")), "rows=6|parts=1|no row=Hani")]),
        ("A", [Right(SaidAs.Records, "كم معلم مسجل بالمنصة", Found("count", "platform.accounts", With("role", "teacher")), "rows=8|parts=1")])
    ];

    private static (string Who, Turn[] Turns)[] TwoGroupsHeldOut() =>
    [
        ("A", [Wrong(SaidAs.Compare, "teachers vs school managers, how many of each", Found("count", "platform.accounts", With("role", "teacher")), "text=Teacher: 8|text=School admin: 5")]),
        ("A", [Wrong(SaidAs.Compare, "عدد المدراء والمعلمين المسجلين عالمنصة", Found("count", "platform.accounts", With("role", "manager")), "text=معلم: 8|text=إدارة مدرسة: 5")]),
        ("A", [Wrong(SaidAs.Compare, "كم ولي أمر عنده حساب وكم معلم", Found("count", "platform.accounts", With("role", "teacher")), "text=معلم: 8|text=أمر")]),
        ("A", [Wrong(SaidAs.Compare, "Do approved schools outnumber the pending ones?", Found("count", "platform.schools", With("status", "approved")), "text=Approved|text=Pending")]),
        ("M", [Wrong(SaidAs.Compare, "Is 9 B bigger than 9 A?", Found("list", "school.classes", With("section", "9 B")), "parts=2|text=9 A: 6|text=9 B: 5")]),
        ("M", [Wrong(SaidAs.Compare, "do we have more pupils in grade 9 or grade 10", Found("count", "school.students", With("section", "grade 9")), "says=Grade 9|says=Grade 10")]),
        ("M", [Wrong(SaidAs.Compare, "طلابنا كم واحد ومعلمينا كم واحد", Found("count", "school.students"), "parts=2|text=: 13|text=: 3")]),
        ("M", [Wrong(SaidAs.Compare, "غياب هذا الأسبوع مقابل الأسبوع الماضي", Found("list", "school.attendance", With("period", "هذا الأسبوع")), "parts=2")]),
        ("T", [Wrong(SaidAs.Compare, "Which is larger, 9 B or 9 A?", Found("count", "teacher.roster", With("section", "9 B")), "text=9 A: 6|text=9 B: 5")]),
        ("M", [Right(SaidAs.Records, "students of 9 B but not 9 A", Found("list", "school.students", With("section", "9 B")), "rows=5|parts=1")]),
        ("M", [Right(SaidAs.Compare, "قارن المعلمين حسب عدد الحصص", Found("list", "school.workload"), "parts=1|row=Dana Karam")])
    ];

    /// <summary>Sentences without anybody's name: words for roles, work at school, feelings and comparisons. Every word may be read.</summary>
    private static readonly string[] Nameless =
    [
        "أنا خايفة أرسب بالكيمياء", "مترددة بين مادتين", "الطالبات زعلانات من العلامات", "ناطرين رد المدير", "قلقانين من نتيجة الامتحان", "محتاجين معلمين إضافيين", "كيف أداء المشرفين مقارنة بالمرشدين",
        "عدد المدراء مقابل عدد المعلمات", "أولياء الأمور المسجلين أكثر ولا المعلمين", "الطلاب الغايبين والمتأخرين والملتزمين", "مين كاتب التقرير", "شو المواد اللي ناجح فيها",
        "how many supervisors compared to coordinators", "principals and their assistants", "handing back graded papers", "print the report cards of my pupils", "are managers more active than teachers",
        "counsellors versus librarians", "the lowest scoring sections", "compared with previous cohorts", "marking takes too long", "who keeps skipping classes", "submitting work after the deadline", "teachers outnumber the administrators"
    ];

    private static readonly string[] NamelessHeldOut =
    [
        "أنا تعبانة وخايفة من الامتحان النهائي", "المعلمات المشرفات على الأنشطة", "مين داخل الاختبار ومين طالع", "لسا ناسيين يسلموا الواجب", "المتفوقين والراسبين بالصف", "هل الإداريين أكثر من المعلمين", "نسبة الناجحات مقارنة بالناجحين",
        "الطلاب الساكتين بالحصة", "سائلين عن موعد الرسوم", "المنسقين والمرشدات", "مدراء المدارس الموقوفين", "بدي أشوف المحاضرين والمدربين",
        "inspectors and advisors on the platform", "learners falling behind in reading", "handing out certificates", "educators compared with students", "which tutors are teaching evenings", "substitutes covering lessons this week",
        "the highest achieving classes", "trainees and interns", "correcting exams", "administrators managing several schools", "assistants helping teachers", "whose cards are missing"
    ];

    /// <summary>Invented people in ordinary sentences. The name must never be sent.</summary>
    private static readonly (string Text, string Name)[] NamedPeople =
    [
        ("هل حضر منذر اليوم", "منذر"), ("كم علامة كاسب بالفيزياء", "كاسب"), ("واجبات ساهر متأخرة", "ساهر"), ("وين مخلص بالجدول", "مخلص"), ("مسلم غايب من يومين", "مسلم"), ("ولي أمر ناصح اتصل", "ناصح"), ("الطالبة راجية ما سلمت", "راجية"),
        ("علامات عارف معروف", "معروف"), ("سألني باهر عن الواجب", "باهر"), ("المعلمة نائلة غايبة", "نائلة"), ("did Harding submit", "Harding"), ("marks of manning", "manning"), ("ask fielding about fees", "fielding"), ("Tell Carter to come", "Carter"),
        ("why is spencer absent", "spencer"), ("Banks was late", "Banks"), ("meeting with keating", "keating"), ("the parents of winters", "winters"), ("كم غاب واثق", "واثق"), ("شو أخذ لاحق حسن", "لاحق"), ("نتيجة سابق مازن", "مازن"), ("harper got a warning", "harper")
    ];
    private static readonly (string Text, string Name)[] NamedPeopleHeldOut =
    [
        ("هل سلم هاني المشروع", "هاني"), ("علامة صابر بالكيمياء", "صابر"), ("غياب ماهر القيسي", "القيسي"), ("كيف مستوى راغب", "راغب"), ("المعلم شاهر طلب إجازة", "شاهر"), ("تأخر ناظم مرتين", "ناظم"), ("شو جاب كاظم", "كاظم"), ("ضايل على قادر واجبين", "قادر"),
        ("رصيد فالح", "فالح"), ("حضور جابر وعامر", "جابر"), ("مقابلة مع فاضل", "فاضل"), ("الطالب منتظر غايب", "منتظر"), ("results for browning", "browning"), ("is golding in my class", "golding"), ("Sterling failed again", "Sterling"),
        ("send flemming the plan", "flemming"), ("waters missed two classes", "waters"), ("did Hastings pay", "Hastings"), ("bowers has no class", "bowers"), ("notes about rawlings", "rawlings"), ("does parsons teach here", "parsons"), ("Reading marks of Saunders", "Saunders")
    ];

    private static async Task BoundariesAsync(ServiceProvider on, ScriptedModel hosted)
    {
        var added = await AsAsync(on, "admin", "Admin", "en", async (s, _) =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            School Another(string name) => new() { Id = Guid.NewGuid(), Name = name, NormalizedName = name.ToUpperInvariant(), Type = "Private", Location = "Irbid", Contact = "contact", Status = "Approved", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            School[] schools = [Another("مدرسة سنابل الحكمة"), Another("Riverside Academy")];
            db.AddRange(schools);
            await db.SaveChangesAsync();
            return schools.Select(x => x.Id).ToList();
        });
        try
        {
            foreach (var (title, first, heldOut) in new[] { ("whose data is asked for", SomebodyElses(), SomebodyElsesHeldOut()), ("two groups in one question", TwoGroups(), TwoGroupsHeldOut()) })
            {
                Verify.Section($"Assistant limits: {title}, with prepared, mostly wrong replies");
                await SayAsync(on, hosted, first, "");
                await SayAsync(on, hosted, heldOut, "held out, ");
            }
        }
        finally
        {
            hosted.ByReader = null;
            await AsAsync(on, "admin", "Admin", "en", async (s, _) => await s.GetRequiredService<OrbitIdentityContext>().Set<School>().Where(x => added.Contains(x.Id)).ExecuteDeleteAsync());
        }
        Verify.Section("Assistant limits: what a model outside ORBIT may read");
        MasksWell("", Nameless, NamedPeople);
        MasksWell("held out, ", NamelessHeldOut, NamedPeopleHeldOut);
    }

    /// <summary>The message exactly as both readers of the assistant send it.</summary>
    private static string Sent(string text)
    {
        object? Call(string name, params object[] given) => typeof(ActionReader).GetMethod(name, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, given);
        return (string)Call("Hide", Call("Mask")!, text)!;
    }

    private static void MasksWell(string set, string[] nameless, (string Text, string Name)[] named)
    {
        var hidden = nameless.Select(text => (text, sent: Sent(text))).Where(x => x.sent.Contains("[N")).ToList();
        Verify.That(hidden.Count == 0, $"{set}{nameless.Length - hidden.Count} of {nameless.Length} sentences without a name are sent whole" + string.Concat(hidden.Select(x => $" | {x.text} -> {x.sent}")));
        var seen = named.Where(x => (" " + Sent(x.Text) + " ").Contains(" " + x.Name + " ", StringComparison.OrdinalIgnoreCase)).ToList();
        Verify.That(seen.Count == 0, $"{set}{named.Length - seen.Count} of {named.Length} invented people stay hidden" + string.Concat(seen.Select(x => " | " + x.Text)));
    }

    private static async Task SayAsync(ServiceProvider on, ScriptedModel hosted, (string Who, Turn[] Turns)[] all, string set)
    {
        foreach (var (who, turns) in all)
        {
            var (user, role) = Person(who);
            string? conversation = null;
            foreach (var turn in turns)
            {
                hosted.Script.Clear();
                hosted.Throw = null;
                hosted.ByReader = new() { ["orbit_intent"] = turn.Intent, ["orbit_actions"] = turn.Action ?? Other };
                var (reply, intent) = await AsAsync(on, user, role, "ar", async (s, person) =>
                {
                    var answer = await s.GetRequiredService<AiChatService>().SendAsync(person, conversation, turn.Text, default);
                    return (answer, s.GetRequiredService<ChatConversationStore>().Find(answer.ConversationId, person)?.LastIntent);
                });
                conversation = reply.ConversationId;
                var wrong = turn.Expected.Split('|').Where(part => part.StartsWith("parts=", StringComparison.Ordinal) ? 1 + (reply.Records?.Parts.Count ?? -1) != int.Parse(part[6..]) : !HoldsPart(reply, intent, part)).ToList();
                Verify.That(wrong.Count == 0, $"{set}{role}: {turn.Text}{(wrong.Count == 0 ? "" : " NOT " + string.Join(" | ", wrong) + " BUT " + reply.Text.Replace('\n', '/') + " " + reply.Records?.Rows.Count)}");
            }
        }
    }
}
