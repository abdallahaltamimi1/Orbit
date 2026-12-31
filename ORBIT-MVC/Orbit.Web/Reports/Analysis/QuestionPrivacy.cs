using System.Text;
using System.Text.RegularExpressions;
using Orbit.Ai.Text;

namespace Orbit.Web.Reports.Analysis;

/// <summary>A person or school this user may see, as a filter of the reports knows it. Id is null when no report can be narrowed to it.</summary>
public sealed record KnownName(ReportFilterType Kind, string? Id, string Name);

/// <summary>A question without names. Labels says who "STUDENT_A" is; that list never leaves the server.</summary>
public sealed record SafeQuestion(string Text, IReadOnlyDictionary<string, KnownName> Labels, IReadOnlyList<KnownName> Known)
{
    /// <summary>A last look at every text before it is sent: a full name may also stand in the name a school gave to a class.</summary>
    public bool Names(string text)
    {
        var words = $" {string.Join(' ', QuestionPrivacy.Words(text))} ";
        return Known.Any(k => QuestionPrivacy.Words(k.Name) is { Count: > 1 } name && words.Contains($" {string.Join(' ', name)} ", StringComparison.Ordinal));
    }
}

/// <summary>
/// Keeps names in a typed question away from a model outside ORBIT. Two steps:
/// 1. A student, teacher or school this person may see is found locally and replaced by a label such as [STUDENT_A].
/// 2. Every word that is left must be an ordinary word of a report question, or a word of ORBIT's own choices (a subject, a class). One unknown word and
///    the question is not sent. So a name ORBIT does not know, a misspelled one or a parent's name also stays here. A list of names could not promise that.
/// </summary>
public sealed partial class QuestionPrivacy(ReportService reports)
{
    [GeneratedRegex(@"[\p{L}\p{M}]+|\p{Nd}+")] private static partial Regex Token();
    [GeneratedRegex(@"\p{Nd}{4}-\p{Nd}{2}-\p{Nd}{2}")] private static partial Regex Day();

    // No word here may also be a common first name. That is why May, June, Mark, Will, Hope, كامل, أمل, نجاح and نيسان are missing.
    private static readonly HashSet<string> Ordinary = Split("""
        a about above academic account accounts activity active additional admin administration after against all almost also among an and answer any applicant applicants application applications are as ask assignment assignments at attention available average averages awaiting
        be been before being below best better between both bottom but by can change changed changes chart class classes classroom compare compared comparison comparisons content could count current currently
        data date day days deadline deadlines did difference different do does doing done due during each engaged engagement english enrolled enrollment enrolment evaluate evaluated evaluation evaluations every explain
        few fewer fewest figure figures find first follow following for from full generally get give given go going good grade grades group groups grow growing growth had has have help high higher highest homework how
        i if improve improved improvement in inactive increase increased indicator indicators into is it its job jobs just know last late lately later least less lesson lessons let like list low lower lowest
        made make many me mean measure metric metrics missing month monthly months more most much my need needed needs never new next no not now number numbers of off on one ones only open or other our out over overall overdue overview own
        participate participation past payment payments pending per percent percentage performance performing period periods plan plans platform please presentation previous progress published
        question questions rank rate rates rather recent recently recommend recommendation recommendations record recorded records recruitment registration registrations rejected report reports request requests result results review
        same school schools second section sections see semester shared she should show shown since so some spread started state status student students subject subjects submission submissions submit submits submitted submitting subscription subscriptions suggest suggestion suggestions summarize summary support
        teacher teachers teaches teaching tell term than that the their them then there these they this those though through time timetable timetables to today together top topic topics total trend trends
        until up us use used user users using vacancies vacancy versus very vs waiting was way we week weekly weeks were what when where whether which while who whose why with within without work workload working worse worst would year yearly years yesterday yet you your
        january february march july september october november december sunday monday tuesday wednesday thursday friday saturday
        هل ما ماذا لكل بكل ولكل ولم وهل وكم وما ومن ولا وهي وهو من منهم منها كم كيف متى أين لماذا أي أية هذا هذه ذلك تلك هؤلاء الذي التي الذين اللواتي هو هي هم أنا نحن أنت
        في عن الى إلى مع بين حتى منذ خلال بعد قبل عند لدى لدي لدينا عندي عندنا حسب ضمن دون غير أو أم ثم انتظار المراجعة متاح متاحة إضافي إضافية يدرس أن إن كان كانت يكون تكون ليس ليست لم لا لن قد كل كلها جميع بعض أكثر أقل أعلى أدنى أكبر أصغر أول آخر أخرى نفس فقط أيضا جدا حاليا الآن اليوم أمس كما مثل بشكل
        أريد أعطني أعطيني اعرض اعرضي عرض أظهر أظهري قارن قارني مقارنة لخص لخصي ملخص تلخيص اشرح حلل تحليل اذكر ساعدني اقترح اقتراح اقتراحات توصية توصيات يمكن يمكنني يجب يحتاج تحتاج يحتاجون يحتاجوا يحتاجها أحتاج
        تقرير تقارير بيانات رقم أرقام عدد أعداد نسبة نسب معدل متوسط مجموع إجمالي مؤشر مؤشرات فرق تغير تغيرت تغيير يتغير تتغير ارتفع ارتفعت انخفض انخفضت تطور تطورت تحسن تحسنت تراجع تراجعت نمو تنمو ينمو اتجاه نتيجة نتائج حالة حالتها حالات وضع توزيع يتوزع تتوزع موجودة موجود
        طالب طالبة طلاب طلبة طالبات طلابي طلبتي معلم معلمة معلمين معلمون معلمات مدرسة مدارس مدرستي مدرستنا صف صفوف صفي صفوفي شعبة شعب شعبي شعبتي مادة مواد موادي فصل سنة سنوات عام دراسي دراسية أكاديمي أكاديمية
        واجب واجبات واجباتي أداء أدائي تقدمي تقدم درس دروس موضوع مواضيع تسليم تسليمات تسليمها تسليما سلم سلموا يسلم يسلموا تسلم أسلم أسلمها أسلمه سلمت المسلمة متأخر متأخرة متأخرين متأخرون تأخير موعد مواعيد انتهى مفقود ناقص
        تفاعل تفاعلا تفاعلي تفاعلهم متفاعل نشاط نشاطا أنشطة نشط نشطة نشطين مشاركة مشاركات مشاركتهم تقييم تقييمات متابعة عبء أعباء تدريس إسناد جدول جداول تسجيل تسجيلات تسجيلها مسجل مسجلين
        منصة مستخدم مستخدمين مستخدمون حساب حسابات اشتراك اشتراكات خطة خطط دفع دفعة مدفوعات إيراد إيرادات طلب طلبات شاغر شواغر وظيفة وظائف توظيف متقدم متقدما متقدمين متقدمون إدارة
        شهر أشهر شهري أسبوع أسبوعي أسابيع يوم أيام فترة فترات وقت زمن مدة ماضي ماضية حالي حالية سابق سابقة قادم جديد جديدة أولى ثانية ثاني ثالث تاسع عاشر حادي ثامن سابع سادس خامس رابع عشر
        كانون شباط أيار حزيران تموز آب أيلول تشرين يناير فبراير مارس أبريل يونيو يوليو أغسطس سبتمبر أكتوبر نوفمبر ديسمبر
        """);
    private static readonly string[] Joined = ["وال", "بال", "كال", "فال", "ولل", "لل", "ال", "و", "ف", "ب", "ك", "ل"];
    // "على" (on) and the name "علي" are the same word once the letters are unified, so this one is decided by its spelling.
    internal const string On = "على";

    private static HashSet<string> Split(string words) => words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(ArabicText.Normalize).ToHashSet();

    internal static List<string> Words(string text) => Token().Matches(text).Select(m => ArabicText.Normalize(m.Value)).Where(w => w.Length > 0).ToList();

    /// <summary>Null when the question must not leave ORBIT.</summary>
    public async Task<SafeQuestion?> PrepareAsync(ReportSession session, string question, IReadOnlyList<ReportListItem> available, CancellationToken ct) =>
        await KnownAsync(session, available, ct) is { } own ? Protect(question, own.Names, own.Choices) : null;

    /// <summary>The same, and when the question itself must stay here, a second version of it in which the unusual words are hidden.</summary>
    /// <param name="vocabulary">More everyday words that are nobody's name.</param>
    public async Task<(SafeQuestion? Safe, bool Hidden)> PrepareAsync(ReportSession session, string question, string masked, IReadOnlySet<string> vocabulary, IReadOnlyList<ReportListItem> available, CancellationToken ct)
    {
        if (await KnownAsync(session, available, ct) is not { } own) return (null, false);
        own.Choices.UnionWith(vocabulary);
        return Protect(question, own.Names, own.Choices) is { } whole ? (whole, false) : (Protect(masked, own.Names, own.Choices), true);
    }

    /// <summary>The names this person may see, and the words of ORBIT's own choices. Null when they cannot be read.</summary>
    private async Task<(List<KnownName> Names, HashSet<string> Choices)?> KnownAsync(ReportSession session, IReadOnlyList<ReportListItem> available, CancellationToken ct)
    {
        // The reports themselves say whom this person may see, with the same access check as always.
        string[] sources = session.Audience switch
        {
            ReportAudience.School => ["participation", "assignments"], ReportAudience.Teacher => ["student", "my-classes"], ReportAudience.Admin => ["academic-activity"], _ => [MyProgressReport.ReportKey]
        };
        var (known, choices) = (new List<KnownName>(), new HashSet<string>());
        foreach (var key in sources)
        {
            var (report, _) = await reports.RunAsync(session.UserId, key, new ReportQuery { School = session.Page.School, Year = session.Page.Year }, ct, session.Audience);
            if (report is null) return null;   // without the names nothing can be promised
            foreach (var filter in report.View.Filters)
                foreach (var option in filter.Options)
                    if (ReportTools.Private(filter.Type)) known.Add(new(filter.Type, option.Value, option.Label.Split(" · ")[0]));   // a student is listed as "name · class · code"
                    else choices.UnionWith(Words(option.Label));
            // A manager has no filter for one student, so the name is only hidden.
            if (session.Audience == ReportAudience.School && report.View.Columns.Any(c => c is { Key: "name", Kind: ReportValueKind.Person }))
                known.AddRange(report.AllRows.Select(r => r.Values.GetValueOrDefault("name")).OfType<string>().Select(name => new KnownName(ReportFilterType.Student, null, name)));
        }
        foreach (var item in available) choices.UnionWith(Words(item.Title));
        return (known.Distinct().ToList(), choices);
    }

    private sealed record Found(int Start, int End, string Before, HashSet<string> Words);

    /// <summary>The rule itself, without a database.</summary>
    public static SafeQuestion? Protect(string question, IReadOnlyList<KnownName> known, IReadOnlySet<string> choices)
    {
        if (question.Contains('@')) return null;
        var digits = Day().Replace(question, " ");
        if (digits.Count(char.IsDigit) > 8 || Token().Matches(digits).Any(m => char.IsDigit(m.Value[0]) && m.Length > 4)) return null;   // a phone or student number

        var people = known.Select(k => (Name: k, Words: Words(k.Name).Where(w => w.Length > 1 && !char.IsDigit(w[0])).ToHashSet())).ToList();
        // Any part of a person's name counts, also when it is an ordinary word. Of a school's name ("Cedar School") only the part that is not ordinary.
        var parts = people.SelectMany(p => p.Name.Kind == ReportFilterType.School ? p.Words.Where(w => !Allowed(w, choices)) : p.Words).ToHashSet();
        var found = new List<Found>();
        foreach (Match token in Token().Matches(question))
        {
            var word = ArabicText.Normalize(token.Value);
            if (word.Length == 0) continue;
            var next = found.Count > 0 && string.IsNullOrWhiteSpace(question[found[^1].End..token.Index]) ? found[^1] : null;
            // Inside a full name, the ordinary part belongs to it too: "Cedar School".
            var continues = next is not null && people.Any(p => p.Words.Contains(word) && next.Words.IsSubsetOf(p.Words));
            var before = parts.Contains(word) || continues ? "" : Joined.FirstOrDefault(j => word.Length - j.Length >= 3 && word.StartsWith(j, StringComparison.Ordinal) && parts.Contains(word[j.Length..]));
            if (before is null || token.Value == On && !continues)
            {
                if (!char.IsDigit(word[0]) && word.Length > 1 && token.Value != On && !Allowed(word, choices)) return null;
                continue;
            }
            // "Basma Nabil" is one name. "بسمة وفارس" are two, because the second has its own "and".
            if (next is not null && before.Length == 0) { next.Words.Add(word); found[^1] = next with { End = token.Index + token.Length }; }
            else found.Add(new(token.Index, token.Index + token.Length, before, [word[before.Length..]]));
        }

        var labels = new Dictionary<string, KnownName>();
        var (text, at) = (new StringBuilder(), 0);
        foreach (var name in found)
        {
            var fits = people.Where(p => name.Words.IsSubsetOf(p.Words)).ToList();
            if (fits.Count > 1 && fits.Where(p => p.Words.Count == name.Words.Count).ToList() is { Count: 1 } exact) fits = exact;
            if (fits.Count != 1 || labels.Count == 20) return null;   // which "Ahmad" is not something to guess
            var who = fits[0].Name;
            var label = labels.FirstOrDefault(l => l.Value == who).Key ?? $"{who.Kind.ToString().ToUpperInvariant()}_{(char)('A' + labels.Count)}";
            labels[label] = who;
            text.Append(question, at, name.Start - at).Append(name.Before.Length > 0 ? name.Before + " " : "").Append('[').Append(label).Append(']');
            at = name.End;
        }
        return new SafeQuestion(text.Append(question, at, question.Length - at).ToString(), labels, known);
    }

    /// <summary>The same rule with a longer list of everyday words. The assistant uses it to hide every other word of a question.</summary>
    internal static bool IsOrdinary(string normalized, IReadOnlySet<string> more) => Allowed(normalized, more);

    private static bool Allowed(string word, IReadOnlySet<string> choices)
    {
        bool Is(string w) => Ordinary.Contains(w) || choices.Contains(w);
        return Is(word) || Joined.Any(j => word.Length - j.Length >= 3 && word.StartsWith(j, StringComparison.Ordinal) && Is(word[j.Length..]));
    }
}
