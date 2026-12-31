using System.Text.RegularExpressions;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Records;
using Orbit.Web.Reports.Analysis;

namespace Orbit.Web.Ai.Chat;

/// <summary>
/// What a question wants to have done with records: one row for each class, the highest, the total. It is read from the words of the question, so the answer has rows also when the model named the
/// right data and forgot this part. It only chooses a table of the same role and fills in <see cref="RecordRefine"/>; the table still checks the person and calculates every figure.
/// </summary>
public static partial class AskedRows
{
    private const string Section = "section", Grade = "grade";

    /// <summary>What a figure can be broken down by, and the columns that hold it.</summary>
    private static readonly (string Key, string Words, string[] Columns)[] Categories =
    [
        (Section, "شعبة شعب صف صفوف class classes section sections", ["class"]), (Grade, "مرحلة مراحل grade grades", [Grade]),
        ("subject", "مادة مواد subject subjects", ["subject"]), ("teacher", "معلم معلمين معلمة أستاذ أساتذة teacher teachers", ["teacher"]), ("student", "طالب طلاب طلبة طالبة student students", []),
        ("school", "مدرسة مدارس school schools", ["school"]), ("status", "حالة وضع status state", ["status", "state"]), ("month", "شهر أشهر month months", ["month"]), ("role", "دور أدوار role roles", ["roles"]),
        ("kind", "نوع أنواع type types kind kinds", ["kind", "type"]), ("place", "مدينة محافظة موقع city cities location locations", ["location"]), ("channel", "قناة قنوات channel channels", ["channel"]),
        ("vacancy", "شاغر شواغر وظيفة وظائف vacancy vacancies job jobs", ["vacancy"]), ("plan", "باقة باقات plan plans", ["plan"])
    ];
    private static readonly Dictionary<string, string> CategoryOf = Categories.SelectMany(c => ChatWords.Clean(c.Words).Split(' ').Select(w => (Word: w, c.Key))).ToDictionary(x => x.Word, x => x.Key);

    /// <summary>Tables with one row for each of these already. Counting their rows would answer "1" for every class.</summary>
    private static readonly Dictionary<string, string> RowsAre = new()
    {
        ["school.classes"] = Section, ["school.class_engagement"] = Section, ["teacher.classes"] = Section, ["teacher.class_results"] = Section, ["school.workload"] = "teacher", ["school.teachers"] = "teacher",
        ["school.registrations"] = "month", ["platform.growth"] = "month", ["platform.school_activity"] = "school", ["platform.schools"] = "school", ["school.channel_activity"] = "channel",
        ["school.vacancies"] = "vacancy", ["platform.vacancies"] = "vacancy"
    };

    /// <summary>The figure a question speaks of, the more special ones first: "the class with the most absent students" is about the absences.</summary>
    private static readonly (string Column, string[] Words)[] Measures =
    [
        ("absent", ["غياب", "غاب", "غايب", "متغيب", "absen", "missed"]), ("late", ["تأخر", "متأخر", "late "]), ("present", ["حضور", "حاضر", "attend", "present "]),
        ("applications", ["متقدم", "تقدم", "طلبات", "applic"]), ("amount", ["دفع", "إيراد", "مبلغ", "دخل", "revenue", "money", "paid", "amount", "income"]), ("comments", ["تعليق", "comment"]), ("posts", ["منشور", "post ", "posts "]),
        ("periods", ["حصة", "حصص", "عبء", "نصاب", "ضغط", "period", "workload", "teaching load", "busy", "busiest"]), ("rate", ["نسبة", "تسليم", "تفاعل", "مشاركة", "rate ", "submission", "engag", "submits", "hand in", "hands in", "handed in", "turn in", "turns in"]),
        ("average", ["علامة", "علامات", "معدل", "متوسط", "نتيجة", "نتائج", "درجات", "mark", "score", "result", "average"]), ("result", ["علامة", "علامات", "علاماتي", "علامتي", "معدل", "نتيجة", "نتائج", "درجات", "درجة", "mark", "score", "result", "grade", "average"]),
        ("submitted", ["سلم", "submitted"]), ("subjects", ["مواد", "مادة", "subject"]), ("teachers", ["معلم", "أساتذة", "teacher"]), ("students", ["طالب", "طلاب", "طلبة", "student", "pupil", "full", "crowded", "مكتظ", "اكتظاظ", "مزدحم"])
    ];

    /// <summary>The table with the rows behind a report. A report without one keeps answering with its figures.</summary>
    private static readonly Dictionary<(AiRole Role, string Report), string> Tables = new()
    {
        [(AiRole.SchoolAdmin, "classes")] = "school.classes", [(AiRole.SchoolAdmin, "class-engagement")] = "school.class_engagement", [(AiRole.SchoolAdmin, "participation")] = "school.student_engagement",
        [(AiRole.SchoolAdmin, "workload")] = "school.workload", [(AiRole.SchoolAdmin, "assignments")] = "school.assignments", [(AiRole.SchoolAdmin, "years")] = "school.years", [(AiRole.SchoolAdmin, "students")] = "school.enrollment",
        [(AiRole.SchoolAdmin, "recruitment")] = "school.vacancies", [(AiRole.SchoolAdmin, "applications")] = "school.applicants", [(AiRole.SchoolAdmin, "registrations")] = "school.registrations", [(AiRole.SchoolAdmin, "teachers")] = "school.workload",
        [(AiRole.Teacher, "my-classes")] = "teacher.class_results", [(AiRole.Teacher, "class-engagement")] = "teacher.class_results", [(AiRole.Teacher, "participation")] = "teacher.student_engagement", [(AiRole.Teacher, "assignments")] = "teacher.assignments",
        [(AiRole.PlatformAdmin, "accounts")] = "platform.accounts", [(AiRole.PlatformAdmin, "schools")] = "platform.schools", [(AiRole.PlatformAdmin, "academic-activity")] = "platform.school_activity",
        [(AiRole.PlatformAdmin, "subscriptions")] = "platform.subscriptions", [(AiRole.PlatformAdmin, "payments")] = "platform.payments", [(AiRole.PlatformAdmin, "school-requests")] = "platform.school_requests",
        [(AiRole.PlatformAdmin, "applications")] = "platform.job_applications", [(AiRole.PlatformAdmin, "recruitment")] = "platform.vacancies", [(AiRole.PlatformAdmin, "platform-growth")] = "platform.growth"
    };

    [GeneratedRegex(@"(^| )(ما|لم|مش|did not|didnt|not|never|havent|have not|hasnt) (\w+ )?(سلم\w*|بسلم\w*|يسلم\w*|مسلم\w*|submit\w*|(hand|turn)\w* ((?<none>anything|a thing|any \w+)|(\w+ )?)\s?in\b)(?<none> (\w+ )?(ولا|اي|any|anything|nothing)\b)?")] private static partial Regex NotHandedIn();
    // "More than three" and "at least two" are conditions and rank nothing.
    [GeneratedRegex(@"(اكثر|اقل|اكبر|اصغر|اعلي|ادني) من|علي (الاقل|الاكثر)|(more|less|fewer|higher|lower|greater) than|at (least|most)|most of")] private static partial Regex Threshold();
    private static readonly string[] Highest = ["أعلى", "أكبر", "أكثر", "أكتر", "أزحم", "أفضل", "أحسن", "highest", "most ", "largest", "biggest", "greatest", "maximum", "busiest", "fullest", "best "];
    private static readonly string[] Lowest = ["أقل", "أدنى", "أصغر", "أضعف", "أسوأ", "أخف", "lowest", "least ", "fewest", "smallest", "minimum", "emptiest", "weakest", "worst "];
    private static readonly string[] Counts = ["كم ", "عدد", "أعداد", "قديش", "قديه", "مجموع", "إجمالي", "توزيع", "توزع", "موزع", "how many", "number", "count", "total", "breakdown", "break ", "distribution", "split", "مجمع", "وزع", "صنف", "قسملي", "group", "spread"];
    private static readonly string[] Compares = ["قارن", "مقارن", "compar"];
    private static readonly string[] Sorts = ["رتب", "ترتيب", "مرتب", "sort", "order ", "rank"];
    private static readonly string[] Without = ["بدون", "بلا ", "من غير", "without", "not in "];
    private static readonly string[] Closed = ["مؤرشف", "أرشيف", "archive"];

    /// <summary>"highest" or "lowest", or null when the question ranks nothing or asks for both ends.</summary>
    public static string? Ranking(ChatWords words)
    {
        var plain = new ChatWords(Threshold().Replace(words.Text, " "));
        var (high, low) = (plain.Has(Highest), plain.Has(Lowest));
        return high == low ? null : high ? "highest" : "lowest";
    }

    /// <summary>
    /// What the question wants one row for: "in each class", "حسب المادة", "which school has the most". Null when it asks for no such thing. "كل الشعب" means all of them together,
    /// so behind "كل" the word must stand without its article.
    /// </summary>
    public static string? PerWhat(ChatWords words) =>
        // "Compare the absences of the classes": what is compared are the classes. Pupils come last, because every figure is about them.
        BreaksDown(words) ?? (words.Has(Compares) ? words.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => Category(w, true)).OfType<string>().OrderBy(key => key == "student").FirstOrDefault() : null);

    /// <summary>The same without the guess for "compare": only what the question says with "each", "by" or a rank.</summary>
    public static string? BreaksDown(ChatWords words)
    {
        var all = words.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < all.Length; i++)
        {
            // "الشعبة الأقل": the thing stands in front of the rank.
            if (i + 1 < all.Length && Ranks.Contains(all[i + 1]) && Category(all[i], true) is { } ranked) return ranked;
            var (each, by) = (EachWords.Contains(all[i]), ByWords.Contains(all[i]));
            if (!each && !by) continue;
            // "by the subject", "each of my classes", "حسب اسم المعلم"
            foreach (var next in all.Skip(i + 1).SkipWhile(Between.Contains).Take(1))
            {
                if (by && next is "الصف" or "صف") return Grade;
                // "أقل طلاب" is the fewest students, and "أقل طالب" is one student: behind a rank only the singular is what the rows are.
                if (SuperlativeWords.Contains(all[i]) && Plurals.Contains(next)) break;
                if (Category(next, by || all[i][0] <= 'z') is { } found) return found;
            }
        }
        return null;
    }
    private static readonly HashSet<string> EachWords = ChatWords.Clean("كل لكل بكل ولكل وبكل بكلا أي أية بأي لأي each every which what أكبر أصغر أكثر أكتر أقل أعلى أدنى أزحم largest biggest smallest busiest fullest emptiest").Split(' ').ToHashSet();
    private static readonly HashSet<string> SuperlativeWords = ChatWords.Clean("أكبر أصغر أكثر أكتر أقل أعلى أدنى أزحم largest biggest smallest busiest fullest emptiest").Split(' ').ToHashSet();
    private static readonly HashSet<string> Plurals = ChatWords.Clean("شعب صفوف classes sections مواد subjects معلمين أساتذة teachers طلاب طلبة students مدارس schools قنوات channels شواغر وظائف vacancies jobs").Split(' ').ToHashSet();
    private static readonly HashSet<string> Ranks = ChatWords.Clean("الأكبر الأصغر الأكثر الأقل الأعلى الأدنى الأزحم الأفضل الأسوأ").Split(' ').ToHashSet();
    private static readonly HashSet<string> ByWords = ChatWords.Clean("حسب بحسب وحسب per by between بين across over among على").Split(' ').ToHashSet();
    private static readonly HashSet<string> Between = ChatWords.Clean("the of my our your one single اسم من").Split(' ').ToHashSet();

    private static string? Category(string word, bool article)
    {
        if (CategoryOf.TryGetValue(word, out var key)) return key;
        // "حسب حالتها": by their state.
        if (word.Length > 5 && word[^2..] is "ها" or "هم" or "هن") word = word[..^2] is var stem && stem.EndsWith('ت') ? stem[..^1] + "ه" : stem;
        if (CategoryOf.TryGetValue(word, out key)) return key;
        return article && word.StartsWith("ال", StringComparison.Ordinal) ? CategoryOf.GetValueOrDefault(word[2..]) : null;
    }

    private static readonly string[] Naming = ["اسمه", "اسمها", "اسم ", "بعنوان", "عنوانه", "عنوانها", "عن ", "حول", "called", "named", "name ", "titled", "about", "with the word", "containing"];

    /// <summary>Whether a searched text is only a word that everybody uses in a question ("work", "total") and nothing in the question says that something is called so.</summary>
    public static bool IsNoName(string searched, string question) => !new ChatWords(question).Has(Naming) && !question.Any(ch => ch is '"' or '«' or '“')
        && !Records.SubjectNames.Others(searched).Any() && ChatWords.Clean(searched).Split(' ').All(QuestionMask.IsOrdinary);

    /// <summary>The totals of a school have no rows. "The size of every class" needs the classes themselves.</summary>
    public static ReadIntent WithRows(ReadIntent intent, ChatWords words) =>
        intent.Id == "school.overview" && PerWhat(words) is Section or Grade || intent.Id == "school.enrollment" && intent.Values.Count == 0 && PerWhat(words) == Section && words.Has(Counts) ? intent with { Id = "school.classes", Values = new Dictionary<string, string>() } : intent;

    /// <summary>Adds the days a question names and the model left out. Without them the answer would silently cover other days.</summary>
    public static ReadIntent WithPeriod(ReadIntent intent, IReadOnlyList<RecordParameter> parameters, ChatWords words) =>
        parameters.All(p => p.Name != RecordPeriod.Name) || new[] { RecordPeriod.Name, "from", "to" }.Any(intent.Values.ContainsKey) || RecordPeriod.Named(words.Text) is not { } period
            ? intent : intent with { Values = intent.Values.Append(new(RecordPeriod.Name, period)).ToDictionary() };

    private static readonly string[] Money = ["إيراد", "أرباح", "ربح", "مبلغ", "مبالغ", "دخل ", "دينار", "revenue", "money", "income", "earned", "earnings", "profit"];
    public static bool LacksMoney(IReadOnlyList<string> columns, ChatWords words) => words.Has(Money) && !columns.Contains("amount");

    /// <summary>The rows behind a report question, or null when a figure of the report is what was asked for.</summary>
    /// <param name="given">What the model already read out of the question.</param>
    public static ReadIntent? ForReport(AiRole role, string report, ChatWords words, IReadOnlyDictionary<string, string>? given = null)
    {
        // "Students without a class" is a condition that no list of classes answers.
        if (words.Has(Without)) return null;
        var per = PerWhat(words);
        var refined = (given ?? new Dictionary<string, string>()).Where(v => RecordRefine.Parameters.Any(p => p.Name == v.Key)).ToDictionary();
        if (per is Section or Grade && report == "students") report = "classes";
        if (!Tables.TryGetValue((role, report), out var table)) return null;
        // The number of classes and everything about them comes from the classes that are open, also without "each".
        if (table != "school.classes" && refined.Count == 0 && (per is null or "student" || !(RowsAre.GetValueOrDefault(table) == per || HasColumn(table, per)))) return null;
        // One name is asked for, and the report knows it with its reason and its note.
        if (table != "school.classes" && refined.Count == 0 && Ranking(words) is not null) return null;
        return new ReadIntent(table, refined);
    }

    private static bool HasColumn(string table, string category) => (ReportRecordTool.All.FirstOrDefault(r => r.Tool == table)?.Columns ?? (table == "platform.accounts" ? ["roles", "status"] : table == "platform.schools" ? ["location", "status"] : []))
        .Intersect(Categories.First(c => c.Key == category).Columns).Any();

    /// <summary>Adds what the question asks for and the model left out. What the model did say stays.</summary>
    /// <param name="columns">The columns of the table. Without them nothing can be sorted or counted.</param>
    public static ReadIntent Complete(ReadIntent intent, IReadOnlyList<string> columns, ChatWords words, ChatWords? prepared = null)
    {
        if (columns.Count == 0) return intent;
        var values = intent.Values.ToDictionary();
        void Add(string name, string value) => values.TryAdd(name, value);
        var (per, ranking) = (PerWhat(words), Ranking(words));
        if (intent.Id == "school.classes" && words.Has(Closed)) Add("status", "archived");

        // "Who did not hand in": only those below the full rate. "Who handed in nothing": those at zero.
        if (columns.Contains("name") && columns.Contains("rate") && NotHandedIn().Match(words.Text) is { Success: true } missing) Add(RecordRefine.Where, missing.Groups["none"].Success ? "rate = 0%" : "rate < 100%");

        var by = per is null || RowsAre.GetValueOrDefault(intent.Id) == per ? null : Categories.First(c => c.Key == per).Columns.FirstOrDefault(columns.Contains);
        // "Which teacher has the most students" is not about the teachers as a figure.
        string? Figure(ChatWords text) => Measures.FirstOrDefault(m => columns.Contains(m.Column) && m.Column != per + "s" && text.Has(m.Words)).Column;
        var measure = Figure(words) ?? (prepared is null ? null : Figure(prepared));
        var grouped = values.ContainsKey(RecordRefine.Group);
        if (by is not null && !grouped && !words.Has(Sorts) && (words.Has(Counts) || ranking is not null || intent.Operation == Operations.Count || measure is not null))
        {
            Add(RecordRefine.Group, by);
            grouped = true;
            // The rows are now classes, so a rank of single students would no longer fit.
            if (values.Remove(RecordRefine.Sort) || ranking is not null || values.ContainsKey(RecordRefine.Order))
            {
                Add(RecordRefine.Sort, measure is null && !values.ContainsKey(RecordRefine.Calculate) ? RecordRefine.CountColumn : RecordRefine.FigureColumn);
                if (ranking is not null) Add(RecordRefine.Order, ranking);
            }
        }
        if (grouped && measure is not null && values.GetValueOrDefault(RecordRefine.Group) != measure) Add(RecordRefine.Calculate, (measure is "rate" or "average" or "result" ? "average " : "sum ") + measure);
        if (!grouped && !values.ContainsKey(RecordRefine.Calculate))
        {
            if (ranking is not null && measure is not null && !values.ContainsKey(RecordRefine.Sort)) { Add(RecordRefine.Sort, measure); Add(RecordRefine.Order, ranking); }
            else if (values.ContainsKey(RecordRefine.Order) && measure is not null) Add(RecordRefine.Sort, measure);
        }
        return intent with { Values = values };
    }
}
