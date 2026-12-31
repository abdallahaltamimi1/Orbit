using System.Globalization;
using System.Text.RegularExpressions;
using Orbit.Ai.Text;
using Orbit.Web.Areas.School.Models.AcademicYears;

namespace Orbit.Web.Reports.Analysis.Smart;

public sealed record SmartGrade(Guid Id, string Name, int? Level);
public sealed record SmartSection(Guid Id, string Name, Guid Grade, string Label);
/// <param name="Names">Every spelling ORBIT knows, for example the Arabic and the English name of a subject.</param>
public sealed record SmartNamed(Guid Id, string Label, IReadOnlyList<string> Names);

/// <summary>What the signed-in manager may choose from. Words are only ever matched against this list, so another school's class cannot be found.</summary>
public sealed record SmartChoices(Guid Year, DateOnly Start, DateOnly End, DateOnly Today, string School, IReadOnlyList<SmartNamed> Years, IReadOnlyList<SmartGrade> Grades,
    IReadOnlyList<SmartSection> Sections, IReadOnlyList<SmartNamed> Subjects, IReadOnlyList<SmartNamed> Teachers)
{
    /// <summary>For whom the choices are. A teacher has only the own classes and subjects here, and no list of colleagues.</summary>
    public ReportAudience Audience { get; init; } = ReportAudience.School;
    /// <summary>The students of the school in this year, or of the teacher's own classes. Used to find a named student and never sent to a model.</summary>
    public IReadOnlyList<SmartNamed> Students { get; init; } = [];
    /// <summary>How many students are in each class now. It explains why a class has no figures.</summary>
    public IReadOnlyDictionary<Guid, int> Enrolled { get; init; } = new Dictionary<Guid, int>();
}

/// <summary>What was understood from the words. Everything here is still a proposal: <see cref="SmartReportPlanner"/> checks it.</summary>
public sealed class SmartDraft
{
    public List<SmartBlock> Blocks { get; set; } = [];
    public bool Comprehensive { get; set; }
    /// <summary>"The best students": best at what?</summary>
    public bool NeedsMetric { get; set; }
    /// <summary>The words compare places without saying in what, so the metrics are ORBIT's usual ones. A change of an earlier report keeps that report's metrics instead.</summary>
    public bool AssumedMetrics { get; set; }
    /// <summary>"Monthly": a report about one month, or months beside each other.</summary>
    public bool Monthly { get; set; }
    public SmartGroup? GroupBy { get; set; }
    /// <summary>What the words name outright as the rows, such as "each section" or "which assignments".</summary>
    public List<SmartGroup> Stated { get; set; } = [];
    public SmartOrder Order { get; set; }
    public int? Top { get; set; }

    public Guid? Year { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public bool SemesterAsked { get; set; }
    public int? Semester { get; set; }
    public List<Guid> Grades { get; set; } = [];
    public List<Guid> Sections { get; set; } = [];
    public List<Guid> Subjects { get; set; } = [];
    /// <summary>More than one when the words fit several teachers.</summary>
    public List<SmartNamed> Teachers { get; set; } = [];

    /// <summary>More than one when the words fit several students.</summary>
    public List<SmartNamed> Students { get; set; } = [];

    public bool Compare { get; set; }
    /// <summary>The days to compare with, when the request names them.</summary>
    public SmartDays? Against { get; set; }
    /// <summary>The first days of the months the request names one by one, such as "November" and "December". Empty for a period "from October to December".</summary>
    public List<DateOnly> Months { get; set; } = [];
    /// <summary>The share each row has of the total was asked for.</summary>
    public bool Share { get; set; }
    /// <summary>Whether there is enough data to rely on was asked.</summary>
    public bool Evidence { get; set; }
    /// <summary>The request names the month before, so the period itself must be a month.</summary>
    public bool CompareMonth { get; set; }
    /// <summary>"Also show ...": keeps the tables that are there.</summary>
    public bool Adds { get; set; }
    public bool? Arabic { get; set; }

    public bool OtherSchool { get; set; }
    /// <summary>The request speaks about teachers. A teacher sees no figures of colleagues.</summary>
    public bool NamesTeachers { get; set; }
    /// <summary>A grade that the chosen year does not have.</summary>
    public List<string> UnknownPlaces { get; set; } = [];
    /// <summary>Things ORBIT does not record, such as attendance.</summary>
    public List<string> Unrecorded { get; set; } = [];
    /// <summary>Words that changed nothing. They are named in the report, and they are the reason to ask a model.</summary>
    public List<string> Unknown { get; set; } = [];
    /// <summary>Words a model outside ORBIT did not get, because they could be a name.</summary>
    public List<string> Unseen { get; set; } = [];
    /// <summary>A model chose what the report shows. The first table is then its main answer.</summary>
    public bool Planned { get; set; }
    /// <summary>Parts of the request the report will not have, each as a finished sentence.</summary>
    public List<string> Missing { get; set; } = [];
    /// <summary>No model read the request. The rules know fewer words, so the report says that it was made this way.</summary>
    public bool RulesOnly { get; set; }
    /// <summary>Which filters a model read from the request, for the reader of the report.</summary>
    public string? Read { get; set; }

    public bool HasScope => Year is not null || From is not null || To is not null || SemesterAsked || Grades.Count + Sections.Count + Subjects.Count + Teachers.Count + Students.Count > 0;
}

/// <summary>
/// Understands a request by its words, in Arabic and English, without a model. It is the first step for every request: places and dates come from here, and the
/// whole report does when no model may be asked or none answers. What a model reads is added by <see cref="Apply"/>. It works on whole ideas (a metric, what the rows are, a period, a place),
/// not on fixed sentences.
/// </summary>
public static partial class SmartRequestReader
{
    [GeneratedRegex(@"\p{Nd}{4}[-/]\p{Nd}{1,2}[-/]\p{Nd}{1,2}|\p{Nd}{1,2}[-/]\p{Nd}{1,2}[-/]\p{Nd}{4}")] private static partial Regex Day();
    [GeneratedRegex(@"[\p{L}\p{M}]+|\p{Nd}+")] private static partial Regex Token();

    private static readonly string[] Joined = ["وال", "بال", "كال", "فال", "ولل", "لل", "ال", "و", "ف", "ب", "ك", "ل"];

    private static HashSet<string> Set(string words) => words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(ArabicText.Normalize).ToHashSet();
    private static string[] List(string words) => words.Split('|').Select(ArabicText.Normalize).ToArray();

    // ---- The nouns that say what the rows are ------------------------------------------------------------------------------------------------
    private static readonly (SmartGroup Group, HashSet<string> Words)[] Nouns =
    [
        (SmartGroup.Student, Set("student students pupil pupils learner learners طالب طالبة طلاب طلبة طالبات تلاميذ")), (SmartGroup.Teacher, Set("teacher teachers معلم معلمة معلمين معلمون معلمات مدرسين مدرسون")),
        (SmartGroup.Section, Set("section sections class classes classroom classrooms شعبة شعب")), (SmartGroup.Grade, Set("grade grades صف صفوف")),
        (SmartGroup.Subject, Set("subject subjects course courses مادة مواد")), (SmartGroup.Month, Set("month months شهر أشهر شهور")), (SmartGroup.Week, Set("week weeks أسبوع أسابيع"))
    ];
    // An assignment is a row only where the words ask for the assignments themselves: "assignments" mostly only names the measure ("submission of assignments by section").
    private static readonly HashSet<string> AssignmentNouns = Set("assignment assignments واجب واجبات"), EachOf = Set("by per each every which what حسب لكل أي أية"), NotRows = Set("submission submissions rate rates completion evaluation evaluations average mark marks");
    private static readonly HashSet<string> By = Set("by per each every across between compare comparing among حسب لكل كل بين عبر وفق قارن مقارنة");

    // ---- Ideas. An English entry must start a word; an Arabic one may stand inside a longer word ("وتسليماتهم") -------------------------------
    private static readonly string[] Engagement = List("engag|participat|active |activity|activities|interact|تفاعل|مشارك|نشاط|نشيط|نشط|أنشطة");
    private static readonly string[] Contents = List("content|publish|lesson|material|post |posts |محتوى|نشر|منشور|دروس|خطط الدروس");
    private static readonly string[] Submissions = List("submission|submit|assignment|homework|تسليم|واجب|سلموا|يسلم");
    private static readonly string[] MissingWork = List("missing|not submit|not been submitted|did not submit|unsubmitted|overdue|ناقص|لم يسلم|لم تسلم|غير مسلم|مفقود|عدم تسليم|بدون تسليم|المتراكم");
    private static readonly string[] Repeated = List("repeated|frequent|recurring|multiple missing|متكرر|تكرار|أكثر من مرة|بشكل متكرر");
    private static readonly string[] LateWork = List("late |lateness|delayed|متأخر|تأخر|تأخير");
    private static readonly string[] AssignmentMarks = List("evaluation|evaluated|تقييم الواجب|تقييمات الواجب|تقييم واجب");
    private static readonly string[] Assessment = List("assessment|exam|test |tests |quiz|اختبار|امتحان|تقييمات|التقييم المدرسي|التقييم ");
    private static readonly string[] Results = List("mark |marks |score|achievement|grade average|علامات|درجات|تحصيل|معدلات");
    /// <summary>"Results" alone can mean any figure, so it never chooses one.</summary>
    private static readonly string[] AnyResults = List("result|نتائج");
    private static readonly string[] Complete = List("complet|إكمال|اكتمال|استكمال|إنجاز");
    private static readonly string[] Performance = List("perform|أداء");
    private static readonly string[] Whole = List("comprehensive|overall|full report|complete report|general report|school performance|school summary|summary of the school|شامل|شاملة|أداء المدرسة|أداء مدرس|ملخص المدرسة|ملخص أداء|الأداء العام|تقرير عام");
    private static readonly string[] FollowUp = List("follow up|follow-up|at risk|need attention|needs attention|need support|need help|struggling|متابعة|يحتاجون|يحتاج إلى|بحاجة|دعم أكاديمي|معرضين");
    private static readonly string[] Judging = List("best |worst|weak|strong|good |excellent|top student|top teacher|outstanding|أفضل|أسوأ|أضعف|ضعيف|ضعاف|متميز|ممتاز|متفوق|أقوى");
    private static readonly string[] High = List("highest|most |top |best |greatest|largest|أعلى|أكثر|أفضل|أكبر|الأوائل");
    private static readonly string[] Low = List("lowest|least |fewest|worst|bottom|smallest|أقل|أدنى|أدناها|أسوأ|أضعف");
    private static readonly string[] Trend = List("monthly|by month|over time|trend|month by month|شهريا|شهري|عبر الزمن|تطور|مع الوقت|على مدار");
    private static readonly string[] Weekly = List("weekly|by week|week by week|أسبوعيا|أسبوعي");
    private static readonly string[] Adding = List("add |also|include|including|as well|plus |أضف|أضيف|أيضا|ضمن |شمل|تضمين|إضافة");
    private static readonly string[] Except = List("except|excluding|other than|without grade|without the|باستثناء|ما عدا|ماعدا|عدا ");
    private static readonly string[] Comparing = List("compar|versus|vs |قارن|مقارن");
    /// <summary>A part of the whole. "نسبة" alone is missing, because it also begins the name of every rate.</summary>
    private static readonly string[] Shares = List("share of|shares|proportion|portion|percentage of the total|percent of the total|of the total|نصيب|حصة كل|من المجموع|من الإجمالي|من إجمالي|من مجموع");
    /// <summary>Whether the data is enough to rely on.</summary>
    private static readonly string[] Reliable = List("enough evidence|enough data|enough records|enough information|sufficient|reliab|rely on|trustworthy|statistically|كافية|كاف |كافيا|موثوق|الاعتماد عليه|الاعتماد عليها|يعتمد عليه|يعتمد عليها|نعتمد عليه|نعتمد عليها");
    private static readonly string[] Others = List("another school|other school|all schools|every school|different school|neighbouring school|neighboring school|مدرسة أخرى|مدارس أخرى|المدارس الأخرى|المدرسة الأخرى|كل المدارس|جميع المدارس|مدرسة ثانية|المدرسة المجاورة");

    /// <summary>Things people ask for that ORBIT does not record. A report never fills them with something similar.</summary>
    private static readonly (string[] Words, string Ar, string En)[] NotRecorded =
    [
        (List("attendance|absen|حضور|غياب|الغائب"), "الحضور والغياب", "attendance"), (List("salar|payroll|راتب|رواتب"), "الرواتب", "salaries"),
        (List("fee |fees |tuition|رسوم|أقساط"), "الرسوم المدرسية", "school fees"), (List("behavio|disciplin|misconduct|سلوك|انضباط"), "السلوك", "behaviour"),
        (List("bus |buses|transport|باص|حافلات|مواصلات"), "المواصلات", "transport"), (List("medical|health|allerg|صحي|طبي|أمراض"), "الصحة", "health"),
        (List("parent|guardian|أولياء|ولي أمر"), "أولياء الأمور", "parents"), (List("ai tutor|tutor usage|المساعد الذكي"), "استخدام الطالب للمساعد الذكي (خاص بالطالب)", "a student's use of the AI tutor (private)")
    ];

    // More everyday words of requests, beside the list of QuestionPrivacy.
    private static readonly HashSet<string> Everyday = Set("""
        generate create produce prepare build make display top bottom five ten chart graph table bar line repeated frequent educational content publish published publishing posted post posts material materials
        assessment assessments completion completed complete comprehensive overall analysis analyze analyse academic followup recommend practical identify determine provide including include excluding except also add group grouped grouping
        exam exams test tests quiz quizzes mark marks score scores result achievement percentage ranked ranking versus weekly daily monthly term trend learners pupils pupil learner attention support risk struggling behind
        highlight focus based actual detailed detail brief short customized custom using used across among respect regarding concerning related terms both only just engaged engaging lateness repeatedly multiple times once ever
        course courses comparison comparing interact interaction interactions homework homeworks assignments outstanding excellent good weak strong best worst please kindly want need would could like see view look whole entire full arabic english language
        أنشئ أنشئي اعمل حضر جهز ولد أصدر حدد استخرج بين وضح مخطط رسم بياني جدولا متكرر متكررة متكررا المتكررة تعليمي تعليمية التعليمي محتوى نشر نشروا نشرا ينشر منشور منشورات تقييمات اختبار اختبارات امتحان امتحانات إكمال اكتمال استكمال إنجاز
        شامل شاملة شاملا تحليلي مفصل مفصلة مختصر مخصص مخصصة عملية توصيات أكاديميا الأكاديمية متابعتهم دعم خطر معرضين علامات درجات تحصيل نتائج معدلات أفضل أسوأ أضعف أضف أضيف تضمين يشمل تشمل شمل شاملا باستثناء عدا جمع مجمعة تجميع
        أسبوعيا شهريا يوميا سنوي سنويا فصلي الفصول الترتيب ترتيب مرتبة مرتبين الأوائل أيضا كذلك فقط الأخير الأخيرة المنشورة الناقصة ناقصة نواقص مفقودة مفقود مفقودات تعثر متعثرين ضعف قوة نقاط أبرز أهم مستوى مستويات قائمة أسماء
        مدرستي مدرسة المدرسة عام عامة خمسة ثلاثة أربعة عشرة ستة سبعة ثمانية تسعة خمس ثلاث أربع ست سبع ثمان تسع تلاميذ مدرسين مدرسون بحسب وفق بناء استنادا عبر مدار إلى حتى كانوا الذين اللاتي لديهم لديها عندهم يحتاجون بحاجة
        نصيب حصة حصته نصيبه نصيبها المجموع واي عاجلة عاجل عاجلا
        باللغة اللغة بالعربية بالإنجليزية العربية الإنجليزية آذار نيسان
        three four six seven eight nine two one april may first second third
        """);

    private static readonly Dictionary<string, int> NumberWords = Numbers();
    private static Dictionary<string, int> Numbers()
    {
        var words = new Dictionary<string, int>();
        var lists = new[] { "one|two|three|four|five|six|seven|eight|nine|ten", "واحد|اثنين|ثلاثة|أربعة|خمسة|ستة|سبعة|ثمانية|تسعة|عشرة", "واحدة|اثنتين|ثلاث|أربع|خمس|ست|سبع|ثمان|تسع|عشر" };
        foreach (var list in lists) { var all = List(list); for (var i = 0; i < all.Length; i++) words[all[i]] = i + 1; }
        return words;
    }

    private static readonly (string Word, string? Second, int Month)[] Months =
        [.. new (string, string?, int)[]
        {
            ("january", null, 1), ("february", null, 2), ("march", null, 3), ("april", null, 4), ("may", null, 5), ("june", null, 6), ("july", null, 7), ("august", null, 8), ("september", null, 9), ("october", null, 10), ("november", null, 11), ("december", null, 12),
            ("كانون", "الثاني", 1), ("شباط", null, 2), ("آذار", null, 3), ("نيسان", null, 4), ("أيار", null, 5), ("حزيران", null, 6), ("تموز", null, 7), ("آب", null, 8), ("أيلول", null, 9), ("تشرين", "الأول", 10), ("تشرين", "الثاني", 11), ("كانون", "الأول", 12),
            ("يناير", null, 1), ("فبراير", null, 2), ("مارس", null, 3), ("أبريل", null, 4), ("مايو", null, 5), ("يونيو", null, 6), ("يوليو", null, 7), ("أغسطس", null, 8), ("سبتمبر", null, 9), ("أكتوبر", null, 10), ("نوفمبر", null, 11), ("ديسمبر", null, 12)
        }.Select(m => (ArabicText.Normalize(m.Item1), m.Item2 is null ? null : ArabicText.Normalize(m.Item2), m.Item3))];

    // ---- The text while it is read -----------------------------------------------------------------------------------------------------------

    /// <summary>The words of the request, and which of them already mean something ("7" in "Grade 7" is not a number of students).</summary>
    private sealed class Reading(string text)
    {
        public readonly List<string> Words = Token().Matches(text).Select(m => ArabicText.Normalize(m.Value)).Where(w => w.Length > 0).ToList();
        public readonly HashSet<int> Used = [];
        private readonly string all = " " + string.Join(' ', Token().Matches(text).Select(m => ArabicText.Normalize(m.Value))) + " ";

        public bool Has(IEnumerable<string> ideas) => ideas.Any(Has);
        private bool Has(string idea) => all.Contains(char.IsAscii(idea[0]) ? " " + idea.Replace('-', ' ') : idea, StringComparison.Ordinal);
        /// <summary>Where the words of an idea stand; -1 when they do not.</summary>
        public int Find(params string[] words)
        {
            for (var i = 0; i + words.Length <= Words.Count; i++)
                if (Enumerable.Range(0, words.Length).All(j => Is(i + j, words[j]))) return i;
            return -1;
        }
        public bool Is(int at, string word) => at >= 0 && at < Words.Count && Forms(Words[at]).Contains(word);
        public bool In(int at, HashSet<string> words) => at >= 0 && at < Words.Count && Forms(Words[at]).Any(words.Contains);
        public void Use(int from, int count) { for (var i = 0; i < count; i++) Used.Add(from + i); }
    }

    /// <summary>The word itself and the word without a joined "and", "in" or "the".</summary>
    private static IEnumerable<string> Forms(string word) =>
        Joined.Where(j => word.Length - j.Length >= 2 && word.StartsWith(j, StringComparison.Ordinal)).Select(j => word[j.Length..]).Prepend(word);

    private static int? NumberAt(Reading r, int at) => at < 0 || at >= r.Words.Count ? null : int.TryParse(r.Words[at], CultureInfo.InvariantCulture, out var n) ? n : Forms(r.Words[at]).Select(w => NumberWords.TryGetValue(w, out var v) ? v : (int?)null).FirstOrDefault(v => v is not null);

    // ---- Reading -----------------------------------------------------------------------------------------------------------------------------

    public static SmartDraft Read(string text, SmartChoices choices)
    {
        var draft = new SmartDraft();
        var days = new List<DateOnly>();
        text = Day().Replace(text, m => { if (DateOf(ArabicText.Normalize(m.Value)) is { } day) { days.Add(day); return " "; } return m.Value; });
        var r = new Reading(text);

        Language(r, draft);
        draft.OtherSchool = r.Has(Others) || NamesOtherSchool(r, choices);
        foreach (var (words, ar, en) in NotRecorded) if (r.Has(words)) draft.Unrecorded.Add(ServerText.Say(ar, en));
        Periods(r, draft, choices, days);
        Places(r, draft, choices);
        Names(r, draft, choices);
        if (r.Has(Except)) Turn(draft, choices);
        draft.Adds = r.Has(Adding);
        Topic(r, draft);
        for (var i = 0; i < r.Words.Count; i++)
            if (!r.Used.Contains(i) && r.Words[i].Length > 1 && !Known(r.Words[i])) draft.Unknown.Add(r.Words[i]);
            else if (!r.Used.Contains(i) && int.TryParse(r.Words[i], out _)) draft.Unknown.Add(r.Words[i]);
        return draft;
    }

    /// <summary>The request with every word that is not an everyday word of reports replaced by "X", for a model outside ORBIT. It uses the strict list of QuestionPrivacy and the given words.</summary>
    public static string Masked(string text, IReadOnlySet<string> words) => Token().Replace(text, m => char.IsDigit(m.Value[0]) || m.Value == QuestionPrivacy.On || ArabicText.Normalize(m.Value) is { } word && (word.Length < 2 || QuestionPrivacy.IsOrdinary(word, words)) ? m.Value : "X");

    private static bool Known(string word) => QuestionPrivacy.IsOrdinary(word, Everyday) || QuestionPrivacy.IsOrdinary(word, Common);

    private static DateOnly? DateOf(string text)
    {
        var parts = text.Split('-', '/').Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();
        var (year, month, day) = parts[0] > 31 ? (parts[0], parts[1], parts[2]) : (parts[2], parts[1], parts[0]);
        return year is > 1900 and < 2200 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month) ? new DateOnly(year, month, day) : null;
    }

    /// <summary>"In Arabic" is the language of the report and not the subject Arabic.</summary>
    private static void Language(Reading r, SmartDraft draft)
    {
        foreach (var (word, arabic) in new[] { ("arabic", true), ("english", false), ("عربيه", true), ("انجليزيه", false) })
            for (var i = 0; i < r.Words.Count; i++)
                if (r.Is(i, word) && (r.Is(i - 1, "in") || r.Is(i + 1, "report") || r.Is(i + 1, "language") || r.Is(i - 1, "لغه") || r.Words[i].StartsWith("بال", StringComparison.Ordinal)))
                {
                    draft.Arabic = arabic;
                    r.Use(r.Is(i - 1, "لغه") ? i - 1 : i, r.Is(i - 1, "لغه") ? 2 : 1);
                }
    }

    /// <summary>"Cedar School" where Cedar is not this school. Whether such a school exists is neither checked nor told.</summary>
    private static bool NamesOtherSchool(Reading r, SmartChoices choices)
    {
        var own = QuestionPrivacy.Words(choices.School).ToHashSet();
        bool Strange(int at) => at >= 0 && at < r.Words.Count && r.Words[at].Length > 2 && !char.IsDigit(r.Words[at][0]) && !Known(r.Words[at]) && !Forms(r.Words[at]).Any(own.Contains) &&
            !choices.Subjects.Concat(choices.Teachers).SelectMany(s => s.Names).SelectMany(QuestionPrivacy.Words).Any(w => Forms(r.Words[at]).Contains(w));
        for (var i = 0; i < r.Words.Count; i++)
            if (r.Words[i] is "school" && (Strange(i - 1) || Strange(i + 1)) || r.Is(i, "مدرسه") && Strange(i + 1)) return true;
        return false;
    }

    private static void Periods(Reading r, SmartDraft d, SmartChoices c, List<DateOnly> days)
    {
        var comparing = r.Has(Comparing);
        void Take(DateOnly from, DateOnly to) => (d.From, d.To) = (from, to < c.Today || from > c.Today ? to : c.Today);
        static DateOnly First(DateOnly day) => new(day.Year, day.Month, 1);
        bool Said(string phrases)
        {
            foreach (var phrase in List(phrases))
                if (r.Find(phrase.Split(' ')) is >= 0 and var at) { r.Use(at, phrase.Split(' ').Length); return true; }
            return false;
        }

        // Another academic year, by its name ("2025/2026") or as "last year".
        foreach (var year in c.Years)
        {
            var name = QuestionPrivacy.Words(year.Label).ToArray();
            if (name.Length > 1 && r.Find(name) is >= 0 and var at) { d.Year = year.Id; r.Use(at, name.Length); }
        }
        if (Said("last year|previous year|السنة الماضية|العام الماضي|السنة السابقة|العام السابق"))
        {
            d.Year = c.Years.SkipWhile(y => y.Id != c.Year).Skip(1).FirstOrDefault()?.Id ?? d.Year;
            if (c.Years.Count == 0) Take(new(c.Today.Year - 1, 1, 1), new(c.Today.Year - 1, 12, 31));
        }
        // The whole platform has no academic years, so there a year is a calendar year.
        if (Said("this year|current year|academic year|school year|السنة الحالية|هذه السنة|العام الدراسي|السنة الدراسية|هذا العام") && c.Years.Count == 0) Take(new(c.Today.Year, 1, 1), c.Today);

        if (days.Count >= 2) (d.From, d.To) = (days.Min(), days.Max());
        else if (days.Count == 1)
            {
            var open = r.Has(List("since|from |after |منذ|ابتداء|بعد"));
            var until = !open && r.Has(List("until|before |up to|حتى|قبل"));
            (d.From, d.To) = (until ? (DateOnly?)null : days[0], open ? (DateOnly?)null : days[0]);
        }

        // The month before belongs to the comparison when the request compares, and is the period itself when it does not.
        var before = Said("last month|previous month|prior month|past month|الشهر الماضي|الشهر السابق|الشهر الفائت");
        if (before && comparing) (d.Compare, d.CompareMonth) = (true, true);
        else if (before) Take(First(c.Today).AddMonths(-1), First(c.Today).AddDays(-1));
        if (Said("this month|current month|the month|هذا الشهر|الشهر الحالي|الشهر الجاري")) Take(First(c.Today), First(c.Today).AddMonths(1).AddDays(-1));
        var sunday = c.Today.AddDays(-(int)c.Today.DayOfWeek);
        if (Said("last week|previous week|past week|الأسبوع الماضي|الأسبوع السابق")) { if (comparing && d.From is null && r.Find("this", "week") >= 0) d.Compare = true; else Take(sunday.AddDays(-7), sunday.AddDays(-1)); }
        if (Said("this week|current week|هذا الأسبوع|الأسبوع الحالي")) Take(sunday, sunday.AddDays(6));
        if (Said("today|اليوم")) Take(c.Today, c.Today);
        if (Said("previous period|prior period|period before|last period|الفترة السابقة|الفترة الماضية")) d.Compare = true;

        // "The last 30 days".
        for (var i = 0; i + 2 < r.Words.Count + 0; i++)
        {
            if (!(r.Words[i] is "last" or "past" || r.Is(i, "اخر")) || NumberAt(r, i + 1) is not { } n || n is < 1 or > 366) continue;
            var unit = r.Words[i + 2];
            DateOnly? start = unit is "day" or "days" || Forms(unit).Any(u => u is "يوم" or "يوما" or "ايام") ? c.Today.AddDays(1 - n) : unit is "week" or "weeks" || Forms(unit).Any(u => u is "اسبوع" or "اسابيع") ? c.Today.AddDays(1 - 7 * n)
                : unit is "month" or "months" || Forms(unit).Any(u => u is "شهر" or "اشهر" or "شهور") ? c.Today.AddMonths(-n).AddDays(1) : null;
            if (start is { } day) { (d.From, d.To) = (day, c.Today); r.Use(i, 3); }
        }

        // Month names. "October and November" is one period from the first to the last.
        var named = new List<DateOnly>();
        var (range, began) = (false, false);
        for (var i = 0; i < r.Words.Count; i++)
            foreach (var (word, second, month) in Months)
            {
                if (r.Used.Contains(i) || !r.Is(i, word) || second is not null && !(i + 1 < r.Words.Count && r.Words[i + 1] == second)) continue;
                // "may" and "march" are ordinary words too, and "اب" could be a part of another one.
                if (word is "may" or "march" && !(i > 0 && r.Words[i - 1] is "in" or "of" or "during" or "for" or "and" or "from" or "since")) continue;
                var length = second is null ? 1 : 2;
                var year = i + length < r.Words.Count && r.Words[i + length].Length == 4 && int.TryParse(r.Words[i + length], out var typed) ? typed : 0;
                // "From October to December" is one period. "October compared to December" names two.
                range |= named.Count > 0 && r.In(i - 1, Until) && !r.In(i - 2, Compared) && (!comparing || began);
                if (named.Count == 0) began = r.In(i - 1, Set("from since من منذ"));
                r.Use(i, length + (year > 0 ? 1 : 0));
                if (year == 0) year = new DateOnly(c.Start.Year, month, 1) >= First(c.Start) ? c.Start.Year : c.End.Year;
                if (year is > 1900 and < 2200) named.Add(new DateOnly(year, month, 1));
                break;
            }
        if (named.Count > 0)
        {
            Take(named.Min(), named.Max().AddMonths(1).AddDays(-1));
            if (!range) d.Months = named.Distinct().Order().ToList();
            // Two months that are compared are a period and the one before it, in the order of the calendar. More months stand beside each other as rows.
            if (comparing && !range && !Against(d, c) && d.Months.Count > 2) d.GroupBy = SmartGroup.Month;
        }

        // A semester. ORBIT stores no dates for it, so the planner has to ask.
        for (var i = 0; i < r.Words.Count; i++)
        {
            if (!(r.Words[i] is "semester" or "semesters" or "term" || r.Is(i, "فصل"))) continue;
            d.SemesterAsked = true;
            r.Use(i, 1);
            foreach (var near in new[] { i - 1, i + 1, i + 2 })
                if (r.In(near, Set("first 1 اول"))) { d.Semester = 1; r.Use(near, 1); }
                else if (r.In(near, Set("second 2 ثاني"))) { d.Semester = 2; r.Use(near, 1); }
            break;
        }
    }

    private static readonly HashSet<string> Until = Set("to until till through الى إلى حتى"), Compared = Set("compared comparison versus vs مقارنة بالمقارنة قياسا");

    /// <summary>Makes the later of two named months the period and the earlier one the days to compare with. False when the request does not name exactly two.</summary>
    private static bool Against(SmartDraft d, SmartChoices c)
    {
        if (d.Months is not [var first, var second]) return false;
        static DateOnly Last(DateOnly month) => month.AddMonths(1).AddDays(-1);
        (d.From, d.To) = (second, second <= c.Today && Last(second) > c.Today ? c.Today : Last(second));
        (d.Compare, d.CompareMonth, d.Against) = (true, false, new(first, Last(first)));
        return true;
    }

    /// <summary>Grades and sections: "Grade 6 and Grade 7", "الصف السادس والسابع", "Grade 9 B".</summary>
    private static void Places(Reading r, SmartDraft d, SmartChoices c)
    {
        for (var i = 0; i < r.Words.Count; i++)
        {
            if (!r.In(i, Set("grade grades صف صفوف"))) continue;
            var at = i + 1;
            // "7th grade" has the number in front.
            if (Level(r, at) is null && i > 0 && !r.Used.Contains(i - 1) && r.Words[i - 1].Any(char.IsDigit) && Level(r, i - 1) is { } front) { Add(front.Level, i - 1, 1); r.Use(i, 1); continue; }
            while (Level(r, at) is { } found)
            {
                r.Use(i, 1);
                var end = at + found.Length;
                Add(found.Level, at, found.Length);
                // The section of this grade: "Grade 9 B", "الصف التاسع شعبة ب".
                var marked = r.In(end, Set("section class شعبة"));
                var place = marked ? end + 1 : end;
                var grades = c.Grades.Where(g => g.Level == found.Level).Select(g => g.Id).ToHashSet();
                if (place < r.Words.Count && c.Sections.FirstOrDefault(s => grades.Contains(s.Grade) && Same(r.Words[place], s.Name) && (marked || r.Words[place] != "و" && (r.Words[place] != "a" || place + 1 == r.Words.Count || r.In(place + 1, AfterPlace)))) is { } section)
                {
                    if (!d.Sections.Contains(section.Id)) d.Sections.Add(section.Id);
                    r.Use(end, place - end + 1);
                    end = place + 1;
                }
                while (end < r.Words.Count && (r.Words[end] is "and" or "or" or "vs" or "versus" or "with" or "to" or "و" or "مع" or "او") && Level(r, end + 1) is not null) end++;
                at = end;
            }
        }
        // "Section B" without a grade: every section with that name.
        for (var i = 0; i + 1 < r.Words.Count; i++)
        {
            if (r.Used.Contains(i) || r.Used.Contains(i + 1) || !r.In(i, Set("section شعبة"))) continue;
            var fits = c.Sections.Where(s => Same(r.Words[i + 1], s.Name) && (d.Grades.Count == 0 || d.Grades.Contains(s.Grade))).ToList();
            if (fits.Count == 0) continue;
            d.Sections.AddRange(fits.Select(s => s.Id).Except(d.Sections));
            r.Use(i, 2);
        }

        void Add(int level, int from, int length)
        {
            r.Use(from, length);
            var ids = c.Grades.Where(g => g.Level == level).Select(g => g.Id).ToList();
            if (ids.Count == 0) d.UnknownPlaces.Add(GradeNames.StandardName(level, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar"));
            d.Grades.AddRange(ids.Except(d.Grades));
        }
    }

    /// <summary>What can follow "Grade 5 A". After the article in "Grade 5 a chart" stands something else.</summary>
    private static readonly HashSet<string> AfterPlace = Set("and or vs versus with to against on in for by from of at over during between this last is has have had did do does grade section class");

    private static bool Same(string word, string name) => QuestionPrivacy.Words(name) is [var one] && (word == one || Forms(word).Contains(one));

    /// <summary>A grade 1-12 at this word: two words first ("الثاني عشر"), then one.</summary>
    private static (int Level, int Length)? Level(Reading r, int at)
    {
        foreach (var length in new[] { 2, 1 })
        {
            if (at < 0 || at + length > r.Words.Count || r.Words.Skip(at).Take(length).Any(w => Nouns.Any(n => n.Words.Contains(w)))) continue;
            var words = r.Words.Skip(at).Take(length).ToArray();
            foreach (var first in Forms(words[0]))
                if (GradeNames.FindStandardLevel(string.Join(' ', words.Skip(1).Prepend(first))) is { } level) return (level, length);
        }
        return null;
    }

    /// <summary>Subjects and teachers by name. The longest name wins, so "Earth science" is not also "Science".</summary>
    private static void Names(Reading r, SmartDraft d, SmartChoices c)
    {
        foreach (var (subject, words) in c.Subjects.SelectMany(s => s.Names.Select(n => (Subject: s, Words: QuestionPrivacy.Words(n)))).Where(x => x.Words.Count > 0).OrderByDescending(x => x.Words.Count))
            for (var i = 0; i + words.Count <= r.Words.Count; i++)
            {
                if (Enumerable.Range(i, words.Count).Any(r.Used.Contains)) continue;
                // The article may be on either side: "رياضيات" and "الرياضيات".
                if (!words.Select((w, j) => Forms(r.Words[i + j]).Intersect(Forms(w)).Any()).All(x => x)) continue;
                r.Use(i, words.Count);
                if (!d.Subjects.Contains(subject.Id)) d.Subjects.Add(subject.Id);
            }

        var best = 0;
        var places = new HashSet<int>();
        foreach (var teacher in c.Teachers)
        {
            var name = teacher.Names.SelectMany(QuestionPrivacy.Words).Where(w => w.Length > 1).ToHashSet();
            var hits = Enumerable.Range(0, r.Words.Count).Where(i => !r.Used.Contains(i) && Forms(r.Words[i]).Any(name.Contains)).ToList();
            // One word is only a name right after "teacher"; two words of a name are enough by themselves.
            if (hits.Count == 0 || hits.Count == 1 && !(r.In(hits[0] - 1, Nouns[1].Words) || r.In(hits[0] - 1, Set("mr ms mrs أستاذ أستاذة")))) continue;
            if (hits.Count > best) { best = hits.Count; d.Teachers.Clear(); places.Clear(); }
            if (hits.Count < best) continue;
            d.Teachers.Add(teacher);
            places.UnionWith(hits);
            foreach (var hit in hits.Where(h => r.In(h - 1, Nouns[1].Words))) places.Add(hit - 1);
        }
        r.Used.UnionWith(places);

        // A student: two words of the name beside each other, or one right after "student". Nothing is guessed when the name fits several; then the planner asks.
        var (longest, taken) = (0, new HashSet<int>());
        foreach (var student in c.Students)
        {
            var name = QuestionPrivacy.Words(student.Names[0]).Where(w => w.Length > 1).ToHashSet();
            for (var i = 0; i < r.Words.Count; i++)
            {
                var length = 0;
                while (i + length < r.Words.Count && !r.Used.Contains(i + length) && Forms(r.Words[i + length]).Any(name.Contains)) length++;
                var titled = r.In(i - 1, Nouns[0].Words);
                if (length < longest || length == 0 || length == 1 && !titled) continue;
                if (length > longest) { longest = length; d.Students.Clear(); taken.Clear(); }
                if (!d.Students.Contains(student)) d.Students.Add(student);
                taken.UnionWith(Enumerable.Range(titled ? i - 1 : i, titled ? length + 1 : length));
                i += length;
            }
        }
        r.Used.UnionWith(taken);
    }

    /// <summary>"All grades except Grade 7".</summary>
    private static void Turn(SmartDraft d, SmartChoices c)
    {
        if (d.Sections.Count > 0) d.Sections = c.Sections.Select(s => s.Id).Except(d.Sections).ToList();
        else if (d.Grades.Count > 0) d.Grades = c.Grades.Select(g => g.Id).Except(d.Grades).ToList();
        if (d.Subjects.Count > 0) d.Subjects = c.Subjects.Select(s => s.Id).Except(d.Subjects).ToList();
    }

    // ---- What is measured, and what the rows are ---------------------------------------------------------------------------------------------

    private static void Topic(Reading r, SmartDraft d)
    {
        bool high = r.Has(High), low = r.Has(Low) && r.Find("at", "least") < 0;
        d.Order = high && low ? SmartOrder.Both : high ? SmartOrder.Highest : low ? SmartOrder.Lowest : SmartOrder.None;
        d.Top = Amount(r);
        d.Monthly = r.Has(Trend);
        (d.Share, d.Evidence) = (r.Has(Shares), r.Has(Reliable));

        var nouns = new List<(SmartGroup Group, int At)>();
        for (var i = 0; i < r.Words.Count; i++)
            if (!r.Used.Contains(i)) foreach (var (kind, words) in Nouns) if (r.In(i, words)) { nouns.Add((kind, i)); break; }
        var stated = nouns.Where(n => r.In(n.At - 1, By) || r.In(n.At - 2, By) && !r.In(n.At - 1, Set("in of في من"))).Select(n => n.Group).Distinct().ToList();
        // "Compare Grade 6 and Grade 7": the named places are the rows.
        if (d.Grades.Count > 1 && !r.Has(Except)) stated.Add(SmartGroup.Grade);
        if (d.Sections.Count > 1 && !r.Has(Except)) stated.Add(SmartGroup.Section);
        if (d.Subjects.Count > 1 && !r.Has(Except)) stated.Add(SmartGroup.Subject);
        // "Grade and section comparisons" names both.
        if (r.Has(Comparing) && stated.Count < 2) stated.AddRange(nouns.Select(n => n.Group).Where(g => g is SmartGroup.Grade or SmartGroup.Section or SmartGroup.Subject));
        stated = stated.Distinct().ToList();
        var byAssignment = Enumerable.Range(0, r.Words.Count).Any(i => NamesAssignments(r, i));
        d.Stated = byAssignment ? [.. stated, SmartGroup.Assignment] : stated;
        if (d.GroupBy is null && stated.Count > 0) d.GroupBy = stated[0];

        var (students, teachers) = (nouns.Any(n => n.Group == SmartGroup.Student), nouns.Any(n => n.Group == SmartGroup.Teacher) || d.Teachers.Count > 0);
        d.NamesTeachers = teachers;
        var ranked = d.Order != SmartOrder.None || d.Top is not null;
        var missing = r.Has(MissingWork);
        var follow = r.Has(FollowUp);
        var only = missing && r.Has(Repeated) ? SmartOnly.RepeatedMissing : missing && students && !ranked ? SmartOnly.Missing : follow && (students || !r.Has(Submissions)) ? SmartOnly.FollowUp : SmartOnly.All;

        // What the rows are: said outright, else the noun after "most" or "lowest", else the first noun.
        SmartGroup? group = null;
        var beside = false;
        if (only != SmartOnly.All) group = SmartGroup.Student;
        else if (stated.Count == 0 && ranked && nouns.Count > 0)
        {
            var rank = Enumerable.Range(0, r.Words.Count).FirstOrDefault(i => Forms(r.Words[i]).Any(w => High.Concat(Low).Any(h => h.Trim() == w)), -1);
            var near = nouns.Where(n => n.At > rank && n.At <= rank + 3).Cast<(SmartGroup Group, int At)?>().FirstOrDefault();
            (group, beside) = ((near ?? nouns[0]).Group, near is not null);
        }

        var metrics = Measures(r, students || group == SmartGroup.Student, teachers, group ?? d.GroupBy);
        var whole = r.Has(Whole);
        if (metrics.Count == 0 && !whole && only == SmartOnly.All)
        {
            if (r.Has(Performance) && !ranked) metrics = [SmartMetric.SubmissionRate, SmartMetric.Evaluation, SmartMetric.AssessmentAverage];
            else if (r.Has(Performance) || r.Has(Judging) || r.Has(AnyResults) || ranked) { d.NeedsMetric = true; if (group is { } rows) d.GroupBy = rows; return; }
        }
        // "A comprehensive report" without a metric of its own is about the whole school, also when it says "monthly".
        if (whole && only == SmartOnly.All && !ranked && metrics.Count == 0 && d.GroupBy is (null or SmartGroup.Month or SmartGroup.Week)) { d.Comprehensive = true; return; }

        if (only != SmartOnly.All)
        {
            d.Blocks.Add(only == SmartOnly.FollowUp ? new(SmartGroup.Student, [SmartMetric.SubmissionRate, SmartMetric.Missing, SmartMetric.LateRate], SmartOrder.Lowest, d.Top, only)
                : new(SmartGroup.Student, [SmartMetric.Missing, SmartMetric.SubmissionRate, SmartMetric.LateRate], SmartOrder.Highest, d.Top, only));
            return;
        }
        if (metrics.Count == 0)
        {
            // Grades or sections compared without saying in what: the figures that both have.
            if (stated.Count > 0 && r.Has(Comparing)) (d.AssumedMetrics, metrics) = (true, [SmartMetric.SubmissionRate, SmartMetric.ActiveRate, SmartMetric.Evaluation, SmartMetric.AssessmentAverage]);
            else return;
        }

        var groups = stated.Count > 0 ? stated.Take(3).ToList() : group is { } one ? [one] : r.Has(Weekly) ? [SmartGroup.Week] : r.Has(Trend) ? [SmartGroup.Month] : teachers && d.Teachers.Count == 0 ? [SmartGroup.Teacher] : Default(metrics[0]);
        // "Which assignments did my students submit least?" is about the assignments. The students there are no rows.
        if (byAssignment) groups = stated.Count == 0 && !(group is { } other && (beside || other != SmartGroup.Student)) ? [SmartGroup.Assignment] : [.. groups, SmartGroup.Assignment];
        foreach (var rows in groups) d.Blocks.Add(new(rows, metrics, d.Order, d.Top));
        // "Monthly performance by subject" keeps the months too.
        if (stated.Count > 0 && r.Has(Trend) && !groups.Contains(SmartGroup.Month)) d.Blocks.Add(new(SmartGroup.Month, metrics));
        d.Blocks = d.Blocks.Select(SmartMetrics.Fit).OfType<SmartBlock>().Select(b => d.Share && SmartMetrics.CanShare(b) ? b with { Share = true } : b).ToList();
    }

    /// <summary>"Per assignment", "which assignments", "the least submitted assignments" and "الواجبات الأقل تسليما".</summary>
    private static bool NamesAssignments(Reading r, int at)
    {
        if (r.Used.Contains(at) || !r.In(at, AssignmentNouns) || r.In(at + 1, NotRows)) return false;
        bool Ranks(int i) => i >= 0 && i < r.Words.Count && Forms(r.Words[i]).Any(w => High.Concat(Low).Any(h => h.Trim() == w));
        // English has the ranking word in front, Arabic behind.
        return r.In(at - 1, EachOf) || (char.IsAscii(r.Words[at][0]) ? Ranks(at - 1) || Ranks(at - 2) : Ranks(at + 1));
    }

    private static List<SmartGroup> Default(SmartMetric metric) => SmartMetrics.Of(metric).Source switch
    {
        SmartSource.Activity => [SmartGroup.Section, SmartGroup.Month], SmartSource.Content => [SmartGroup.Teacher], SmartSource.Assessments => [SmartGroup.Subject], _ => [SmartGroup.Subject, SmartGroup.Section]
    };

    private static List<SmartMetric> Measures(Reading r, bool students, bool teachers, SmartGroup? group)
    {
        var found = new List<SmartMetric>();
        void Add(params SmartMetric[] metrics) => found.AddRange(metrics.Except(found));
        bool marks = r.Has(AssignmentMarks), assessment = r.Has(Assessment) && !marks, complete = r.Has(Complete), work = r.Has(Submissions);
        if (r.Has(LateWork)) Add(SmartMetric.LateRate, SmartMetric.SubmissionRate);
        if (r.Has(MissingWork)) Add(SmartMetric.Missing, SmartMetric.SubmissionRate);
        if (assessment) { if (complete) Add(SmartMetric.Completion, SmartMetric.AssessmentAverage); else Add(SmartMetric.AssessmentAverage, SmartMetric.Completion); }
        if (marks) Add(SmartMetric.Evaluation);
        if (r.Has(Results) && !assessment && !marks) Add(SmartMetric.AssessmentAverage, SmartMetric.Evaluation);
        // "Teacher activity" and "published" are about what teachers publish, not about the activity of students.
        var publishing = r.Has(Contents) || teachers && !students && r.Has(Engagement);
        if (publishing) { if (work) Add(SmartMetric.Assignments); Add(SmartMetric.Content); }
        else if (r.Has(Engagement)) { if (group == SmartGroup.Student || students) Add(SmartMetric.Activities, SmartMetric.ActiveRate); else Add(SmartMetric.ActiveRate, SmartMetric.Activities); }
        if (work && !publishing) Add(SmartMetric.SubmissionRate, SmartMetric.Missing, SmartMetric.LateRate);
        return found;
    }

    /// <summary>"The five most engaged students", "أعلى 5 شعب": a number near a ranking word or a noun. A grade or a date is already used.</summary>
    private static int? Amount(Reading r)
    {
        for (var i = 0; i < r.Words.Count; i++)
        {
            if (r.Used.Contains(i) || NumberAt(r, i) is not { } n || n is < 1 or > 50) continue;
            for (var j = Math.Max(0, i - 2); j <= Math.Min(r.Words.Count - 1, i + 3); j++)
                if (j != i && (Forms(r.Words[j]).Any(w => High.Concat(Low).Any(h => h.Trim() == w)) || Nouns.Any(noun => r.In(j, noun.Words)))) { r.Use(i, 1); return n; }
        }
        return null;
    }
}
