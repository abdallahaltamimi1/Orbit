using System.Text;
using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;
using Orbit.Ai.Lessons;
using Orbit.Ai.Rag;
using Orbit.Ai.Text;
using Orbit.Ai.Validation;

namespace Orbit.Web.Ai.TeacherStudio.Planning;

public sealed record TeachingTerm(string Name, string Meaning);
public sealed record TeachingSymbol(string Symbol, string Quantity, string Unit);
public sealed record WorkedProblem(string Given, string Find, IReadOnlyList<string> Steps, string Answer);
public sealed record CommonMistake(string Wrong, string Right);

/// <summary>
/// The practical activity of a lesson. Parts the lesson does not have are empty; nothing is made up for them. Suggested: ORBIT designed it from the
/// lesson's concepts. False only when a source describes every step.
/// </summary>
public sealed record ClassInvestigation(string Question, string Prediction, IReadOnlyList<string> Materials, IReadOnlyList<string> Steps,
    IReadOnlyList<string> Independent, IReadOnlyList<string> Dependent, IReadOnlyList<string> Controlled, IReadOnlyList<string> Columns,
    IReadOnlyList<string> Analysis, string Conclusion, string Outcome, bool Suggested);

/// <summary>The teaching material read from a lesson's own text. ExampleText is what the Examples section says outside its complete worked examples.</summary>
public sealed record TeachingContent(IReadOnlyList<string> Ideas, IReadOnlyList<TeachingTerm> Terms, IReadOnlyList<string> Laws, string Formula,
    IReadOnlyList<TeachingSymbol> Symbols, IReadOnlyList<WorkedProblem> Examples, IReadOnlyList<string> ExampleText, IReadOnlyList<string> Life, IReadOnlyList<CommonMistake> Mistakes,
    ClassInvestigation? Investigation)
{
    /// <summary>More relations of the lesson after the first one ("1 kg = 1000 g" after "1 km = 1000 m").</summary>
    public IReadOnlyList<string> OtherFormulas { get; init; } = [];

    /// <summary>Why the lesson's practical activity cannot be done and is not in <see cref="Investigation"/>: Procedure, ResultsTable. Empty when there is nothing wrong or no activity.</summary>
    public IReadOnlyList<string> ActivityGaps { get; init; } = [];
}

/// <summary>
/// The teaching material of a lesson (explanations, definitions, law, worked example, practical activity) as labelled lines inside its sections:
/// "Law: ..." from the model, «القانون: ...» in the saved text. It is always read from the saved text and never stored a second time, so the
/// slides follow every edit and every regenerated section.
/// </summary>
public static class LessonTeachingText
{
    /// <summary>The section ORBIT adds for the practical activity, after the timed activities.</summary>
    public const string Investigation = "Investigation";

    // The label the model writes, then the words a teacher sees.
    private static readonly (string Key, string Ar, string En)[] Labels =
    [
        ("Idea", "الفكرة", "Idea"), ("Term", "تعريف", "Definition"), ("Law", "القانون", "Law"), ("Formula", "العلاقة الرياضية", "Formula"),
        ("Symbols", "الرموز والوحدات", "Symbols and units"), ("Mistake", "خطأ شائع", "Common mistake"), ("Correction", "التصحيح", "Correction"),
        ("Given", "المعطيات", "Given"), ("Find", "المطلوب", "Find"), ("Step", "خطوة", "Step"), ("Answer", "الجواب", "Answer"), ("Life", "من الحياة اليومية", "Real life"),
        ("Question", "سؤال النشاط", "Activity question"), ("Prediction", "التوقع", "Prediction"), ("Materials", "المواد", "Materials"),
        ("Independent", "المتغير المستقل", "Independent variable"), ("Dependent", "المتغير التابع", "Dependent variable"), ("Controlled", "المتغيرات المضبوطة", "Controlled variables"),
        ("Table", "أعمدة جدول البيانات", "Data table columns"), ("Analysis", "سؤال التحليل", "Analysis question"), ("Conclusion", "الاستنتاج", "Conclusion"),
        ("Outcome", "نتيجة التعلم من النشاط", "Expected outcome"), ("Origin", "مصدر النشاط", "Activity source")
    ];
    private static readonly string[] InvestigationKeys =
        ["Question", "Prediction", "Materials", "Step", "Independent", "Dependent", "Controlled", "Table", "Analysis", "Conclusion", "Outcome", "Origin"];

    private static readonly Regex LabelledLine = new(@"^[\s>*#_\-•–]*(?:\d{1,2}[.)]\s*)?\**(?<label>" +
        string.Join('|', Labels.SelectMany(x => new[] { x.Key, x.Ar, x.En }).Distinct().OrderByDescending(x => x.Length).Select(Regex.Escape)) +
        @")[ \t]?\d{0,2}\**[ \t]*[:：][ \t]*\**[ \t]*(?<value>.*)$", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private static readonly Regex ListMark = new(@"^\s*(?:[-*•–]|\d{1,2}[.)])\s+", RegexOptions.Compiled);
    private static readonly Regex SymbolPart = new(@"^(?<symbol>[^\s:()]{1,8})\s*[:：\-–]?\s+(?<name>[^()]{2,80}?)\s*(?:\((?<unit>[^()]{1,20})\))?$", RegexOptions.Compiled);

    // ---- What the model is asked -------------------------------------------------------------------------------------------------------

    /// <summary>The Concepts section: real explanations for the students, not a note about what to explain.</summary>
    public static string ConceptsRequest =>
        "This section is the teaching text itself: explain the science to the students, never write what the teacher should explain. Write only labelled lines, each on its own line: " +
        "Idea: (2 to 4 lines, each explains one idea fully in one to three sentences), Term: (one line per important term: the term, a colon, its definition), " +
        "Law: (the rule in words with its condition; not a repeated Idea), and only when a source prints a relation for this lesson Formula: (only the relation, exactly as printed), " +
        "Symbols: (each symbol, a space, its quantity, its unit in brackets; separated by semicolons and without an equals sign), " +
        "Mistake: (a wrong idea that a source warns about), Correction: (the right idea). ";

    /// <summary>The Examples section: a clear question first, then its complete solution with the facts and numbers of the source.</summary>
    public static string ExamplesRequest =>
        "Write one worked example as labelled lines, each on its own line: Given: (only the situation and its values in one complete sentence; never the answer), " +
        "Find: (one complete question about that same situation and its values that ends with a question mark), " +
        "Step: (one line per step, 2 to 4 lines, each a complete sentence; for a calculation first the relation, then quantity, operation, quantity, equals, result, each with its unit and with no symbol before it), " +
        "Answer: (one complete sentence that answers the question, with its unit). Then Life: (one or two other situations from daily life). " +
        "Use only an example whose facts, values and result a source prints; without numbers in the source, ask which, what or why and reason with its rule. Never say the same thing twice. ";

    private const string LeaveOut = "When the sources have nothing for a line, leave the whole line out; never write that something is missing, not given or not in the source. " +
        "Keep these labels in English too. ";

    /// <summary>
    /// The practical activity, written after the timed activities, in the way of the lesson's strategy: an investigation with a prediction for inquiry,
    /// a problem to work on, or guided practice of what was explained. Whatever it is, all its lines belong to one and the same activity.
    /// </summary>
    public static string InvestigationRequest(LessonTeachingPlan plan) =>
        "Then describe the main practical activity for the students, with more labelled lines, each on its own line. " +
        "Use the activity of a source when it describes one for this lesson. Otherwise design a simple, safe classroom activity " +
        (plan.InvestigatesFirst ? "in which students investigate an idea of this lesson before it is explained"
            : plan.LeadStrategy == "direct" ? "of guided practice: the teacher models the first step, then the students apply the explained idea themselves"
            : "in which students use an idea of this lesson in the way of the strategy") +
        "; its Materials and Step lines are instructions, so they need no source and get no marker; put a marker on a step only when a source describes that step. Question: (" +
        (plan.InvestigatesFirst ? "the opening investigation question, without its answer" : "the question or task of the activity") + "), " +
        (plan.Predicts ? "Prediction: (a question that asks what they expect to happen in exactly this activity, and why), " : "") +
        "Materials: (always; common things that are simple and safe, separated by semicolons), Step: (3 to 5 lines, one instruction each), " +
        "The steps must let the students answer exactly that Question from what they do and see: they work with everything the Question names, and the Question has no value that the steps do not use. " +
        "Analysis: (2 lines, a question about the results each), Conclusion: (the rule the activity is about, as a source states it, with its marker), Outcome: (what the students can do afterwards). " +
        "When the students change one thing and measure another, also write Independent: (the one thing they change), Dependent: (what they measure), Controlled: (what they keep the same), " +
        "Table: (only the column names of the results table, with units, separated by semicolons, for what they change and what they measure). " +
        "Then the question, " + (plan.Predicts ? "the prediction, " : "") + "the steps, the table and the analysis are all about changing that one thing and its effect on what they measure: name both with the same words every time, " +
        "let a step really change it, and never write it under Controlled. If nothing is measured, leave those four lines out. " +
        "The activity was not done yet: write no results, no measurements and no numbers of your own. " + LeaveOut;

    public static string SectionRequest(string key) => (key == "Concepts" ? ConceptsRequest : ExamplesRequest) + LeaveOut;

    /// <summary>The request for the practical activity alone, when a new lesson has none that can be used.</summary>
    public static string ActivityOnlyRequest(LessonTeachingPlan plan) => InvestigationRequest(plan).Replace("Then describe", "Describe") + "Write nothing else. ";

    // ---- What is not content -------------------------------------------------------------------------------------------------------------

    // Matched against ArabicText.Normalize. "There is no net force on a body at rest" is science; "there are no materials in the source" is not.
    private const string NoneAr = @"(?:لا\s+(?:توجد|يوجد|تتوفر|يتوفر|يذكر|تذكر|يحدد|ينطبق)|لم\s+(?:يذكر|تذكر|يرد|ترد|يحدد|تحدد|يتوفر|يكتب)|ليس\s+(?:هناك|في)|ليست\s+هناك|غير\s+(?:مذكور\p{L}*|متوفر\p{L}*|موجود\p{L}*|متاح\p{L}*|محدد\p{L}*|مطبوع\p{L}*))";
    private const string NoneEn = @"(?:no|none|not|there\s+(?:is|are)\s+no|the\s+(?:source|sources|textbook|text|passage)s?\s+(?:do|does|did)(?:\s+not|n't))";
    private static readonly Regex OnlyNone = new(@"^\W*(?:" + NoneAr + @"|none|no|n/?a|not\s+(?:given|applicable|available|mentioned|specified|provided|stated)|unknown)?\W*$", RegexOptions.Compiled);
    private static readonly Regex NoneInSource = new(@"^\W*(?:" + NoneAr + @"(?=.*(?:(?:ال|لل)(?:مصدر|مصادر|كتاب|نص)(?!\p{L})|مطبوع|مذكور))|" + NoneEn +
        @"\b(?=.*\b(?:sources?(?!\s+of)|textbook|printed|given(?!\s+(?:off|by|to))|mentioned|provided|passage)\b))", RegexOptions.Compiled);
    private static readonly Regex NonePart = new(@"^\W*(?:" + NoneAr + @"\s+(?:اي\s+)?(?:مواد|ادوات|رموز|وحدات|خطوات|متغير\p{L}*|اعمده|جدول|بيانات|معادل\p{L}*|صيغ\p{L}*|علاق\p{L}*\s+رياضي\p{L}*|مثال|امثله)(?!\p{L})|" + NoneEn +
        @"\s+(?:materials?|tools?|symbols?|units?|steps?|variables?|columns?|table|data|formulas?|equations?|examples?)\b)", RegexOptions.Compiled);

    /// <summary>
    /// A line that only says that something is missing ("Materials: not given in the source"). A model writes one although it is asked to leave the
    /// line out. It teaches students nothing, so it is never kept as content; <see cref="Missing"/> tells the teacher instead.
    /// </summary>
    public static bool SaysMissing(string text)
    {
        var plain = ArabicText.Normalize(LessonClaimSupport.WithoutMarkers(text)).Trim();
        return OnlyNone.IsMatch(plain) || NoneInSource.IsMatch(plain) || NonePart.IsMatch(plain);
    }

    public static string NoExample(bool arabic) => arabic ? "لا يوجد مثال محلول مكتمل في هذا الدرس. أعد توليد هذا القسم أو اكتب مثالًا." : "This lesson has no complete worked example. Generate this section again or write one.";
    public static string NoQuestions(bool arabic) => arabic ? "لا توجد أسئلة تقويم مؤكدة لهذا الدرس بعد." : "This lesson has no confirmed assessment questions yet.";

    /// <summary>A section that only holds one of ORBIT's own notes to the teacher. It is shown on the teacher's page and never in a document.</summary>
    public static bool IsTeacherNote(TeacherStudioSection section) =>
        section.Body.Trim() is var body && (body == NoExample(true) || body == NoExample(false) || body == NoQuestions(true) || body == NoQuestions(false));

    /// <summary>
    /// The sections of a planned lesson without lines that only say something is missing, without repeated labelled lines, and without a worked
    /// example whose question or solution cannot be used. Lessons saved earlier are cleaned the same way when they are read.
    /// </summary>
    public static IReadOnlyList<TeacherStudioSection> Clean(IReadOnlyList<TeacherStudioSection> sections, bool arabic)
    {
        var clean = new List<TeacherStudioSection>();
        foreach (var section in sections)
        {
            if (IsTeacherNote(section)) { clean.Add(section); continue; }
            var body = section.Key switch
            {
                "Concepts" => Localize(section.Body, arabic),
                "Examples" => WithUsableExamples(section.Body, arabic),
                Investigation => WithOrigin(section.Body, arabic),
                // The timed activities have their own reader and labels.
                LessonPlanText.Activities => section.Body,
                _ => string.Join('\n', section.Body.Replace("\r", "").Split('\n').Where(x => x.Trim().Length == 0 || !SaysMissing(ValueOf(x)))).Trim()
            };
            if (body.Length > 0) clean.Add(section with { Body = body });
            else if (section.Key == "Examples") clean.Add(section with { Body = NoExample(arabic) });
            else if (section.Key != Investigation) clean.Add(section);
        }
        return clean;
    }

    /// <summary>The text of a line without its list mark and short label ("- Support: ...").</summary>
    internal static string ValueOf(string line)
    {
        var text = ListMark.Replace(line, "").Trim();
        var colon = text.IndexOf(':');
        return colon is > 0 and < 30 && text.Length > colon + 1 ? text[(colon + 1)..].Trim() : text;
    }

    // ---- Reading and writing the lines -------------------------------------------------------------------------------------------------

    private static string Name(string key, bool arabic)
    {
        var label = Labels.First(x => x.Key == key);
        return arabic ? label.Ar : label.En;
    }

    private static string? KeyOf(string label) =>
        Labels.FirstOrDefault(x => new[] { x.Key, x.Ar, x.En }.Any(name => name.Equals(label, StringComparison.OrdinalIgnoreCase))).Key;

    /// <summary>
    /// The labelled lines of a text, and its other lines as they were (Key null). A label alone on its line gives its name to the list under it.
    /// </summary>
    internal static List<(string? Key, string Text)> Read(string body, IReadOnlyCollection<string>? only = null)
    {
        var lines = new List<(string? Key, string Text)>();
        var seen = new HashSet<string>();
        string? open = null;
        // A labelled line that says something is missing, or that repeats an earlier one, is not content.
        void Add(string key, string value)
        {
            if (!SaysMissing(value) && seen.Add(key + Letters(value))) lines.Add((key, value));
        }
        foreach (var line in body.Replace("\r", "").Split('\n'))
        {
            var match = LabelledLine.Match(line);
            var key = match.Success ? KeyOf(match.Groups["label"].Value) : null;
            if (key is not null && (only is null || only.Contains(key)))
            {
                var value = match.Groups["value"].Value.Replace("**", "").Trim();
                open = value.Length == 0 ? key : null;
                if (value.Length > 0) Add(key, value);
            }
            else if (open is not null && line.Trim().Length > 0 && !LessonPlanText.HasLabel(line)) Add(open, ListMark.Replace(line, "").Trim());
            else if (only is null && line.Trim().Length > 0 && SaysMissing(ListMark.Replace(line, ""))) { }
            else
            {
                if (line.Trim().Length > 0) open = null;
                lines.Add((null, line));
            }
        }
        return lines;
    }

    /// <summary>One line on its own: its label, if it has one of the known labels, and its text.</summary>
    internal static (string? Key, string Value) Labelled(string line) =>
        LabelledLine.Match(line) is { Success: true } match ? (KeyOf(match.Groups["label"].Value), match.Groups["value"].Value.Replace("**", "").Trim()) : (null, line);

    internal static string Letters(string text) => new(ArabicText.Normalize(LessonClaimSupport.WithoutMarkers(text)).Where(char.IsLetterOrDigit).ToArray());

    internal static string Line(string key, string value, bool arabic) => $"- {Name(key, arabic)}: {value}";

    /// <summary>The same text with the model's English labels in the words of the lesson's language.</summary>
    public static string Localize(string body, bool arabic) =>
        string.Join('\n', Read(body).Select(x => x.Key is null ? x.Text : Line(x.Key, x.Text, arabic))).Trim();

    // ---- Whether an activity can be done ---------------------------------------------------------------------------------------------------

    private static readonly Regex ExampleMark = new(@"^\W*(?:مثال|example)(?:\s+[^:]{1,20})?\s*[:：]", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// The different steps that tell the students to do something. A copied example, a question and a line that is the activity's own question, prediction or
    /// conclusion are none. Whether a remaining step is a good instruction is for the teacher to judge.
    /// </summary>
    private static int Instructions(ClassInvestigation work)
    {
        var said = new[] { work.Question, work.Prediction, work.Conclusion }.Select(Letters).Where(x => x.Length > 0).ToHashSet();
        return work.Steps.Where(x => !ExampleMark.IsMatch(ArabicText.Normalize(x)) && !x.TrimEnd().EndsWith('?') && !x.TrimEnd().EndsWith('؟')).Select(Letters).Where(x => x.Length > 0 && !said.Contains(x)).Distinct().Count();
    }

    /// <summary>What an activity needs before students can do it: two different instructions, and a results table when they measure. Empty: it can be done.</summary>
    internal static IReadOnlyList<string> Gaps(ClassInvestigation work) =>
        [.. Instructions(work) < 2 ? new[] { "Procedure" } : [], .. work.Columns.Count == 0 && LessonTeachingRules.TakesValues(work.Steps) ? new[] { "ResultsTable" } : []];

    // ---- One activity, one relationship ----------------------------------------------------------------------------------------------------

    private static readonly string[] VagueWords = ["نوع", "مقدار", "قيمه", "عدد", "تغير", "تغيير", "اختلاف", "type", "kind", "size", "amount", "value", "number", "change"];

    /// <summary>Whether a text names a variable of the activity, in any of its word forms and without words that fit every variable.</summary>
    internal static bool Names(string text, IReadOnlyList<string> variable)
    {
        var all = SourceSupport.ContentTerms(LessonClaimSupport.WithoutMarkers(Regex.Replace(string.Join(' ', variable), @"\([^()]*\)", " ")));
        var own = all.Where(x => !VagueWords.Any(y => SourceSupport.StemsMatch(x, ArabicText.Stem(y)))).ToList();
        var words = SourceSupport.ContentTerms(text);
        return (own.Count > 0 ? own : all).Any(x => words.Any(y => SourceSupport.StemsMatch(x, y)));
    }

    /// <summary>
    /// The parts of an activity that are about something else than its variables: Question, Steps, Controlled, Conclusion. Empty when nothing is
    /// changed and measured, because then there is no such relationship. Compared by words, so it is a reason to look, not a proof.
    /// Answer: the students could do every step and still not answer the activity's question. This is checked with and without variables.
    /// </summary>
    public static IReadOnlyList<string> Mismatches(ClassInvestigation work)
    {
        var parts = new List<string>();
        if (!CanAnswer(work)) parts.Add("Answer");
        if (work.Independent.Count == 0 || work.Dependent.Count == 0) return parts;
        if (!Names(work.Question, work.Independent) && !Names(work.Question, work.Dependent)) parts.Add("Question");
        if (!Names(string.Join(' ', work.Steps), work.Independent)) parts.Add("Steps");
        if (work.Controlled.Any(x => work.Independent.Any(y => Letters(x) == Letters(y)))) parts.Add("Controlled");
        if (work.Conclusion.Length > 0 && !Names(work.Conclusion, [work.Question, .. work.Independent, .. work.Dependent])) parts.Add("Conclusion");
        return parts;
    }

    // Words of a question that name nothing the students work with.
    private static readonly string[] AskingWords = [.. VagueWords, "يحدث", "يوثر", "تاثير", "اثر", "علاقه", "نحدد", "نعرف", "نستطيع", "يمكن", "نستخدم", "استخدام", "سبب", "فرق", "افضل", "طريقه",
        "happen", "affect", "effect", "relationship", "determine", "find", "know", "use", "using", "best", "way", "reason", "difference", "between"];
    private static readonly Regex Figure = new(@"(?<![\p{L}\p{N}])\d+(?:[.,٫]\d+)?", RegexOptions.Compiled);

    /// <summary>
    /// Whether the procedure can lead to an answer: every value the question names is used in the steps, the materials or the table, something the question
    /// names is worked with there, and at least half of its words belong to the activity as a whole (its analysis and its conclusion included).
    /// </summary>
    private static bool CanAnswer(ClassInvestigation work)
    {
        static List<string> Figures(string text) => Figure.Matches(ArabicText.Normalize(LessonClaimSupport.WithoutMarkers(text))).Select(x => x.Value.Replace('٫', '.').Replace(',', '.')).ToList();
        var question = LessonClaimSupport.WithoutMarkers(work.Question);
        var done = string.Join(' ', [.. work.Steps, .. work.Materials, .. work.Columns, .. work.Independent, .. work.Dependent]);
        if (Figures(question).Except(Figures(done)).Any()) return false;
        var asked = SourceSupport.ContentTerms(Figure.Replace(ArabicText.Normalize(question), " ")).Where(x => x.Length > 1 && !AskingWords.Any(y => SourceSupport.StemsMatch(x, ArabicText.Stem(y)))).Distinct().ToList();
        if (asked.Count == 0) return true;
        int Named(string text) { var words = SourceSupport.ContentTerms(text); return asked.Count(x => words.Any(y => SourceSupport.StemsMatch(x, y))); }
        return Named(done) > 0 && Named(string.Join(' ', [done, .. work.Analysis, work.Conclusion, work.Outcome])) * 2 >= asked.Count;
    }

    /// <summary>
    /// A newly written activity in which the prediction, the results table and the analysis belong to its own variables. A prediction about another
    /// change is replaced by a question made from the variables, a missing column of a variable is added empty, and an analysis that names neither
    /// variable gets a question that does. Nothing is said about the result. A strategy without a prediction stage gets no prediction.
    /// Only for new text: what a teacher edited is never changed.
    /// </summary>
    public static string? Align(string? body, bool predicts, bool arabic)
    {
        if (body is null) return null;
        var lines = Read(body);
        if (!predicts) lines.RemoveAll(x => x.Key == "Prediction");
        if (ReadInvestigation(lines, true) is { Independent.Count: > 0, Dependent.Count: > 0 } work)
        {
            string Plain(IReadOnlyList<string> items) => LessonClaimSupport.WithoutMarkers(string.Join(arabic ? "، " : ", ", items)).Trim();
            var (changed, measured) = (Plain(work.Independent), Plain(work.Dependent));
            void Put(string key, string text)
            {
                var at = lines.FindIndex(x => x.Key == key);
                lines.RemoveAll(x => x.Key == key);
                // The order of the lines on the lesson page is the order of the work.
                if (at < 0) at = key == "Prediction" ? lines.FindIndex(x => x.Key == "Question") + 1 : lines.FindIndex(x => x.Key is "Conclusion" or "Outcome" or "Origin");
                lines.Insert(at < 0 || at > lines.Count ? lines.Count : at, (key, text));
            }
            if (predicts && !Names(work.Prediction, work.Independent))
                Put("Prediction", PredictionQuestion(changed, measured, arabic));
            var columns = ActivityMeasurements.Of(work.Independent, work.Dependent, work.Controlled, work.Columns.Select(x => (x, (string?)null))).Completed(6)
                .Select(x => x.Unit is null ? x.Name : $"{x.Name} ({x.Unit})").ToList();
            if (columns.Count > 1 && !columns.SequenceEqual(work.Columns)) Put("Table", string.Join(arabic ? "؛ " : "; ", columns));
            if (!work.Analysis.Any(x => Names(x, work.Independent) || Names(x, work.Dependent)))
            {
                var at = lines.FindLastIndex(x => x.Key == "Analysis") is >= 0 and var last ? last + 1 : lines.FindIndex(x => x.Key is "Conclusion" or "Outcome" or "Origin");
                lines.Insert(at < 0 ? lines.Count : at, ("Analysis", RelationQuestion(changed, measured, arabic)));
            }
        }
        return string.Join('\n', lines.Select(x => x.Key is null ? x.Text : Line(x.Key, x.Text, arabic))).Trim();
    }

    /// <summary>
    /// Whether a line says what an earlier line already said: nearly all its content words are in that line, with the same numbers. A longer line that
    /// adds something ("a zero BETWEEN two digits is significant") is not a repetition.
    /// </summary>
    public static bool Repeats(string text, IEnumerable<string> earlier)
    {
        static string Numbers(string x) => string.Join(' ', Regex.Matches(ArabicText.Normalize(x), @"\d+(?:[.,٫]\d+)?").Select(y => y.Value).Order());
        var words = SourceSupport.ContentTerms(text);
        return earlier.Any(x =>
        {
            if (Letters(x) == Letters(text)) return true;
            var other = SourceSupport.ContentTerms(x);
            return words.Count >= 4 && Numbers(x) == Numbers(text) && words.Count(a => other.Any(b => SourceSupport.StemsMatch(a, b))) >= 0.85 * words.Count &&
                   SourceSupport.Conflicts(text, words, x) is null;
        });
    }

    /// <summary>Takes the practical activity out of the model's Activities answer. Investigation is null when the answer has none.</summary>
    public static (string Activities, string? Investigation) TakeInvestigation(string body, bool arabic)
    {
        var lines = Read(body, InvestigationKeys);
        var own = WithOrigin(string.Join('\n', lines.Where(x => x.Key is not null).Select(x => Line(x.Key!, x.Text, arabic))), arabic);
        return (string.Join('\n', lines.Where(x => x.Key is null).Select(x => x.Text)).Trim(), own.Length == 0 ? null : own);
    }

    /// <summary>
    /// The practical activity with one line that says where it comes from. "Textbook" only when every step still carries the marker of a source,
    /// which the engine removes when that source does not support the step. The teacher can correct the line.
    /// </summary>
    private static string WithOrigin(string body, bool arabic)
    {
        var lines = Read(body);
        if (lines.All(x => x.Key is null)) return Localize(body, arabic);
        var origin = lines.Any(x => x.Key == "Origin") ? "" : "\n" + Line("Origin", IsSuggested(lines)
            ? SuggestedOrigin(arabic)
            : arabic ? "نشاط وارد في الكتاب المدرسي" : "An activity from the textbook", arabic);
        return (Localize(body, arabic) + origin).Trim();
    }

    internal static string PredictionQuestion(string changed, string measured, bool arabic) =>
        arabic ? $"ما الذي تتوقعه بشأن «{measured}» عندما نغيّر «{changed}»؟ ولماذا؟" : $"What do you expect about \"{measured}\" when we change \"{changed}\", and why?";
    internal static string RelationQuestion(string changed, string measured, bool arabic) =>
        arabic ? $"ما العلاقة التي تلاحظها في جدولك بين «{changed}» و«{measured}»؟ علّل من نتائجك."
            : $"What relationship between \"{changed}\" and \"{measured}\" do you see in your table? Give reasons from your results.";

    internal static string SuggestedOrigin(bool arabic) =>
        arabic ? "نشاط مقترح من ORBIT مبني على مفاهيم الدرس، وليس من الكتاب المدرسي" : "Suggested by ORBIT from the lesson's concepts; not a textbook activity";

    private static readonly Regex SourceMarker = new(@"\[S\d+\]", RegexOptions.Compiled);
    private static bool IsSuggested(List<(string? Key, string Text)> lines)
    {
        return IsSuggested(lines.FirstOrDefault(x => x.Key == "Origin").Text ?? "", lines.Where(x => x.Key == "Step").Select(x => x.Text).ToList());
    }

    /// <param name="steps">The steps with their source markers.</param>
    internal static bool IsSuggested(string origin, IReadOnlyList<string> steps) => origin.Length > 0
        ? origin.Contains("مقترح") || origin.Contains("suggest", StringComparison.OrdinalIgnoreCase) : steps.Count == 0 || !steps.All(x => SourceMarker.IsMatch(x));

    /// <summary>The Examples section with only its usable worked examples; every other line stays.</summary>
    private static string WithUsableExamples(string body, bool arabic)
    {
        var lines = Read(body);
        var usable = Problems(lines, arabic, Readable).SelectMany(x => new[] { Line("Given", x.Given, arabic), Line("Find", x.Find, arabic) }
            .Concat(x.Steps.Select(step => Line("Step", step, arabic))).Append(Line("Answer", x.Answer, arabic)));
        var others = lines.Where(x => x.Key is not ("Given" or "Find" or "Step" or "Answer")).Select(x => x.Key is null ? x.Text : Line(x.Key, x.Text, arabic));
        return string.Join('\n', usable.Concat(others)).Trim();
    }

    // ---- The structured content ----------------------------------------------------------------------------------------------------------

    public static TeachingContent Content(IReadOnlyList<TeacherStudioSection> sections)
    {
        List<(string? Key, string Text)> Lines(string section) =>
            Read(LessonCitations.ForExport(sections.FirstOrDefault(x => x.Key == section && !IsTeacherNote(x))?.Body ?? "")).Where(x => x.Text.Trim().Length > 0).ToList();
        var (concepts, examples) = (Lines("Concepts"), Lines("Examples"));
        List<string> All(IEnumerable<(string? Key, string Text)> from, string key) => from.Where(x => x.Key == key).Select(x => x.Text.Trim()).ToList();
        var both = concepts.Concat(examples).ToList();
        // A plain line (written by the teacher, or by a model that left the label out) is part of the explanation too, so no text disappears.
        static bool IsIllustration(string text) => text.StartsWith("Illustrations", StringComparison.OrdinalIgnoreCase);
        List<string> Plain(IEnumerable<(string? Key, string Text)> from) => from.Select(x => ListMark.Replace(x.Text, "").Trim()).Where(x => x.Length > 2 && !IsIllustration(x)).ToList();
        var problems = Problems(examples, examples.Any(x => ArabicText.ContainsArabic(x.Text)), Usable);
        // A daily-life example that only repeats the worked example or another line is not shown twice.
        var said = problems.Select(x => Letters(x.Given)).ToHashSet();
        List<string> New(IEnumerable<string> texts) => texts.Where(x => said.Add(Letters(x))).ToList();
        List<string> Different(IEnumerable<string> texts)
        {
            var kept = new List<string>();
            foreach (var text in New(texts)) if (!Repeats(text, kept)) kept.Add(text);
            return kept;
        }
        var investigation = sections.FirstOrDefault(x => x.Key == Investigation)?.Body ?? "";
        var work = ReadInvestigation(Lines(Investigation), IsSuggested(Read(investigation)));
        var gaps = work is null ? [] : Gaps(work);
        return new TeachingContent(New(Plain(concepts.Where(x => x.Key is null or "Idea"))), All(concepts, "Term").Select(Term).OfType<TeachingTerm>().ToList(), New(All(concepts, "Law")),
            All(concepts, "Formula").FirstOrDefault()?.TrimEnd('.', ' ') ?? "", All(concepts, "Symbols").SelectMany(Items).Select(Symbol).OfType<TeachingSymbol>().ToList(),
            problems, New(Plain(examples.Where(x => x.Key is null))), Different(All(both, "Life")), Mistakes(concepts), gaps.Count == 0 ? work : null)
        { ActivityGaps = gaps, OtherFormulas = All(concepts, "Formula").Skip(1).Select(x => x.TrimEnd('.', ' ')).Where(x => x.Length > 0).ToList() };
    }

    /// <summary>
    /// The parts a complete lesson should have and this one does not, for the teacher only: Explanation, Definitions, Symbols, WorkedExample,
    /// Investigation, and for a practical activity Materials, Procedure, Variables, ResultsTable, ActivityConsistency (its question, steps and variables
    /// are not about the same thing, or its steps cannot answer its question). Many lessons have no formula, so a missing one is not reported; a formula without its symbols is.
    /// Variables and a results table are only expected where something is measured, and in an inquiry lesson (<paramref name="investigates"/>).
    /// </summary>
    public static IReadOnlyList<string> Missing(IReadOnlyList<TeacherStudioSection> sections, bool investigates = false) =>
        Missing(Content(sections), investigates, sections.Any(x => x.Key == Investigation && x.Body.Length > 0));

    /// <param name="described">Whether the lesson has a text for its practical activity, also when that text cannot be used.</param>
    public static IReadOnlyList<string> Missing(TeachingContent content, bool investigates, bool described)
    {
        var missing = new List<string>();
        if (content.Ideas.Count == 0) missing.Add("Explanation");
        if (content.Terms.Count == 0) missing.Add("Definitions");
        if (content.Formula.Length > 0 && content.Symbols.Count == 0) missing.Add("Symbols");
        if (content.Examples.Count == 0) missing.Add("WorkedExample");
        if (content.Investigation is not { } work)
        {
            // An activity whose steps are missing cannot be done, so it is not shown at all.
            missing.AddRange(content.ActivityGaps.Count > 0 ? content.ActivityGaps : [described ? "Procedure" : "Investigation"]);
            return missing;
        }
        if (work.Materials.Count == 0) missing.Add("Materials");
        if (investigates || work.Independent.Count + work.Dependent.Count + work.Columns.Count > 0)
        {
            if (work.Independent.Count == 0 || work.Dependent.Count == 0) missing.Add("Variables");
            if (work.Columns.Count == 0) missing.Add("ResultsTable");
        }
        if (Mismatches(work).Any(x => x != "Conclusion")) missing.Add("ActivityConsistency");
        return missing;
    }

    internal static IEnumerable<string> Items(string text) =>
        text.Split([';', '؛', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => x.TrimEnd('.')).Where(x => x.Length > 0);

    internal static TeachingTerm? Term(string text)
    {
        var colon = text.IndexOf(':');
        return colon is > 1 and < 80 && text.Length - colon > 4 ? new(text[..colon].Trim(), text[(colon + 1)..].Trim()) : null;
    }

    internal static TeachingSymbol? Symbol(string text) =>
        SymbolPart.Match(text) is { Success: true } x ? new(x.Groups["symbol"].Value, x.Groups["name"].Value.Trim(), x.Groups["unit"].Value.Trim()) : null;

    /// <summary>Each "Given" starts a problem. One without a question, steps or an answer, or whose situation already gives the answer, is not a worked example.</summary>
    private static List<WorkedProblem> Problems(List<(string? Key, string Text)> lines, bool arabic, Func<string, string, IReadOnlyList<string>, string, bool, WorkedProblem?> accept)
    {
        var problems = new List<WorkedProblem>();
        var starts = Enumerable.Range(0, lines.Count).Where(i => lines[i].Key == "Given" && (i == 0 || lines[i - 1].Key != "Given")).ToList();
        for (var i = 0; i < starts.Count; i++)
        {
            var part = lines[starts[i]..(i + 1 < starts.Count ? starts[i + 1] : lines.Count)];
            string Joined(string key) => string.Join(" ", part.Where(x => x.Key == key).Select(x => x.Text.Trim()));
            var (given, answer) = (Joined("Given"), Joined("Answer"));
            if (accept(given, Joined("Find"), part.Where(x => x.Key == "Step").Select(x => x.Text.Trim()).ToList(), answer, arabic) is { } problem) problems.Add(problem);
        }
        return problems;
    }

    /// <summary>The worked example with a clear question and only its useful steps, or null when it cannot be taught from.</summary>
    internal static WorkedProblem? Usable(string given, string find, IReadOnlyList<string> steps, string answer, bool arabic) =>
        Readable(given, find, steps, answer, arabic) is { } problem && !AnswerLeak.InSituation(given, find, problem.Steps, answer) && WorkedAnswer.ShowsCalculation(given, find, problem.Steps, answer) ? problem : null;

    /// <summary>
    /// An example that a saved lesson keeps in its text. One that is readable and not usable (its result is already given, its calculation is missing) stays on
    /// the lesson page, where the teacher can correct it, and is left out of the slides and the preparation.
    /// </summary>
    private static WorkedProblem? Readable(string given, string find, IReadOnlyList<string> steps, string answer, bool arabic)
    {
        // A step that only repeats the situation or the answer explains nothing.
        var useful = steps.Where(x => Letters(x) != Letters(given) && Letters(x) != Letters(answer)).ToList();
        return useful.Count > 0 && answer.Length > 0 && !GivesAnswer(given, answer) && UsesGiven(given, find, string.Join(' ', useful) + " " + answer) && AsQuestion(find, answer, arabic) is { } question
            ? new(given, question, useful, answer) : null;
    }

    private static readonly Regex QuestionWord = new(@"^\W*(?:(?:ف|و|ب|ل|ك|من|في|الي|علي|عن)?\s*(?:ما|ماذا|لماذا|كيف|كم|اين|متي|اي|ايهما|ايهم|هل|من)(?!\p{L})|(?:what|why|how|which|when|where|who|is|are|does|do|can|will)\b)", RegexOptions.Compiled);
    private static readonly Regex TaskWord = new(@"^\W*(?:احسب|جد|اوجد|حدد|فسر|وضح|اشرح|استنتج|قارن|اذكر|صف|رتب|حلل|اثبت|اكتب|calculate|find|explain|determine|compute|state|identify|describe|compare|show|solve|write|name)(?!\p{L})", RegexOptions.Compiled);

    /// <summary>
    /// What the example asks, as a clear question or task, or null. "the acceleration" of a calculation becomes "Calculate the acceleration.";
    /// any other fragment is not a question, and ORBIT does not guess what was meant.
    /// </summary>
    private static string? AsQuestion(string find, string answer, bool arabic)
    {
        var marker = string.Concat(SourceMarker.Matches(find).Select(x => " " + x.Value).Distinct());
        var text = SourceMarker.Replace(find, "").Trim().TrimEnd('.', ' ');
        if (text.Length < 3) return null;
        if (text.EndsWith('?') || text.EndsWith('؟')) return text + marker;
        var plain = ArabicText.Normalize(text);
        if (QuestionWord.IsMatch(plain)) return text + (arabic ? "؟" : "?") + marker;
        if (TaskWord.IsMatch(plain)) return text + "." + marker;
        return answer.Any(char.IsDigit) && text.Split(' ').Length <= 6 ? (arabic ? "احسب " : "Calculate ") + text + "." + marker : null;
    }

    /// <summary>
    /// False when the question brings its own values and the solution never uses a value of the situation: then the question is about another case than
    /// the one that was described.
    /// </summary>
    private static bool UsesGiven(string given, string find, string solution)
    {
        static HashSet<decimal> Values(string text) => SchoolQuantities.Read(LessonClaimSupport.WithoutMarkers(text)).Where(x => x.Unit.Length > 0 || x.Number.Contains('.')).Select(x => x.Value).ToHashSet();
        var (described, asked) = (Values(given), Values(find));
        return described.Count == 0 || asked.Count == 0 || described.Overlaps(asked) || described.Overlaps(Values(solution));
    }

    /// <summary>Whether the situation already says the answer, so that nothing is left to work out.</summary>
    internal static bool GivesAnswer(string given, string answer)
    {
        var (situation, result) = (Letters(given), Letters(answer));
        // The same number may be given and asked for again (two equal forces), so a bare quantity in both is not a leaked answer.
        if (result.Length >= (answer.Any(char.IsDigit) ? 15 : 3) && situation.Contains(result, StringComparison.Ordinal)) return true;
        var terms = SourceSupport.ContentTerms(LessonClaimSupport.WithoutMarkers(answer));
        return terms.Count >= 3 && !answer.Any(char.IsDigit) && SourceSupport.LexicalCoverage(terms, given) >= 0.9;
    }

    /// <summary>Whether a text is a question or tells the students to do something.</summary>
    internal static bool IsTask(string text) => ArabicText.Normalize(text) is var plain && (QuestionWord.IsMatch(plain) || TaskWord.IsMatch(plain));

    private static List<CommonMistake> Mistakes(List<(string? Key, string Text)> lines)
    {
        var mistakes = new List<CommonMistake>();
        for (var i = 0; i < lines.Count; i++)
            if (lines[i].Key == "Mistake") mistakes.Add(new(lines[i].Text.Trim(), i + 1 < lines.Count && lines[i + 1].Key == "Correction" ? lines[i + 1].Text.Trim() : ""));
        return mistakes;
    }

    private static readonly Regex ColumnValue = new(@"=|^\s*[0-9٠-٩]|\s[0-9٠-٩]+(?:[.,٫][0-9٠-٩]+)?(?:\s|$)", RegexOptions.Compiled);

    /// <summary>A column with a value in it would be an invented result; a number may only stand in a unit such as (m/s2).</summary>
    internal static bool IsColumn(string text) => !ColumnValue.IsMatch(text);

    private static ClassInvestigation? ReadInvestigation(List<(string? Key, string Text)> lines, bool suggested)
    {
        List<string> All(string key) => lines.Where(x => x.Key == key).Select(x => x.Text.Trim()).ToList();
        string One(string key) => string.Join(" ", All(key));
        List<string> List(string key) => All(key).SelectMany(Items).ToList();
        var result = new ClassInvestigation(One("Question"), One("Prediction"), List("Materials"), All("Step"), List("Independent"), List("Dependent"), List("Controlled"),
            List("Table").Where(IsColumn).ToList(), All("Analysis"), One("Conclusion"), One("Outcome"), suggested);
        return result.Question.Length > 0 && result.Steps.Count > 0 ? result : null;
    }
}
