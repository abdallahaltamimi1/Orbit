using System.Globalization;

namespace Orbit.Web.Reports.Analysis.Smart;

/// <summary>The days a report covers and the days it is compared with.</summary>
/// <param name="From">Null for a report about the platform without a first day: then everything since the beginning counts.</param>
/// <param name="Impossible">A comparison was asked for, but the period before has no data of this academic year.</param>
internal sealed record SmartPeriods(DateOnly? From, DateOnly To, (DateOnly From, DateOnly To)? Before = null, bool Impossible = false);

/// <summary>The figures of one part of the report, with the keys they have in ORBIT's own report. Id is empty for the measures of a school or teacher.</summary>
internal sealed record SmartPart(string Id, string Title, IReadOnlyList<ReportFact> Facts, int Rows);

/// <summary>How a figure changed. For a count Size is percent of the earlier value, for a rate it is percentage points. Size is null when the earlier value was zero.</summary>
internal sealed record SmartChange(string Part, ReportFact Fact, decimal Now, decimal Before, decimal? Size)
{
    public bool IsRate => Fact.Kind == ReportValueKind.Percent;
    /// <summary>With fewer than five a percentage says little: from 2 to 4 is "100% more".</summary>
    public bool Tiny => !IsRate && Before is > 0 and < 5;
    /// <summary>Orders the changes: a large relative change first, but less so when only a few records are behind it.</summary>
    public decimal Weight => Now == Before ? 0 : IsRate ? Math.Abs(Now - Before) / 25 : Math.Abs(Now - Before) / Math.Max(Before, 1) * Math.Min(1, Math.Max(Now, Before) / 10);

    public static SmartChange? Of(string part, ReportFact fact)
    {
        if (!ReportFigures.IsFigure(fact) || ReportFigures.Number(fact.Value) is not { } now || ReportFigures.Number(fact.Previous) is not { } before) return null;
        decimal? size = fact.Kind == ReportValueKind.Percent ? Math.Abs(now - before) : before == 0 ? null : Math.Round(Math.Abs(now - before) * 100 / Math.Abs(before), 1, MidpointRounding.AwayFromZero);
        return new(part, fact, now, before, size);
    }
}

/// <summary>
/// Writes the summary, the findings and the recommendations of every role by fixed rules, when no model may write or its text was refused. It says what a figure
/// means, which periods are compared and what changed most, and leaves the rest to the figures on the page. It names no cause: the records do not hold any.
/// </summary>
internal sealed class SmartStory(ReportContext c, SmartPeriods periods, IReadOnlyList<SmartPart> parts, IReadOnlyList<SmartCalculated> tables, IReadOnlyDictionary<string, (int Count, int Total)> shares, FollowUpOptions rule)
{
    private const int MostChanges = 3, MostFindings = 7;
    /// <summary>A fall is worth a second look from here on: a tenth, and at least five records before.</summary>
    private const decimal NoticeableFall = 10, EnoughRecords = 5;
    /// <summary>Two averages this many points apart are worth a look.</summary>
    private const decimal NoticeableGap = 10;


    /// <summary>Fewer of these is no reason to look for a problem.</summary>
    private static readonly string[] BetterLower = ["missing", "lateRate", "suspended", "failed", "cancelled", "pending", "averageDays", "seconds"];

    /// <summary>A model chose the tables, so the first one is the main answer and every column in it was asked for.</summary>
    public bool Planned { get; init; }
    /// <summary>The reader asks whether the data is enough to rely on.</summary>
    public bool Evidence { get; init; }
    /// <summary>How many records are behind each figure, by its key.</summary>
    public IReadOnlyDictionary<string, int> Records { get; init; } = new Dictionary<string, int>();

    private bool zeroExplained, smallExplained;
    private readonly List<SmartStatement> findings = [], attention = [], advice = [], later = [];

    // ---- Words ----------------------------------------------------------------------------------------------------------------------------------------------------

    private static readonly string[] MonthsAr = ["كانون الثاني", "شباط", "آذار", "نيسان", "أيار", "حزيران", "تموز", "آب", "أيلول", "تشرين الأول", "تشرين الثاني", "كانون الأول"];

    /// <summary>"1 to 28 December 2026". What both days share is said once.</summary>
    public static string Days(ReportContext c, DateOnly from, DateOnly to)
    {
        string Month(DateOnly d) => c.Arabic ? MonthsAr[d.Month - 1] : d.ToString("MMMM", CultureInfo.InvariantCulture);
        var end = $"{to.Day} {Month(to)} {to.Year}";
        if (from == to) return end;
        var start = from.Year != to.Year ? $"{from.Day} {Month(from)} {from.Year}" : from.Month != to.Month ? $"{from.Day} {Month(from)}" : $"{from.Day}";
        return c.T($"{start} إلى {end}", $"{start} to {end}");
    }

    private string T(string arabic, string english) => c.T(arabic, english);
    private string Role(string school, string teacher, string admin) => c.Platform ? admin : c.Teacher is not null ? teacher : school;
    private static string Number(decimal n) => n.ToString("0.##", CultureInfo.InvariantCulture);
    private static string Text(ReportFact f) => ReportExport.Text(f.Value, f.Kind);
    /// <summary>English counts one thing differently from several. Arabic sentences are written so that the number needs no agreement.</summary>
    private static string Many(decimal n, string one, string many) => $"{Number(n)} {(n == 1 ? one : many)}";
    private static string Was(decimal n) => n == 1 ? "was" : "were";
    private static string First(string text) => char.ToUpperInvariant(text[0]) + text[1..];
    private string List(IReadOnlyList<string> items) => c.Arabic ? string.Join(" و", items) : items.Count < 2 ? string.Concat(items) : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}";

    /// <summary>What a figure counts, as it stands inside a sentence. An unknown figure keeps its label in quotation marks.</summary>
    private string Noun(string part, ReportFact f)
    {
        var (ar, en) = $"{part}:{f.Key}" switch
        {
            ":students" => ("عدد الطلبة", "the number of students"),
            ":rate" => ("نسبة تسليم الواجبات", "the submission rate"),
            ":missing" => ("عدد التسليمات الناقصة", "the number of missing submissions"),
            ":lateRate" => ("نسبة التسليم المتأخر", "the share of late submissions"),
            ":evaluation" => ("متوسط تقييم الواجبات", "the average assignment evaluation"),
            ":activities" => ("عدد أنشطة الطلبة المسجلة", "the number of recorded student activities"),
            ":activeRate" => ("نسبة الطلبة النشطين", "the share of active students"),
            ":content" => ("عدد المواد التعليمية المنشورة", "the number of published learning items"),
            ":assignments" or "schools:assignments" or "academic-activity:assignments" => ("عدد الواجبات المنشورة", "the number of published assignments"),
            ":completion" => ("نسبة اكتمال نتائج التقييمات", "the share of recorded assessment results"),
            ":average" => ("متوسط نتائج التقييمات المدرسية", "the average assessment result"),
            "schools:submissions" or "academic-activity:submissions" => ("عدد تسليمات الطلبة", "the number of student submissions"),
            "schools:plans" or "academic-activity:plans" => ("عدد خطط الدروس", "the number of lesson plans"),
            "schools:lessons" or "academic-activity:lessons" => ("عدد الدروس المشتركة", "the number of shared lessons"),
            "schools:posts" or "academic-activity:posts" => ("عدد المنشورات", "the number of posts"),
            "schools:comments" or "academic-activity:comments" => ("عدد التعليقات", "the number of comments"),
            "schools:presentations" or "academic-activity:presentations" => ("عدد العروض المرفوعة", "the number of uploaded presentations"),
            "accounts:accounts" or "platform-growth:accounts" => ("عدد الحسابات الجديدة", "the number of new accounts"),
            "accounts:student" or "platform-growth:students" => ("عدد حسابات الطلبة الجديدة", "the number of new student accounts"),
            "accounts:teacher" or "platform-growth:teachers" => ("عدد حسابات المعلمين الجديدة", "the number of new teacher accounts"),
            "accounts:school" => ("عدد حسابات إدارات المدارس الجديدة", "the number of new school manager accounts"),
            "accounts:admin" => ("عدد حسابات إدارة المنصة الجديدة", "the number of new platform admin accounts"),
            "platform-growth:schools" => ("عدد المدارس الجديدة", "the number of new schools"),
            "platform-growth:activeStudents" => ("عدد الطلبة النشطين", "the number of active students"),
            "platform-growth:activeTeachers" => ("عدد المعلمين النشطين", "the number of active teachers"),
            "school-requests:requests" => ("عدد طلبات تسجيل المدارس", "the number of school registration requests"),
            "school-requests:averageDays" => ("متوسط أيام انتظار القرار", "the average number of days until a decision"),
            "payments:payments" => ("عدد معاملات الدفع", "the number of payment transactions"),
            "payments:succeeded" => ("عدد المعاملات الناجحة", "the number of successful transactions"),
            "payments:failed" => ("عدد المعاملات الفاشلة", "the number of failed transactions"),
            "audit-log:events" => ("عدد الإجراءات الإدارية", "the number of administrative actions"),
            "ai-usage:requests" => ("عدد طلبات الذكاء الاصطناعي", "the number of AI requests"),
            "ai-usage:people" => ("عدد مستخدمي الذكاء الاصطناعي", "the number of people using AI"),
            "ai-usage:rate" => ("نسبة طلبات الذكاء الاصطناعي المجابة", "the share of answered AI requests"),
            "ai-usage:seconds" => ("متوسط زمن رد الذكاء الاصطناعي بالثواني", "the average AI response time in seconds"),
            "ai-usage:roleStudent" => ("عدد طلبات الطلبة للذكاء الاصطناعي", "the number of AI requests by students"),
            "ai-usage:roleTeacher" => ("عدد طلبات المعلمين للذكاء الاصطناعي", "the number of AI requests by teachers"),
            "ai-usage:roleSchoolAdmin" => ("عدد طلبات إدارات المدارس للذكاء الاصطناعي", "the number of AI requests by school managers"),
            _ => ($"مؤشر «{f.Label}»", $"the figure “{f.Label}”")
        };
        return c.T(ar, en);
    }

    // ---- The whole text -----------------------------------------------------------------------------------------------------------------------------------------------

    public SmartNarrative Write(SmartWriting state, string message)
    {
        var changes = parts.SelectMany(p => p.Facts.Where(f => Told(p, f)).Select(f => SmartChange.Of(p.Id, f))).OfType<SmartChange>().ToList();
        // The same count can stand in two reports of the platform, for example the assignments. Missing submissions grow with the work that is due, so the rate says it better.
        var rated = changes.Any(x => x.Part == "" && x.Fact.Key == "rate");
        var notable = changes.Where(x => x.Weight > 0 && !(rated && x.Part == "" && x.Fact.Key == "missing")).OrderByDescending(x => x.Weight).DistinctBy(x => Noun(x.Part, x.Fact)).ToList();
        var told = parts.SelectMany(p => Overview(p).Select(text => new SmartStatement(text, [Source(p)]))).ToList();

        var summary = new List<string> { Opening() };
        // What was asked for first is answered first, also when the answer is that there is no data yet.
        var open = Planned ? Unanswered() : null;
        if (open is not null) summary.Add(open);
        summary.AddRange(told.Take(c.Platform ? 2 : 1).Select(t => t.Text));
        if (told.Count == 0 && open is null) summary.Add(T("لا توجد في هذه الفترة سجلات تكفي لحساب ما طُلب. هذا يعني غياب البيانات ولا يعني صفرًا.", "This period has too few records to calculate what was asked for. That means missing data, not zero."));
        var top = notable.FirstOrDefault();
        if (top is not null) summary.Add(T("مقارنة بالفترة السابقة، ", "Compared with the previous period, ") + Sentence(top));
        else if (changes.Count > 0) summary.Add(T("لم تتغير الأرقام المقارنة عن الفترة السابقة.", "The compared figures did not change from the previous period."));
        else if (periods.Before is not null && told.Count > 0) summary.Add(T("لا توجد في الفترة السابقة بيانات تصلح للمقارنة، لذلك لا يمكن تحديد ارتفاع أو انخفاض.", "The previous period has no data to compare with, so no rise or fall can be stated."));
        if (periods.Impossible) summary.Add(T("لا يمكن إجراء مقارنة، لأن الفترة السابقة تبدأ قبل بداية السنة الدراسية.", "A comparison is not possible, because the previous period begins before the academic year does."));

        if (Evidence) Enough();
        findings.AddRange(notable.Skip(1).Take(MostChanges).Select(x => new SmartStatement(First(Sentence(x)), [Both(x)])));
        Standouts();
        findings.AddRange(told.Skip(c.Platform ? 2 : 1));
        Missing();
        foreach (var fall in notable.Where(x => x.Now < x.Before && x.Size >= NoticeableFall && (x.IsRate || x.Before >= EnoughRecords) && !BetterLower.Contains(x.Fact.Key)
            // The advice to look at the sections is no help below a table of the sections.
            && !(x.Part == "" && tables.Any(t => t.Block.Group == SmartGroup.Section))).Take(1)) Fell(fall);
        foreach (var part in parts) Watch(part);
        if (advice.Count == 0) Largest();
        advice.AddRange(later);
        if (advice.Count == 0) advice.Add(new(told.Count == 0
            ? T("اختر فترة أطول أو نطاقًا أوسع، وتأكد من أن السجلات المطلوبة أُدخلت في أوربت.", "Choose a longer period or a wider scope, and check that the records in question were entered in ORBIT.")
            : periods.Before is null
            ? T("اطلب مقارنة مع الفترة السابقة لمعرفة ما إذا كانت هذه الأرقام ترتفع أو تنخفض.", "Ask for a comparison with the previous period to see whether these figures are rising or falling.")
            : T("لا يظهر في هذه الأرقام ما يستدعي إجراءً محددًا. أعد التقرير في الفترة القادمة لمتابعة التغير.", "These figures point to no specific action. Repeat the report next period to follow the change."), []));
        // A short report may have everything in the summary already; then the first statement is also its finding.
        if (findings.Count == 0) findings.AddRange(told.Take(1));
        return new SmartNarrative(state, message, string.Join(" ", summary), findings.DistinctBy(f => f.Text).Take(MostFindings).ToList(), [], attention.Take(4).ToList(), advice.DistinctBy(a => a.Text).Take(4).ToList());
    }

    /// <summary>Says that the main figure cannot be calculated, when no row and no total has it.</summary>
    private string? Unanswered()
    {
        if (tables.Count == 0 || tables[0] is not { Block.Library: null } main || main.Table.Measure is not { } key || main.All.Any(r => r.Values.GetValueOrDefault(key) is not null)) return null;
        var fact = parts.SelectMany(p => p.Facts).FirstOrDefault(f => f.Key == key);
        return fact is null || fact.Value is not null ? null : T($"لا يمكن بعد حساب {Noun("", fact)}، لأن السجلات اللازمة غير متوفرة. هذا لا يعني أن القيمة صفر.", $"{First(Noun("", fact))} cannot be calculated yet, because there are no records for it. That does not mean zero.");
    }

    /// <summary>Answers "is there enough evidence?" with the number of records behind each figure that was asked for. It is a count and no statistical test, and the text says so.</summary>
    private void Enough()
    {
        var asked = tables.SelectMany(t => t.Block.Metrics.Select(m => SmartMetrics.Of(m).Key)).ToHashSet();
        var figures = parts.SelectMany(p => p.Facts.Where(f => Records.ContainsKey(f.Key) && (p.Id.Length > 0 || asked.Contains(f.Key))).Select(f => (Noun: Noun(p.Id, f), N: Records[f.Key]))).DistinctBy(x => x.Noun).ToList();
        foreach (var (noun, n) in figures.Take(3))
            findings.Add(new(n == 0 ? T($"لا توجد أدلة تكفي للاعتماد على {noun}: لا يوجد أي سجل خلفه.", $"There is not enough evidence to rely on {noun}: no record is behind it.")
                : n < SmartReportCalculator.SmallSample ? T($"الأدلة قليلة للاعتماد على {noun}: عدد السجلات {n} فقط، وأوربت تعد ما دون {SmartReportCalculator.SmallSample} عينة صغيرة.", $"There is little evidence to rely on {noun}: only {Many(n, "record is", "records are")} behind it, and ORBIT treats fewer than {SmartReportCalculator.SmallSample} as a small sample.")
                : T($"عدد السجلات خلف {noun} هو {n}. هذا يكفي لوصف هذه الفترة، ولا يثبت سببًا أو اتجاهًا.", $"{First(noun)} rests on {n} records. That is enough to describe this period, and it proves no cause or trend."), []));
    }

    private string Source(SmartPart p) => p.Title.Length > 0 ? p.Title : T("المؤشرات المحسوبة في هذا التقرير", "The calculated figures of this report");
    private static string Both(SmartChange x) => $"{x.Fact.Label}: {ReportExport.Text(x.Fact.Previous, x.Fact.Kind)} ← {ReportExport.Text(x.Fact.Value, x.Fact.Kind)}";
    /// <summary>The parts of "activities" and the size of the group explain other figures and are not told on their own.</summary>
    private static bool Told(SmartPart p, ReportFact f) => p.Id.Length > 0 || f.Key is not ("students" or "submissions" or "comments");

    private string Opening() => periods switch
    {
        { From: null } => T($"يغطي هذا التقرير كل ما سُجّل حتى {Days(c, periods.To, periods.To)}.", $"This report covers everything recorded up to {Days(c, periods.To, periods.To)}."),
        { Before: { } b } => T($"يغطي هذا التقرير الفترة {Span(periods.From.Value, periods.To)}، ويقارنها بالفترة {Span(b.From, b.To)}.", $"This report covers {Span(periods.From.Value, periods.To)} and compares it with {Span(b.From, b.To)}."),
        _ => T($"يغطي هذا التقرير الفترة {Span(periods.From.Value, periods.To)}.", $"This report covers {Span(periods.From.Value, periods.To)}.")
    };
    private string Span(DateOnly from, DateOnly to) => from == to ? T("يوم ", "") + Days(c, from, to) : T("من ", "") + Days(c, from, to);

    /// <summary>One change as a sentence without a cause: what, from where to where, and by how much.</summary>
    private string Sentence(SmartChange x)
    {
        var noun = Noun(x.Part, x.Fact);
        var (now, before) = (ReportExport.Text(x.Fact.Value, x.Fact.Kind), ReportExport.Text(x.Fact.Previous, x.Fact.Kind));
        var female = noun.StartsWith("نسبة", StringComparison.Ordinal);
        var up = x.Now > x.Before;
        var verb = up ? female ? "ارتفعت" : "ارتفع" : female ? "انخفضت" : "انخفض";
        if (x.Size is not { } size)
        {
            // Said once in a text, not at every figure that began at zero.
            var why = zeroExplained ? "" : T(" لا تُحسب نسبة مئوية للتغير لأن القيمة السابقة صفر.", " A percentage change cannot be calculated from zero.");
            zeroExplained = true;
            return T($"{verb} {noun} من صفر إلى {now}.", $"{noun} rose from zero to {now}.") + why;
        }
        if (x.IsRate) return T($"{verb} {noun} من {before} إلى {now}، أي بفارق {Number(size)} نقطة مئوية.", $"{noun} {(up ? "rose" : "fell")} from {before} to {now}, a difference of {Many(size, "percentage point", "percentage points")}.");
        var care = x.Tiny ? T(" العدد السابق صغير، لذلك لا تدل النسبة على الكثير.", " The earlier number is small, so the percentage says little.") : "";
        return T($"{verb} {noun} من {before} إلى {now}، أي بنسبة {Number(size)}%.", $"{noun} {(up ? "rose" : "fell")} from {before} to {now}, {(up ? "an increase" : "a decrease")} of {Number(size)}%.") + care;
    }

    // ---- What the figures mean -----------------------------------------------------------------------------------------------------------------------------------------

    private IEnumerable<string> Overview(SmartPart p)
    {
        ReportFact? Fact(string key) => p.Facts.FirstOrDefault(f => f.Key == key && f.Value is not null);
        decimal N(string key) => Fact(key) is { } f ? ReportFigures.Number(f.Value) ?? 0 : 0;
        // What the first table is about is said first.
        var main = Planned && tables.Count > 0 && tables[0].Block.Library is null ? tables[0].Table.Measure : null;
        return p.Id == "" ? p.Facts.Where(f => Told(p, f) && f.Value is not null).OrderBy(f => f.Key != main).Select(f => Meaning(f, N)) : Platform(p, Fact, N).Where(s => s.Length > 0).Take(1);
    }

    /// <summary>A measure of a school or of a teacher's classes, said in the words of its definition.</summary>
    private string Meaning(ReportFact f, Func<string, decimal> other)
    {
        var (value, n) = (Text(f), ReportFigures.Number(f.Value)!.Value);
        var (count, total) = shares.GetValueOrDefault(f.Key);
        return f.Key switch
        {
            "rate" => T($"سلّم الطلبة {count} من أصل {total} من التسليمات التي انتهى موعدها، أي أن نسبة التسليم بلغت {value}.", $"Students handed in {count} of the {Many(total, "submission", "submissions")} that {Was(total)} due, a submission rate of {value}."),
            "missing" => n == 0 ? T("لا توجد تسليمات ناقصة بين الواجبات التي انتهى موعدها.", "No submission is missing among the assignments whose deadline has passed.")
                : T($"بلغ عدد التسليمات المطلوبة التي لم تصل بعد انتهاء موعدها {value}.", $"{Many(n, "required submission", "required submissions")} did not arrive by the deadline."),
            "lateRate" => count == 0 ? T("وصلت كل التسليمات المستلمة في موعدها.", "Every submission received arrived on time.")
                : T($"وصل {count} من أصل {total} من التسليمات المستلمة بعد الموعد، أي بنسبة {value}.", $"{count} of the {Many(total, "submission", "submissions")} received arrived after the deadline ({value})."),
            "evaluation" => T($"بلغ متوسط تقييمات الواجبات التي نُشرت للطلبة {value}. وهو ليس علامة رسمية.", $"The assignment evaluations released to students average {value}. This is not an official grade."),
            "activities" => n == 0 ? T("لم يُسجل للطلبة أي تسليم أو تعليق.", "No submission or comment by students was recorded.")
                : T($"بلغ عدد أنشطة الطلبة المسجلة {value}: {Number(other("submissions"))} من تسليمات الواجبات و{Number(other("comments"))} من تعليقات القنوات.", $"Students recorded {Many(n, "activity", "activities")}: {Many(other("submissions"), "assignment submission", "assignment submissions")} and {Many(other("comments"), "channel comment", "channel comments")}."),
            "activeRate" => T($"نشط {count} من أصل {total} من الطلبة مرة واحدة على الأقل، أي بنسبة {value}.", $"{count} of {Many(total, "student", "students")} {Was(count)} active at least once ({value})."),
            "content" => T($"بلغ عدد المواد التعليمية المنشورة {value}، وتشمل الواجبات والخطط والدروس والمنشورات.", $"{Many(n, "learning item", "learning items")} {Was(n)} published, counting assignments, lesson plans, lessons and posts."),
            "assignments" => T($"بلغ عدد الواجبات المنشورة {value}.", $"{Many(n, "assignment", "assignments")} {Was(n)} published."),
            "completion" => T($"سُجلت {count} من أصل {total} من نتائج التقييمات المتوقعة، أي بنسبة {value}.", $"{count} of {Many(total, "expected assessment result", "expected assessment results")} {Was(count)} recorded ({value})."),
            "average" => T($"بلغ متوسط العلامات المسجلة في التقييمات المدرسية المنشورة {value}.", $"The marks recorded in published school assessments average {value}."),
            _ => T($"بلغ {Noun("", f)} {value}.", $"{First(Noun("", f))} is {value}.")
        };
    }

    /// <summary>One of ORBIT's own reports in one or two sentences. Parts that are zero are left out, and a whole of zero is said as such.</summary>
    private IEnumerable<string> Platform(SmartPart p, Func<string, ReportFact?> fact, Func<string, decimal> n)
    {
        var dated = periods.From is not null;
        // "of these, 82 students, 45 teachers": only what is there.
        string Of(params (string Key, string Ar, string One, string Many)[] kinds) => List(kinds.Where(k => n(k.Key) > 0).OrderByDescending(k => n(k.Key)).Take(4).Select(k => T($"{Number(n(k.Key))} {k.Ar}", Many(n(k.Key), k.One, k.Many))).ToList());
        string States(params string[] not) => List(p.Facts.Where(f => !not.Contains(f.Key) && f.Kind == ReportValueKind.Number && ReportFigures.IsFigure(f) && ReportFigures.Number(f.Value) > 0).OrderByDescending(f => ReportFigures.Number(f.Value)).Take(3)
            .Select(f => T($"{Text(f)} ضمن «{f.Label}»", $"{Text(f)} under “{f.Label}”")).ToList());
        string Then(string text, string ar, string en) => text.Length == 0 ? "" : T(ar + text, en + text);
        (string, string, string, string)[] work = [("submissions", "من تسليمات الطلبة", "student submission", "student submissions"), ("assignments", "من الواجبات المنشورة", "published assignment", "published assignments"), ("plans", "من خطط الدروس", "lesson plan", "lesson plans"),
            ("lessons", "من الدروس المشتركة", "shared lesson", "shared lessons"), ("posts", "من المنشورات", "post", "posts"), ("comments", "من التعليقات", "comment", "comments"), ("presentations", "من العروض المرفوعة", "uploaded presentation", "uploaded presentations")];
        var total = p.Facts.Count == 0 ? 0 : ReportFigures.IsFigure(p.Facts[0]) ? ReportFigures.Number(p.Facts[0].Value) ?? 0 : 0;
        switch (p.Id)
        {
            case "schools":
                yield return total == 0 ? T("لا توجد مدارس مسجلة ضمن هذا النطاق.", "No school is registered in this scope.")
                    : T($"يبلغ عدد المدارس المسجلة الآن {Number(total)}، منها {Number(n("approved"))} مقبولة، وتضم {Number(n("students"))} من الطلبة الملتحقين و{Number(n("teachers"))} من المعلمين النشطين.",
                        $"{Many(total, "school is", "schools are")} registered now, {Number(n("approved"))} of them approved, with {Many(n("students"), "enrolled student", "enrolled students")} and {Many(n("teachers"), "active teacher", "active teachers")}.");
                break;
            case "accounts":
                var roles = Of(("student", "للطلبة", "for a student", "for students"), ("teacher", "للمعلمين", "for a teacher", "for teachers"), ("school", "لإدارات المدارس", "for a school manager", "for school managers"), ("admin", "لإدارة المنصة", "for a platform admin", "for platform admins"));
                yield return total == 0 ? T(dated ? "لم تُنشأ أي حسابات جديدة في هذه الفترة." : "لا توجد حسابات ضمن هذا النطاق.", dated ? "No new account was created in this period." : "There is no account in this scope.")
                    : dated ? T($"بلغ عدد الحسابات الجديدة {Number(total)}", $"{Many(total, "new account", "new accounts")} {Was(total)} created") + Then(roles, "، منها ", ": ") + "." : T($"يبلغ عدد الحسابات على المنصة {Number(total)}", $"The platform has {Many(total, "account", "accounts")}") + Then(roles, "، منها ", ": ") + ".";
                break;
            case "platform-growth":
                yield return T($"بلغ عدد الحسابات الجديدة {Number(n("accounts"))} وعدد المدارس الجديدة {Number(n("schools"))}. وكان عدد الطلبة النشطين {Number(n("activeStudents"))} وعدد المعلمين النشطين {Number(n("activeTeachers"))}.",
                    $"{Many(n("accounts"), "new account", "new accounts")} and {Many(n("schools"), "new school", "new schools")} were added. {Many(n("activeStudents"), "student", "students")} and {Many(n("activeTeachers"), "teacher", "teachers")} were active.");
                break;
            case "subscriptions":
                yield return total == 0 ? T("لا يوجد مشتركون ضمن هذا النطاق.", "There is no subscriber in this scope.")
                    : n("paid") == 0 ? T($"يبلغ عدد المشتركين الآن {Number(total)}، ولا يستخدم أي منهم باقة مدفوعة.", $"There {(total == 1 ? "is" : "are")} {Many(total, "subscriber", "subscribers")} now, and none of them has a paid plan.")
                    : T($"يبلغ عدد المشتركين الآن {Number(total)}، منهم {Number(n("paid"))} بباقة مدفوعة ({Share(n("paid"), total)}).", $"There {(total == 1 ? "is" : "are")} {Many(total, "subscriber", "subscribers")} now, {Number(n("paid"))} of them with a paid plan ({Share(n("paid"), total)}).");
                break;
            case "payments":
                var live = p.Facts.Any(f => f.Key == "revenue" && f.Value is null) ? T("لا يمكن عرض إيرادات حقيقية، لأن المنصة غير مرتبطة بعد بمزود دفع حقيقي. ", "Real revenue cannot be shown, because the platform has no live payment provider yet. ") : "";
                string Net(string prefix, string ar, string en) => string.Concat(p.Facts.Where(f => f.Key.StartsWith(prefix, StringComparison.Ordinal) && f.Value is not null).Select(f => T($" {ar} {Text(f)} {f.Key[prefix.Length..]}.", $" {en} {Text(f)} {f.Key[prefix.Length..]}.")));
                yield return live + (n("payments") == 0 ? T("لم تُسجل أي معاملات دفع.", "No payment transaction was recorded.")
                    : T($"بلغ عدد معاملات الدفع {Number(n("payments"))}، نجح منها {Number(n("succeeded"))}.", $"{Many(n("payments"), "payment transaction", "payment transactions")} {Was(n("payments"))} recorded, {Number(n("succeeded"))} of them successful."))
                    + Net("net-", "بلغ صافي الإيرادات بعد الاسترداد", "Net revenue after refunds came to") + Net("testNet-", "بلغ صافي المدفوعات التجريبية", "Test payments, which are not revenue, came to a net");
                break;
            case "academic-activity":
                var most = Of(work);
                yield return most.Length == 0 ? T("لم يُسجل أي نشاط أكاديمي.", "No academic activity was recorded.") : T($"سجّلت المنصة {most}.", $"The platform recorded {most}.");
                break;
            case AiUsageKey:
                yield return n("requests") == 0 ? T("لم تُسجل أي طلبات للذكاء الاصطناعي.", "No AI request was recorded.")
                    : T($"بلغ عدد طلبات الذكاء الاصطناعي {Number(n("requests"))}، أرسلها {Number(n("people"))} من المستخدمين، وحصل {Number(n("rate"))}% منها على إجابة.", $"{Many(n("people"), "person", "people")} made {Many(n("requests"), "AI request", "AI requests")}, and {Number(n("rate"))}% of them were answered.");
                break;
            case "school-requests":
                yield return total == 0 ? T("لم تصل أي طلبات لتسجيل مدارس.", "No school registration request was received.") : T($"بلغ عدد طلبات تسجيل المدارس {Number(total)}", $"{Many(total, "school registration request", "school registration requests")} {Was(total)} received") + Then(States("requests", "averageDays"), "، منها ", ", ") + "."
                    + (fact("averageDays") is { } days ? T($" واستغرق القرار {Text(days)} من الأيام في المتوسط.", $" A decision took {Many(ReportFigures.Number(days.Value) ?? 0, "day", "days")} on average.") : "");
                break;
            default:
                // Any other report of ORBIT: how much it lists, and its first figures by name.
                var named = States();
                yield return p.Rows == 0 ? T($"لا توجد سجلات في تقرير «{p.Title}» ضمن هذا النطاق.", $"The report “{p.Title}” has no records in this scope.")
                    : T($"يضم تقرير «{p.Title}» عدد {p.Rows} من السجلات", $"The report “{p.Title}” lists {Many(p.Rows, "record", "records")}") + Then(named, "، منها ", ". Its largest figures are ") + ".";
                break;
        }
    }
    private const string AiUsageKey = SmartPlatform.AiUsage;
    private static string Share(decimal part, decimal total) => $"{Number(Math.Round(part * 100 / total, 1, MidpointRounding.AwayFromZero))}%";

    // ---- What stands out ---------------------------------------------------------------------------------------------------------------------------------------------

    private void Standouts()
    {
        foreach (var (block, table, all, _) in tables.Where(t => (t.Block.Library is null || t.Block.View?.By is not null) && t.Table.Measure is not null))
        {
            var (kindsAr, kindsEn) = block.View is null ? SmartMetrics.GroupNames(block.Group) : ("الصفوف", "rows");
            var column = table.Columns.First(x => x.Key == table.Measure);
            var measure = c.Arabic ? column.Label : column.Kind == ReportValueKind.Percent ? char.ToLowerInvariant(column.Label[0]) + column.Label[1..] : $"figure for “{column.Label}”";
            var ranked = all.Where(r => r.Values[column.Key] is not null).OrderByDescending(r => ReportFigures.Number(r.Values[column.Key])).ToList();
            decimal Value(ReportRow r) => ReportFigures.Number(r.Values[column.Key])!.Value;
            string Name(ReportRow r) => block.Group == SmartGroup.Assignment && block.View is null ? Quoted(c, $"{r.Values["name"]}") : $"{r.Values["name"]}";
            string Row(ReportRow r) => $"{Name(r)} ({Exact(r, column)})";
            if (block.Only != SmartOnly.All) { Listed(block.Only, table); continue; }
            if (block.Limit is not null) { Met(block, table, all, Row); continue; }
            if (block.Share) Parts(table, all, Name);
            var time = Dated(block);
            // People are never named for having the least or nothing at all.
            var people = block.Group is SmartGroup.Student or SmartGroup.Teacher || table.Columns[0].Kind == ReportValueKind.Person;
            var before = findings.Count;
            var aside = "";
            if (!time && !people && !Compared(block, table, all, ranked, column, measure, kindsAr, kindsEn, Name, out aside)) { Low(block, table, ranked, column, Row); Few(ranked, column, before); continue; }
            if (ranked.Count < 2 || Value(ranked[0]) == Value(ranked[^1])) continue;
            // Several rows can share the first or the last place. All are named, or it is said how many they are.
            string Place(decimal value) => ranked.Where(r => Value(r) == value).ToList() is var same && same.Count <= 3 ? List(same.Select(Name).ToList()) : T($"{same.Count} من {kindsAr}", $"{same.Count} {kindsEn}");
            string Shown(ReportRow r) => ReportExport.Text(r.Values[column.Key], column.Kind);
            // The last month may still be running, and nobody is held up as the lowest student: there only the highest is named.
            findings.Add(new(block.Group is SmartGroup.Month or SmartGroup.Week or SmartGroup.Student or SmartGroup.Teacher || table.Columns[0].Kind == ReportValueKind.Person
                ? T($"سُجلت أعلى قيمة في «{measure}» لدى {Place(Value(ranked[0]))} ({Shown(ranked[0])}).", $"The highest {measure} is {Shown(ranked[0])}, for {Place(Value(ranked[0]))}.")
                : T($"سُجلت أعلى قيمة في «{measure}» لدى {Place(Value(ranked[0]))} ({Shown(ranked[0])})، وأدنى قيمة لدى {Place(Value(ranked[^1]))} ({Shown(ranked[^1])}).", $"The highest {measure} is {Shown(ranked[0])}, for {Place(Value(ranked[0]))}, and the lowest is {Shown(ranked[^1])}, for {Place(Value(ranked[^1]))}."), [table.Title]));
            // A ranking is about more than its two ends.
            if (Planned && !people && !time && block.Order == SmartOrder.Highest && ranked.Count > 3 && !block.Share)
                findings.Add(new(T($"أول ثلاثة في الترتيب: {List(ranked.Take(3).Select(Row).ToList())}.", $"The first three of the ranking: {List(ranked.Take(3).Select(Row).ToList())}."), [table.Title]));
            if (aside.Length > 0) findings.Add(new(aside, [table.Title]));
            Low(block, table, ranked, column, Row);
            Few(ranked, column, before);
        }
        // The main figure of every table comes first, then the further ones.
        if (Planned)
            foreach (var (block, table, all, _) in tables.Where(t => (t.Block.Library is null || t.Block.View?.By is not null) && t.Table.Measure is not null && t.Block.Only == SmartOnly.All && t.Block.Limit is null))
                Others(block, table, all, table.Columns.First(x => x.Key == table.Measure), r => block.Group == SmartGroup.Assignment && block.View is null ? Quoted(c, $"{r.Values["name"]}") : $"{r.Values["name"]}");
    }

    private bool People(SmartBlock block, SmartTable table) => block.Group is SmartGroup.Student or SmartGroup.Teacher && block.View is null || table.Columns[0].Kind == ReportValueKind.Person;

    /// <summary>The rows that meet a condition of the request, such as "without any submission". No row is an answer as well.</summary>
    private void Met(SmartBlock block, SmartTable table, IReadOnlyList<ReportRow> all, Func<ReportRow, string> row)
    {
        if (all.Count == 0) { findings.Add(new(T($"لا يوجد أي صف يحقق شرط «{table.Title}».", $"Nothing meets the condition of “{table.Title}”."), [table.Title])); return; }
        // People are counted here and named only in the table.
        var names = People(block, table) || all.Count > 5 ? "" : List(all.Select(row).ToList());
        findings.Add(new(T($"عدد ما يحقق شرط «{table.Title}»: {all.Count}", $"{Many(all.Count, "row meets", "rows meet")} the condition of “{table.Title}”") + (names.Length > 0 ? $": {names}." : "."), [table.Title]));
        if (block.Group == SmartGroup.Assignment && block.View is null && table.Measure == "rate") Low(block, table, all.Where(r => r.Values["rate"] is not null).OrderByDescending(r => ReportFigures.Number(r.Values["rate"])).ToList(), table.Columns.First(x => x.Key == "rate"), row);
    }

    /// <summary>The share each row has of the total, with the two numbers behind it.</summary>
    private void Parts(SmartTable table, IReadOnlyList<ReportRow> all, Func<ReportRow, string> name)
    {
        var some = all.Where(r => r.Values.GetValueOrDefault(SmartReportCalculator.Share) is not null).OrderByDescending(r => ReportFigures.Number(r.Values[SmartReportCalculator.Share])).ToList();
        if (some.Count == 0) return;
        string Of(ReportRow r) => ReportFigures.Number(r.Values[SmartReportCalculator.Share + "Count"]) is { } n && ReportFigures.Number(r.Values[SmartReportCalculator.Share + "Total"]) is { } sum
            ? T($"{name(r)} {Share(n, sum)} ({Number(n)} من {Number(sum)})", $"{name(r)} {Share(n, sum)} ({Number(n)} of {Number(sum)})") : name(r);
        findings.Add(new(T($"النصيب من المجموع: {List(some.Take(5).Select(Of).ToList())}{(some.Count > 5 ? "، والباقي في الجدول" : "")}.", $"Share of the total: {List(some.Take(5).Select(Of).ToList())}{(some.Count > 5 ? ", with the others in the table" : "")}."), [table.Title]));
    }

    /// <summary>The further figures of a table. Each of them was asked for, so each gets its own answer: the highest and the lowest row, or why there is none.</summary>
    private void Others(SmartBlock block, SmartTable table, IReadOnlyList<ReportRow> all, ReportColumn main, Func<ReportRow, string> name)
    {
        var keys = block.View is null ? block.Metrics.Select(m => SmartMetrics.Of(m).Key).ToList() : table.Columns.Where(x => x.Key.Contains("-also", StringComparison.Ordinal)).Select(x => x.Key).ToList();
        foreach (var column in table.Columns.Where(x => x.Key != main.Key && keys.Contains(x.Key)))
        {
            var label = Quoted(c, column.Label);
            var some = all.Where(r => r.Values.GetValueOrDefault(column.Key) is not null).OrderByDescending(r => ReportFigures.Number(r.Values[column.Key])).ToList();
            if (some.Count == 0)
            {
                var why = all.Count <= 5 && all.All(r => r.Values.GetValueOrDefault(SmartReportCalculator.Why + column.Key) is string) ? ": " + string.Join(T("؛ ", "; "), all.Select(r => $"{name(r)}: {r.Values[SmartReportCalculator.Why + column.Key]}")) : "";
                findings.Add(new(T($"لا توجد بيانات لحساب {label}{why}.", $"There is no data for {label}{why}."), [table.Title]));
                if (all.Count <= 5) Steps(table, all, column.Key, name);
                continue;
            }
            if (Dated(block)) continue;
            var (first, last) = (ReportFigures.Number(some[0].Values[column.Key]), ReportFigures.Number(some[^1].Values[column.Key]));
            string Those(decimal? value) => some.Where(r => ReportFigures.Number(r.Values[column.Key]) == value).ToList() is var same && same.Count <= 3 ? List(same.Select(name).ToList()) : T($"{same.Count} من الصفوف", $"{same.Count} rows");
            if (some.Count == 1) findings.Add(new(T($"{label}: البيانات متوفرة لدى {name(some[0])} فقط ({Exact(some[0], column)}).", $"{label}: only {name(some[0])} has data ({Exact(some[0], column)})."), [table.Title]));
            else if (first == last) findings.Add(new(T($"{label}: القيمة متساوية ({ReportExport.Text(some[0].Values[column.Key], column.Kind)}).", $"{label}: all rows with data have the same value ({ReportExport.Text(some[0].Values[column.Key], column.Kind)})."), [table.Title]));
            // Nobody is held up as the lowest person.
            else findings.Add(new(T($"{label}: الأعلى لدى {Those(first)} ({Exact(some[0], column)})", $"{label}: highest for {Those(first)} ({Exact(some[0], column)})")
                + (People(block, table) ? "." : T($"، والأدنى لدى {Those(last)} ({Exact(some[^1], column)}).", $", lowest for {Those(last)} ({Exact(some[^1], column)}).")), [table.Title]));
        }
    }

    /// <summary>What would give rows without a figure one. The step follows from what the records lack, so a class that has students is never told to enroll some.</summary>
    private void Steps(SmartTable table, IEnumerable<ReportRow> rows, string key, Func<ReportRow, string> name)
    {
        foreach (var same in rows.GroupBy(r => r.Values.GetValueOrDefault(SmartReportCalculator.Step + key) as string ?? ""))
        {
            var names = List(same.Take(5).Select(name).ToList());
            var step = same.Key switch
            {
                "evaluate" => Role(T($"اطلب من المعلمين تقييم التسليمات التي وصلت ونشر تقييمها للطلبة في: {names}.", $"Ask the teachers to evaluate the submissions received in {names} and to release the evaluations."), T($"قيّم التسليمات التي وصلت وانشر تقييمها للطلبة في: {names}.", $"Evaluate the submissions you received in {names} and release the evaluations."), ""),
                "submit" => T($"تابع مع الطلبة تسليم الواجبات التي انتهى موعدها في: {names}.", $"Follow up with the students on the work that is due in {names}."),
                "enroll" => Role(T($"سجّل الطلبة في: {names}، ثم تُنشر لهم الواجبات.", $"Enroll students in {names}, so that assignments can be published for them."), T($"اطلب من إدارة المدرسة تسجيل الطلبة في: {names}.", $"Ask the school to enroll students in {names}."), ""),
                "publish" => Role(T($"اطلب من المعلمين نشر واجب بموعد تسليم في: {names}.", $"Ask the teachers to publish an assignment with a deadline in {names}."), T($"انشر واجبًا بموعد تسليم في: {names}.", $"Publish an assignment with a deadline in {names}."), ""),
                "record" => Role(T($"اطلب من المعلمين تسجيل العلامات ونشرها في: {names}.", $"Ask the teachers to record and publish the marks of {names}."), T($"سجّل العلامات وانشرها في: {names}.", $"Record and publish the marks of {names}."), ""),
                _ => ""
            };
            if (step.Length > 0) later.Add(new(step, [table.Title]));
        }
    }

    private static string Quoted(ReportContext c, string name) => c.T($"«{name}»", $"“{name}”");
    /// <summary>A rate with the numbers behind it: "12.5%, 1 of 8".</summary>
    private string Exact(ReportRow r, ReportColumn column) => ReportExport.Text(r.Values[column.Key], column.Kind) + (Behind(r, column) is { } n ? T($"، {n.Count} من {n.Total}", $", {n.Count} of {n.Total}") : "");
    private static (int Count, int Total)? Behind(ReportRow r, ReportColumn column) => column is { CountColumn: { } count, TotalColumn: { } total } && r.Values.GetValueOrDefault(count) is int part && r.Values.GetValueOrDefault(total) is int all && all > 0 ? (part, all) : null;
    private static bool Dated(SmartBlock block) => block.Group is SmartGroup.Month or SmartGroup.Week || block.View?.By is { } by && (by == "month" || SmartViews.Of(block.Library)?.Columns.Any(x => x.Key == by && x.Kind == SmartColumnKind.Date) == true);

    /// <summary>
    /// Says why rows cannot be compared: only one has data, or all have the same value. True when there is a highest and a lowest row.
    /// Rows without data are named with the reason that was found in the records.
    /// <param name="aside">What to say about the rows without data, after the highest and the lowest one.</param>
    /// </summary>
    private bool Compared(SmartBlock block, SmartTable table, IReadOnlyList<ReportRow> all, List<ReportRow> ranked, ReportColumn column, string measure, string kindsAr, string kindsEn, Func<ReportRow, string> Name, out string aside)
    {
        void Say(string text) => findings.Add(new(text, [table.Title]));
        aside = "";
        var blank = all.Where(r => r.Values[column.Key] is null).ToList();
        if (block.Group == SmartGroup.Section && ranked.Count < 2 && blank.Count is > 0 and <= 5 && SmartMetrics.All.Any(m => m.Key == column.Key && m.Source == SmartSource.Work))
            Steps(table, blank, column.Key, Name);
        var why = blank.Count is > 0 and <= 5 && blank.All(r => r.Values.GetValueOrDefault(SmartReportCalculator.Why) is string)
            ? string.Join(T("؛ ", "; "), blank.Select(r => $"{Name(r)}: {r.Values[SmartReportCalculator.Why]}")) : blank.Count > 0 ? T($"{blank.Count} من {kindsAr} بلا بيانات", blank.Count == 1 ? "one has no data" : $"{blank.Count} {kindsEn} have no data") : "";
        if (ranked.Count == 1 && block.Group != SmartGroup.School | block.View is not null)
        {
            var only = ranked[0];
            Say(blank.Count > 0
                ? T($"لا يمكن مقارنة {kindsAr} في «{measure}»، لأن البيانات متوفرة لدى {Name(only)} فقط ({Exact(only, column)}). {why}.", $"The {kindsEn} cannot be compared by {measure}, because only {Name(only)} has data ({Exact(only, column)}). {why}.")
                : T($"لا مجال للمقارنة في «{measure}»، لأن النطاق يضم {Name(only)} فقط ({Exact(only, column)}).", $"There is nothing to compare by {measure}, because the scope has only {Name(only)} ({Exact(only, column)})."));
            return false;
        }
        if (ranked.Count == 0 && blank.Count > 0) Say(T($"لا توجد بيانات تكفي لحساب «{measure}»: {why}.", $"There is not enough data for {measure}: {why}."));
        if (ranked.Count < 2) return false;
        if (blank.Count > 0) aside = T($"خارج المقارنة في «{measure}»: {why}.", $"Not part of the comparison by {measure}: {why}.");
        if (ReportFigures.Number(ranked[0].Values[column.Key]) != ReportFigures.Number(ranked[^1].Values[column.Key])) return true;
        var value = ReportExport.Text(ranked[0].Values[column.Key], column.Kind);
        Say(T($"تتساوى القيم في «{measure}» لدى {(ranked.Count <= 5 ? List(ranked.Select(Name).ToList()) : $"{ranked.Count} من {kindsAr}")} ({value})، فلا يوجد أعلى أو أدنى بينها.", $"{(ranked.Count <= 5 ? List(ranked.Select(Name).ToList()) : $"{ranked.Count} {kindsEn}")} have the same {measure} ({value}), so none is the highest or the lowest."));
        if (aside.Length > 0) Say(aside);
        return false;
    }

    /// <summary>A rate of three submissions changes a lot with one more. It is said once for the whole text, and only when such a rate was told.</summary>
    private void Few(List<ReportRow> ranked, ReportColumn column, int before)
    {
        if (smallExplained || findings.Count == before && attention.Count == 0 || !ranked.Any(r => Behind(r, column) is { Total: < SmartReportCalculator.SmallSample })) return;
        smallExplained = true;
        findings.Add(new(T($"بعض هذه النسب محسوبة من أقل من {SmartReportCalculator.SmallSample} سجلات، فسجل واحد يغيّرها كثيرًا. خذها مؤشرًا وليس حكمًا.", $"Some of these rates rest on fewer than {SmartReportCalculator.SmallSample} records, so a single one changes them a lot. Take them as a sign and not as a verdict."), []));
    }

    /// <summary>The rows that need a look first, and a step that fits the measure. Every step names the figure it rests on. A person is only named by the follow-up rule itself.</summary>
    private void Low(SmartBlock block, SmartTable table, List<ReportRow> ranked, ReportColumn column, Func<ReportRow, string> row)
    {
        if (ranked.Count == 0 || block.View is not null || block.Group is not (SmartGroup.Section or SmartGroup.Subject or SmartGroup.Grade or SmartGroup.Assignment)) return;
        decimal Value(ReportRow r) => ReportFigures.Number(r.Values[column.Key])!.Value;
        string Named(ReportRow r) => block.Group == SmartGroup.Assignment ? $"{Quoted(c, $"{r.Values["name"]}")} ({Exact(r, column)})" : row(r);
        string Names(IEnumerable<ReportRow> rows) => List(rows.Take(3).Select(Named).ToList());
        void Step(string text) => advice.Add(new(text, [table.Title]));
        var (high, low) = (ranked[0], ranked[^1]);
        switch (column.Key)
        {
            case "rate":
                // Below the limit ORBIT also uses for a single student.
                var below = ranked.Where(r => Value(r) < rule.SubmissionRateBelow).Reverse().ToList();
                if (below.Count == 0) return;
                if (block.Group != SmartGroup.Assignment)
                {
                    attention.Add(new(T($"نسبة تسليم الواجبات أقل من {rule.SubmissionRateBelow}% لدى {List(below.Take(5).Select(row).ToList())}.", $"Fewer than {rule.SubmissionRateBelow}% of the submissions due arrived from {List(below.Take(5).Select(row).ToList())}."), [table.Title]));
                    Step(Role(T($"الأولوية لـ: {Names(below)}. راجع مع المعلمين المعنيين مواعيد الواجبات وطريقة تذكير الطلبة بها.", $"Start with {Names(below)}: review the deadlines and the reminders to students with the teachers concerned."),
                        T($"الأولوية لـ: {Names(below)}. ذكّر الطلبة بالواجبات غير المسلمة، وتأكد من وضوح مواعيدها.", $"Start with {Names(below)}: remind the students of the work they have not handed in, and check that the deadlines are clear."), ""));
                    return;
                }
                attention.Add(new(T($"الواجبات الأقل تسليمًا: {List(below.Take(5).Select(Named).ToList())}.", $"The least submitted assignments: {List(below.Take(5).Select(Named).ToList())}."), [table.Title]));
                var (none, some) = (below.Where(r => Value(r) == 0).ToList(), below.Where(r => Value(r) > 0).ToList());
                if (none.Count > 0) Step(Role(T($"لم يصل أي تسليم في: {Names(none)}. اطلب من المعلم المعني التأكد من أن الطلبة اطلعوا على الواجب وفهموا المطلوب، والنظر في موعد جديد.", $"Nothing was handed in for {Names(none)}. Ask the teacher concerned to check that the students saw the assignment and understood it, and to consider a new deadline."),
                    T($"لم يصل أي تسليم في: {Names(none)}. تأكد من أن الطلبة اطلعوا على الواجب وفهموا المطلوب، وفكّر في موعد جديد.", $"Nothing was handed in for {Names(none)}. Check that the students saw the assignment and understood it, and consider a new deadline."), ""));
                if (some.Count > 0) Step(Role(T($"اطلب من المعلمين تذكير من لم يسلّموا: {Names(some)}، والسؤال عما أعاقهم.", $"Ask the teachers to remind those who have not handed in {Names(some)}, and to ask what held them up."),
                    T($"ذكّر من لم يسلّموا: {Names(some)}، واسألهم عما أعاقهم.", $"Remind those who have not handed in {Names(some)}, and ask what held them up."), ""));
                return;
            case "missing" when Value(high) > 0:
                Step(T($"ابدأ متابعة التسليمات الناقصة من: {Names(ranked.Where(r => Value(r) == Value(high)))}، فهي الأكثر عددًا.", $"Start following up on missing submissions with {Names(ranked.Where(r => Value(r) == Value(high)))}, which has the most of them."));
                return;
            case "lateRate" when Value(high) >= rule.LateRateFrom:
                Step(T($"راجع مواعيد التسليم وتذكيرات ما قبل الموعد لدى: {Names(ranked.Where(r => Value(r) >= rule.LateRateFrom))}، حيث التأخر أعلى.", $"Review the deadlines and the reminders before them for {Names(ranked.Where(r => Value(r) >= rule.LateRateFrom))}, where work arrives late most often."));
                return;
            case "activeRate" when Value(low) < 50:
                Step(T($"ابدأ بتشجيع المشاركة لدى: {Names(ranked.Where(r => Value(r) < 50).Reverse())}، حيث نشط أقل من نصف الطلبة.", $"Encourage participation first in {Names(ranked.Where(r => Value(r) < 50).Reverse())}, where fewer than half of the students were active."));
                return;
            case "evaluation" or "average" when Value(high) - Value(low) >= NoticeableGap:
                Step(T($"راجع نتائج {Named(low)} أولًا، فمتوسطها أقل من {Named(high)} بفارق {Number(Value(high) - Value(low))} نقطة.", $"Look at the results of {Named(low)} first: their average is {Number(Value(high) - Value(low))} points below {Named(high)}."));
                return;
        }
    }

    /// <summary>For a count of the records of ORBIT there is no good or bad. The advice then says where most of them are.</summary>
    private void Largest()
    {
        foreach (var (block, table, all, _) in tables.Where(t => t.Block.View is { By: not null, How: SmartHow.Count } && t.Table.Measure is not null && t.Table.Columns[0].Kind != ReportValueKind.Person && !Dated(t.Block) && t.Block.Limit is null))
        {
            var counted = all.Select(r => (Name: $"{r.Values["name"]}", N: ReportFigures.Number(r.Values[table.Measure!]) ?? 0)).OrderByDescending(x => x.N).ToList();
            var sum = counted.Sum(x => x.N);
            if (counted.Count < 2 || counted[0].N == counted[1].N || sum < EnoughRecords) continue;
            advice.Add(new(T($"ابدأ المراجعة من {Quoted(c, counted[0].Name)}، ففيها {Number(counted[0].N)} من أصل {Number(sum)} من السجلات ({Share(counted[0].N, sum)}).", $"Begin a review with {Quoted(c, counted[0].Name)}: it has {Number(counted[0].N)} of the {Number(sum)} records ({Share(counted[0].N, sum)})."), [table.Title]));
            return;
        }
    }

    private void Listed(SmartOnly only, SmartTable table)
    {
        findings.Add(new(table.Total == 0 ? T($"لا ينطبق شرط قائمة «{table.Title}» على أي طالب.", $"No student meets the condition of the list “{table.Title}”.")
            : T($"ينطبق شرط قائمة «{table.Title}» على {table.Total} من الطلبة.", $"{Many(table.Total, "student meets", "students meet")} the condition of the list “{table.Title}”."), [table.Title]));
        if (table.Total == 0) return;
        if (only == SmartOnly.FollowUp) attention.Add(new(T($"وصل {table.Total} من الطلبة إلى حد المتابعة في أوربت: تسليم أقل من {rule.SubmissionRateBelow}% أو تأخر في {rule.LateRateFrom}% من التسليمات على الأقل.",
            $"{Many(table.Total, "student has", "students have")} reached ORBIT's follow-up limit: fewer than {rule.SubmissionRateBelow}% submitted, or at least {rule.LateRateFrom}% late."), [table.Title]));
        advice.Add(new(Role(T("راجع قائمة الطلبة مع معلميهم، واتفقوا على من يتواصل مع كل طالب أولًا.", "Go through the listed students with their teachers and agree on who contacts each of them first."),
            T("افتح تقرير كل طالب في القائمة لمعرفة الواجبات غير المسلمة قبل التواصل معه.", "Open the report of each listed student to see which assignments are missing before you contact them."), ""), [table.Title]));
    }

    /// <summary>What has no value or no earlier value. Neither is a zero, and the text says so once.</summary>
    private void Missing()
    {
        var known = parts.SelectMany(p => p.Facts.Where(f => Told(p, f) && ReportFigures.IsFigure(f) && f.Key != "revenue").Select(f => (Part: p.Id, Fact: f))).ToList();
        if (known.Where(x => x.Fact.Value is null).Select(x => Noun(x.Part, x.Fact)).Take(4).ToList() is { Count: > 0 } none)
            findings.Add(new(T($"لا توجد بيانات لحساب {List(none)}. هذا لا يعني أن القيمة صفر.", $"There is no data to calculate {List(none)}. That does not mean zero."), []));
        if (periods.Before is not null && known.Any(x => x.Fact.Previous is not null) && known.Where(x => x.Part == "" && x.Fact.Value is not null && x.Fact.Previous is null).Select(x => Noun(x.Part, x.Fact)).Take(4).ToList() is { Count: > 0 } single)
            findings.Add(new(T($"لا تتوفر مقارنة تخص {List(single)}، لعدم وجود بيانات في الفترة السابقة.", $"No comparison is available for {List(single)}, as the previous period has no data."), []));
    }

    /// <summary>The largest fall of a count. The advice is to look where it comes from, because the figures do not say why.</summary>
    private void Fell(SmartChange x) => advice.Add(new(Role(
        T($"{Dropped(x)}. اطلب التقرير حسب الشعبة أو المعلم لمعرفة موضع الانخفاض.", $"{First(Noun(x.Part, x.Fact))} fell noticeably. Ask for the report by section or teacher to see where."),
        T($"{Dropped(x)}. اطلب التقرير حسب الشعبة لمعرفة موضع الانخفاض.", $"{First(Noun(x.Part, x.Fact))} fell noticeably. Ask for the report by section to see where."),
        x.Part is "schools" or "academic-activity" ? T($"{Dropped(x)}. اختر كل مدرسة على حدة لمعرفة موضع الانخفاض.", $"{First(Noun(x.Part, x.Fact))} fell noticeably. Look at the schools one by one to see where.")
            : T($"{Dropped(x)}. افتح التقرير الكامل للاطلاع على التفاصيل.", $"{First(Noun(x.Part, x.Fact))} fell noticeably. Open the full report to look at the details.")), [Both(x)]));
    private string Dropped(SmartChange x) => Noun(x.Part, x.Fact) is var noun ? $"{(noun.StartsWith("نسبة", StringComparison.Ordinal) ? "انخفضت" : "انخفض")} {noun} بشكل ملحوظ" : "";

    /// <summary>Figures that call for a look by themselves, with a step that fits the role.</summary>
    private void Watch(SmartPart p)
    {
        decimal N(string key) => p.Facts.FirstOrDefault(f => f.Key == key) is { Value: not null } f && ReportFigures.IsFigure(f) ? ReportFigures.Number(f.Value) ?? 0 : 0;
        void Note(string text, string step) { if (text.Length > 0) attention.Add(new(text, [Source(p)])); advice.Add(new(step, [Source(p)])); }
        switch (p.Id)
        {
            case "":
                if (shares.TryGetValue("completion", out var done) && done.Count < done.Total)
                    Note("", Role(T("اطلب من المعلمين تسجيل العلامات الناقصة للاختبارات التي مضى موعدها.", "Ask the teachers to record the missing marks of assessments whose date has passed."), T("سجّل العلامات الناقصة للاختبارات التي مضى موعدها.", "Record the missing marks of assessments whose date has passed."), ""));
                if (N("lateRate") >= rule.LateRateFrom)
                    Note(T($"وصل {Number(N("lateRate"))}% من التسليمات بعد الموعد.", $"{Number(N("lateRate"))}% of the submissions arrived after the deadline."), Role(T("راجع مع المعلمين توزيع مواعيد الواجبات على الأسبوع.", "Review with the teachers how the deadlines are spread over the week."), T("راجع توزيع مواعيد واجباتك، وذكّر الطلبة قبل الموعد.", "Review how your deadlines are spread, and remind the students before each one."), ""));
                if (advice.Count == 0 && p.Facts.Any(f => f is { Key: "rate", Value: not null }) && shares.TryGetValue("rate", out var handed) && handed.Count < handed.Total)
                    Note("", Role(T($"لم تصل {handed.Total - handed.Count} من أصل {handed.Total} من التسليمات المطلوبة. اطلب من المعلمين متابعتها، بدءًا بأقدمها.", $"{handed.Total - handed.Count} of the {Many(handed.Total, "submission", "submissions")} due did not arrive. Ask the teachers to follow up on them, starting with the oldest."),
                        T($"لم تصل {handed.Total - handed.Count} من أصل {handed.Total} من التسليمات المطلوبة. تابعها مع الطلبة، بدءًا بأقدمها.", $"{handed.Total - handed.Count} of the {Many(handed.Total, "submission", "submissions")} due did not arrive. Follow up on them with the students, starting with the oldest."), ""));
                if (N("missing") > 0 && advice.Count == 0) Note("", Role(T("اطلب من المعلمين متابعة التسليمات الناقصة، بدءًا بأقدمها.", "Ask the teachers to follow up on the missing submissions, starting with the oldest."), T("تابع التسليمات الناقصة مع الطلبة، بدءًا بأقدمها.", "Follow up on the missing submissions with the students, starting with the oldest."), ""));
                break;
            case "schools" when N("schools") > N("approved"):
                Note(T($"عدد المدارس غير المقبولة حتى الآن {Number(N("schools") - N("approved"))}.", $"{Many(N("schools") - N("approved"), "school is", "schools are")} not approved at present."), T("راجع حالة المدارس غير المقبولة، وأصدر قرارًا في الطلبات التي ما زالت مفتوحة.", "Check the status of the schools that are not approved, and decide on the requests that are still open."));
                break;
            case "accounts" when N("suspended") > 0:
                Note(T($"عدد الحسابات الموقوفة {Number(N("suspended"))}.", $"{Many(N("suspended"), "account is", "accounts are")} suspended."), T("تأكد من أن إيقاف هذه الحسابات ما زال مطلوبًا.", "Check whether the suspended accounts still need to be suspended."));
                break;
            case "subscriptions":
                if (N("expiring") > 0) Note(T($"تنتهي خلال 30 يومًا اشتراكات عددها {Number(N("expiring"))}.", $"{Many(N("expiring"), "subscription ends", "subscriptions end")} within 30 days."), T("تواصل مع المشتركين الذين يقترب موعد انتهاء باقاتهم بشأن التجديد.", "Contact the subscribers whose plans end soon about renewing."));
                else if (N("owners") > 0 && N("paid") == 0) Note("", T("راجع عرض الباقات المدفوعة وأسعارها، فلا يوجد مشترك بباقة مدفوعة حاليًا.", "Review how the paid plans are offered and priced; no subscriber has one at present."));
                break;
            case "payments":
                if (N("failed") > 0) Note(T($"عدد معاملات الدفع الفاشلة {Number(N("failed"))}.", $"{Many(N("failed"), "payment transaction", "payment transactions")} failed."), T("افتح تقرير المدفوعات وراجع المعاملات الفاشلة.", "Open the payments report and look at the failed transactions."));
                if (p.Facts.Any(f => f.Key == "revenue" && f.Value is null)) Note("", T("اربط المنصة بمزود دفع حقيقي قبل الاعتماد على أرقام الإيرادات.", "Connect a live payment provider before relying on revenue figures."));
                break;
            case AiUsageKey when N("requests") >= EnoughRecords && N("rate") < 90:
                Note(T($"لم يحصل {Number(100 - N("rate"))}% من طلبات الذكاء الاصطناعي على إجابة.", $"{Number(100 - N("rate"))}% of the AI requests were not answered."), T("راجع صفحة حالة النظام وإدارة الذكاء الاصطناعي لمعرفة حالة الطلبات غير المجابة.", "Check System Health and AI management for the status of the unanswered requests."));
                break;
        }
    }
}
