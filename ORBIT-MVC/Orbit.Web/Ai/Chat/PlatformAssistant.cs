using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Commercial;
using Orbit.Web.Data;
using Orbit.Web.Models;
using Orbit.Web.Reports;
using Orbit.Web.Reports.Analysis;
using Orbit.Web.Resources;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Ai.Chat;

/// <summary>An answer that needed no learning sources.</summary>
public sealed record PlatformAnswer(string Text, IReadOnlyList<ChatLink> Links, string Kind = ChatKinds.Platform, Records.RecordView? Records = null)
{
    /// <summary>The query behind a list, so that the conversation can show its next page and understand "which of them".</summary>
    public Records.RecordQuery? Query { get; init; }
    /// <summary>The request could not be served as it was asked, so the chat also offers the actions this role really has.</summary>
    public bool Offer { get; init; }
    /// <summary>The things whose actions are offered next to the answer, because the message can also mean making one.</summary>
    public IReadOnlyList<ChatSubject> OfferFor { get; init; } = [];
    /// <summary>Rows that stand for a report, see <see cref="AskedRows"/>.</summary>
    public bool OfReport { get; init; }
    /// <summary>The analysis or the open question behind the answer, for the next message.</summary>
    public AnalysisMemory? Analysis { get; init; }
}

/// <summary>
/// The part of the assistant that knows ORBIT itself. It is asked before the learning sources and answers in a fixed order:
/// <code>
/// greeting -> "what can I do here" -> a change that is no action of the assistant (the steps and its page) -> how do I / where is -> plan, credits, applications,
/// meetings, channels -> figures of a report -> nothing (the question goes on to the records and the learning sources)
/// </code>
/// Everything is read through the services the pages use, with their own access checks. It has no way to change a record: orders go to Ai/Actions first. Only a broad question about a
/// report may reach a model, through <see cref="ReportAssistant"/> and all of its rules; every other answer is calculated and charges nothing.
/// </summary>
public sealed partial class PlatformAssistant(ChatNavigator navigator, PlatformGuides guides, AiFeatureService features, OrbitIdentityContext db, SubscriptionEntitlements plans,
    AiCreditLedgerService credits, SchoolAccess schools, SchoolChannelAccess channels, IStringLocalizer<PublicPagesResource> publicTexts,
    ChatRecords records, Records.RecordToolRegistry tools, TimeProvider clock, NavigationRegistry navigation, ReportAssistant? reports = null)
{
    private const int MaxLines = 3;

    private static readonly string[] Greetings = ["hi ", "hello", "hey ", "good morning", "good evening", "thanks", "thank you", "مرحبا", "أهلا", "السلام عليكم", "صباح الخير", "مساء الخير", "هلا ", "شكرا"];
    private static readonly string[] AboutItself = ["what can you do", "how can you help", "who are you", "what can i ask", "ماذا تستطيع", "ماذا يمكنك", "كيف يمكنك مساعدتي", "كيف تساعدني", "من أنت", "شو بتقدر تعمل", "شو بتعمل"];
    private static readonly string[] AboutPage = ["what can i do here", "what is this page", "about this page", "help with this page", "explain this page", "how does this page work", "ماذا أفعل هنا", "ماذا يمكنني أن أفعل هنا", "ما هذه الصفحة", "عن هذه الصفحة",
        "اشرح هذه الصفحة", "اشرح لي هذه الصفحة", "شو هاي الصفحة", "شو بقدر أعمل هون"];
    internal static readonly string[] HowTo = ["how do i", "how do we", "how can i", "how can we", "how to", "how should i", "can i ", "i want to", "i need to", "help me", "show me how", "steps ", "way to", "كيفية", "طريقة ", "خطوات", "شلون", "بدي", "أريد", "أبغى", "ساعدني",
        "كيف أ", "كيف ن", "كيف ب", "كيف يمكن", "كيف بقدر", "كيف فيني", "كيف ممكن", "هل أستطيع", "هل يمكنني"];
    private static readonly string[] Where = ["where", "open the", "open my", "go to", "take me", "link to", "أين", "وين", "فين", "افتح", "خذني", "رابط"];

    // A message that tells the assistant to do something: one of these words first, and something of ORBIT right behind it.
    private static readonly string[] Polite = ["please", "can you", "could you", "would you", "will you", "orbit", "من فضلك", "لو سمحت", "رجاء", "ممكن", "هل يمكنك", "هل تستطيع", "بتقدر", "أريد منك أن", "أريدك أن",
        // "No, I meant: add one" is the order "add one". "لا" alone stays, because "لا تحذف" is not an order to delete.
        "لا قصدي", "لأ قصدي", "قصدي", "لا أقصد", "أقصد", "no i meant", "i meant", "i mean"];
    /// <summary>A wish in front of the verb: "بدي أحذف القناة".</summary>
    private static readonly string[] Wishes = ["بدي ", "بدنا ", "أريد ", "نريد ", "ودي ", "حابب ", "حابة ", "أبغى ", "محتاج ", "محتاجة ", "محتاجين ", "خلينا ", "أرغب ", "نرغب ", "أود ", "نود "];
    /// <summary>What stands between a wish and its verb: "أريد أن أضيف", "أرغب في إضافة".</summary>
    private static readonly string[] BehindWish = ["أن ", "في ", "ب "];
    private static readonly string[] VerbNouns = ["إضافة ", "إنشاء "];
    internal static readonly string[] Actions = ["delete", "remove", "approve", "reject", "accept", "suspend", "reactivate", "activate", "deactivate", "cancel", "pay ", "refund", "buy ", "subscribe", "publish", "send ", "submit", "enroll", "enrol ", "register", "change", "reset",
        "update", "edit ", "transfer", "create", "add ", "make me", "schedule a", "assign ", "upgrade", "downgrade", "archive", "promote", "apply", "grant", "invite", "احذف", "حذف", "تحذف", "امسح", "ألغ", "تلغي", "إلغاء", "اعتمد", "تعتمد", "اعتماد", "اقبل", "تقبل", "ارفض", "ترفض", "علق ", "تعلق", "أوقف",
        "ادفع", "تدفع", "اشتر", "تشتري", "انشر", "تنشر", "أرسل", "ترسل", "سلم ", "غير ", "تغير", "تغيير", "عدل ", "تعدل", "تعديل", "انقل", "تنقل", "أضف", "تضيف", "أنشئ", "تنشئ", "فعل ", "تفعل", "امنح", "ادع ", "أرشف", "قم ب"];
    private static readonly string[] Things = ["account", "user", "student", "teacher", "school", "class ", "classes", "section", "channel", "meeting", "post ", "vacanc", "job", "application", "assignment", "homework", "lesson", "subscription", "my plan", "payment", "invoice", "credit",
        "timetable", "schedule", "academic year", "source", "password", "announcement", "message", "permission", "order", "invitation", "submission", "quota", "حساب", "مستخدم", "طالب", "طلاب", "طلبة", "معلم", "مدرسة", "مدارس", "شعبة", "شعب ", "صف ", "صفوف", "قناة", "قناتي", "قنوات", "اجتماع", "منشور", "شاغر", "فرصة", "وظيفة", "طلب ",
        "طلبات", "طلبي", "واجب", "درس ", "درسا", "دروس", "حصة ", "حصص", "اشتراك", "باقة", "فاتورة", "دفعة", "رصيد", "جدول", "سنة دراسية", "مصدر", "كلمة المرور", "كلمة السر", "إعلان", "رسالة", "صلاحي", "دعوة", "تسليم"];
    private static readonly string[] OnlyQuestions = ["add up ", "add together ", "update me ", "change in ", "changes in ", "تغير ", "التغير ", "تغيرات "];
    // Learning material is not something of ORBIT to change: "create a summary of the lesson" is a question for the learning sources.
    internal static readonly string[] Material = ["summary", "quiz", "question", "explanation", "example", "exercise", "story", "ملخص", "أسئلة", "سؤال", "شرح", "مثال", "أمثلة", "اختبار", "تمرين", "تمارين", "قصة"];

    // Words that make a question one about figures. A report must still match its subject.
    private static readonly string[] FigureWords = ["how many", "number of", "count ", "rate ", "rates ", "percent", "compare", "comparison", "trend", "over time", "lowest", "highest", "least", "the most", "average", "statistic", "figures", "report", "state of", "status ", "follow up", "overdue", "due ", "summary of", "summarize",
        "who teaches", "كم ", "عدد ", "نسبة", "معدل ", "قارن", "مقارنة", "اتجاه", "مع الوقت", "الأقل", "أقل ", "أدنى", "الأعلى", "أعلى", "الأكثر", "أكثر", "متوسط", "إحصا", "تقرير", "تقارير", "أرقام", "ما حالة", "متابعة", "بانتظار", "waiting", "pending", "revenue", "إيرادات", "have no ", "without", "بلا ", "بدون", "يتوزع", "تتوزع", "لخص", "ملخص", "من يدرس"];
    // Words of a question about a school subject. "What is the rate of a chemical reaction?" is not about participation.
    internal static readonly string[] SubjectWords = ["explain", "define", "definition", "meaning", "what does", "solve", "why ", "equation", "formula", "chemical", "chemistry", "reaction", "law of", "theorem", "اشرح", "شرح", "عرف ", "تعريف", "معنى", "حل ", "لماذا", "معادلة", "كيميائي", "قانون", "نظرية", "سياسة", "policy"];

    /// <summary>"Why does ice float?" is a lesson and "why did my marks drop?" is not, so these words alone decide nothing when a model can tell.</summary>
    internal static readonly string[] Reasons = ["why ", "what does", "لماذا", "ليش", "ليه "];
    /// <summary>A time in a question. A rule by words that does not use it must not answer, because its figure would be about other days.</summary>
    internal static readonly string[] Periods = ["today", "yesterday", "tomorrow", "this week", "last week", "next week", "this month", "last month", "this year", "last year", "past ", "since", "between", "اليوم", "هاليوم", "امبارح", "إمبارح", "أمس", "بكرا", "غدا",
        "هذا الأسبوع", "هالأسبوع", "الأسبوع", "هذا الشهر", "هالشهر", "الشهر", "شهر ", "أسبوعين", "هذه السنة", "هالسنة", "السنة الماضية", "آخر ثلاث", "منذ", "بين "];
    /// <summary>A comparison or a condition. A rule by words only answers these when the reports know the question itself.</summary>
    internal static readonly string[] Limits = ["compare", "comparison", "versus", "vs ", "than ", "most ", "least", "highest", "lowest", "top ", "best", "worst", "average", "percent", "rate ", "without", "failed", "expired", "except", "only ", "قارن", "مقارنة", "أكثر", "أكتر", "أقل", "أعلى", "أدنى", "أفضل",
        "أحسن", "أسوأ", "متوسط", "نسبة", "معدل ", "بدون", "بلا ", "ما عدا", "فقط", "منتهي", "فاشل", "راسب"];

    /// <summary>Attendance and results have their own records and are in no report. "How many students failed math?" must not get the number of enrolled students.</summary>
    internal static readonly string[] NotInReports = ["absent", "absence", "attendance", "attended", "missed class", "passed", "failed", "my marks", "marks of", "exam", "غبت", "غاب", "غياب", "غايب", "متغيب", "حضور", "رسب", "راسب", "نجح", "ناجح", "علامة", "علامات", "امتحان"];

    /// <summary>
    /// The words of a plain count, such as "how many teachers do we have". While the model that reads questions does not answer, only these get a figure by words: one more word
    /// ("suspended", "accepted", the name of a school) asks for something narrower, and the rules would drop it.
    /// </summary>
    private static readonly HashSet<string> PlainCount = ChatWords.Clean("""
        how many number of the do does we have are is there our my i in on total all orbit platform school schools student students teacher teachers class classes section sections account accounts user users
        كم عدد قديش قديه شو ما هو هي في على عنا عندنا لدينا عندي لدي كل مجموع إجمالي يوجد المنصة أوربت المدرسة مدرستنا مدرسة المدارس مدارس طالب طلاب طلابنا الطلاب طلبة الطلبة معلم معلمين المعلمين معلمينا شعبة شعب الشعب صف صفوف الصفوف
        حساب حسابات الحسابات مستخدم مستخدمين المستخدمين
        """).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
    internal static bool IsPlainCount(ChatWords words) => words.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(PlainCount.Contains);

    // Words of ORBIT that nobody uses about lesson content.
    internal static readonly string[] AboutOrbit = ["channel", "assignment", "homework", "submission", "meeting", "timetable", "credit", "subscription", "vacanc", "job application", "my application", "notification",
        "my students", "my classes", "my plan", "my marks", "my grades", "my attendance", "my absences", "my average", "my achievements", "my points", "my badges", "my interview", "my teachers", "my exams", "announcement", "report card",
        "علاماتي", "علامات", "معدلي", "غيابي", "غياباتي", "غيابات", "حضوري", "إنجازاتي", "نقاطي", "أوسمتي", "مستواي", "مقابلتي", "مقابلاتي", "معلميني", "أساتذتي", "امتحاناتي", "إعلانات", "كشف العلامات", "المنصة", "أوربت", "قناة", "قنوات", "قنواتي", "واجب", "تسليمات", "اجتماع", "جدولي", "جدول الحصص", "جدول حصص", "رصيد", "اشتراك", "باقة", "باقتي", "شاغر", "شواغر", "توظيف", "طلباتي", "إشعارات",
        "طلابي", "طلبتي", "شعبي ", "صفوفي"];

    private static readonly string[] CreditWords = ["credit", "my plan", "our plan", "current plan", "subscription", "رصيد", "باقتي", "باقتنا", "باقة", "اشتراك"];
    private static readonly string[][] ApplicationWords = [["my application", "application status", "status of my", "applied", "طلباتي", "طلبي", "حالة طلب", "حالة الطلب", "تقدمت"]];
    private static readonly string[][] MeetingWords = [["meeting", "اجتماع"], ["my ", "our ", "next", "upcoming", "when", "today", "this week", "any ", "اجتماعاتي", "القادم", "قادم", "متى", "إيمتى", "اليوم", "الأسبوع", "عندي", "لدي", "لدينا", "هل "]];
    private static readonly string[][] ChannelWords = [["channel", "قناة", "قنوات", "قنواتي"], ["how many", "which channels", "list my", "my channels", "كم ", "عدد ", "ما قنوات", "ما هي قنوات", "قنواتي"]];

    /// <summary>The answers that need no understanding: a greeting, an order, and the questions ORBIT itself offers. Null for everything else.</summary>
    /// <param name="canAsk">True when a model can still be asked what an unclear order means.</param>
    internal async Task<PlatformAnswer?> CertainAsync(AiPrincipal who, string question, ChatPage? page, bool canAsk, CancellationToken ct)
    {
        var words = new ChatWords(question);
        if (words.Has(AboutPage)) return Here(who, page);
        if (words.Has(AboutItself) || words.Count <= 3 && words.StartsWith(Greetings) && !words.Has(AboutOrbit)) return Capabilities(who);
        // "سلم أحمد الواجب؟" may ask whether Ahmad submitted. Where a model can tell, a question is not taken for an order.
        if (AsksToChange(words) && !(canAsk && (question.Contains('?') || question.Contains('؟') || words.StartsWith(["سلم "])))) return await RefuseAsync(who, words, question, ct);
        // The questions a page offers are about its report, whatever words they use.
        if (IsOffered(who, words)) return await ReportAsync(who, question, page, ct);
        return PlatformGuides.For(who.Role).FirstOrDefault(g => ChatWords.Clean(g.AskAr) == words.Text || ChatWords.Clean(g.AskEn) == words.Text) is { } guide && await IsOnAsync(guide, ct) ? await StepsAsync(who, guide, ct) : null;
    }

    private static bool IsOffered(AiPrincipal who, ChatWords words) => ReportAssistant.AudienceOf(who.Role) is { } audience
        && AssistantPages.For(audience).SelectMany(p => p.Questions).Any(q => ChatWords.Clean(q.Ar) == words.Text || ChatWords.Clean(q.En) == words.Text);

    /// <summary>The answer by words alone, without a model.</summary>
    /// <param name="page">Where the person is. It helps to understand the question and never decides what may be read.</param>
    /// <returns>Null when no rule fits. The question may then be about learning.</returns>
    public async Task<PlatformAnswer?> AnswerAsync(AiPrincipal who, string question, ChatPage? page, CancellationToken ct)
    {
        if (!Guid.TryParse(who.UserId, out var userId)) return null;
        if (await CertainAsync(who, question, page, false, ct) is { } certain) return certain;
        var words = new ChatWords(question);
        var where = words.Has(Where);
        if ((where || words.Has(HowTo)) && await GuideAsync(who, words, ct) is { } guide) return await StepsAsync(who, guide, ct);
        if (where && navigator.Match(who, question) is { Count: > 0 } pages)
            return new(Say("تجد ذلك في الصفحة التالية:", "You will find it on this page:"), pages);
        // One or two words that name a page, such as "system health".
        if (words.Count <= 2 && !words.Has(FigureWords) && !words.Has(CreditWords) && navigator.Match(who, question) is { Count: > 0 } named)
            return new(Say("هذه هي الصفحة:", "This is the page:"), named);
        if (!words.Has(SubjectWords) && await FactAsync(who, userId, words, ct) is { } fact) return fact;
        if (words.Has(SubjectWords) || !words.Has(FigureWords)) return null;
        return await ReportAsync(who, question, page, ct);
    }

    /// <summary>Questions this assistant can answer on a page: about its report, about how to use it, and one for the role.</summary>
    public async Task<IReadOnlyList<string>> SuggestionsAsync(AiPrincipal who, string? path, string? pageKey, IEnumerable<string> general, CancellationToken ct)
    {
        var questions = new List<string>();
        if (reports is not null && ReportAssistant.AudienceOf(who.Role) is { } audience && AssistantPages.Find(pageKey, audience) is { } page) questions.AddRange(AssistantPages.View(page).Questions.Take(2));
        if (ChatNavigator.KeyOf(who, path) is { } key)
            foreach (var guide in PlatformGuides.For(who.Role).Where(g => g.Nav == key).Take(questions.Count > 0 ? 1 : 2))
                if (await IsOnAsync(guide, ct)) questions.Add(guide.Question);
        return questions.Concat(general).Distinct().Take(4).ToList();
    }

    // ---- Guidance -------------------------------------------------------------------------------------------------------------------------------

    internal static PlatformAnswer Capabilities(AiPrincipal who) => new(who.Role switch
    {
        AiRole.Student => Say("أعرض واجباتك واجتماعاتك وقنواتك ورصيدك، وأجيب عن أسئلة الدروس من المصادر المعتمدة، وأجهّز لك درسًا أو جلسة تعلّم أو انضمامًا إلى قناة. لا أنفّذ شيئًا قبل تأكيدك.\nجرّب مثلًا: «ما الواجبات التي لم أسلمها؟» أو «أنشئ لي درسًا عن قانون أوم»", "I show your assignments, meetings, channels and credits, answer lesson questions from approved sources, and prepare a lesson, a learning session or joining a channel for you. Nothing runs before you confirm.\nFor example: \"Which assignments have I not submitted?\" or \"Create a lesson about Ohm's law\""),
        AiRole.Teacher => Say("أجهّز لك الدروس والقنوات والمنشورات والواجبات والاجتماعات، وأعطيك أرقام شعبك وحالة طلبات التوظيف ورصيدك. لا أنفّذ شيئًا قبل تأكيدك.\nجرّب مثلًا: «أنشئ واجبًا في قناة الفيزياء» أو «أي شعبة من شعبي هي الأقل تسليمًا؟»", "I prepare lessons, channels, posts, assignments and meetings, and give you the figures of your classes, your job applications and your credits. Nothing runs before you confirm.\nFor example: \"Create an assignment in the physics channel\" or \"Which of my classes has the lowest submission rate?\""),
        AiRole.SchoolAdmin => Say("أسجّل الطلبة فرديًا أو من ملف Excel، وأنشئ الصفوف والشعب، وأجهّز تكليف المعلمين والإعلانات والاجتماعات، وأعطيك أرقام المدرسة. لا أنفّذ شيئًا قبل تأكيدك.\nجرّب مثلًا: «سجّل طالبًا في التاسع أ» أو «كم عدد الطلاب المسجلين الآن؟»", "I register students one by one or from an Excel file, create grades and sections, prepare teacher allocations, announcements and meetings, and give you the school's figures. Nothing runs before you confirm.\nFor example: \"Register a student in 9 A\" or \"How many students are enrolled?\""),
        _ => Say("أبحث عن المدارس والحسابات، وأعطيك أرقام المنصة، وأجهّز طلب المعلومات من مدرسة قيد المراجعة. القرارات الحساسة تبقى في صفحاتها.\nجرّب مثلًا: «ما أكثر المدارس نشاطًا؟»", "I find schools and accounts, give you the platform's figures, and prepare a request for information to a school under review. Sensitive decisions stay on their own pages.\nFor example: \"Which schools are the most active?\"")
    }, []);

    private PlatformAnswer Here(AiPrincipal who, ChatPage? page)
    {
        if (ChatNavigator.KeyOf(who, page?.Path) is not { } key || navigator.Link(who, key) is not { } link) return Capabilities(who);
        var help = PlatformGuides.For(who.Role).Where(g => g.Nav == key).Take(MaxLines).Select(g => g.Question).ToList();
        if (help.Count < MaxLines && ReportAssistant.AudienceOf(who.Role) is { } audience && AssistantPages.Find(page!.Key, audience) is { } report)
            help.AddRange(AssistantPages.View(report).Questions.Take(MaxLines - help.Count));
        var title = Say($"أنت في «{link.Label}».", $"You are on \"{link.Label}\".");
        return new(help.Count == 0 ? title + Say(" اسألني عمّا تريد إنجازه هنا.", " Ask me what you want to do here.") : string.Join('\n', [title + Say(" يمكنك أن تسأل:", " You can ask:"), .. help]), []);
    }

    private async Task<PlatformGuide?> GuideAsync(AiPrincipal who, ChatWords words, CancellationToken ct) => PlatformGuides.Find(who.Role, words) is { } guide && await IsOnAsync(guide, ct) ? guide : null;
    private async Task<bool> IsOnAsync(PlatformGuide guide, CancellationToken ct) => guide.Needs is not { } feature || await features.IsEnabledAsync(feature, ct);

    internal async Task<PlatformAnswer?> HowToAsync(AiPrincipal who, string key, CancellationToken ct) =>
        PlatformGuides.For(who.Role).FirstOrDefault(g => g.Key == key) is { } guide && await IsOnAsync(guide, ct) ? await StepsAsync(who, guide, ct) : null;

    private async Task<PlatformAnswer> StepsAsync(AiPrincipal who, PlatformGuide guide, CancellationToken ct)
    {
        // A tab of an academic year has no sidebar entry. Without an active year the steps start from the years.
        if ((navigator.Link(who, guide.Nav) ?? await navigation.LinkAsync(who, guide.Nav, ct) ?? navigator.Link(who, "Nav.AcademicYears")) is { } link)
            return new(guides.StepsOf(guide), [guide.Path is null ? link : link with { Href = guide.Path.StartsWith('+') ? link.Href + guide.Path[1..] : guide.Path }]);
        // A manager without one approved school has only the registration page.
        return new(Say("تتاح هذه الصفحة بعد اعتماد المدرسة. تابع حالة الطلب من لوحة المدرسة.", "This page opens once your school is approved. Follow the request on the school dashboard."), navigator.Link(who, "Nav.SchoolDashboard") is { } home ? [home] : []);
    }

    internal static ChatWords WithoutPolite(ChatWords words)
    {
        for (var i = 0; i < 3 && Polite.FirstOrDefault(p => words.StartsWith([p + " "])) is { } polite; i++) words = words.Skip(ChatWords.Clean(polite).Split(' ').Length);
        return words;
    }

    /// <summary>"محتاجين نضيف شعبة": the order without the wish in front of it.</summary>
    private static ChatWords WithoutWish(ChatWords words) => WithoutPolite(words) is var order && order.StartsWith(Wishes) ? order.Skip(1) : order;

    // "Suspended accounts" names the state they are in and orders nothing.
    [System.Text.RegularExpressions.GeneratedRegex(@"^(suspend|approv|reject|accept|delet|remov|cancell?|publish|submitt|enroll|register|archiv|assign|transferr|creat|activat|deactivat|invit)ed ")] private static partial System.Text.RegularExpressions.Regex AlreadyDone();

    internal static bool AsksToChange(ChatWords words)
    {
        words = WithoutPolite(words);
        // "Add up my submissions" and "update me on my classes" ask for a figure and change nothing.
        if (words.StartsWith(OnlyQuestions) || AlreadyDone().IsMatch(words.Text)) return false;
        if (!words.StartsWith(Actions))
        {
            var wished = words.StartsWith(Wishes);
            if (wished) words = words.Skip(1);
            if (wished && words.StartsWith(BehindWish)) words = words.Skip(1);
            if (MeaningWords.Of(words.Take(1).Text) == WantedChange.None && !(wished && (words.StartsWith(VerbNouns) || words.StartsWith(Actions)))) return false;
        }
        var behind = words.Skip(1).Take(3);
        return behind.Has(Things) && !behind.Has(Material);
    }

    /// <summary>A change that the assistant does not carry out itself: the steps, or the page, or an honest "not here". It never says that something is possible which it does not know.</summary>
    /// <param name="page">The page the model named. It is only shown when this account has it.</param>
    /// <param name="guideKey">The steps the model named.</param>
    /// <param name="subject">What the conversation is about, for a message that names nothing itself.</param>
    internal async Task<PlatformAnswer> RefuseAsync(AiPrincipal who, ChatWords words, string question, CancellationToken ct, string? page = null, string? guideKey = null, ChatSubject? subject = null, bool changesExisting = false)
    {
        var about = ChatSubjects.In(words);
        if (about.Count == 0 && subject is not null) about = [subject];
        // Whoever wants to change or delete a meeting is not helped by a button that makes a new one.
        var existing = changesExisting || ChatSubjects.FirstChange(WithoutPolite(words)) is WantedChange.Edit or WantedChange.Delete;
        var no = Say("هذا التغيير يُنفَّذ من صفحته حتى تراجعه بنفسك، ولم يتغير شيء.", "This change is made on its own page, where you can review it. Nothing was changed.");
        var steps = guideKey is not null ? await HowToAsync(who, guideKey, ct) : null;
        if (steps is null && await GuideAsync(who, words, ct) is { } guide) steps = await StepsAsync(who, guide, ct);
        // The steps are for doing it by hand. When an action can make such a thing as well, it is offered next to them.
        if (steps is not null) return steps with { Text = no + "\n" + steps.Text, OfferFor = !existing && ChatSubjects.FirstChange(WithoutWish(words)) == WantedChange.Add && ChatSubjects.Main(about) is { } made ? [made] : [] };

        var links = new List<ChatLink>();
        foreach (var key in new[] { page }.Concat((ChatSubjects.Main(about)?.Pages ?? [])).OfType<string>())
            if (links.Count == 0 && await navigation.LinkAsync(who, key, ct) is { } link) links.Add(link);
        return new(links.Count > 0
            ? no + Say(" إن كان هذا التغيير متاحًا لحسابك فستجده هنا:", " If your account may make this change, you will find it here:")
            : Say("لا أستطيع تنفيذ هذا التغيير من المحادثة، ولم أجد له صفحة في حسابك. لم يتغير شيء.", "I cannot make this change from the chat, and I found no page for it in your account. Nothing was changed."),
            links.Count > 0 ? links : navigator.Match(who, question)) { Offer = !existing || links.Count == 0, OfferFor = !existing && ChatSubjects.Main(about) is { } main ? [main] : [] };
    }

    // ---- Facts of the person's own account --------------------------------------------------------------------------------------------------------

    private async Task<PlatformAnswer?> FactAsync(AiPrincipal who, Guid userId, ChatWords words, CancellationToken ct)
    {
        if (who.Role == AiRole.PlatformAdmin) return null;   // the administrator has reports about every school instead
        if (words.Has(CreditWords)) return await PlanAsync(who, userId, ct);
        if (who.Role == AiRole.Teacher && words.HasAll(ApplicationWords)) return await RecordsAsync(who, "teacher.job_applications", null, ct);
        if (words.HasAll(MeetingWords)) return await RecordsAsync(who, Records.SharedTools.Prefix(who.Role) + ".meetings", words.Has(Periods) ? words.Text : null, ct);
        if (who.Role != AiRole.SchoolAdmin && words.HasAll(ChannelWords)) return await ChannelsAsync(who, userId, ct);
        return null;
    }

    internal async Task<PlatformAnswer?> PlanAsync(AiPrincipal who, Guid userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (who.Role == AiRole.Student) return new(await BalanceAsync("Student", userId, now, ct), [new(Say("رصيدي", "My credits"), "/subscriptions/student")]);
        var school = who.Role == AiRole.SchoolAdmin;
        // A manager sees the balance of the school the server resolved, and only while still managing it.
        var owner = !school ? userId : Guid.TryParse(who.SchoolId, out var id) && await schools.IsManagerAsync(id, userId, ct) ? id : Guid.Empty;
        if (owner == Guid.Empty || (school ? await plans.School(owner, now, ct) : await plans.PersonalTeacher(owner, now, ct)) is not { } plan) return null;
        var name = PlanNames.Display(publicTexts, plan.Plan.Id, plan.Plan.Name);
        var ends = plan.ProExpiresAt is { } end && end > now ? Say($"، حتى {ChannelFeedFormat.When(end)[..10]}", $", until {ChannelFeedFormat.When(end)[..10]}") : "";
        return new(Say(school ? "باقة المدرسة: " : "باقتك: ", school ? "School plan: " : "Your plan: ") + name + ends + ".\n" + await BalanceAsync(plan.OwnerKind, owner, now, ct), navigator.Link(who, "Nav.Plans") is { } link ? [link] : []);
    }

    private async Task<string> BalanceAsync(string kind, Guid owner, DateTimeOffset now, CancellationToken ct)
    {
        var (included, purchased, period) = await credits.BalanceAsync(kind, owner, now, ct);
        return Say($"رصيد الذكاء الاصطناعي المتبقي: {included + purchased}.\nمن الرصيد الشهري {included} من {period}، ومن الرصيد المشترى {purchased}.",
            $"AI credits left: {included + purchased}.\nFrom this month's credits {included} of {period}, and {purchased} purchased.");
    }

    private Task<PlatformAnswer?> RecordsAsync(AiPrincipal who, string tool, string? period, CancellationToken ct) =>
        records.AnswerAsync(who, new(tool, new(period is null ? new Dictionary<string, string>() : new() { [Records.RecordPeriod.Name] = period }), Say("ar", "en")), null, ct);

    internal async Task<PlatformAnswer> ChannelsAsync(AiPrincipal who, Guid userId, CancellationToken ct)
    {
        var student = who.Role == AiRole.Student;
        var school = student ? channels.StudentChannels(userId, clock.GetUtcNow().UtcDateTime) : channels.TeacherChannels(userId);
        // A channel of an earlier year is still readable, but it is not one the person has now.
        var active = db.Set<EducationalChannel>().AsNoTracking().Where(c => c.Status == "Active" && (c.Kind != "School" || db.Set<AcademicYear>().Any(y => y.Id == c.AcademicYearId && y.Status == "Active")));
        var own = await active.CountAsync(c => c.Kind == "School" && school.Contains(c.Id), ct);
        var independent = await active.CountAsync(c => c.Kind == "Independent" && (c.OwnerUserId == userId || db.Set<ChannelMembership>().Any(m => m.ChannelId == c.Id && m.UserId == userId && m.Status == "Active" && m.LeftAt == null)), ct);
        var arabic = Say("ar", "en") == "ar";
        var names = await active.Where(c => c.Kind == "School" ? school.Contains(c.Id) : c.OwnerUserId == userId || db.Set<ChannelMembership>().Any(m => m.ChannelId == c.Id && m.UserId == userId && m.Status == "Active" && m.LeftAt == null))
            .OrderBy(c => c.NameEn).Select(c => arabic && c.NameAr != null && c.NameAr != "" ? c.NameAr : c.NameEn).Take(MaxLines).ToListAsync(ct);
        var list = names.Count == 0 ? "" : "\n" + string.Join(Say("، ", ", "), names) + (own + independent > MaxLines ? Say($"، و{own + independent - MaxLines} غيرها", $", and {own + independent - MaxLines} more") : "") + ".";
        return new(Say($"لديك {own} من قنوات المدرسة و{independent} من القنوات المستقلة.", $"You have {own} school channel{(own == 1 ? "" : "s")} and {independent} independent channel{(independent == 1 ? "" : "s")}.") + list,
            navigator.Link(who, student ? "Nav.MyChannels" : "Nav.EducationalChannels") is { } link ? [link] : []);
    }

    // ---- Figures of the reports -------------------------------------------------------------------------------------------------------------------

    internal async Task<PlatformAnswer?> ReportAsync(AiPrincipal who, string question, ChatPage? page, CancellationToken ct)
    {
        if (reports is null || ReportAssistant.AudienceOf(who.Role) is not { } audience || question.Length > 500) return null;
        if (ReportQuestions.Match(question, audience) is { } match && AskedRows.ForReport(who.Role, match.Key, new ChatWords(question)) is { } rows && await RowsAsync(who, rows, question, null, page, ct) is { } table) return table;
        if (ReportQuestions.Match(question, audience) is null && (audience == ReportAudience.Admin || !ReportQuestions.AsksForFollowUp(question))) return null;
        var filters = page?.Filters is { } chosen && Validator.TryValidateObject(chosen, new ValidationContext(chosen), null, true) ? chosen : new ReportQuery();
        if (audience == ReportAudience.School) filters.School ??= Guid.TryParse(who.SchoolId, out var own) ? own : null;
        var request = new AssistantRequest { Question = question, Page = AssistantPages.Find(page?.Key, audience)?.Key, Report = page?.Report is { Length: <= 40 } open ? open : null, Filters = filters };
        var (view, failure) = await reports.AskAsync(who, request, ct, figuresOnly: true);
        if (view is null && failure is ReportFailure.InvalidFilter or ReportFailure.NotFound)
        {
            // The page may hold a choice that no longer exists. The school stays: without it another one could be meant.
            request = new AssistantRequest { Question = question, Filters = new ReportQuery { School = filters.School } };
            (view, failure) = await reports.AskAsync(who, request, ct, figuresOnly: true);
        }
        if (view is null) return failure == ReportFailure.NoAccess ? new(Say("لا تملك صلاحية الاطلاع على هذه البيانات.", "You do not have access to this data."), []) : null;
        // One figure or a list of names answers the question itself. Only a broader question is worth a written text.
        if (view.Status == AssistantStatus.Calculated && view.Direct.Count == 0 && view.FollowUp.Count == 0 && !ReportQuestions.AsksForFollowUp(question) && reports.MayWrite(who))
            view = (await reports.AskAsync(who, request, ct)).View ?? view;
        return Short(who, view, ReportQuestions.AsksForFollowUp(question));
    }

    /// <summary>The rows behind a report question: one for each class, subject or school, instead of the total. Null when the table cannot answer it; the report then does.</summary>
    /// <param name="prepared">The prepared question the model chose. It says which figure is meant when the person only wrote "the most".</param>
    internal async Task<PlatformAnswer?> RowsAsync(AiPrincipal who, ReadIntent rows, string question, string? place, ChatPage? page, CancellationToken ct, ChatWords? prepared = null)
    {
        // The filters a person has set on an open report belong to that report, and the table does not know them.
        if (page?.Filters is { } f && (f.Grade ?? f.Section ?? f.Subject ?? f.Teacher ?? f.Year) is not null || page?.Filters is { From: not null } or { To: not null } or { Status: not null } or { Search: not null }) return null;
        if (tools.Find(who.Role, rows.Id) is not { } tool) return null;
        var values = rows.Values.ToDictionary();
        place ??= ReportQuestions.PlaceOf(question) is { } named ? $"{named.Grade}{(named.Sure ? " " + named.Section : "")}" : null;
        if (place is not null)
        {
            if (tool.Parameters.All(p => p.Name != "section")) return null;
            values["section"] = place;
        }
        var query = ChatRecords.Query(AskedRows.Complete(rows with { Values = values }, tool.Columns, new ChatWords(question), prepared));
        return await records.AnswerAsync(who, query, null, ct) is { Query: not null } answer ? answer with { OfReport = true } : null;
    }

    /// <summary>A few lines and the link to the report itself, which has the charts, the table and the filters.</summary>
    private PlatformAnswer Short(AiPrincipal who, AssistantView view, bool followUp)
    {
        var lines = new List<string>();
        if (view.Message.Length > 0) lines.Add(view.Message);
        if (view.WrittenByAi) lines.AddRange(new[] { view.Summary! }.Concat(view.Findings.Take(1).Select(f => f.Text)));
        else if (view.Status == AssistantStatus.Calculated && view.FollowUp.Count > 0)
        {
            var names = string.Join(Say("، ", ", "), view.FollowUp.Take(MaxLines).Select(f => f.Class is null ? f.Name : $"{f.Name} ({f.Class})"));
            var more = view.FollowUp.Count - MaxLines;
            lines.Add((who.Role == AiRole.Student ? Say($"واجبات انتهى موعدها ولم تُسلَّم: {view.FollowUp.Count}.", $"Assignments past their due date without a submission: {view.FollowUp.Count}.")
                : Say($"طلبة قد يحتاجون متابعة: {view.FollowUp.Count}.", $"Students who may need follow-up: {view.FollowUp.Count}.")) + "\n" + names + (more > 0 ? Say($"، و{more} غيرهم", $", and {more} more") : "") + ".");
        }
        else if (view.Status == AssistantStatus.Calculated && followUp && view.FollowUp.Count == 0)
            lines.Add(who.Role == AiRole.Student ? Say("لا توجد واجبات متأخرة عليك.", "You have no overdue assignments.") : Say("لا يوجد طلبة تنطبق عليهم قاعدة المتابعة حاليًا.", "No student meets the follow-up rule at the moment."));
        // "Nothing is recorded" must not be followed by zeros.
        else if (view.Status == AssistantStatus.Calculated) lines.AddRange((view.Direct.Count > 0 ? view.Direct : view.Figures).Take(MaxLines).Select(f => $"{f.Label}: {f.Value}"));
        if (view.Sources.FirstOrDefault() is { } source && !view.WrittenByAi && source.Scope.Length > 0) lines.Add(Say("النطاق: ", "Scope: ") + source.Scope);
        var links = view.Sources.Where(s => s.Url is not null).Select(s => new ChatLink(s.Title, s.Url!)).DistinctBy(l => l.Href).Take(2).ToList();
        if (links.Count == 0 && who.Role == AiRole.Student && navigator.Link(who, "Nav.MyChannels") is { } link) links.Add(link);
        return new(string.Join('\n', lines), links, view.WrittenByAi ? ChatKinds.ReportWritten : ChatKinds.Report);
    }
}
