using Orbit.Ai.Text;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Reports.Analysis.Smart;

/// <summary>
/// The AI reports of the platform admin. Their tables are ORBIT's own admin reports, so every figure is the one the reports page shows. This class only decides from the
/// words, or from the proposal of a model, which of them are asked for, about which school and which days.
/// </summary>
public static class SmartPlatform
{
    private const int Most = 6;

    // The order is the order of the tables. An English idea starts a word; an Arabic one may stand inside a longer word.
    private static readonly (string Key, string[] Words)[] Topics =
    [
        ("payments", List("payment|revenue|income|refund|invoice|transaction|مدفوعات|دفعات|دفع |إيراد|فواتير|فاتورة|استرداد|معاملات")),
        ("subscriptions", List("subscri|plans|paid |renewal|اشتراك|باقات|باقة|تجديد")),
        (AiUsage, List("ai |artificial intelligence|assistant|tutor|ذكاء الاصطناعي|الذكاء|المساعد الذكي")),
        ("platform-growth", List("growth|grow|grew|new |نمو|جديد")),
        ("school-requests", List("school request|registration request|pending school|awaiting|waiting|طلبات المدارس|طلبات تسجيل|طلبات التسجيل|قيد المراجعة|بانتظار")),
        ("schools", List("schools|each school|by school|مدارس")),
        ("accounts", List("account|user|حساب|مستخدم")),
        ("academic-activity", List("academic|activity|activities|engag|assignment|submission|lesson|homework|نشاط|تفاعل|واجب|تسليم|دروس|أكاديمي")),
        ("applications", List("applicant|application|متقدمين|متقدمون|طلبات التوظيف")),
        ("recruitment", List("recruit|vacanc|hiring|jobs|توظيف|شاغر|شواغر")),
        ("audit-log", List("audit|admin action|administrative|security log|تدقيق|سجل الإدارة|الإجراءات الإدارية"))
    ];
    public const string AiUsage = "ai-usage";
    private static readonly string[] Everything = ["schools", "accounts", "subscriptions", "payments", "academic-activity", AiUsage];
    private static readonly string[] Whole = List("comprehensive|overall|overview|full report|platform performance|platform summary|platform statistics|platform report|شامل|ملخص المنصة|أداء المنصة|إحصاءات المنصة|إحصائيات المنصة|تقرير عام");

    /// <summary>Every report a request can lead to. A model chooses from this list too.</summary>
    public static IEnumerable<string> Keys => Topics.Select(t => t.Key);

    /// <summary>The choices when a request does not say what to measure.</summary>
    private static readonly (string Key, string Ar, string En)[] Options =
    [
        ("schools", "المدارس", "Schools"), ("accounts", "المستخدمون والحسابات", "Users and accounts"), ("platform-growth", "نمو المنصة", "Platform growth"), ("subscriptions", "الاشتراكات", "Subscriptions"),
        ("payments", "المدفوعات", "Payments"), ("academic-activity", "النشاط الأكاديمي", "Academic activity"), (AiUsage, "استخدام الذكاء الاصطناعي", "AI usage")
    ];

    /// <summary>The words of the choices of the platform, in both languages.</summary>
    internal static IEnumerable<string> Words => Options.SelectMany(o => QuestionPrivacy.Words($"{o.Ar} {o.En}")).Concat(QuestionPrivacy.Words("service role plan status provider الخدمة خدمة الدور دور الباقة الحالة المزود"));

    private static SmartBlock Ready(string key) => new(SmartGroup.School, [], Library: key);

    private static string[] List(string words) => words.Split('|').Select(ArabicText.Normalize).ToArray();

    /// <summary>What an admin may choose from: the schools, which stand in the place of the subjects of a school report, and no academic year.</summary>
    public static SmartChoices Choices(ReportContext c, IReadOnlyList<ReportFilter> filters)
    {
        var today = ReportContext.LocalDate(c.UtcNow);
        var schools = filters.Where(f => f.Type == ReportFilterType.School).SelectMany(f => f.Options).Select(o => new SmartNamed(Guid.Parse(o.Value), o.Label, [o.Label])).ToList();
        // A month without a year is the latest one: in March, "November" is that of last year.
        return new SmartChoices(Guid.Empty, new DateOnly(today.Year, today.Month, 1).AddMonths(-11), today, today, c.SchoolName, [], [], [], schools, []) { Audience = ReportAudience.Admin };
    }

    /// <summary>The reports the words ask for. Empty when they name none.</summary>
    public static IReadOnlyList<string> Reports(string text)
    {
        var words = $" {string.Join(' ', QuestionPrivacy.Words(text))} ";
        bool Has(string[] ideas) => ideas.Any(idea => words.Contains(char.IsAscii(idea[0]) ? " " + idea : idea, StringComparison.Ordinal));
        if (Has(Whole)) return Everything;
        var keys = Topics.Where(t => Has(t.Words)).Select(t => t.Key).Take(Most).ToList();
        // The questions the report assistant already understands mean the same here.
        return keys.Count > 0 ? keys : ReportQuestions.Match(text, ReportAudience.Admin) is { } match ? [match.Key] : [];
    }

    /// <param name="earlier">The report the request changes. What it does not name stays.</param>
    public static SmartPlan Plan(SmartDraft draft, SmartReportRequest request, SmartChoices choices, SmartSpec? earlier)
    {
        var answers = request.Answers ?? [];
        if (draft.NeedsMetric && draft.Planned)
        {
            // The model read the request, and it does not say what to measure.
            if (answers.GetValueOrDefault("report") is not { } picked || !Keys.Contains(picked))
                return new(null, new("report", Say("ماذا تريد أن يقيس التقرير؟", "What should the report measure?"), Options.Select(o => new SmartOption(o.Key, Say(o.Ar, o.En))).ToList()));
            draft.Blocks = [Ready(picked)];
        }
        var blocks = !draft.Planned ? Reports(request.Text).Select(Ready).ToList() : draft.Comprehensive ? Everything.Select(Ready).ToList() : draft.Blocks.Where(b => b.Library is not null).Take(Most).ToList();
        if (draft.Subjects.Count > 1)
        {
            if (draft.Subjects.FirstOrDefault(id => id.ToString() == answers.GetValueOrDefault("school")) is var one && one == Guid.Empty)
                return new(null, new("school", Say("تقرير عن أي مدرسة؟", "Which school should the report be about?"), choices.Subjects.Where(s => draft.Subjects.Contains(s.Id)).Take(8).Select(s => new SmartOption(s.Id.ToString(), s.Label)).ToList()));
            draft.Subjects = [one];
        }
        var filters = new SmartReportRequest { From = request.From, To = request.To, Subject = request.School };
        var old = earlier is null ? null : earlier.Scope with { Subjects = earlier.Scope.School is { } kept ? [kept] : [] };
        var (scope, question) = old is null ? SmartReportPlanner.Scope(draft, filters, choices, answers) : (SmartReportPlanner.Changed(draft, old, choices), null);
        if (question is not null) return new(null, question);

        var changes = draft.HasScope || draft.Compare;
        var before = earlier?.Blocks.ToList() ?? [];
        // A model gives the whole report after the change; the words only name what is added.
        blocks = blocks.Count == 0 ? changes ? before : [] : draft.Adds ? [.. before, .. blocks.Where(b => before.All(old => old.Library != b.Library || old.View is not null || b.View is not null))] : blocks;
        blocks = SmartBlocks.Unique(blocks).Take(Most).ToList();
        if (blocks.Count == 0) return new(null, null, earlier is null
            ? Say("لم نجد في الطلب ما يمكن قياسه من بيانات المنصة. اذكر مثلًا المدارس أو المستخدمين أو الاشتراكات أو الإيرادات أو النشاط الأكاديمي أو استخدام الذكاء الاصطناعي.", "The request names nothing that the platform's data can measure. Name for example schools, users, subscriptions, revenue, academic activity or AI usage.")
            : Say("لم نفهم التعديل المطلوب. جرّب مثلًا: آخر 30 يومًا، أو قارن بالشهر السابق، أو أضف الاشتراكات.", "The change was not understood. Try for example: the last 30 days, compare with last month, or also show subscriptions."));

        var notes = new List<string>();
        if (draft.Read is { } read) notes.Add(read);
        if (draft.Unseen.Count > 0) notes.Add(SmartReportPlanner.Unseen(draft));
        if (draft.RulesOnly) notes.Add(SmartReportPlanner.ByRules);
        var compare = draft.Compare || earlier is { Compare: true };
        if (compare && scope.From is null)
        {
            scope = scope with { From = new DateOnly(choices.Today.Year, choices.Today.Month, 1), To = choices.Today };
            notes.Add(Say("لم تُذكر فترة، لذلك يغطي التقرير الشهر الحالي ويقارنه بالفترة السابقة له.", "No period was named, so the report covers the current month and compares it with the period before it."));
        }
        if (scope.From > scope.To) return new(null, null, Say("تاريخ البداية بعد تاريخ النهاية.", "The first date is after the last date."));
        if (scope.From > choices.Today) return new(null, null, Say("الفترة المطلوبة لم تبدأ بعد، فلا توجد بيانات عنها.", "The requested period has not started yet, so there is no data about it."));
        if (draft.SemesterAsked) notes.Add(Say("ليس للمنصة فصول دراسية. حدد تاريخين لاختيار فترة.", "The platform has no semesters. Set two dates to choose a period."));
        return new(new SmartSpec(blocks,
            new SmartScope { From = scope.From, To = scope.To, School = scope.Subjects is [var school, ..] ? school : null }, compare, blocks.All(b => b.View is null) && blocks.Select(b => b.Library).SequenceEqual(Everything))
            { Notes = notes, Audience = ReportAudience.Admin, Planned = draft.Planned, Missing = draft.Missing.Concat(!draft.Planned && draft.Unrecorded.Count > 0 && draft.Missing.Count == 0 ? [Say($"لا تسجل أوربت هذه البيانات: {string.Join("، ", draft.Unrecorded)}.", $"ORBIT does not record this data: {string.Join(", ", draft.Unrecorded)}.")] : []).ToList(), Against = compare && (draft.Against ?? earlier?.Against) is { } against && against.From <= against.To && against.To < scope.From ? against : null, Evidence = draft.Evidence });
    }
}
