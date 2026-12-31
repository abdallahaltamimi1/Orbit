using Orbit.Ai.Text;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Reports.Analysis.Smart;

/// <summary>Brings together what the words say and what a model understood. A place or a date the words name clearly always wins.</summary>
public static partial class SmartRequestReader
{
    /// <summary>
    /// Everyday words of requests a model outside ORBIT may also see, beside the strict list of <see cref="QuestionPrivacy"/>. No word here may also be a person's
    /// name, so a word such as "grace", "mark" or "أمل" must never be added.
    /// </summary>
    public static readonly IReadOnlySet<string> Vocabulary = Set("""
        graders grader learners learner pupils pupil kids turning turned handing handed hand turn homework homeworks falling fall slipping keeping up struggling behind risk trouble worry worried worrying concern concerns concerned
        improving declining decline dropping dropped drop increasing decreasing slow slowly quickly often rarely usually regularly consistently skip skipping skipped ignore ignoring ignored forgot forget doing
        comprehensive comparing versus ranking ranked weekly daily exams exam tests test quiz quizzes scores score results content publish publishing posted posts post materials interact interaction engaging comments
        math maths mathematics science sciences physics chemistry biology history geography subjects active busy busiest quiet quietest productive money revenue income earn earned earning sales spending cost costs customers signups signup joined join
        services service popular adoption adopt adopted sixth seventh eighth ninth tenth eleventh twelfth
        مفصل تعثر متعثرين يتعثرون ضعف مشكلة مشاكل قلق مقلق يقلقني يهملون إهمال ينسون بانتظام غالبا نادرا ببطء بسرعة يتأخرون يتأخر يتحسن يتحسنون يتراجع يتراجعون هبوط
        above below under over than least most at exactly between except excluding without only instead rather half third quarter double twice number numbers amount amounts total totals average averages mean median share percentage percent ratio
        attendance absence absences absent salary salaries payroll fees tuition behaviour behavior discipline complaint complaints parent parents health medical bus buses transport weather predict prediction forecast expect expected future why reason reasons cause causes
        person people persons anyone someone everyone apply applies applied applying handle handled each per kind kinds type types
        failed failing pending cancelled canceled refunded refund succeeded successful suspended archived expired expiring rejected approved accepted shortlisted draft closed open waiting vacancy vacancies applicant applicants application applications job jobs hiring hired candidates
        provider providers currency plan plans subscription subscriptions account accounts signup registration registrations enrolled withdrawn transferred workload periods duty log audit action actions request requests
        أكثر أقل فوق تحت دون بين باستثناء عدا ماعدا بدون فقط نصف ثلث ربع ضعف عدد أعداد مبلغ مبالغ مجموع إجمالي متوسط معدل نسبة
        الحضور الغياب غياب حضور راتب رواتب رسوم أقساط سلوك شكوى شكاوى أولياء الأمور صحة صحية حافلة حافلات مواصلات طقس توقع توقعات يتوقع المستقبل لماذا سبب أسباب
        فاشلة فشلت معلقة ملغاة مستردة ناجحة موقوف موقوفة مؤرشف منتهية مرفوض مرفوضة مقبول مقبولة مسودة مغلقة مفتوحة شاغر شواغر وظيفة وظائف متقدم متقدمين متقدمون طلبات توظيف مزود مزودي عملة باقة باقات اشتراك اشتراكات حساب حسابات تسجيل منسحب منقول عبء حصص سجل إجراء إجراءات
        اختبار اختبارات امتحان امتحانات محتوى نشر منشورات تعليقات رياضيات فيزياء كيمياء أحياء علوم تاريخ جغرافيا الأوائل خدمات خدمة أرباح دخل مبيعات عملاء انضم انضموا
        """);

    /// <summary>Puts the proposal of a model into the draft. The planner checks the result like every other draft.</summary>
    public static void Apply(SmartDraft d, SmartIntent intent, string text, SmartChoices c)
    {
        var found = Settle(intent, text, c);
        d.Unseen = Unseen(intent, text);
        if (!intent.Available && found is { Added.Count: 0, Whole: false }) return;   // the caller tells the person what is missing
        d.Missing.AddRange(Gaps(found.Open));
        if (intent.Unclear && found.Added.Count == 0)
        {
            // The planner asks what to measure, with the measures of these rows as buttons.
            (d.Blocks, d.Comprehensive, d.NeedsMetric, d.Planned) = ([], false, true, true);
            return;
        }
        var unsaid = false;
        // A number the request does not hold would be the model's own idea, so such a condition is left out, and the person is told.
        SmartLimit? Limit(SmartLimit? limit) { if (limit is null || Says(text, limit.Value) || limit is { Value: 0, Is: SmartIs.AtMost or SmartIs.Equals } && QuestionPrivacy.Words(text).Any(w => Forms(w).Any(Nothing.Contains))) return limit; unsaid |= !Empty(limit); return null; }
        // "Above zero" and "at least one" only leave out rows without anything. A model adds them unasked, and without them the report shows more and not less.
        static bool Empty(SmartLimit limit) => limit.Value == 0 || limit is { Is: SmartIs.AtLeast, Value: 1 };
        SmartWhere Named(SmartWhere where) => intent.Labels.TryGetValue(where.Value.Trim('[', ']', ' '), out var name) ? where with { Value = name } : where;
        bool Stated(SmartAsk ask, SmartWhere where)
        {
            if (intent.Labels.Values.Contains(where.Value)) return true;   // found in the request by the server itself
            var kind = SmartViews.Of(ask.Report)?.Columns.FirstOrDefault(x => x.Key == where.Column)?.Kind;
            if (kind == SmartColumnKind.Code || (kind is SmartColumnKind.Number or SmartColumnKind.Percent ? decimal.TryParse(where.Value, System.Globalization.CultureInfo.InvariantCulture, out var n) && Says(text, n) : Says(text, where.Value))) return true;
            unsaid = true;
            return false;
        }
        var blocks = (intent.Tables ?? []).Select(t => new SmartBlock(t.Rows!.Value, t.Metrics!.Distinct().ToList(), t.Order ?? SmartOrder.None, t.Top is > 0 ? t.Top : null, t.Only ?? SmartOnly.All) { Limit = Limit(t.Limit), Share = t.Share is true })
            .Concat((intent.Views ?? []).Select(v => new SmartBlock(SmartGroup.School, [], v.Order ?? SmartOrder.None, v.Top is > 0 ? Math.Min(v.Top.Value, 50) : null, Library: v.Report)
                { Limit = Limit(v.Limit), Share = v.Share is true, View = SmartUnderstanding.View(v) is var view ? OfAll(v, view with { Where = view.Where.Select(Named).Where(w => Stated(v, w)).ToList() }) : null }))
            .Concat((intent.Reports ?? []).Distinct().Select(key => new SmartBlock(SmartGroup.School, [], Library: key))).Concat(found.Added).ToList();
        if (d.Share || found.Share) blocks = blocks.Select(b => SmartMetrics.CanShare(b) ? b with { Share = true } : b).ToList();
        // "Compare Grade 5 A and Grade 6 B": the named sections are the rows, and not their grades.
        if (d.Sections.Count > 1) blocks = blocks.Select(b => b.Library is null && (b.Group == SmartGroup.Grade || b.Group == SmartGroup.School && !intent.ComparesPeriods) ? b with { Group = SmartGroup.Section } : b).ToList();
        blocks = Fitting(d, blocks, found.Open, text, c);
        d.Evidence |= intent.Evidence || found.Evidence;
        if (unsaid) d.Missing.Add(Say("شرط لم يرد نصه في طلبك، فلم يُطبق. اكتب القيمة المطلوبة في الطلب.", "A condition whose value is not in your request was not applied. Write the value in the request."));
        var whole = intent.Comprehensive || found.Whole && blocks.Count == 0;
        if (blocks.Count > 0 || whole)
        {
            // "The five lowest": a number that stands in the words is not lost when the model leaves it out.
            if (d.Top is not null && blocks.Count > 0 && blocks[0].Library is null && blocks.All(b => b.Top is null)) blocks[0] = blocks[0] with { Top = d.Top, Order = blocks[0].Order == SmartOrder.None ? d.Order : blocks[0].Order };
            (d.Blocks, d.Comprehensive, d.Planned) = (blocks, whole && blocks.Count == 0, true);
            (d.NeedsMetric, d.AssumedMetrics, d.Adds) = (false, false, false);
            // Of a request with hidden words, only those are named (Unseen). Without word pairs it is not known which ones they were.
            if (!intent.Hidden || Pairs(intent, text) is not null) d.Unknown.Clear();
        }

        var read = new List<string>();
        // "Compare the sections for last month": the model says that the sections are compared, so the month is the period and nothing is compared with it.
        if (intent.Comparing == SmartComparing.Rows && d.CompareMonth) (d.Compare, d.CompareMonth) = (false, false);
        // A comparison needs a second row. "Grade 5 A against the other sections" names one place and wants all of them.
        if (intent.Comparing == SmartComparing.Rows && blocks.Count > 0)
        {
            if (d.Sections.Count == 1 && blocks[0].Group == SmartGroup.Section && blocks[0].Library is null) d.Sections = [];
            else if (d.Grades.Count == 1 && d.Sections.Count == 0 && blocks[0].Group == SmartGroup.Grade && blocks[0].Library is null) d.Grades = [];
        }
        if (d.From is null && d.To is null && d.Year is null && !d.SemesterAsked && (Days(intent.From, intent.To, c) ?? Dates(intent.Period, intent.Days, c)) is { } dates)
        {
            (d.From, d.To) = dates;
            read.Add(Say("الفترة", "the period"));
        }
        if (intent.ComparesPeriods && !d.Compare)
        {
            d.Compare = true;
            read.Add(Say("المقارنة", "the comparison"));
        }
        // The later days are the period and the earlier ones the comparison, in whatever order a model gives them.
        var (main, other) = (Days(intent.From, intent.To, c), Days(intent.AgainstFrom, intent.AgainstTo, c));
        if (main is { } a && other is { } b && a.To < b.From) (main, other) = (b, a);
        // "From January to February, February against January": the model may divide the days the words name, and never leave them.
        if (d.Against is null && d.From is { } start && d.To is { } end && main is { } later && other is { } sooner && sooner.To < later.From && sooner.From >= start && later.To <= end)
            (d.From, d.To) = later;
        // Two months the words name are compared with each other, also when the model gave no days.
        if (d.Against is null && intent.ComparesPeriods && other is null) Against(d, c);
        if (d.Against is null && other is { } against && (d.From is null || against.To < d.From))
        {
            (d.Compare, d.Against) = (true, new(against.From, against.To));
            read.Add(Say("فترة المقارنة", "the days to compare with"));
        }
        if (Use(d, intent.Places ?? [], text, c)) read.Add(Say("الصفوف أو المواد", "the grades or subjects"));
        // A filter that was guessed would hide records, so a grade or subject also has to stand in the request.
        if (d.Grades.Count + d.Sections.Count == 0 && Grades(intent.Grades, text, c) is { Count: > 0 } grades)
        {
            d.Grades = grades;
            read.Add(Say("الصف", "the grade"));
        }
        if (d.Subjects.Count == 0 && c.Audience != ReportAudience.Admin && Subjects(intent.Subjects, text, c) is { Count: > 0 } subjects)
        {
            d.Subjects = subjects;
            read.Add(Say("المادة", "the subject"));
        }
        if (read.Count > 0) d.Read = Say($"فهم الذكاء الاصطناعي من الطلب: {string.Join("، ", read)}. تجدها في خيارات التقرير، ويمكنك تغييرها.", $"AI understood from the request: {string.Join(", ", read)}. They are listed with the filters of the report, and you can change them.");
    }

    /// <summary>Words that say "nothing at all". They make a condition of zero one of the request and not one of the model.</summary>
    private static readonly HashSet<string> Nothing = Set("no none not never without zero nobody nothing any empty لا لم ليس بدون دون صفر أي بلا");

    /// <summary>"The share of the rejected schools": a condition on the kind would leave only that kind, with 100%. So the records are split by it instead.</summary>
    private static SmartView OfAll(SmartAsk ask, SmartView view) => ask.Share is true && view is { By: null, Where: [{ Is: SmartIs.Equals } only] } &&
        SmartViews.Of(ask.Report)?.Columns.Any(x => x.Key == only.Column && x.Kind == SmartColumnKind.Code) == true ? view with { By = only.Column, Where = [] } : view;

    /// <summary>What the model says is missing, as sentences of ORBIT. Only the name of the thing is the model's word.</summary>
    public static IReadOnlyList<string> Gaps(IEnumerable<SmartGap> missing) => missing.Where(g => g.Why is not null).GroupBy(g => g.Why!.Value).OrderBy(g => g.Key).Select(g =>
    {
        var what = string.Join(Say("، ", ", "), g.Select(x => Plain(x.What)).OfType<string>().Distinct().Take(4));
        if (what.Length == 0) what = Say("جزء من طلبك", "a part of your request");
        return g.Key switch
        {
            SmartWhy.NotRecorded => Say($"لا تسجل أوربت هذه البيانات: {what}.", $"ORBIT does not record this data: {what}."),
            SmartWhy.NotAllowed => Say($"لا تتيح صلاحياتك عرض: {what}.", $"Your role does not allow you to see: {what}."),
            SmartWhy.NotFound => Say($"لم نجد ضمن بياناتك: {what}.", $"Not found in your data: {what}."),
            // The records say what happened. A cause or a forecast is in none of them.
            _ when g.Any(x => Beyond(QuestionPrivacy.Words(x.What ?? ""))) => Say($"لا تستطيع التقارير الذكية حساب: {what}. تسجل أوربت ما حدث، ولا تسجل أسبابه أو ما سيحدث.", $"AI Reports cannot calculate: {what}. ORBIT records what happened, and not why or what will happen."),
            _ => Say($"لا تستطيع التقارير الذكية حساب: {what}. هذا الحساب ليس ضمن المقاييس المتاحة.", $"AI Reports cannot calculate: {what}. This calculation is not among the available measures.")
        };
    }).ToList();

    /// <summary>A few plain words, or null for anything else: a hidden word, a link, a sign of code or a whole paragraph.</summary>
    private static string? Plain(string? what) => what?.Trim().TrimEnd('.') is { Length: > 1 and <= 90 } text && text.All(ch => char.IsLetterOrDigit(ch) || char.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.NonSpacingMark || " '’-،,()/".Contains(ch)) && !Hidden().IsMatch(text) ? text : null;

    [System.Text.RegularExpressions.GeneratedRegex(@"\bX\b|_[A-Z]\b")] private static partial System.Text.RegularExpressions.Regex Hidden();

    /// <summary>Whether the request itself holds these words, or this number as digits or as a word.</summary>
    private static bool Says(string text, string words)
    {
        var all = QuestionPrivacy.Words(text).SelectMany(Forms).ToHashSet();
        var wanted = QuestionPrivacy.Words(words);
        return wanted.Count > 0 && wanted.All(w => Forms(w).Any(all.Contains));
    }
    private static bool Says(string text, decimal number)
    {
        // Arabic digits become 0-9 here, and "12.5" stays one number.
        var digits = string.Concat(text.Select(ch => char.IsDigit(ch) ? (char)('0' + (int)char.GetNumericValue(ch)) : ch == '٫' ? '.' : ch));
        return System.Text.RegularExpressions.Regex.Matches(digits, @"\d+(\.\d+)?").Any(m => decimal.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture) == number) ||
            QuestionPrivacy.Words(text).SelectMany(Forms).Any(w => NumberWords.TryGetValue(w, out var n) && n == number);
    }

    private static (DateOnly From, DateOnly To)? Days(string? from, string? to, SmartChoices c)
    {
        static DateOnly? Day(string? text) => DateOnly.TryParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day) ? day : null;
        return Day(from) is { } first && (Day(to) ?? c.Today) is var last && first <= last && first <= c.Today && first.Year >= c.Start.Year - 5 ? (first, last > c.Today ? c.Today : last) : null;
    }

    /// <summary>
    /// Uses the grades and subjects as the model understood them. Each one must be an offered choice, and its words must stand in the request. "Mentioned" takes a filter
    /// away that the rules set because they only saw the word.
    /// </summary>
    private static bool Use(SmartDraft d, IReadOnlyList<SmartPick> picks, string text, SmartChoices c)
    {
        var said = picks.Where(p => p.Value is not null && p.Said is { } words && Says(text, words)).ToList();
        List<Guid> Chosen(List<Guid> now, IReadOnlyList<(Guid Id, string Name)> all)
        {
            List<Guid> Ids(SmartUse use) => said.Where(p => (p.Use ?? SmartUse.Only) == use).SelectMany(p => all.Where(a => a.Name == p.Value)).Select(a => a.Id).Distinct().ToList();
            var (only, without, mentioned) = (Ids(SmartUse.Only), Ids(SmartUse.Without), Ids(SmartUse.Mentioned));
            if (only.Count + without.Count + mentioned.Count == 0) return now;
            // What the words name clearly stays, unless the model says what it is there for.
            var kept = now.Count > 0 && now.Count < all.Count && without.Count == 0 ? now.Except(mentioned).Union(only).ToList() : only.Count > 0 ? only : [];
            return without.Count > 0 ? (only.Count > 0 ? only : all.Select(a => a.Id)).Except(without).ToList() : kept;
        }
        var (grades, subjects) = (d.Grades, d.Subjects);
        if (d.Sections.Count == 0) d.Grades = Chosen(d.Grades, c.Grades.Select(g => (g.Id, g.Name)).ToList());
        d.Subjects = c.Audience == ReportAudience.Admin ? d.Subjects : Chosen(d.Subjects, c.Subjects.Select(s => (s.Id, s.Label)).ToList());
        return !grades.ToHashSet().SetEquals(d.Grades) || !subjects.ToHashSet().SetEquals(d.Subjects);
    }

    /// <summary>The dates of a period in words, the same way the rules count them.</summary>
    private static (DateOnly From, DateOnly To)? Dates(SmartPeriod? period, int? days, SmartChoices c)
    {
        var today = c.Today;
        var (month, sunday) = (new DateOnly(today.Year, today.Month, 1), today.AddDays(-(int)today.DayOfWeek));
        return period switch
        {
            SmartPeriod.Today => (today, today), SmartPeriod.ThisWeek => (sunday, today), SmartPeriod.LastWeek => (sunday.AddDays(-7), sunday.AddDays(-1)),
            SmartPeriod.ThisMonth => (month, today), SmartPeriod.LastMonth => (month.AddMonths(-1), month.AddDays(-1)),
            SmartPeriod.LastDays when days is >= 1 and <= 366 => (today.AddDays(1 - days.Value), today),
            // A school report covers its academic year anyway. The platform has none, so there it is the calendar year.
            SmartPeriod.ThisYear when c.Audience == ReportAudience.Admin => (new DateOnly(today.Year, 1, 1), today),
            _ => null
        };
    }

    private static List<Guid> Grades(List<int>? levels, string text, SmartChoices c)
    {
        var r = new Reading(text);
        bool Named(int level) => Enumerable.Range(0, r.Words.Count).Any(i => Level(r, i) is { } found && found.Level == level);
        return (levels ?? []).Distinct().Where(Named).SelectMany(level => c.Grades.Where(g => g.Level == level)).Select(g => g.Id).ToList();
    }

    /// <summary>"Math" is Mathematics when exactly one subject of this person begins like that.</summary>
    private static List<Guid> Subjects(List<string>? names, string text, SmartChoices c)
    {
        var (words, found) = (QuestionPrivacy.Words(text).SelectMany(Forms).ToHashSet(), new List<Guid>());
        foreach (var name in (names ?? []).SelectMany(QuestionPrivacy.Words).Where(w => w.Length >= 4 && words.Contains(w)))
        {
            var fits = c.Subjects.Where(s => s.Names.SelectMany(QuestionPrivacy.Words).SelectMany(Forms).Any(w => w.StartsWith(name.TrimEnd('s'), StringComparison.Ordinal))).ToList();
            if (fits.Count == 1 && !found.Contains(fits[0].Id)) found.Add(fits[0].Id);
        }
        return found;
    }
}
