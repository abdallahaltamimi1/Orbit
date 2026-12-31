using Orbit.Ai.Text;

namespace Orbit.Web.Reports.Analysis.Smart;

/// <summary>
/// Checks what a model says is missing. A model can be wrong about what ORBIT can do, so its word alone never removes a part of the request:
/// <code>
/// "the least submitted assignments cannot be calculated"  ->  the catalogue has that calculation  ->  the table is added
/// "recommendations cannot be calculated"                  ->  text is written from the figures and is no calculation  ->  not missing
/// "salaries are not recorded"                             ->  nothing in the catalogue  ->  the reader is told
/// </code>
/// </summary>
public static partial class SmartRequestReader
{
    /// <summary>
    /// Plain words of requests that are nobody's name, in both languages. The rules know them, and a model outside ORBIT may see them. The same warning holds as for
    /// <see cref="Vocabulary"/>: a word that is also a name must never be added. That is why تحسين, زيادة, أيهم, مفيدة, منه, عليه and major are missing.
    /// </summary>
    public static readonly IReadOnlySet<string> Common = Set("""
        smallest largest biggest greatest slowest fastest identify identifying determine determining provide providing offer offering highlight pinpoint specify describe practical concrete actionable useful realistic specific clear clearly
        commitment committed discipline punctual engagement teach taught assigned responsible role roles spread distributed distribution across actual actually real based according depending using order ordered sort sorted
        advice advise steps step actions measures ways way tips ideas idea help helps raise raising boost reduce reducing encourage encouraging motivate address tackle fix solve weakness weaknesses strength strengths gap gaps issue issues problem problems
        performed performs perform turnout participation responses response least most equal tied tie similar different differences whose any several various individual respectively
        create created creates creating differ differs differing difference differences instructor instructors learner learners receive received receives receiving enough sufficient insufficient rely relied reliable reliability dependable trustworthy share shares portion proportion proportions total urgent urgently immediate immediately margin margins profit profits status statuses
        كافية كافيا موثوقة موثوق الاعتماد نعتمد أعتمد عاجلة عاجل عاجلا واي المجموع
        breakdown broken split divided listed listing summarise summarised overview insight insights finding findings conclusion conclusions evidence evidence-based data-driven latest newest oldest
        أدرس أدرسها أدرسهم أدرسه تدرسها يدرسها ندرسها أعلمها مسندة إلي لدي حدد حددي تحديد قدم قدمي تقديم أعط اذكري استعرض رتب رتبي أبرز أظهر عملية عملي قابلة للتنفيذ تنفيذ واقعية محددة واضحة ملموسة
        رفع تقليل خفض تعزيز تشجيع تحفيز معالجة حل حلول التزام الالتزام انضباطهم مواظبة بناء استنادا اعتمادا وفقا الفعلية فعلية الفعلي فعلي حقيقية الحقيقية الواقعية المسجلة المتوفرة المتاحة الموجودة
        الأقل الأكثر الأعلى الأدنى الأكبر الأصغر الأضعف متساوية متساو تعادل متقاربة مختلفة اختلاف اختلافات فروق فروقات الأدوار أدوار دور توزع موزعين موزعة موزع
        لديها لديه لديهم لديهن عندها عنده عليها عليهم فيها فيه فيهم بها به بهم لها له لهم إليها إليه عنها عنه عنهم أيهما أيها إحدى أحد كلا كلتا سواء خاصة خصوصا تحديدا تفصيلا تفصيلي تفصيلية بالتفصيل باختصار
        نصائح نصيحة مقترحات مقترح اقترحي تقترح تقترحين تنصح تنصحني خطوات خطوة إجراءات إجراء أساليب طرق طريقة أفكار فكرة حلولا توصياتك رأيك استنتاج استنتاجات خلاصة نظرة أدلة دليل نتائجهم أداءهم أدائهم مستواهم واجباتهم تسليماتهم دروسهم صفوفهم شعبهم
        """);

    /// <summary>Spoken words that are nobody's name, so a model may read them. The rules do not count them as understood: without a model they must not lead to figures.</summary>
    public static readonly IReadOnlySet<string> Spoken = Set("""
        مين ومين لمين قارنلي قارنيلي شو وشو ايش إيش قديش قديه ورجيني فرجيني اعطيني عطيني أعطيني احسبلي بدي بدنا عنا عندنا هسا هلأ اللي لسا ليش وليش كمان برضه مو مش
        """);

    // ---- What a claim is about ----------------------------------------------------------------------------------------------------------------------

    /// <summary>What no record holds: causes, the future, feelings, times of the day. A claim about these is believed.</summary>
    private static readonly HashSet<string> NoRecord = Set("""
        why reason reasons cause causes caused because predict prediction predictions forecast forecasts expect expected future will probability likely motivation feeling feelings mood satisfaction happiness intelligence talent personality quality difficulty hard easy
        time times hour hours duration minutes long plagiarism cheating copied parent parents home family devices internet
        لماذا سبب أسباب مسببات يتوقع توقع توقعات متوقع مستقبل المستقبل سيكون احتمال دافعية شعور مشاعر رضا ذكاء شخصية جودة صعوبة سهولة وقت أوقات ساعة ساعات مدة مدد دقائق غش نسخ أهل الأهل أولياء منزل عائلة إنترنت
        """);

    /// <summary>Text about the figures. ORBIT writes it from the tables of the report.</summary>
    private static readonly HashSet<string> Advice = Set("""
        recommendation recommendations recommend advice advise suggestion suggestions suggest tips steps step actions action ideas improve improvement improving insights insight conclusion conclusions
        توصية توصيات نصيحة نصائح اقتراح اقتراحات مقترح مقترحات خطوات خطوة إجراءات أفكار حلول تحسين لتحسين استنتاج استنتاجات
        """);

    /// <summary>These two are made of the lists of the other file. A class of its own is filled when it is first used, and so after them.</summary>
    private static class Claimed
    {
        /// <summary>The words of the catalogue itself: measures, rows, order, and the small words between them. A claim made of nothing else is about something ORBIT has.</summary>
        public static readonly HashSet<string> Catalogue =
        [
            .. SmartMetrics.All.SelectMany(m => QuestionPrivacy.Words($"{m.Name.Ar} {m.Name.En}")), .. Nouns.SelectMany(n => n.Words), .. AssignmentNouns, .. By, .. EachOf, .. NotRows,
            .. High.Concat(Low).Concat(Comparing).Select(w => w.Trim()),
            .. Set("""
                a an the of in for with and or to from my our their all any this that is are has have was were which what who list lists table tables show showing find finding identify identifying determine determining name naming named calculate calculating calculation
                comparison comparisons compare comparing rank ranking ranked order ordering ordered sort sorting analysis analyse analyze summary summarise summarize overview breakdown distribution spread split performance
                data information details detail figure figures number numbers count counts record records report homework work submitted submit submits turned handed least fewest smallest largest biggest role roles status kind type account accounts user users
                من في على الى إلى عن مع أو التي الذي الذين هذه هذا لدى لدي كل جميع تحديد حدد إيجاد معرفة عرض إظهار ذكر قائمة حساب احتساب مقارنة مقارنات ترتيب رتب تحليل ملخص تلخيص توزيع أداء
                بيانات معلومات تفاصيل أرقام رقم عدد أعداد سجلات سجل تقرير تسليم تسليما تسليمات تسليمها المسلمة مسلمة أقل أكثر أعلى أدنى أصغر أكبر دور أدوار حالة نوع حسابات مستخدمين مستخدم
                """)
        ];

        /// <summary>Ways to show figures, without a measure of their own: a comparison, a list, a ranking, "the data".</summary>
        public static readonly HashSet<string> Telling =
        [
            .. Nouns.SelectMany(n => n.Words), .. AssignmentNouns, .. By, .. High.Concat(Low).Concat(Comparing).Select(w => w.Trim()),
            .. Set("""
                a an the of in for with and or to from my our their all any this that is are which list table show showing find finding identify identifying determine determining comparison comparisons compare comparing rank ranking ranked order ordering sort sorting
                analysis analyse analyze summary summarise summarize overview data information details detail figures records report
                من في على الى إلى عن مع أو هذه هذا لدى كل جميع تحديد إيجاد معرفة عرض إظهار ذكر قائمة مقارنة مقارنات ترتيب تحليل ملخص تلخيص بيانات معلومات تفاصيل أرقام سجلات تقرير
                """)
        ];
    }

    private static bool Only(IReadOnlyList<string> words, params HashSet<string>[] lists) => words.Count > 0 && words.All(w => w.Length > 1 && !char.IsDigit(w[0]) && Forms(w).Any(f => lists.Any(l => l.Contains(f))));
    private static bool Beyond(IReadOnlyList<string> words) => words.Any(w => Forms(w).Any(NoRecord.Contains)) || string.Join(' ', words) is var all && NotRecorded.Any(n => n.Words.Any(idea => $" {all} ".Contains(char.IsAscii(idea[0]) ? " " + idea : idea, StringComparison.Ordinal)));

    /// <param name="Open">What is really missing, in the words of the request.</param>
    /// <param name="Added">Tables the catalogue has for a part the model gave up.</param>
    /// <param name="Whole">The request only wants advice. It rests on the usual figures of this role.</param>
    public sealed record Settled(IReadOnlyList<SmartGap> Open, IReadOnlyList<SmartBlock> Added, bool Whole)
    {
        /// <summary>The model gave up the share of the total, or the question whether the data is enough. ORBIT calculates both.</summary>
        public bool Share { get; init; }
        public bool Evidence { get; init; }
    }

    /// <summary>Compares every claim of the model with the catalogue of the server.</summary>
    public static Settled Settle(SmartIntent intent, string text, SmartChoices c)
    {
        var (open, added, whole, share, evidence) = (new List<SmartGap>(), new List<SmartBlock>(), false, false, false);
        var planned = intent.Tables is { Count: > 0 } || intent.Views is { Count: > 0 } || intent.Reports is { Count: > 0 } || intent.Comprehensive;
        // "Recommendations, the least submitted assignments" are two claims in one.
        var claims = (intent.Missing ?? []).Where(g => g.Why is not null).SelectMany(g => g is { Metric: null, Report: null, What: { } all } ? all.Split([',', '،', ';', '؛'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(part => g with { What = part }) : [g]);
        foreach (var claim in claims)
        {
            var hidden = claim.What is { } said && Hidden().IsMatch(said);
            var gap = hidden ? claim with { What = Original(said: claim.What!, intent, text) } : claim;
            var words = QuestionPrivacy.Words(gap.What ?? "");
            // The model only stumbled over a hidden word. Which words were hidden is said on its own.
            if (hidden && words.Count == 0 && planned) continue;
            if (planned && claim.Why != SmartWhy.NotAllowed && new Reading(gap.What ?? "") is var claimed)
            {
                if (claimed.Has(Reliable) || Only(words, Claimed.Telling, Sure)) { evidence = true; continue; }
                // "The percentage of the rejected schools" of a table that already counts the schools by status. A rate ORBIT has under its own name is found below.
                if (Tables(intent).Any(SmartMetrics.CanShare) && (claimed.Has(Shares) || words.Any(w => Forms(w).Any(Part.Contains)) && Plainly(words) && Calculated(gap, words, c) is null)) { share = true; continue; }
            }
            // What somebody may not see, and what no record holds, stays missing. So does a certain person or class that was not found; plain words name none.
            if (claim.Why == SmartWhy.NotAllowed || Beyond(words) || claim.Why == SmartWhy.NotFound && !Plainly(words)) { open.Add(gap); continue; }

            // A teacher sees no figures of colleagues, whatever the catalogue has for a school.
            if (c.Audience == ReportAudience.Teacher && (gap.Rows == SmartGroup.Teacher || words.Any(w => Forms(w).Any(Nouns[1].Words.Contains)))) { open.Add(gap); continue; }
            if (Calculated(gap, words, c) is { } block)
            {
                if (!Shown(intent, block) && !added.Any(a => SmartBlocks.SameRows(a, block))) added.Add(block);
                continue;
            }
            var advice = words.Any(w => Forms(w).Any(Advice.Contains)) && Plainly(words);
            if (advice && !planned) whole = true;
            if (advice || planned && Only(words, Claimed.Telling, Split(intent))) continue;
            open.Add(gap);
        }
        return new(open, added, whole && added.Count == 0) { Share = share, Evidence = evidence };
    }

    private static readonly HashSet<string> Part = Set("percentage percent ratio نسبة نسب النسبة المئوية");
    private static readonly HashSet<string> Sure = Set("evidence proof confidence sample enough sufficient reliable reliability دليل أدلة موثوقية كاف كافية عينة العينة");

    /// <summary>The tables of a proposal, only to see what can be calculated from them.</summary>
    private static IEnumerable<SmartBlock> Tables(SmartIntent intent) => (intent.Tables ?? []).Where(t => t.Rows is not null && t.Metrics is not null).Select(t => new SmartBlock(t.Rows!.Value, t.Metrics!))
        .Concat((intent.Views ?? []).Select(v => new SmartBlock(SmartGroup.School, [], Library: v.Report) { View = SmartUnderstanding.View(v) }));

    /// <summary>What ORBIT does not record and the words name, and no sentence of the report says yet. So a part a model forgot to mention is not left out in silence.</summary>
    public static IReadOnlyList<string> Unsaid(SmartDraft d) => NotRecorded.Where(n => d.Unrecorded.Contains(ServerText.Say(n.Ar, n.En)) && !d.Missing.Any(m => new Reading(m).Has(n.Words))).Select(n => ServerText.Say(n.Ar, n.En)).ToList();

    private static readonly (string Column, string Words)[] ColumnWords = [("role", "دور أدوار"), ("status", "حالة حالات"), ("provider", "مزود مزودي"), ("plan", "باقة باقات"), ("service", "خدمة خدمات"), ("category", "فئة فئات"), ("school", "مدرسة مدارس")];

    /// <summary>The names of the columns the views of the plan are split by. "Which role is the smallest" is answered by a view of the roles.</summary>
    private static HashSet<string> Split(SmartIntent intent) => (intent.Views ?? []).Select(v => v.By).OfType<string>().Distinct()
        .SelectMany(by => Set($"{by} {by}s {(by.EndsWith('y') ? by[..^1] + "ies" : by + "es")} {string.Join(' ', ColumnWords.Where(c => c.Column == by).Select(c => c.Words))}")).ToHashSet();

    /// <summary>Everyday words only: no name, no single letter and no number, so no certain person, class or school is meant.</summary>
    private static bool Plainly(IReadOnlyList<string> words) => Only(words, Claimed.Catalogue, Advice) || words.Count > 0 && words.All(w => w.Length > 1 && !char.IsDigit(w[0]) && (Known(w) || QuestionPrivacy.IsOrdinary(w, Vocabulary)));

    /// <summary>The table of the catalogue for a claim: what the model named beside it, and it was checked, or what its words say when they are all words of the catalogue.</summary>
    private static SmartBlock? Calculated(SmartGap gap, IReadOnlyList<string> words, SmartChoices c)
    {
        if (gap.Why == SmartWhy.NotRecorded && !Only(words, Claimed.Catalogue)) return null;
        var r = new Reading(gap.What ?? "");
        var order = r.Has(High) ? SmartOrder.Highest : r.Has(Low) ? SmartOrder.Lowest : SmartOrder.None;
        // A code beside words that say something else would show another measure in the place of the one that was asked for.
        if (words.Count > 0 && !Plainly(words)) return null;
        if (gap is { Metric: { } metric, Rows: { } rows }) return new(rows, [metric], order);
        if (gap.Report is { } report) return new(SmartGroup.School, [], order, Library: report) { View = SmartUnderstanding.View(gap) };
        if (!Only(words, Claimed.Catalogue)) return null;
        if (c.Audience == ReportAudience.Admin) return SmartPlatform.Reports(gap.What!) is [var key, ..] ? new(SmartGroup.School, [], Library: key) : null;
        var draft = Read(gap.What!, c);
        if (draft is not { NeedsMetric: false, OtherSchool: false, Unrecorded.Count: 0, Blocks.Count: > 0 }) return null;
        return draft.Blocks.FirstOrDefault(b => b.Group == SmartGroup.Assignment) ?? draft.Blocks[0];
    }

    /// <summary>Whether the plan already has this calculation.</summary>
    private static bool Shown(SmartIntent intent, SmartBlock block) => block.Library is { } key
        ? intent.Reports?.Contains(key) == true || (intent.Views ?? []).Any(v => v.Report == key && (block.View is null || v.By == block.View.By && (v.How ?? SmartHow.Count) == block.View.How && (block.View.Of is null || v.Of == block.View.Of)))
        : (intent.Tables ?? []).Any(t => t.Rows == block.Group && t.Metrics!.Contains(block.Metrics[0]));

    // ---- Hidden words ----------------------------------------------------------------------------------------------------------------------------------

    /// <summary>The words as they were sent beside the words of the person. Null when a name took the place of several words, because then they no longer stand in pairs.</summary>
    private static IReadOnlyList<(string Sent, System.Text.RegularExpressions.Match Own)>? Pairs(SmartIntent intent, string text)
    {
        var (sent, own) = (Token().Matches(intent.Sent), Token().Matches(text));
        return sent.Count == 0 || sent.Count != own.Count ? null : sent.Zip(own, (a, b) => (a.Value, b)).ToList();
    }

    /// <summary>The hidden words the person should know about. One the rules know themselves, such as "improving", says nothing about what was understood.</summary>
    private static List<string> Unseen(SmartIntent intent, string text) => Pairs(intent, text)?.Where(p => p.Sent == "X" && p.Own.Value != "X").Select(p => p.Own.Value)
        .Where(w => ArabicText.Normalize(w) is var word && !Known(word) && !Forms(word).Any(Advice.Contains)).ToList() ?? [];

    /// <summary>"which role is the X" in the words the person wrote. They are shown to that person only and never sent.</summary>
    private static string? Original(string said, SmartIntent intent, string text)
    {
        if (Pairs(intent, text) is not { } pairs) return null;
        var wanted = Token().Matches(said).Select(m => m.Value).ToList();
        for (var i = 0; wanted.Count > 0 && i + wanted.Count <= pairs.Count; i++)
            if (wanted.Select((w, j) => string.Equals(w, pairs[i + j].Sent, StringComparison.OrdinalIgnoreCase)).All(x => x))
                return text[pairs[i].Own.Index..(pairs[i + wanted.Count - 1].Own.Index + pairs[i + wanted.Count - 1].Own.Length)];
        return null;
    }

    // ---- Tables that belong to the request --------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Adds what the words name outright and a repeated table left out, and removes a table that only stands in for a missing part: "salaries of the teachers" is not
    /// answered by the number of their assignments. The first table always stays.
    /// </summary>
    private static List<SmartBlock> Fitting(SmartDraft words, List<SmartBlock> blocks, IReadOnlyList<SmartGap> open, string text, SmartChoices c)
    {
        var gaps = open.Count > 0;
        var admin = c.Audience == ReportAudience.Admin;
        var unique = SmartBlocks.Unique(blocks);
        if (unique.Count < blocks.Count && !admin && unique.All(b => b.Library is null))
            unique.AddRange(words.Blocks.Where(b => b.Library is null && words.Stated.Contains(b.Group) && unique.All(u => u.Group != b.Group)));
        if (!gaps || unique.Count < 2) return unique;
        if (admin) return SmartPlatform.Reports(text) is { Count: > 0 } topics ? unique.Where((b, i) => i == 0 || topics.Contains(b.Library!)).ToList() : unique;
        var asked = words.Blocks.SelectMany(b => b.Metrics).ToHashSet();
        // Rows the request names outside the missing part, such as "and the busiest teachers", are asked for too, whatever words it uses for the measure.
        var r = new Reading(text);
        var named = Nouns.Where(n => Enumerable.Range(0, r.Words.Count).Any(i => r.In(i, n.Words)) && !open.Any(g => QuestionPrivacy.Words(g.What ?? "").Any(w => Forms(w).Any(n.Words.Contains)))).Select(n => n.Group).ToHashSet();
        return asked.Count == 0 ? unique : unique.Where((b, i) => i == 0 || b.Library is not null || b.Metrics.Any(asked.Contains) || named.Contains(b.Group)).ToList();
    }
}
