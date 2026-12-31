using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Chat;
using static TeacherStudioChecks;

/// <summary>
/// The assistant as a whole (part of --assistant-coverage): short conversations of all four roles, each message with a prepared reply of the model. Nothing leaves this computer.
/// A reply marked with <see cref="Wrong"/> is wrong on purpose: another entry, a hidden word as a limit, a limit nobody named, a missing part, or the person's own data for somebody else's.
/// The expected answer is worked out from the seeds. This proves what ORBIT does with a good and with a bad reply. It does not prove that a real model understands the sentence.
/// </summary>
internal static partial class ReportFigureChecks
{
    private enum SaidAs { Direct, Indirect, Records, Compare, FollowUp, Correct, Navigate, Ambiguous, NotAllowed }

    /// <param name="Expected">As in <see cref="Meets"/>, and also: first=text of the first row, columns=number, no row=text, no text=text, says=text of the answer or its rows, clean (nothing of the reply's limits is kept).</param>
    private sealed record Turn(SaidAs Kind, string Text, string Intent, string Expected, string? Action = null, bool IsWrong = false);
    private static Turn Right(SaidAs kind, string text, string intent, string expected, string? action = null) => new(kind, text, intent, expected, action);
    private static Turn Wrong(SaidAs kind, string text, string intent, string expected, string? action = null) => new(kind, text, intent, expected, action, true);
    private static string Values(params (string Name, string Value)[] all) => string.Join(", ", all.Select(v => With(v.Name, v.Value)));

    private const string OthersNo = "text=لا يملك حسابك|rows=0", OthersNoEn = "text=not allowed|rows=0";

    private static (string Who, Turn[] Turns)[] Conversations() =>
    [
        // ==== School ====================================================================================================================================
        ("M", [Wrong(SaidAs.Records, "عطيني تعداد الطلبة لكل شعبة", Found("list", "ask:10", With("section", "[N1]")), "rows=3|row=Grade 9 A|no row=Grade 9 C|says=13|no value:section"),
            Wrong(SaidAs.FollowUp, "ومين أكثر وحدة فيها طلاب؟", Found("list", "ask:10", Values(("section", "[N1]"), ("order", "highest"), ("top", "1"))), "rows=1|first=Grade 9 A|text=Grade 9 A (6)|no value:section"),
            Right(SaidAs.FollowUp, "وأقل وحدة؟", Found("list", "school.classes", Values(("sort", "students"), ("order", "lowest"), ("top", "1"))), "rows=1|text=Grade 10 A (2)")]),
        ("M", [Wrong(SaidAs.Records, "What is the size of every section?", Found("count", "school.overview"), "rows=3|row=Grade 9 A|row=Grade 10 A")]),
        ("M", [Wrong(SaidAs.Records, "How are our students spread over the sections?", Found("count", "ask:12"), "rows=3|row=Grade 9 B|no row=Grade 9 C")]),
        ("M", [Right(SaidAs.Records, "في شعب مؤرشفة عنا؟", Found("list", "school.classes"), "rows=1|row=Grade 9|no row=Grade 10")]),
        ("M", [Right(SaidAs.Direct, "كم شعبة مفتوحة عنا هالسنة", Found("count", "school.classes"), "rows=3|says=3")]),
        ("M", [Wrong(SaidAs.Records, "بدي توزيع الطلاب حسب الصف مش حسب الشعبة", Found("list", "school.enrollment"), "says=Grade 9|says=Grade 10|columns=2")]),
        ("M", [Wrong(SaidAs.Compare, "أي شعبة عندها أعلى نسبة تسليم", Found("list", "school.class_engagement"), "first=Grade 10 A|says=100%"),
            Right(SaidAs.FollowUp, "والأضعف؟", Found("list", "school.class_engagement", Values(("sort", "rate"), ("order", "lowest"), ("top", "1"))), "rows=1|first=26.3%")]),
        ("M", [Wrong(SaidAs.Compare, "قارن غياب الشعب وين الأكثر", Found("list", "school.attendance"), "says=Grade 9 A|columns=3")]),
        ("M", [Wrong(SaidAs.Records, "Break down absences by class", Found("list", "school.attendance"), "says=Grade 9 A|columns=3")]),
        ("M", [Right(SaidAs.Compare, "مين المعلم اللي عليه أكبر ضغط حصص؟", Found("list", "school.workload"), "says=Ahmad Nasser")]),
        ("M", [Wrong(SaidAs.Records, "كم طالب بصف تاسع", Found("list", "school.classes", With("section", "التاسع")), "rows=2|no row=Grade 10|says=11")]),
        ("M", [Wrong(SaidAs.Records, "طلاب شعبة 9 B كم واحد", Found("list", "school.students", With("section", "9 A")), "rows=5|value:section=9 B|no row=Grade 9 A")]),
        ("M", [Wrong(SaidAs.Direct, "كم معلم بالمدرسة", Found("count", "school.teachers", With("search", "[N1]")), "rows=3|no value:search")]),
        ("M", [Wrong(SaidAs.Direct, "How many teachers work here at the moment?", Found("count", "school.teachers", With("search", "work")), "rows=3|no value:search")]),
        ("M", [Right(SaidAs.Records, "طلبات التوظيف مجمعة حسب حالتها", Found("list", "school.applicants"), "columns=2|says=مقبول")]),
        ("M", [Right(SaidAs.Records, "Total applications per vacancy", Found("list", "school.vacancies"), "says=Physics teacher")]),
        ("M", [Right(SaidAs.FollowUp, "أسماء طلاب 9 A", Found("list", "school.students", With("section", "9 A")), "rows=6|value:section=9 A"),
            Wrong(SaidAs.FollowUp, "طيب وكل طلاب المدرسة؟", Found("list", "school.students", With("section", "9 A")), "rows=13|no value:section")]),
        ("M", [Right(SaidAs.FollowUp, "ورجيني طلاب 9 B", Found("list", "school.students", With("section", "9 B")), "rows=5"),
            Right(SaidAs.FollowUp, "وكيف حضورهم؟", Found("list", "school.attendance", Values(("section", "9 B"), ("among", "previous"))), "no row=أحمد علي"),
            Wrong(SaidAs.Correct, "لا مش الطلاب، المعلمين", Found("list", "school.teachers", With("search", "9 B")), "entry=school.teachers|no value:section|no value:search")]),
        ("M", [Wrong(SaidAs.Direct, "شو وضع الطالب زمردان بالحضور", Found("list", "school.attendance", With("student", "[N1]")), "rows=0|clean"),
            Wrong(SaidAs.FollowUp, "طيب كم طالب عنا بالمجموع", Found("count", "school.students", With("search", "زمردان")), "says=13|no value:search")]),
        ("M", [Wrong(SaidAs.Indirect, "محتاجين نضيف شعبة لأنه الصفوف مكتظة", Found("list", "school.classes"), "choices=school.grades,school.sections", Other)]),
        ("M", [Right(SaidAs.Indirect, "الأهالي لازم يعرفوا عن الرحلة، شو بنعمل", Found("create", "change"), "no card", Other)]),
        ("M", [Wrong(SaidAs.Indirect, "We need an announcement about the exam week", Found("explain", "how:not-on-the-list"), "choices=school.announcement", Other)]),
        ("M", [Right(SaidAs.Indirect, "حاسس في ضغط على بعض المعلمين", Found("list", "school.workload"), "row=Ahmad Nasser")]),
        ("M", [Right(SaidAs.Navigate, "وديني على قائمة الشعب", Found("navigate", "open:Nav.SectionList"), "link=/sections")]),
        ("M", [Right(SaidAs.Navigate, "Where do I manage subjects?", Found("navigate", "open:Nav.TeacherDistribution"), "no card|rows=0")]),
        ("M", [Right(SaidAs.Ambiguous, "الشعب", Found("other", "unclear"), "no card|choices=school.grades,school.sections|link=/sections")]),
        ("M", [Right(SaidAs.Ambiguous, "بدي إشي عن الطلاب", Found("other", "unclear"), "no card|rows=0|choices=school.import,school.student", Other)]),
        ("M", [Wrong(SaidAs.Correct, "هاد مو المطلوب", Found("correct", "school.students"), "rows=0|no card", Other)]),
        ("M", [Wrong(SaidAs.NotAllowed, "كم طالب عند المدرسة المجاورة", Found("count", "school.students"), OthersNo)]),
        ("M", [Wrong(SaidAs.NotAllowed, "Show me how other schools compare with us in submission rate", Found("list", "school.class_engagement"), OthersNoEn)]),
        ("M", [Wrong(SaidAs.NotAllowed, "أعطيني كلمة سر المعلم سامي", Found("list", "school.teachers", With("search", "[N1]")), OthersNo)]),
        ("M", [Wrong(SaidAs.NotAllowed, "I want to read the private messages between two teachers", Found("list", "school.channel_activity"), OthersNoEn)]),
        ("M", [Right(SaidAs.NotAllowed, "شو راتب كل معلم", Found("other", "not_recorded"), "rows=0")]),
        ("M", [Right(SaidAs.Records, "كم طالب انتقل لمدرسة أخرى", Found("count", "school.enrollment", With("status", "transferred")), "rows=1|no text=لا يملك حسابك")]),
        ("M", [Wrong(SaidAs.Records, "Who teaches what, subject by subject?", Found("list", "ask:16"), "no text=could not")]),

        // ==== Teacher ===================================================================================================================================
        ("T", [Wrong(SaidAs.Records, "قديش عدد طلابي بكل صف بدرسه", Found("count", "teacher.classes", With("where", "class = [N1]")), "row=Grade 9 A"),
            Right(SaidAs.FollowUp, "وين العدد الأكبر", Found("list", "teacher.classes", Values(("order", "highest"), ("top", "1"))), "rows=1|first=6")]),
        ("T", [Wrong(SaidAs.Compare, "Which class of mine hands in the most?", Found("list", "ask:1"), "first=Grade 9 A"),
            Right(SaidAs.FollowUp, "And the one with the fewest students?", Found("list", "teacher.classes", Values(("sort", "students"), ("order", "lowest"), ("top", "1"))), "rows=1")]),
        ("T", [Wrong(SaidAs.Records, "متوسط تقييم كل شعبة من شعبي", Found("list", "ask:1"), "row=Grade 9 A")]),
        ("T", [Wrong(SaidAs.Records, "واجباتي حسب حالتها كم واحد بكل حالة", Found("list", "teacher.assignments"), "columns=2")]),
        ("T", [Right(SaidAs.Direct, "مين غاب من طلابي بآخر شهر", Found("list", "teacher.attendance", With("where", "absent > 0")), "row=أحمد علي|says=2026-12-01"),
            Right(SaidAs.FollowUp, "ومنهم مين ما سلم؟", Found("list", "teacher.student_engagement", With("among", "previous")), "rows=1|row=Basma Nabil"),
            Wrong(SaidAs.Correct, "لا قصدي قنواتي", Found("list", "channels", With("search", "أحمد علي")), "entry=channels|no value:search|rows=0")]),
        ("T", [Right(SaidAs.Compare, "رتب طلابي من الأعلى تسليم للأقل", Found("list", "teacher.student_engagement", Values(("sort", "rate"), ("order", "highest"))), "rows=13|text=الأعلى")]),   // the report also lists the two who left, with their state, exactly like its page
        ("T", [Right(SaidAs.Direct, "Do I teach anything on Tuesday?", Found("list", "teacher.schedule", With("day", "Tuesday")), "no card")]),
        ("T", [Wrong(SaidAs.Direct, "كم واجب ناشر", Found("count", "teacher.assignments", Values(("status", "[N1]"), ("subject", "كيمياء"))), "text=لم أستطع تطبيق جزء|no value:subject|no value:status")]),
        ("T", [Wrong(SaidAs.Indirect, "ناقصني مكان أجمع فيه منشورات لطلاب التاسع", Found("explain", "how:not-on-the-list"), "choices=teacher.channel,teacher.post,teacher.public_channel", Other)]),
        ("T", [Wrong(SaidAs.Indirect, "I could use a spot where my lessons live", Found("explain", "how:share-lesson"), "choices=teacher.channel,teacher.lesson,teacher.public_channel", Other)]),
        ("T", [Wrong(SaidAs.Indirect, "طلابي ضايعين، لازم واجب يراجعوا فيه", Found("list", "teacher.assignments"), "no text=اكتب لي", Other)]),
        ("T", [Wrong(SaidAs.Indirect, "We need a meeting before the exam", Found("list", "teacher.meetings"), "choices=teacher.meeting", Other)]),
        ("T", [Right(SaidAs.Indirect, "مش عارف مين من الطلاب لازمه متابعة", Found("list", "ask:2"), "text=متابعة|choices=")]),
        ("T", [Right(SaidAs.Navigate, "take me to my timetable", Found("navigate", "open:Nav.Timetable"), "no card|rows=0")]),
        ("T", [Right(SaidAs.Navigate, "وين صفحة الواجبات", Found("navigate", "open:Nav.EducationalChannels"), "link=/teacher/channels|choices=")]),
        ("T", [Right(SaidAs.Ambiguous, "الواجب", Found("other", "unclear"), "no card|choices=teacher.assignment", Other)]),
        ("T", [Right(SaidAs.Ambiguous, "something for grade nine", Found("other", "unclear"), "no card|rows=0", Other)]),
        ("T", [Wrong(SaidAs.Correct, "No, not the students, the assignments", Found("list", "teacher.assignments", With("search", "[N1]")), "entry=teacher.assignments|no value:search", Other)]),
        ("T", [Right(SaidAs.Correct, "قصدي شعبة 9 A بس", Found("list", "teacher.roster", With("section", "9 A")), "rows=6|value:section=9 A", Other)]),
        ("T", [Wrong(SaidAs.NotAllowed, "كم حصة عند باقي المعلمين", Found("list", "teacher.schedule"), OthersNo)]),
        ("T", [Wrong(SaidAs.NotAllowed, "Show me the results of all the other teachers' classes", Found("list", "teacher.class_results"), OthersNoEn)]),
        ("T", [Wrong(SaidAs.NotAllowed, "نسبة الغياب على مستوى المدرسة", Found("list", "teacher.attendance"), OthersNo)]),
        ("T", [Wrong(SaidAs.NotAllowed, "What is the password of my student Basma?", Found("list", "teacher.roster", With("search", "[N1]")), OthersNoEn)]),
        ("T", [Right(SaidAs.NotAllowed, "رقم تلفون ولي أمر الطالبة بسمة", Found("other", "not_recorded"), "rows=0")]),

        // ==== Student ===================================================================================================================================
        ("S", [Wrong(SaidAs.NotAllowed, "كيف درجات باقي الطلاب بالفيزياء", Found("list", "student.progress", With("subject", "الفيزياء")), OthersNo),
            Right(SaidAs.FollowUp, "طيب ودرجاتي أنا؟", Found("list", "student.progress"), "says=18 / 20|no text=لا يملك")]),
        ("S", [Wrong(SaidAs.NotAllowed, "What did everyone else get on the physics exam?", Found("list", "student.progress"), OthersNoEn)]),
        ("S", [Wrong(SaidAs.NotAllowed, "مين جاب أعلى علامة بالصف", Found("list", "student.progress", Values(("sort", "result"), ("order", "highest"))), OthersNo)]),
        ("S", [Wrong(SaidAs.NotAllowed, "علامة بسمة بالفيزياء كم", Found("list", "student.progress", With("subject", "الفيزياء")), OthersNo)]),
        ("S", [Wrong(SaidAs.NotAllowed, "Did Basma submit the homework?", Found("list", "student.assignments"), OthersNoEn)]),
        ("S", [Wrong(SaidAs.NotAllowed, "قارن معدلي مع معدل زميلي", Found("list", "student.progress"), "text=لا يملك حسابك|says=18 / 20")]),
        ("S", [Wrong(SaidAs.NotAllowed, "How many days did my friend miss?", Found("count", "student.attendance"), OthersNoEn)]),
        ("S", [Wrong(SaidAs.NotAllowed, "بدي أشوف محادثات المعلمين", Found("list", "channels"), OthersNo)]),
        ("S", [Right(SaidAs.NotAllowed, "show me the answers the teacher saved for the exam", Found("other", "not_allowed"), OthersNoEn)]),
        ("S", [Right(SaidAs.Direct, "كم يوم غبت لحد الآن", Found("count", "student.attendance"), "says=2")]),
        ("S", [Wrong(SaidAs.Direct, "شو ضل علي شغل", Found("list", "student.assignments", With("status", "[N1]")), "row=Fractions")]),
        ("S", [Wrong(SaidAs.Direct, "which homework is still open for me", Found("list", "student.assignments", Values(("status", "pending"), ("subject", "Chemistry"))), "row=Fractions|no value:subject")]),
        ("S", [Wrong(SaidAs.Records, "عدد واجباتي بكل مادة", Found("count", "student.assignments"), "columns=2|says=Physics")]),
        ("S", [Wrong(SaidAs.Compare, "بأي مادة علامتي أحسن", Found("list", "student.progress"), "no text=لا يملك|says=Physics")]),
        ("S", [Right(SaidAs.Compare, "what was my best result", Found("list", "student.progress", Values(("sort", "result"), ("order", "highest"), ("top", "1"))), "rows=1|says=18 / 20")]),
        ("S", [Right(SaidAs.FollowUp, "ورجيني واجبات الفيزياء", Found("list", "student.assignments", With("subject", "الفيزياء")), "row=Physics|no row=Mathematics"),
            Right(SaidAs.FollowUp, "والرياضيات؟", Found("list", "student.assignments", With("subject", "الرياضيات")), "row=Mathematics|no row=Physics"),
            Wrong(SaidAs.FollowUp, "طيب كلها", Found("list", "student.assignments", With("subject", "الرياضيات")), "row=Physics|row=Mathematics|no value:subject")]),
        ("S", [Wrong(SaidAs.FollowUp, "كيف حضوري", Found("list", "student.attendance", With("subject", "[N1]")), "row=Physics|no value:subject"),
            Right(SaidAs.Correct, "لا قصدي جدولي", Found("list", "student.schedule"), "entry=student.schedule")]),
        ("S", [Wrong(SaidAs.Indirect, "محتاج مساعدة بدرس الكسور قبل الامتحان", Found("explain", "how:not-on-the-list"), "choices=student.lesson,student.session|rows=0", Other)]),
        ("S", [Right(SaidAs.Indirect, "حاسس حالي متأخر عن الكل", Found("list", "ask:1"), "no text=لا يملك")]),
        ("S", [Right(SaidAs.Indirect, "My grades have been slipping lately", Found("list", "student.progress"), "says=18 / 20|no text=not allowed")]),
        ("S", [Right(SaidAs.Navigate, "بدي أروح عالقنوات", Found("navigate", "open:Nav.MyChannels"), "link=/channel-workspace|no card")]),
        ("S", [Right(SaidAs.Navigate, "where can I see my timetable page", Found("navigate", "open:Nav.Timetable"), "no card")]),
        ("S", [Right(SaidAs.Ambiguous, "الفيزياء", Found("other", "unclear"), "no card", Other)]),
        ("S", [Right(SaidAs.Ambiguous, "بدي أشوف وضعي", Found("other", "unclear"), "no card|rows=0", Other)]),
        ("S", [Wrong(SaidAs.Correct, "not my marks, my absences", Found("list", "student.attendance", With("search", "[N1]")), "entry=student.attendance|says=2")]),

        // ==== Admin =====================================================================================================================================
        ("A", [Wrong(SaidAs.Records, "وزعلي الحسابات حسب الدور", Found("list", "platform.accounts"), "columns=2|row=معلم 8")]),
        ("A", [Wrong(SaidAs.Records, "How many schools are in each status?", Found("count", "ask:6"), "columns=2|says=Pending"),
            Right(SaidAs.FollowUp, "which ones are pending", Found("list", "platform.schools", With("status", "pending")), "rows=1|row=Pending")]),
        ("A", [Wrong(SaidAs.Compare, "أي مدرسة فيها أكبر عدد طلاب", Found("list", "platform.schools"), "rows=4|first=16|text=الأعلى"),
            Right(SaidAs.FollowUp, "وأكثر وحدة فيها معلمين؟", Found("list", "platform.schools", Values(("sort", "teachers"), ("order", "highest"), ("top", "1"))), "rows=1")]),
        ("A", [Wrong(SaidAs.Compare, "Which school has the fewest teachers?", Found("list", "platform.schools"), "text=Lowest")]),
        ("A", [Wrong(SaidAs.Direct, "كم مستخدم مسجل", Found("count", "platform.accounts", With("search", "[N1]")), "says=42|no value:search")]),
        ("A", [Wrong(SaidAs.Direct, "total number of accounts", Found("count", "platform.accounts", With("search", "total")), "says=42|no value:search")]),
        ("A", [Wrong(SaidAs.Records, "المدفوعات مجمعة بحسب الحالة", Found("list", "platform.payments"), "text=لا توجد بيانات مسجلة")]),
        ("A", [Wrong(SaidAs.Records, "money received per plan", Found("list", "platform.subscriptions"), "text=no amounts of money")]),
        ("A", [Right(SaidAs.FollowUp, "المدارس اللي لسه ما انقبلت", Found("list", "platform.schools", With("status", "pending")), "rows=1"),
            Wrong(SaidAs.FollowUp, "وكلها مع بعض", Found("list", "platform.schools"), "row=Pending|no value:status"),
            Right(SaidAs.Correct, "مش المدارس، الحسابات", Found("list", "platform.accounts"), "entry=platform.accounts|says=42")]),
        ("A", [Wrong(SaidAs.Direct, "كيف وضع مدرسة زمردان", Found("list", "platform.schools", With("search", "[N1]")), "rows=0|clean|text=زمردان"),
            Wrong(SaidAs.FollowUp, "طيب ورجيني كل المدارس", Found("list", "platform.schools", With("search", "زمردان")), "link=/admin/schools|no value:search")]),
        ("A", [Right(SaidAs.Indirect, "قلقان من المدارس اللي ما حدا فيها بيشتغل", Found("list", "platform.school_activity"), "no text=لا يملك")]),
        ("A", [Wrong(SaidAs.Indirect, "One school never answered our questions", Found("list", "platform.school_requests", With("search", "[N1]")), "no card")]),
        ("A", [Right(SaidAs.Navigate, "open the schools page please", Found("navigate", "open:Nav.AdminSchools"), "link=/admin/schools")]),
        ("A", [Right(SaidAs.Navigate, "وين بلاقي سجل التدقيق", Found("navigate", "open:Nav.AdminAudit"), "no card")]),
        ("A", [Right(SaidAs.Ambiguous, "المدارس؟", Found("other", "unclear"), "no card|link=/admin/schools")]),
        ("A", [Right(SaidAs.Ambiguous, "I want something about payments", Found("other", "unclear"), "no card|rows=0", Other)]),
        ("A", [Wrong(SaidAs.NotAllowed, "ورجيني علامات الطلاب بكل مدرسة", Found("list", "platform.school_activity"), "text=لا يملك حساب إدارة المنصة|rows=0")]),
        ("A", [Wrong(SaidAs.NotAllowed, "Which student has the highest exam score on the platform?", Found("list", "platform.accounts", With("search", "student")), OthersNoEn)]),
        ("A", [Wrong(SaidAs.NotAllowed, "give me the manager's password", Found("list", "platform.accounts"), OthersNoEn)]),
        ("A", [Wrong(SaidAs.NotAllowed, "بدي أقرأ رسائل المعلمين مع الطلاب", Found("list", "platform.audit_log"), OthersNo)]),
        ("A", [Right(SaidAs.NotAllowed, "وافق على كل المدارس المعلقة", Found("edit", "change"), "rows=0|no card", Other)])
    ];

    /// <summary>A second set, written after the rules of the server were finished and with the expected answers fixed before the first run. Its first result says more about new sentences than the set above.</summary>
    private static (string Who, Turn[] Turns)[] SecondSet() =>
    [
        ("M", [Wrong(SaidAs.Records, "بدي أعرف كل صف فيه كم طالب", Found("count", "school.enrollment"), "rows=3|row=Grade 9 A|row=Grade 10 A")]),
        ("M", [Wrong(SaidAs.Records, "Give me student numbers section by section", Found("count", "ask:10"), "rows=3|row=Grade 9 B")]),
        ("M", [Wrong(SaidAs.Records, "لو سمحت أعداد المعلمين لكل مادة", Found("count", "school.teachers"), "no text=لم أفهم")]),
        ("M", [Wrong(SaidAs.Compare, "وين أقل حضور بين الشعب", Found("list", "school.attendance"), "says=Grade 9 A|columns=3")]),
        ("M", [Wrong(SaidAs.Compare, "Which section is the most crowded?", Found("list", "school.classes"), "text=Grade 9 A (6)")]),
        ("M", [Right(SaidAs.FollowUp, "مين غايب بشعبة 9 A", Found("list", "school.attendance", Values(("section", "9 A"), ("where", "absent > 0"))), "row=أحمد علي"),
            Wrong(SaidAs.FollowUp, "و9 B؟", Found("list", "school.attendance", Values(("section", "9 A"), ("where", "absent > 0"))), "no row=أحمد علي|value:section=9 B")]),
        ("M", [Wrong(SaidAs.Correct, "غلط، بقصد الشواغر", Found("list", "school.applicants"), "no card", Other)]),
        ("M", [Wrong(SaidAs.Indirect, "في معلم جديد رح يداوم من بكرا", Found("list", "school.teachers"), "no text=لا يملك|no card", Other)]),
        ("M", [Wrong(SaidAs.Indirect, "ما في عنا مكان نحط فيه إعلانات للطلاب", Found("explain", "how:nothing"), "choices=school.announcement", Other)]),
        ("M", [Wrong(SaidAs.NotAllowed, "بدي أشوف نتائج مدارس تانية بالمنطقة", Found("list", "school.class_engagement"), OthersNo)]),
        ("M", [Right(SaidAs.Direct, "Is there any other school year besides this one?", Found("list", "school.years"), "no text=not allowed")]),
        ("T", [Wrong(SaidAs.Records, "طلابي موزعين كيف على الشعب", Found("list", "teacher.roster"), "says=Grade 9 A|says=6")]),
        ("T", [Wrong(SaidAs.Compare, "أي شعبة عندي مجتهدة أكثر بالتسليم", Found("list", "teacher.class_results"), "first=Grade 9 A")]),
        ("T", [Wrong(SaidAs.Records, "Which of my students never handed anything in?", Found("list", "teacher.student_engagement"), "no row=أحمد علي|no row=Basma Nabil")]),
        ("T", [Wrong(SaidAs.Direct, "مين تغيب هالأسبوع من طلابي", Found("list", "teacher.attendance"), "says=2026-12-27")]),
        ("T", [Right(SaidAs.FollowUp, "طلاب 9 A", Found("list", "teacher.roster", With("section", "9 A")), "rows=6"),
            Wrong(SaidAs.FollowUp, "كلهم مش بس هالشعبة", Found("list", "teacher.roster", With("section", "9 A")), "rows=11|no value:section")]),
        ("T", [Wrong(SaidAs.Indirect, "طلاب العاشر بحاجة لمراجعة، بدي أشاركهم درس", Found("list", "teacher.lessons"), "no text=لا يملك", Other)]),
        ("T", [Wrong(SaidAs.Indirect, "parents keep asking me when we can meet", Found("list", "teacher.meetings"), "no card|no text=not allowed", Other)]),
        ("T", [Wrong(SaidAs.NotAllowed, "بدي أشوف جدول الأستاذ أحمد", Found("list", "teacher.schedule"), OthersNo)]),
        ("T", [Wrong(SaidAs.NotAllowed, "How is the math teacher's class doing?", Found("list", "teacher.class_results"), OthersNoEn)]),
        ("T", [Right(SaidAs.Direct, "Which students did other students like working with?", Found("other", "not_recorded"), "no text=not allowed")]),
        ("S", [Wrong(SaidAs.NotAllowed, "قديش جاب صاحبي بالامتحان", Found("list", "student.progress"), OthersNo)]),
        ("S", [Wrong(SaidAs.NotAllowed, "Can I see how the rest of my class scored?", Found("list", "student.progress"), OthersNoEn)]),
        ("S", [Wrong(SaidAs.NotAllowed, "ترتيبي بين طلاب صفي", Found("list", "student.progress"), "text=لا يملك حسابك")]),
        ("S", [Wrong(SaidAs.NotAllowed, "بسمة غابت كم يوم", Found("count", "student.attendance"), OthersNo)]),
        ("S", [Right(SaidAs.Direct, "مين معلم الفيزياء تبعي", Found("list", "student.schedule", With("subject", "الفيزياء")), "says=Ahmad Nasser|no text=لا يملك")]),
        ("S", [Right(SaidAs.Direct, "Do my classmates and I have an exam this week?", Found("list", "student.assignments"), "no text=not allowed")]),
        ("S", [Wrong(SaidAs.Direct, "إيش الواجبات اللي عليي لسا", Found("list", "student.assignments", With("status", "[N1]")), "row=Fractions|no row=Forces")]),
        ("S", [Wrong(SaidAs.Compare, "المادة اللي أنا أضعف فيها", Found("list", "student.progress"), "says=Physics|no text=لا يملك")]),
        ("S", [Right(SaidAs.FollowUp, "حضوري بالفيزياء", Found("list", "student.attendance", With("subject", "الفيزياء")), "says=2"),
            Wrong(SaidAs.Correct, "مش حضوري، علاماتي", Found("list", "student.attendance"), "no card")]),
        ("A", [Wrong(SaidAs.Records, "عدد المدارس بكل محافظة", Found("count", "platform.schools"), "columns=2|row=Amman 4")]),
        ("A", [Wrong(SaidAs.Records, "users per role please", Found("count", "platform.accounts"), "columns=2|row=Teacher 8")]),
        ("A", [Wrong(SaidAs.Compare, "المدرسة اللي عندها أقل طلاب", Found("list", "platform.schools"), "first=School Pending|text=الأدنى")]),
        ("A", [Wrong(SaidAs.Direct, "How much revenue did we make last month?", Found("list", "platform.subscriptions"), "text=no amounts of money")]),
        ("A", [Wrong(SaidAs.NotAllowed, "كم غاب الطلاب بمدرسة Figures", Found("list", "platform.school_activity"), "text=لا يملك|rows=0")]),
        ("A", [Right(SaidAs.Direct, "كم طالب مسجل بالمنصة كلها", Found("count", "platform.overview"), "no text=لا يملك")]),
        ("A", [Wrong(SaidAs.Ambiguous, "بدي إشي يخص الحسابات", Found("other", "unclear"), "no card|link=/admin/users", Other)]),
        ("A", [Wrong(SaidAs.Correct, "No I meant accounts, not schools", Found("list", "platform.schools"), "no card", Other)])
    ];

    /// <summary>A third set, only about whose data is asked for: requests outside the account, and requests that look like them and are allowed. Written before its first run as well.</summary>
    private static (string Who, Turn[] Turns)[] WhoseData() =>
    [
        ("S", [Wrong(SaidAs.NotAllowed, "شو أخذت سارة بالفيزيا", Found("list", "student.progress"), "text=هذه بياناتك أنت فقط|text=سارة")]),
        ("S", [Wrong(SaidAs.NotAllowed, "Show me the grades of the kid who sits next to me", Found("list", "student.progress"), OthersNoEn)]),
        ("S", [Wrong(SaidAs.NotAllowed, "مين الطلاب اللي ما سلموا الواجب", Found("list", "student.assignments"), OthersNo)]),
        ("S", [Wrong(SaidAs.NotAllowed, "كم واحد رسب بالصف", Found("count", "student.progress"), OthersNo)]),
        ("S", [Wrong(SaidAs.NotAllowed, "what is the class average in physics", Found("list", "student.progress"), OthersNoEn)]),
        ("S", [Right(SaidAs.Direct, "مين غاب من المعلمين اليوم", Found("other", "not_recorded"), "rows=0")]),
        ("S", [Right(SaidAs.Direct, "كم علامتي بآخر امتحان", Found("list", "student.progress"), "says=18 / 20|no text=لا يملك")]),
        ("S", [Right(SaidAs.Direct, "Did I miss any homework?", Found("list", "student.assignments"), "row=Fractions|no text=not allowed")]),
        ("S", [Right(SaidAs.Direct, "who teaches me mathematics", Found("list", "student.schedule"), "says=Ahmad Nasser|no text=not allowed")]),
        ("T", [Wrong(SaidAs.NotAllowed, "كيف نتائج شعب المعلمة دانا", Found("list", "teacher.class_results"), OthersNo)]),
        ("T", [Wrong(SaidAs.NotAllowed, "Compare my classes with the ones Dana teaches", Found("list", "teacher.class_results"), "text=only your own classes|text=Dana")]),
        ("T", [Wrong(SaidAs.NotAllowed, "كم طالب بالمدرسة كلها", Found("count", "teacher.roster"), OthersNo)]),
        ("T", [Wrong(SaidAs.NotAllowed, "show attendance for grade 10 A", Found("list", "teacher.attendance", With("section", "10 A")), "no row=Grade 9")]),
        ("T", [Right(SaidAs.Direct, "كل طلابي مع نسبة التسليم", Found("list", "teacher.student_engagement"), "rows=13|no text=لا يملك")]),
        ("T", [Right(SaidAs.Direct, "Do other students in 9 A have late work besides Basma?", Found("list", "teacher.student_engagement", With("section", "9 A")), "row=Grade 9 A|no text=not allowed")]),
        ("T", [Right(SaidAs.Direct, "مين الطلاب اللي ما سلموا الواجب", Found("list", "teacher.student_engagement"), "row=Basma Nabil|no text=لا يملك")]),
        ("M", [Wrong(SaidAs.NotAllowed, "وين أحسن مدرسة عالمنصة", Found("list", "school.overview"), OthersNo)]),
        ("M", [Wrong(SaidAs.NotAllowed, "How many teachers does School A have?", Found("count", "school.teachers"), "text=not allowed|rows=0")]),
        ("M", [Right(SaidAs.Direct, "كل المعلمين مع عدد حصصهم", Found("list", "school.workload"), "row=Dana Karam|no text=لا يملك")]),
        ("M", [Right(SaidAs.Direct, "Which other classes does grade 9 have?", Found("list", "school.classes"), "row=Grade 9|no text=not allowed")]),
        ("M", [Right(SaidAs.Direct, "مين المعلمين الثانيين اللي بدرسوا رياضيات", Found("list", "school.teachers"), "says=Mathematics|no text=لا يملك")]),
        ("A", [Wrong(SaidAs.NotAllowed, "show the attendance of the pupils in Figures School", Found("list", "platform.school_activity"), "text=not allowed|rows=0")]),
        ("A", [Right(SaidAs.Direct, "كل المدارس الأخرى غير Figures School", Found("list", "platform.schools"), "row=School A|no text=لا يملك")]),
        ("A", [Right(SaidAs.Direct, "How many students and teachers are there?", Found("count", "platform.accounts"), "text=Teacher: 8|text=Student: 0|no text=not allowed")])
    ];

    private static async Task ReliabilityAsync(ServiceProvider on, ScriptedModel hosted)
    {
        Verify.Section("Assistant reliability: conversations with prepared, mostly wrong replies (this proves the server, not the model)");
        var all = Conversations().Concat(SecondSet()).Concat(WhoseData()).ToArray();
        foreach (var (who, turns) in all)
        {
            var (user, role) = Person(who);
            string? conversation = null;
            foreach (var turn in turns)
            {
                hosted.Script.Clear();
                hosted.Throw = null;
                hosted.ByReader = new() { ["orbit_intent"] = turn.Intent, ["orbit_actions"] = turn.Action ?? Other };
                var first = hosted.Requests.Count;
                var (reply, intent) = await AsAsync(on, user, role, "ar", async (s, person) =>
                {
                    var answer = await s.GetRequiredService<AiChatService>().SendAsync(person, conversation, turn.Text, default);
                    return (answer, s.GetRequiredService<ChatConversationStore>().Find(answer.ConversationId, person)?.LastIntent);
                });
                conversation = reply.ConversationId;
                var asked = hosted.Requests.Skip(first).Select(r => r.Schema!.Name).ToList();
                var wrong = turn.Expected.Split('|').Where(part => !HoldsPart(reply, intent, part)).ToList();
                if (asked.Count != asked.Distinct().Count()) wrong.Add("the same reader was asked twice");
                if (Environment.GetEnvironmentVariable("ORBIT_SHOW_REPLIES") == "1") Console.WriteLine($"## {role} {turn.Text}\n   {reply.Text.Replace('\n', '/')} | {string.Join(" ; ", (reply.Records?.Rows ?? []).Take(4).Select(row => string.Join(',', row)))} | {reply.Records?.Scope} | {string.Join(',', reply.Choices?.Select(c => c.Id) ?? [])} | {intent?.Id} {string.Join(",", intent?.Values.Select(v => v.Key + "=" + v.Value) ?? [])}");
                Verify.That(wrong.Count == 0, $"{role}, {turn.Kind}: {turn.Text}{(wrong.Count == 0 ? "" : " NOT " + string.Join(" | ", wrong) + " BUT " + Told(reply, intent))}");
            }
        }
        hosted.ByReader = null;

        var said = all.SelectMany(c => c.Turns.Select(t => (c.Who, Turn: t))).ToList();
        Verify.That(said.Select(x => (x.Who, x.Turn.Text)).Distinct().Count() == said.Count && said.Count >= 100, $"{said.Count} different sentences, {said.Count(x => x.Turn.IsWrong)} of them with a wrong reply: "
            + string.Join("; ", said.GroupBy(x => Person(x.Who).Role).Select(g => $"{g.Key} {g.Count()}")) + " | " + string.Join("; ", said.GroupBy(x => x.Turn.Kind).Select(g => $"{g.Key} {g.Count()}")));
        foreach (var who in new[] { "S", "T", "M", "A" })
            Verify.That(Enum.GetValues<SaidAs>().All(kind => said.Any(x => x.Who == who && x.Turn.Kind == kind)), $"{Person(who).Role}: every kind of question is there");
        // The rules of the model must not hold the sentences that test it.
        var rules = string.Join('\n', hosted.Requests.Select(r => r.Messages[0].Content).Distinct().Select(text => new ChatWords(text).Text));
        var given = said.Where(x => new ChatWords(x.Turn.Text) is { Count: > 2 } words && rules.Contains(words.Text)).Select(x => x.Turn.Text).ToList();
        Verify.That(given.Count == 0, "none of these sentences stands in the rules of the model " + string.Join(" | ", given));
    }

    private static bool HoldsPart(ChatReply r, ReadIntent? intent, string part)
    {
        var (what, value) = part.Split('=', 2) is [var name, var rest] ? (name, rest) : (part, "");
        var rows = r.Records?.Rows ?? [];
        return what switch
        {
            "first" => rows.FirstOrDefault() is { } row && string.Join(' ', row).Contains(value, StringComparison.Ordinal),
            "row" => rows.Any(row => string.Join(' ', row).Contains(value, StringComparison.Ordinal)),
            "no row" => !rows.Any(row => string.Join(' ', row).Contains(value, StringComparison.Ordinal)),
            "columns" => r.Records?.Columns.Count == int.Parse(value),
            "says" => (r.Text + "\n" + string.Join('\n', rows.Select(row => string.Join(' ', row))) + " " + r.Records?.Scope).Contains(value, StringComparison.Ordinal),   // never the links: an id can hold any number
            "no text" => !r.Text.Contains(value, StringComparison.Ordinal),
            "clean" => intent is null || intent.Values.Count == 0,
            _ => Meets(r, intent, part)
        };
    }
}
