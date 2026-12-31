using System.Globalization;
using System.Text;
using Microsoft.Extensions.Options;
using Orbit.Ai.Text;
using Orbit.Web.Areas.School.Models.AcademicYears;

namespace Orbit.Web.Reports.Analysis;

/// <summary>
/// Question to report to calculated figures to (later) a written explanation. Every step except the last works without AI, so the answer
/// always contains the right report and its figures.
/// </summary>
public sealed class ReportAnalysisService(ReportService reports, IReportExplainer explainer, IOptions<ReportAnalysisOptions> options)
{
    /// <summary>A pattern over fewer rows than this would describe individuals, not a group.</summary>
    private const int MinimumRows = 5;

    /// <summary>Finds the report that answers the question and analyses it. Null when the person has no school to report on.</summary>
    public async Task<ReportAnalysisView?> AskAsync(Guid userId, ReportQuestion question, CancellationToken ct)
    {
        if (await reports.ListAsync(userId, question.School, ct) is null) return null;
        if (ReportQuestions.Match(question.Question ?? "") is not { } match)
            return Without(ReportAnalysisStatus.NoMatchingReport, Say("لا يوجد تقرير يجيب عن هذا السؤال من بيانات أوربت.", "No report answers this question from ORBIT's data."));
        var (view, _) = await AnalyseAsync(userId, match.Key, new ReportQuery { School = question.School }, match.LowestFirst, ct);
        return view;
    }

    public async Task<(ReportAnalysisView? View, ReportFailure Failure)> AnalyseAsync(Guid userId, string key, ReportQuery query, bool lowestFirst, CancellationToken ct)
    {
        var (report, failure) = await reports.RunAsync(userId, key, query, ct);
        if (report is null) return (null, failure);
        var evidence = Evidence(report);
        var measured = report.Data.Measure is { } measure ? report.AllRows.Count(row => row.Values.GetValueOrDefault(measure) is not null) : 0;
        ReportAnalysisView View(ReportAnalysisStatus status, string message, ReportExplanation? text = null, IReadOnlyList<ReportFinding>? findings = null) => new(status, message, key,
            Url("", key, query, report, lowestFirst), text?.Summary, findings ?? [], text?.Suggestions ?? [], evidence.Select(e => new ReportEvidence(e.Label, e.Value)).ToList(),
            Period(report), report.View.Notes, Limitations(report, measured));

        if (report.AllRows.Count == 0 || measured < MinimumRows)
            return (View(ReportAnalysisStatus.NotEnoughData, Say("البيانات أقل من أن تُستخلص منها أنماط. الأرقام المتاحة معروضة في التقرير.", "There is too little data to describe a pattern. The report shows the figures there are.")), ReportFailure.None);
        var explanation = options.Value.Enabled ? await explainer.ExplainAsync(Prompt(report, evidence), Schema, ct) : null;
        if (explanation is null)
            return (View(ReportAnalysisStatus.Unavailable, Say("الشرح المكتوب غير مفعّل بعد. التقرير وأرقامه متاحة بالكامل.", "The written explanation is not switched on yet. The report and its figures are fully available.")), ReportFailure.None);
        if (Check(explanation, evidence) is not { } verified)
            return (View(ReportAnalysisStatus.Refused, Say("لم يجتز الشرح فحص الأرقام، لذلك لم يُعرض.", "The explanation did not pass the check against the figures, so it is not shown.")), ReportFailure.None);
        return (View(ReportAnalysisStatus.Ready, "", explanation with { Summary = verified.Summary, Suggestions = verified.Suggestions }, verified.Findings), ReportFailure.None);
    }

    // ---- Figures ----------------------------------------------------------------------------------------------------------------------

    /// <summary>The headline figures, the highest and lowest rows of the report's measure, and the first and last point of each line chart with the change.</summary>
    private static IReadOnlyList<EvidenceItem> Evidence(ReportResult report)
    {
        var book = new EvidenceBook();
        ReportFigures.Add(book, report, report.Data.Measure, top: 3);
        return book.Items;
    }

    /// <param name="folder">"", "/teacher" or "/admin".</param>
    internal static string Url(string folder, string key, ReportQuery q, ReportResult report, bool lowestFirst)
    {
        var parts = new List<string>();
        void Add(string name, object? value) { if (value is not null) parts.Add($"{name}={Uri.EscapeDataString(value is DateOnly day ? day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : value.ToString()!)}"); }
        Add("school", q.School); Add("year", q.Year); Add("from", q.From); Add("to", q.To); Add("grade", q.Grade); Add("section", q.Section);
        Add("subject", q.Subject); Add("teacher", q.Teacher); Add("student", q.Student); Add("status", q.Status); Add("role", q.Role); Add("plan", q.Plan); Add("provider", q.Provider); Add("category", q.Category); Add("search", q.Search);
        // Weeks stay in time order; every other report opens sorted by its measure.
        if (q.Sort is not null) { Add("sort", q.Sort); Add("direction", q.Direction); }
        else if (report.Data.Measure is { } measure && report.View.Columns[0].Kind != ReportValueKind.Date) { Add("sort", measure); Add("direction", lowestFirst ? "asc" : "desc"); }
        return $"{folder}/reports/{key}" + (parts.Count == 0 ? "" : "?" + string.Join('&', parts));
    }

    private static string Period(ReportResult report)
    {
        var (q, c) = (report.Context.Query, report.Context);
        if (q.From is null && q.To is null) return report.View.Scope;
        return $"{report.View.Scope} · {q.From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "..."} - {q.To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? c.T("اليوم", "today")}";
    }

    private static List<string> Limitations(ReportResult report, int measured)
    {
        var c = report.Context;
        var list = new List<string> { c.T("الأرقام تصف ما سُجل في أوربت فقط، ولا تفسر الأسباب.", "The figures describe only what is recorded in ORBIT. They do not explain causes.") };
        if (report.Data.Measure is not null && measured < report.AllRows.Count)
            list.Add(c.T($"{report.AllRows.Count - measured} من السجلات بلا قيمة قابلة للحساب ولم تدخل في المقارنة.", $"{report.AllRows.Count - measured} records have no value to calculate and are left out of the comparison."));
        return list;
    }

    // ---- What a model will receive, and the check of what it returns ---------------------------------------------------------------------

    private static string Prompt(ReportResult report, IReadOnlyList<EvidenceItem> evidence)
    {
        var text = new StringBuilder();
        text.AppendLine($"You explain a school report to its manager. Write in {(report.Context.Arabic ? "simple Modern Standard Arabic" : "simple English")}.")
            .AppendLine("Use only the figures below. Write a figure only as its placeholder, for example {{E1}}. Never write a digit yourself and never calculate.")
            .AppendLine("Describe what the figures show. Do not state causes as facts, do not judge or name a person, and do not call participation achievement.")
            .AppendLine("Each finding lists the ids of its figures in evidence. suggestions are follow-up steps for a person to consider.")
            .AppendLine().AppendLine($"Report: {report.View.Title}");
        foreach (var note in report.View.Notes) text.AppendLine($"Definition: {note}");
        foreach (var item in evidence) text.AppendLine($"{item.Id} | {item.ModelLabel} | {item.Value}");
        return text.ToString();
    }

    private const string Schema = """
        {"type":"object","additionalProperties":false,"required":["summary","findings","suggestions"],"properties":{"summary":{"type":"string"},
        "findings":{"type":"array","maxItems":5,"items":{"type":"object","additionalProperties":false,"required":["text","evidence","kind"],"properties":{"text":{"type":"string"},
        "evidence":{"type":"array","minItems":1,"items":{"type":"string"}},"kind":{"enum":["Pattern","Change","Difficulty","Engagement"]}}}},
        "suggestions":{"type":"array","maxItems":4,"items":{"type":"string"}}}}
        """;

    /// <summary>
    /// Accepts the text only when every number comes from a placeholder that exists and every finding has evidence. Then the real figures are
    /// put in. One bad sentence refuses the whole text: a partly wrong explanation is worse than none.
    /// </summary>
    private static (string Summary, List<ReportFinding> Findings, List<string> Suggestions)? Check(ReportExplanation text, IReadOnlyList<EvidenceItem> evidence)
    {
        var known = evidence.ToDictionary(e => e.Id);
        var valid = true;
        string Fill(string sentence)
        {
            if (EvidenceText.Problem(sentence, known) is not null) { valid = false; return ""; }
            return EvidenceText.Fill(sentence, known);
        }
        var summary = Fill(text.Summary);
        var findings = new List<ReportFinding>();
        foreach (var finding in text.Findings)
        {
            if (finding.Evidence.Count == 0 || finding.Evidence.Any(id => !known.ContainsKey(id)) || !Enum.TryParse<ReportFindingKind>(finding.Kind, out var kind)) return null;
            findings.Add(new(Fill(finding.Text), finding.Evidence.Distinct().Select(id => new ReportEvidence(known[id].Label, known[id].Value)).ToList(), kind));
        }
        var suggestions = text.Suggestions.Select(Fill).ToList();
        return valid && findings.Count > 0 ? (summary, findings, suggestions) : null;
    }

    private static string Say(string arabic, string english) => Orbit.Web.ServerText.Say(arabic, english);
    private static ReportAnalysisView Without(ReportAnalysisStatus status, string message) => new(status, message, null, null, null, [], [], [], null, [], []);
}

/// <summary>
/// Matches a question to a report by its words, without AI. A question about something ORBIT does not report (attendance, official grades,
/// salaries) matches nothing, so nobody receives a different report as if it were the answer.
/// </summary>
public static class ReportQuestions
{
    // Each group is one idea; a report matches when every one of its groups has a word in the question. The most specific report comes first.
    private static readonly (string Key, string[][] Groups)[] Rules =
    [
        ("learning-topics", [["مفهوم", "مفاهيم", "صعوب", "يتعثر", "يعاني", "concept", "struggl", "difficult", "topic"]]),
        // "Teacher activity" is about the teachers. The rules below read "activity" as the activity of the students.
        ("workload", [["معلم", "teacher"], ["نشاط", "activity"]]),
        // Submissions compared between classes, not between assignments.
        ("class-engagement", [["تسليم", "submission"], ["شعب", "صفوف", "class", "section"], ["قارن", "مقارن", "بين", "compar", "between"]]),
        // "Which section has the lowest submission rate?" ranks the classes too.
        ("class-engagement", [["تسليم", "submission"], ["اي شعبه", "اي صف", "ما الشعبه", "الشعبه الاقل", "الشعبه الاعلي", "الشعبه الاكثر", "الشعبه الادني", "which section", "which class", "which of my class", "section has", "class has"]]),
        ("participation-trend", [["مشارك", "تفاعل", "نشاط", "participat", "engag", "activ"], ["تغير", "الزمن", "الوقت", "تطور", "شهر", "اسبوع", "over time", "chang", "trend", "week", "month"]]),
        ("class-engagement", [["مشارك", "تفاعل", "نشاط", "participat", "engag", "activ"], ["شعب", "صف", "صفوف", "class", "section"]]),
        ("participation", [["مشارك", "تفاعل", "نشاط", "participat", "engag", "activ"]]),
        ("workload", [["عبء", "اعباء", "نصاب", "حصص", "workload", "teaching load", "periods"]]),
        ("applications", [["متقدم", "طلبات التوظيف", "applicant", "applications"]]),
        ("recruitment", [["شاغر", "شواغر", "توظيف", "vacanc", "recruit", "hiring"]]),
        ("assignments", [["واجب", "تسليم", "assignment", "homework", "submission"]]),
        ("shared-lessons", [["دروس مشترك", "خطط", "shared lesson", "lesson plan"]]),
        // A number of students is the student report, also when the question says "enrolled". The number in every class is the class report.
        ("classes", [["كل شعبه", "كل صف", "each class", "each section", "per class", "per section", "every class", "every section"], ["طالب", "طلب", "طلاب", "student"]]),
        ("students", [["كم", "عدد", "how many", "number of"], ["طالب", "طلبه", "الطلب ", "طلاب", "student"]]),
        ("registrations", [["تسجيل", "منسحب", "registration", "enrol", "withdraw"]]),
        ("timetables", [["جدول", "جداول", "timetable", "schedule"]]),
        ("years", [["السنوات", "سنه دراسيه", "السنه الماضيه", "academic year", "last year", "years"]]),
        ("teaching", [["اسناد", "من يدرس", "who teaches", "teaching assignment"]]),
        ("teachers", [["معلم", "teacher"]]),
        ("classes", [["شعب", "صفوف", "class", "section"]]),
        ("students", [["طالب", "طلب", "طلاب", "student"]])
    ];
    // Words that mean another report for another role: "my classes" of a teacher, "schools" of the platform admin.
    private static readonly Dictionary<ReportAudience, (string Key, string[][] Groups)[]> OwnRules = new()
    {
        [ReportAudience.Teacher] = [.. Rules.Where(r => r.Key is "participation-trend" or "class-engagement" or "participation" or "assignments"), ("my-classes", [["شعب", "صف", "صفوف", "مواد", "ماده", "تقييم", "class", "section", "subject", "evaluation", "result"]]), ("participation", [["طالب", "طلب", "طلاب", "student"]])],
        [ReportAudience.Admin] =
        [
            ("payments", [["دفع", "مدفوعات", "ايراد", "payment", "revenue", "refund", "invoice"]]), ("subscriptions", [["اشتراك", "خطه", "subscri", "plan"]]), ("audit-log", [["سجل التدقيق", "اجراءات", "audit"]]),
            ("applications", [["متقدم", "طلبات التوظيف", "applicant", "applications"]]), ("recruitment", [["شاغر", "شواغر", "توظيف", "vacanc", "recruit", "hiring"]]),
            ("school-requests", [["انتظار", "قيد المراجعه", "waiting", "pending", "await"], ["مدرس", "مدارس", "school"]]), ("school-requests", [["طلبات المدارس", "طلبات التسجيل", "طلب تسجيل", "school request", "registration request"]]), ("platform-growth", [["نمو", "تطور", "جديد", "growth", "over time", "new "]]),
            // Accounts before activity: "active accounts" is a question about accounts.
            ("accounts", [["حساب", "مستخدم", "account", "user"]]), ("academic-activity", [["نشاط", "تفاعل", "مشارك", "تسليم", "واجب", "activ", "engag", "submission", "assignment"]]), ("schools", [["مدرسه", "مدارس", "school"]]),
            ("accounts", [["كم", "عدد", "how many", "number of"], ["معلم", "طالب", "طلاب", "طلبه", "teacher", "student"]])
        ],
        [ReportAudience.Student] = [(MyProgressReport.ReportKey, [["واجب", "تسليم", "تقدم", "تقييم", "نتيج", "ماده", "مواد", "ادائي", "assignment", "homework", "submi", "progress", "evaluation", "result", "subject", "doing"]])]
    };
    private static readonly string[] FollowUps = ["متابعه", "يحتاج", "تحتاج", "لم يسلم", "لم اسلم", "متاخر", "follow up", "follow-up", "attention", "need help", "not submitted", "missing", "overdue", "at risk"];
    private static readonly string[] NotRecorded = ["حضور", "غياب", "علامه", "علامات", "راتب", "رواتب", "attendance", "absen", "official grade", "average grade", "exam", "marks", "salary", "salaries"];
    private static readonly string[] Lowest = ["اقل", "ادني", "اضعف", "lower", "lowest", "least", "fewest", "weakest", "struggl", "صعوب"];

    /// <param name="audience">Each role has its own reports, so the same word can mean another one.</param>
    public static (string Key, bool LowestFirst)? Match(string question, ReportAudience audience = ReportAudience.School)
    {
        var text = Normal(question);
        if (text.Length == 0 || AsksForUnrecorded(question)) return null;
        foreach (var (key, groups) in OwnRules.GetValueOrDefault(audience, Rules))
            if (groups.All(words => Has(text, words))) return (key, Has(text, Lowest) || key == "learning-topics");
        return null;
    }

    /// <summary>The reports a question of this role can lead to.</summary>
    public static IEnumerable<string> Keys(ReportAudience audience) => OwnRules.GetValueOrDefault(audience, Rules).Select(r => r.Key).Distinct();

    /// <summary>Attendance, official grades and salaries are not part of any report.</summary>
    public static bool AsksForUnrecorded(string question) => Has(Normal(question), NotRecorded);
    /// <summary>Which students or assignments need a look.</summary>
    public static bool AsksForFollowUp(string question) => Has(Normal(question), FollowUps);
    public static bool AsksForLowest(string question) => Has(Normal(question), Lowest);

    private static readonly string[] Highest = ["اعلي", "اكثر", "اكبر", "highest", "most ", "largest", "biggest"];
    // The figure a question names, by the key of the report's fact. Only for figures a report already has.
    private static readonly (string Key, string[] Words)[] Named =
    [
        ("withdrawn", ["منسحب", "انسحب", "withdr"]), ("transferred", ["منقول", "نقل", "transfer"]), ("unplaced", ["بلا شعبه", "without a class", "not placed"]), ("pending", ["انتظار", "await", "pending", "waiting"]),
        ("late", ["متاخر", " late"]), ("missing", ["ناقص", "missing"]), ("rate", ["نسبه التسليم", "نسبه تسليم", "submission rate"]),
        ("enrolled", ["ملتحق", "مسجل", "enrol", "كم طالب", "عدد الطلاب", "عدد الطلبه", "how many students", "number of students"]),
        ("students", ["كم طالب", "عدد الطلاب", "عدد الطلبه", "how many students", "number of students"])
    ];

    /// <summary>
    /// The figures that answer the question itself, to be shown first: who is highest or lowest, or the number that was asked for. Empty when the question is
    /// broader than one figure. It chooses among calculated figures and calculates nothing.
    /// </summary>
    public static IReadOnlyList<EvidenceItem> Direct(string question, IReadOnlyList<EvidenceItem> items)
    {
        var text = Normal(question);
        EvidenceRank? rank = Has(text, Lowest) ? EvidenceRank.Lowest : Has(text, Highest) ? EvidenceRank.Highest : null;
        if (rank is not null) return items.Where(item => item.Name is not null && item.Rank == rank).ToList();
        foreach (var (key, words) in Named)
            if (Has(text, words) && items.FirstOrDefault(item => item.Series == key && item.Name is null) is { } found) return [found];
        return [];
    }

    /// <summary>The grade and class named in a question, for example "Grade 5 A" or "الصف الخامس شعبة أ". Null when none is named.</summary>
    /// <param name="Section">The class within the grade, as typed. Sure is false when it is only a word after the grade and may mean something else.</param>
    public sealed record Place(byte Grade, string? Section, bool Sure);

    public static Place? PlaceOf(string question)
    {
        var words = new string(Normal(question).Select(ch => char.IsLetterOrDigit(ch) ? ch : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            if (words[i] is not ("grade" or "صف" or "الصف" or "للصف" or "بالصف" or "والصف")) continue;
            var (level, next) = ((byte?)null, i + 1);
            // "الثاني عشر" is two words, so two are tried before one. "5th grade" has the number in front.
            foreach (var length in new[] { 2, 1 })
                if (level is null && i + length < words.Length && GradeNames.FindStandardLevel(string.Join(' ', words[(i + 1)..(i + 1 + length)])) is { } after) (level, next) = (after, i + 1 + length);
            if (level is null && i > 0) level = GradeNames.FindStandardLevel(words[i - 1]);
            if (level is null) continue;
            var sure = next < words.Length && words[next] is "section" or "class" or "شعبه" or "الشعبه";
            if (sure) next++;
            return new(level.Value, next < words.Length ? words[next] : null, sure && next < words.Length);
        }
        return null;
    }

    private static bool Has(string text, IEnumerable<string> words) => words.Any(word => text.Contains(Normal(word), StringComparison.Ordinal));
    private static string Normal(string text) => ArabicText.Normalize(text).Trim().ToLowerInvariant();
}
