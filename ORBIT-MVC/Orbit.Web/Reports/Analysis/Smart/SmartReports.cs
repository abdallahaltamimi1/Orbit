using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Orbit.Ai.Security;
using Orbit.Web.Data;
using static Orbit.Web.ServerText;

namespace Orbit.Web.Reports.Analysis.Smart;

/// <summary>
/// "AI Reports": the whole way from a typed request to a finished report.
/// <code>
/// request -> access check (ReportService) -> a model reads it (SmartUnderstanding), else the words (SmartRequestReader) -> checked specification (SmartReportPlanner)
///         -> fixed queries (SmartReportData) -> figures (SmartReportCalculator) -> text (SmartReportWriter, else SmartNarratives) -> kept (SmartReportHistory)
/// </code>
/// Refining a report starts the same way again with the earlier specification: access, queries and figures are never taken from the earlier text.
/// </summary>
/// <remarks>
/// One engine serves the school manager, the teacher and the platform admin. The page says for whom it is (<see cref="ReportAudience"/>), and that has to be the role of
/// the signed-in person too. Without it the check for school managers runs, so a forgotten argument refuses a teacher instead of showing the whole school.
/// A teacher gets the own classes and subjects only; an admin gets the reports of the platform (<see cref="SmartPlatform"/>).
/// </remarks>
public sealed partial class SmartReports(ReportService reports, SmartReportData data, AiUsageReport usage, SmartUnderstanding understanding, SmartReportWriter writer, SmartReportStore store, SmartReportHistory history, IOptions<ReportAnalysisOptions> options, TimeProvider clock, ILogger<SmartReports> log)
{
    private static readonly TimeSpan Calculation = TimeSpan.FromSeconds(60);
    /// <summary>The words of a report that was changed again and again. The latest changes stay.</summary>
    private const int MaxWords = 1500;
    /// <summary>Rows of one table in a report about the platform. All of them are in the standard report.</summary>
    private const int PlatformRows = 50;
    private static bool Arabic => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";

    private static SmartEvent NotAvailable(string message, string? url = null) => new(SmartEventKind.NotAvailable) { Message = message, Url = url };
    private static SmartEvent Failed(string message) => new(SmartEventKind.Failed) { Message = message };
    private static SmartEvent Denied => Failed(Say("لا يمكنك فتح هذه التقارير.", "You cannot open these reports."));

    /// <summary>The signed-in person, when the role is the one the page is for. The database is asked as well, by <see cref="ReportService.OpenAsync"/>.</summary>
    private static Guid? User(AiPrincipal who, ReportAudience audience) =>
        who.Role == audience switch { ReportAudience.School => AiRole.SchoolAdmin, ReportAudience.Teacher => AiRole.Teacher, ReportAudience.Admin => AiRole.PlatformAdmin, _ => (AiRole?)null } && Guid.TryParse(who.UserId, out var id) ? id : null;

    public bool MayWrite(AiPrincipal who, ReportAudience audience = ReportAudience.School) => User(who, audience) is not null && writer.MayWrite(who);

    private async Task<SmartChoices> ChoicesAsync((ReportContext Context, IReadOnlyList<ReportFilter> Filters) open, CancellationToken ct) =>
        open.Context.Platform ? SmartPlatform.Choices(open.Context, open.Filters) : await data.ChoicesAsync(open.Context, open.Filters, ct);

    /// <summary>
    /// The checked school and year. Without a chosen year the reports take the active one, which can be a year that is only being prepared. It has no data, so the latest
    /// year that has begun is taken instead. A year the person chose is never exchanged.
    /// </summary>
    /// <param name="chosen">What is chosen already, for the lists of the page.</param>
    /// <returns>Instead: the name of the year that has not begun, when another one took its place.</returns>
    private async Task<(ReportContext Context, IReadOnlyList<ReportFilter> Filters, string? Instead)?> BegunAsync(Guid user, Guid? school, Guid? year, ReportQuery? chosen, ReportAudience audience, CancellationToken ct)
    {
        if (await reports.OpenAsync(user, school, year, ct, chosen, audience) is not { } open) return null;
        var today = ReportContext.LocalDate(open.Context.UtcNow);
        if (year is null && open.Context.Year is { } first && first.StartDate > today && open.Context.Years.Where(y => y.StartDate <= today).MaxBy(y => y.StartDate) is { } latest
            && await reports.OpenAsync(user, open.Context.SchoolId, latest.Id, ct, chosen, audience) is { } other) return (other.Context, other.Filters, first.Name);
        return (open.Context, open.Filters, null);
    }

    /// <summary>The filters of the page. Null when this person may not open the reports of the school.</summary>
    public async Task<IReadOnlyList<ReportFilter>?> FiltersAsync(AiPrincipal who, ReportQuery chosen, CancellationToken ct, ReportAudience audience = ReportAudience.School) =>
        User(who, audience) is { } user && await BegunAsync(user, chosen.School, chosen.Year, chosen, audience, ct) is { } open
            ? open.Filters.Where(f => f.Type is ReportFilterType.School or ReportFilterType.Year or ReportFilterType.DateRange or ReportFilterType.Grade or ReportFilterType.Section or ReportFilterType.Subject or ReportFilterType.Teacher).ToList() : null;

    /// <param name="stage">Called when a step really begins, so that the page never shows invented progress.</param>
    public async Task<SmartEvent> CreateAsync(AiPrincipal who, SmartReportRequest request, Func<SmartStep, Task> stage, CancellationToken ct, ReportAudience audience = ReportAudience.School)
    {
        if (User(who, audience) is not { } user) return Denied;
        return await OnceAsync(user, async () =>
        {
            await stage(SmartStage.Understanding);
            SmartStored? earlier = null;
            if (request.Refines is { } id && (earlier = await KeptAsync(user, id, audience, ct)) is null) return Failed(Say("لم يعد التقرير السابق محفوظًا. اكتب الطلب كاملًا من جديد.", "The earlier report is no longer kept. Please write the whole request again."));
            return await MakeAsync(who, user, request, earlier, stage, audience, answer: null, ct);
        }, ct);
    }

    /// <summary>From the words to the finished report. The page and the assistant in the chat both come through here, so that they understand and calculate alike.</summary>
    /// <param name="answer">Null for a report of the page. For the chat: whether a model may read the words; then no model writes a text and nothing is kept.</param>
    private async Task<SmartEvent> MakeAsync(AiPrincipal who, Guid user, SmartReportRequest request, SmartStored? earlier, Func<SmartStep, Task> stage, ReportAudience audience, SmartAnswerMode? answer, CancellationToken ct)
    {
        // The school and year of the earlier report, checked again.
        var (school, year) = earlier is null ? (request.School, request.Year) : (earlier.SchoolId, earlier.Spec.Scope.Year);
        var admin = audience == ReportAudience.Admin;   // the school of an admin is a filter and not the place the report belongs to
        if (await BegunAsync(user, admin ? null : school, admin ? null : year, null, audience, ct) is not { } begun) return Denied;
        var open = (begun.Context, begun.Filters);
        if (!admin && open.Context.Year is null) return NotAvailable(Say("لا توجد سنة دراسية بعد، فلا توجد بيانات لإعداد تقرير.", "There is no academic year yet, so there is no data for a report."));
        var choices = await ChoicesAsync(open, ct);
        if (!admin && choices.Start > choices.Today) return NotAvailable(Say($"لم تبدأ السنة الدراسية {open.Context.Year!.Name} بعد، فلا توجد بيانات عنها. اختر سنة أخرى من خيارات التقرير.", $"The academic year {open.Context.Year!.Name} has not started yet, so there is no data about it. Choose another year in the filters of the report."));
        if ((Unfit(request, choices) || admin && request.School is { } wanted && choices.Subjects.All(s => s.Id != wanted)) && earlier is null) return Failed(Say("أحد الخيارات المحددة لا يناسب الخيارات الأخرى. اختره من جديد.", "One of the selected filters does not fit the others. Choose it again."));

        var draft = SmartRequestReader.Read(request.Text, choices);
        if (draft.Year is { } named && named != choices.Year)
        {
            if (earlier is null && request.Year is not null && request.Answers?.GetValueOrDefault("conflict-year") is not ("text" or "filter"))
                return new(SmartEventKind.Clarify) { Clarification = new("conflict-year", Say("السنة في النص تختلف عن السنة المحددة. أيهما نستخدم؟", "The year in your text differs from the selected one. Which one should be used?"),
                    [new("text", choices.Years.First(y => y.Id == named).Label), new("filter", choices.Years.First(y => y.Id == choices.Year).Label)]) };
            if (request.Answers?.GetValueOrDefault("conflict-year") != "filter")
            {
                // Another year has other classes, so the words are read once more against its choices.
                if (await reports.OpenAsync(user, school, named, ct, null, audience) is not { } other) return Denied;
                (open, choices, begun.Instead) = (other, await ChoicesAsync(other, ct), null);
                if (Unfit(request, choices)) return Failed(Say("الصف أو الشعبة المحددة لا توجد في السنة المذكورة في النص.", "The selected grade or section does not exist in the year named in your text."));
                draft = SmartRequestReader.Read(request.Text, choices);
            }
        }

        // A model has already sorted this question as an analysis, so spoken words such as "مين" and "قارنلي" leave nothing open. A question no model read stays strict.
        if (answer == SmartAnswerMode.MayAsk) draft.Unknown.RemoveAll(w => QuestionPrivacy.IsOrdinary(w, SmartRequestReader.Spoken));

        SmartPlan Plan(SmartDraft d) => admin ? SmartPlatform.Plan(d, request, choices, earlier?.Spec) : SmartReportPlanner.Plan(d, request, choices, earlier?.Spec);
        // The plan of the rules is only used when no model may be asked or none answers, or when the rules know every word of a simple request.
        var plan = Plan(draft);
        var certain = Certain(draft, plan, choices);
        string? asked = null;
        // In the chat a model has read the question once already, so words the rules know completely are not sent a second time.
        var ask = WorthAsking(draft, plan, choices, earlier) && (answer is null || answer == SmartAnswerMode.MayAsk && !(certain && earlier is null));
        var intent = ask ? await understanding.ReadAsync(who, user, audience, request, choices, admin ? null : school, earlier?.Spec, admin ? SmartPlatform.Reports(request.Text).Count > 0 : draft.Blocks.Count > 0, ct) : null;
        if (intent is not null)
        {
            asked = intent.Asked;
            // The planner changes a draft while it works, so the words are read again.
            var proposed = SmartRequestReader.Read(request.Text, choices);
            SmartRequestReader.Apply(proposed, intent, request.Text, choices);
            var better = intent.Available || proposed.Planned ? Plan(proposed) : new SmartPlan(null, null, Impossible(SmartRequestReader.Gaps(SmartRequestReader.Settle(intent, request.Text, choices).Open), admin));
            // What the model understood is the answer, also when it cannot be calculated. A report the rules find instead would be about something else.
            if (better.Spec is not null || better.Question is not null || !certain) (draft, plan) = (proposed, better);
        }
        // The chat never shows what the rules only guessed: a figure for another question is worse than none.
        else if (answer is not null && !certain && plan.Question is null && !SmartReportPlanner.Denied(draft, choices))
            return NotAvailable(Say("لم أستطع قراءة هذا السؤال التحليلي بدقة الآن، لذلك لا أعرض أرقامًا قد تخص سؤالًا آخر. افتح التقارير أو حاول بعد قليل.", "I could not read this analytical question precisely right now, so I show no figures that may belong to another question. Open the reports, or try again shortly."));
        else if (ask && !certain)
        {
            draft = SmartRequestReader.Read(request.Text, choices);
            draft.RulesOnly = true;
            plan = Plan(draft);
        }
        if (intent is null && plan is { Spec: null, Question: null, Problem: null } && earlier is null && ReportQuestions.Match(request.Text, audience) is { } match)
        {
            // One of ORBIT's own reports may be exactly what was asked for, for example the vacancies or the timetables.
            draft.Blocks = [new(SmartGroup.School, [], Library: match.Key)];
            plan = Plan(draft);
        }
        if (plan.Question is { } question) return new(SmartEventKind.Clarify) { Clarification = question };
        if (plan.Spec is not { } spec)
            return NotAvailable(plan.Problem ?? (earlier is null
                ? Say("لم نجد في الطلب ما يمكن قياسه من بيانات أوربت. اذكر ما تريد قياسه، مثل التسليم أو النشاط أو المحتوى المنشور أو التقييمات، ولمن.", "The request names nothing that ORBIT's data can measure. Say what to measure, such as submissions, activity, published content or assessments, and for whom.")
                : Say("لم نفهم التعديل المطلوب. جرّب مثلًا: الصف السابع فقط، أو قارن بالشهر السابق، أو اجمع حسب المعلم.", "The change was not understood. Try for example: only Grade 7, compare with last month, or group by teacher.")));
        // The reader chose no year, and the one ORBIT would take has not begun.
        if (begun.Instead is { } later) spec = spec with { Notes = [Say($"لم تبدأ السنة الدراسية {later} بعد، لذلك يغطي التقرير السنة {open.Context.Year!.Name}.", $"The academic year {later} has not started yet, so the report covers {open.Context.Year!.Name}."), .. spec.Notes] };
        var words = earlier is null ? request.Text.Trim() : $"{earlier.Report.Request} ← {request.Text.Trim()}";
        if (words.Length > MaxWords) words = "…" + words[^MaxWords..];
        return await BuildAsync(who, user, open.Context, choices, spec, words, draft.Arabic ?? earlier?.Report.Arabic ?? Arabic, false, stage, ct, asked, answer is not null);
    }

    /// <summary>The same specification with the data of this moment. The earlier report stays as it was.</summary>
    public async Task<SmartEvent> AgainAsync(AiPrincipal who, Guid id, Func<SmartStep, Task> stage, CancellationToken ct, ReportAudience audience = ReportAudience.School)
    {
        if (User(who, audience) is not { } user) return Denied;
        return await OnceAsync(user, async () =>
        {
            if (await KeptAsync(user, id, audience, ct) is not { } earlier) return Failed(Say("لم يعد هذا التقرير محفوظًا.", "This report is no longer kept."));
            var admin = audience == ReportAudience.Admin;
            if (await reports.OpenAsync(user, admin ? null : earlier.SchoolId, admin ? null : earlier.Spec.Scope.Year, ct, null, audience) is not { } open || !admin && open.Context.Year is null) return Denied;
            var choices = await ChoicesAsync(open, ct);
            return await BuildAsync(who, user, open.Context, choices, earlier.Spec, earlier.Report.Request, earlier.Report.Arabic, true, stage, ct);
        }, ct);
    }

    /// <summary>A kept report, for the page and the files.</summary>
    public async Task<SmartReport?> FindAsync(AiPrincipal who, Guid id, CancellationToken ct, ReportAudience audience = ReportAudience.School) => User(who, audience) is { } user ? (await KeptAsync(user, id, audience, ct))?.Report : null;

    public async Task<SmartHistoryPage> HistoryAsync(AiPrincipal who, CancellationToken ct, ReportAudience audience = ReportAudience.School)
    {
        var permanent = audience != ReportAudience.Admin && await history.PermanentAsync(ct);
        if (User(who, audience) is not { } user) return new(permanent, history.RetentionDays, []);
        var allowed = new Dictionary<Guid, ReportContext>();
        foreach (var school in await history.SchoolsAsync(user, ct)) if (await OpenedAsync(user, school, audience, ct) is { } context) allowed[school] = context;
        var items = await history.ListAsync(user, allowed.Keys, ct);
        return new(permanent, history.RetentionDays, items.Where(i => i.Audience == audience && StillTaught(i.Taught, allowed[i.SchoolId])).Select(i => new SmartHistoryItem(i.Id, i.Title, i.Request, i.GeneratedAt, i.WrittenByAi, i.Temporary)).ToList());
    }

    public async Task<bool> RemoveAsync(AiPrincipal who, Guid id, CancellationToken ct, ReportAudience audience = ReportAudience.School)
    {
        if (User(who, audience) is not { } user || await history.SchoolOfAsync(user, id, ct) is not { } school || await OpenedAsync(user, school, audience, ct) is null || !await history.RemoveAsync(user, school, id, ct)) return false;
        log.LogInformation("AI report {Report} of school {School} was deleted by {User}.", id, school, user);
        return true;
    }

    /// <summary>
    /// The only way to a kept report. Owner and school first, then the right to open the reports of that school as it is now, and only then the report itself:
    /// a manager who lost the school or its plan gets nothing, not even from an old report. The same holds for a teacher who no longer teaches a class in it, and a
    /// report made in one role never opens in another.
    /// </summary>
    private async Task<SmartStored?> KeptAsync(Guid user, Guid id, ReportAudience audience, CancellationToken ct) =>
        await history.SchoolOfAsync(user, id, ct) is { } school && await OpenedAsync(user, school, audience, ct) is { } context && await history.FindAsync(user, school, id, ct) is { } kept &&
        kept.Spec.Audience == audience && StillTaught(kept.Spec.Taught, context) ? kept : null;

    /// <summary>The checked right to the reports of a school, or for an admin to those of the platform, whose reports are kept without a school.</summary>
    private async Task<ReportContext?> OpenedAsync(Guid user, Guid school, ReportAudience audience, CancellationToken ct) =>
        school == Guid.Empty != (audience == ReportAudience.Admin) ? null : (await reports.OpenAsync(user, school == Guid.Empty ? null : school, null, ct, null, audience))?.Context;

    private static bool StillTaught(IReadOnlyList<string> taught, ReportContext c) => taught.Count == 0 || c.Teacher is { } teacher && taught.All(teacher.Classes.Select(Pair).ToHashSet().Contains);
    private static string Pair(ParticipationMetrics.TaughtClass t) => $"{t.SectionId} {t.SubjectId}";
    /// <summary>The classes and subjects a report of this teacher can show: those of its year and of its filters.</summary>
    private static IReadOnlyList<string> Taught(ReportContext c, SmartScope s) => c.Teacher is null ? [] : c.Teacher.Classes.Where(t => t.YearId == c.Year?.Id && (s.Sections.Count == 0 || s.Sections.Contains(t.SectionId)) &&
        (s.Grades.Count == 0 || s.Grades.Contains(t.GradeId)) && (s.Subjects.Count == 0 || s.Subjects.Contains(t.SubjectId))).Select(Pair).Distinct().Order(StringComparer.Ordinal).ToList();

    /// <summary>Whether asking again could not give a better text. After "the service is busy" the same request must try the model again.</summary>
    private bool Complete(SmartWriting writing, AiPrincipal who) => writing is SmartWriting.Written or SmartWriting.NoData || writing == SmartWriting.Off && !writer.MayWrite(who);

    // ---- The work ----------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A model reads every new request. It is not asked when the answer is already certain: a request that is refused anyway, "the best students" (best at what has to
    /// be asked), or a small change such as "only Grade 7" that the rules understood completely.
    /// </summary>
    private static bool WorthAsking(SmartDraft draft, SmartPlan plan, SmartChoices choices, SmartStored? earlier) =>
        !SmartReportPlanner.Denied(draft, choices) && (draft.Unknown.Count > 0 || (earlier is null ? !draft.NeedsMetric || choices.Audience == ReportAudience.Admin : plan.Spec is null && plan.Question is null));

    /// <summary>
    /// The rules know every word of the request, chose the measures from the words and left nothing out. The rules of the platform only look for topics and do not know
    /// which words they skipped, so there they are never certain.
    /// </summary>
    private static bool Certain(SmartDraft draft, SmartPlan plan, SmartChoices choices) => choices.Audience != ReportAudience.Admin && plan.Spec is not null &&
        draft is { AssumedMetrics: false, NeedsMetric: false, Unknown.Count: 0, Unrecorded.Count: 0 };

    /// <summary>The answer to a request ORBIT has no data for: what is missing, and what can be asked instead.</summary>
    private static string Impossible(IReadOnlyList<string> gaps, bool admin) => (gaps.Count > 0 ? string.Join(" ", gaps) : Say("لا توجد في أوربت بيانات تجيب عن هذا الطلب.", "ORBIT has no data that answers this request.")) + " " + (admin
        ? Say("يمكنك السؤال عن المدارس والحسابات والاشتراكات والمدفوعات والنشاط الأكاديمي والتوظيف واستخدام الذكاء الاصطناعي وسجل الإدارة.", "You can ask about schools, accounts, subscriptions, payments, academic activity, recruitment, AI usage and the administration log.")
        : Say($"يمكنك السؤال عن: {string.Join("، ", SmartMetrics.All.Select(m => m.Name.Ar))}، وعن بيانات التقارير الجاهزة.", $"You can ask about: {string.Join(", ", SmartMetrics.All.Select(m => m.Name.En.ToLowerInvariant()))}, and about the data of the standard reports."));

    private async Task<SmartEvent> OnceAsync(Guid user, Func<Task<SmartEvent>> work, CancellationToken ct)
    {
        if (!store.TryStart(user)) return Failed(Say("يجري إعداد تقرير آخر لك الآن. انتظر حتى ينتهي أو ألغِه.", "Another report is being prepared for you. Wait until it is finished, or cancel it."));
        try { return await work(); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Failed(Say("استغرق حساب التقرير وقتًا طويلًا. اختر فترة أو نطاقًا أصغر.", "Calculating the report took too long. Choose a shorter period or a smaller scope.")); }
        finally { store.Finish(user); }
    }

    private static bool Unfit(SmartReportRequest q, SmartChoices c) =>
        q.Grade is { } grade && c.Grades.All(g => g.Id != grade) || q.Section is { } section && c.Sections.All(s => s.Id != section || q.Grade is not null && s.Grade != q.Grade) ||
        q.Subject is { } subject && c.Subjects.All(s => s.Id != subject) || q.Teacher is { } teacher && c.Teachers.All(t => t.Id != teacher) || q.From > q.To;

    private async Task<SmartEvent> BuildAsync(AiPrincipal who, Guid user, ReportContext context, SmartChoices choices, SmartSpec spec, string words, bool arabic, bool fresh, Func<SmartStep, Task> stage, CancellationToken ct, string? asked = null, bool chat = false)
    {
        if (SmartReportData.Combinations(spec.Scope) > SmartReportData.MaxCombinations) return NotAvailable(Say("يجمع الطلب صفوفًا ومواد كثيرة. اختر عددًا أقل.", "The request combines too many grades and subjects. Choose fewer."));
        // A report can be asked for in the other language. Then everything on it is in that language, also the names of the subjects.
        var page = CultureInfo.CurrentUICulture;
        if (arabic != Arabic)
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(arabic ? "ar" : "en");
            if (await reports.OpenAsync(user, context.Platform ? null : context.SchoolId, context.Year?.Id, ct, null, spec.Audience) is not { } translated) { CultureInfo.CurrentUICulture = page; return Denied; }
            (context, choices) = (translated.Context, await ChoicesAsync(translated, ct));
        }
        try
        {
            var c = context;
            spec = spec with { Taught = Taught(c, spec.Scope) };
            var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{c.SchoolId}|{arabic}|{words}|{JsonSerializer.Serialize(spec)}")));
            if (!fresh && !chat && await history.FindSameAsync(user, c.SchoolId, fingerprint, ct) is { } same && Complete(same.Report.Narrative.Writing, who)) return new(SmartEventKind.Report) { Report = same.Report with { Reused = true } };

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Calculation);
            var measures = spec.Blocks.SelectMany(b => b.Metrics).Distinct().Select(SmartMetrics.Of).Select(m => c.T(m.Name.Ar, m.Name.En)).ToList();
            await stage(new(SmartStage.Retrieving, measures.Count == 0 ? null : string.Join(" · ", measures.Take(3)) + (measures.Count > 3 ? $" +{measures.Count - 3}" : "")));
            var own = spec.Blocks.Where(b => b.Library is null).ToList();
            var sources = SmartMetrics.Sources(own);
            var students = own.Any(b => b.Group == SmartGroup.Student);
            var now = own.Count == 0 ? new SmartRecords() : await data.LoadAsync(c, spec.Scope, sources, students, limit.Token);
            // Days that have not come yet have no data, so a running period is compared with equally many days. "Since" a day means until today.
            var last = c.Platform || choices.Today < choices.End ? choices.Today : choices.End;
            var until = spec.Scope.To is { } end && (end < last || spec.Scope.From > last) ? end : last;
            // Days the request names come first, else the period just before.
            var before = spec.Against is { } against ? spec.Scope with { From = against.From, To = against.To } : Before(spec.Scope with { To = until });
            // The days before the academic year have no records of it. Counting them would compare with too few days, or with a zero that is none.
            var impossible = spec.Compare && !c.Platform && before is not null && before.From < choices.Start;
            if (impossible || !spec.Compare && !c.Platform) before = null;
            var periods = new SmartPeriods(spec.Scope.From ?? (c.Platform ? null : choices.Start), until, before is null ? null : (before.From!.Value, before.To!.Value), impossible);
            // No report about days in the wrong order, whatever led to them.
            if (periods.From > periods.To || before?.From > before?.To) return NotAvailable(Say("الفترة المطلوبة لم تبدأ بعد، فلا توجد بيانات عنها.", "The requested period has not started yet, so there is no data about it."));
            var earlier = before is null || own.Count == 0 ? null : await data.LoadAsync(c, before, sources, students, limit.Token);
            var ignored = new List<string>();
            var library = new List<(SmartBlock Block, ReportResult Result, ReportResult? Before)>();
            foreach (var block in spec.Blocks.Where(b => b.Library is not null))
            {
                async Task<ReportResult?> Run(SmartScope scope)
                {
                    var query = Query(scope, c.Platform ? spec.Scope.School : c.SchoolId, periods);
                    if (block.View is not null) SmartViews.Narrow(block.Library!, block.View, query);
                    return (await reports.RunAsync(user, block.Library!, query, limit.Token, spec.Audience, c.Platform ? usage : null)).Result;
                }
                var result = await Run(spec.Scope);
                if (result is null) return NotAvailable(Say("لا يمكن عرض هذا التقرير بهذه الخيارات.", "This report cannot be shown with these filters."));
                if (!c.Platform && block.View is null && result.AllRows.Count > ReportExport.MaxPdfRows) return NotAvailable(Say($"يتجاوز هذا التقرير {ReportExport.MaxPdfRows} سجل. ضيّق النطاق أو افتحه من التقارير الجاهزة.", $"This report has more than {ReportExport.MaxPdfRows} records. Narrow the scope, or open it under the standard reports."), $"{(c.Teacher is null ? "" : "/teacher")}/reports/{block.Library}");
                if (Unused(spec.Scope, result, c) is { Count: > 0 } unused)
                    ignored.Add(c.T($"«{result.View.Title}» لا يمكن تضييقه حسب: {string.Join("، ", unused)}. أرقامه تشمل الكل.", $"“{result.View.Title}” cannot be narrowed by: {string.Join(", ", unused)}. Its figures include everything."));
                // The earlier days are only comparable when the report has dates.
                var dated = result.View.Filters.Any(f => f.Type == ReportFilterType.DateRange);
                library.Add((block, result, block.View is not null && dated && spec.Compare && before is not null ? await Run(before) : null));
            }

            var read = Coverage(c, now, sources);
            await stage(new(SmartStage.Calculating, read.Count > 0 ? string.Join(" · ", read) : c.T($"سجلات: {library.Sum(l => l.Result.AllRows.Count)}", $"records: {library.Sum(l => l.Result.AllRows.Count)}")));
            var calculator = new SmartReportCalculator(c, spec, choices, now, earlier, options.Value.FollowUp) { Periods = periods };
            var facts = calculator.Facts().ToList();
            var tables = own.Select((b, i) => calculator.Table(b, $"table-{i + 1}")).ToList();
            var inside = calculator.Inside.ToHashSet();
            var (parts, records) = (new List<SmartPart>(), calculator.Records.ToDictionary(r => r.Key, r => r.Value));
            if (facts.Count > 0) parts.Add(new("", "", facts.ToList(), 0));
            var views = 0;
            foreach (var (block, result, earlierRows) in library)
            {
                if (block.View is not null)
                {
                    // The model asked for one calculation, so the other figures of that report stay out.
                    var view = SmartViews.Calculate(c, block, $"view-{++views}", result, earlierRows);
                    facts.AddRange(view.Facts);
                    if (view.Facts.Count > 0) records[view.Facts[^1].Key] = (int)(ReportFigures.Number(view.Facts[0].Value) ?? 0);
                    var calculated = parts.FindIndex(p => p.Id == "");
                    if (calculated < 0) parts.Insert(0, new("", "", view.Facts, view.Table.All.Count));
                    else parts[calculated] = parts[calculated] with { Facts = [.. parts[calculated].Facts, .. view.Facts] };
                    if (view.Inside) inside.UnionWith(view.Facts.Select(f => f.Key));
                    tables.Add(view.Table with { Table = view.Table.Table with { Rows = view.Table.Table.Rows.Take(PlatformRows).ToList() } });
                    continue;
                }
                // The reports of the platform stand side by side, and several of them count "active" or "accounts". So the name of the report stands before each figure.
                ReportFact Of(ReportFact f) => c.Platform ? f with { Key = $"{result.View.Key}:{f.Key}", Label = $"{result.View.Title}: {f.Label}" } : f;
                facts.AddRange(result.View.Facts.Select(Of));
                parts.Add(new(result.View.Key, result.View.Title, result.View.Facts, result.AllRows.Count));
                inside.UnionWith(SmartPrivacy.Inside(result).Select(f => Of(f).Key));
                tables.Add(new(block, new SmartTable(result.View.Key, result.View.Title, result.View.Columns, c.Platform ? result.AllRows.Take(PlatformRows).ToList() : result.AllRows, result.View.Charts, result.View.Notes, result.Data.Measure, result.AllRows.Count), result.AllRows));
            }

            await stage(new(SmartStage.Analyzing, c.T($"مؤشرات: {facts.Count(f => f.Value is not null)} · صفوف: {tables.Sum(t => t.Table.Total)}", $"figures: {facts.Count(f => f.Value is not null)} · rows: {tables.Sum(t => t.Table.Total)}")));
            var book = SmartNarratives.Evidence(c, facts, tables, inside);
            SmartNarratives.AddComparison(c, book, facts, periods, inside);
            var nothing = tables.All(t => t.All.All(r => t.Table.Measure is { } m && r.Values.GetValueOrDefault(m) is null)) &&
                // "0 failed payments" is an answer, as long as payments are recorded at all.
                !library.Any(l => l.Block.View is not null && l.Result.View.Availability != ReportAvailability.NotRecorded) &&
                // "No assignment is without a submission" is one too: the condition was checked and no row meets it.
                !(tables.Any(t => t.Block.Limit is not null && t.All.Count == 0) && facts.Any(f => f.Value is not null));
            // Every name that must not leave ORBIT: the people of this report and the teachers and the name of the school; for the platform every school.
            var names = c.Platform ? choices.Subjects.Select(s => s.Label) : now.Members.Select(m => m.Class.Name).Concat(choices.Teachers.Select(t => t.Label)).Append(c.SchoolName)
                .Concat(library.SelectMany(l => l.Result.View.Columns.Where(x => x.Kind == ReportValueKind.Person).SelectMany(x => l.Result.AllRows.Select(r => r.Values.GetValueOrDefault(x.Key) as string).OfType<string>())));
            var people = names.Distinct().Select(n => new KnownName(ReportFilterType.Student, null, n)).ToList();
            // The first table is the main answer. A model outside ORBIT that may not see it cannot answer the request, so then the server writes the whole text. An overview of
            // the whole school or platform is answered by its figures and not by one table.
            var overview = spec.Comprehensive || spec.Blocks.All(b => b is { Library: not null, View: null });
            var (text, state, outside) = nothing || library.Count > 0 && own.Count == 0 && book.Items.Count == 0 ? (null, SmartWriting.NoData, false)
                : chat ? (null, SmartWriting.Off, false)
                : await writer.WriteAsync(who, book, tables.Select(t => t.Table.Title).ToList(), spec, people, arabic, stage, ct, asked, overview || tables.Count == 0 || SmartNarratives.Seen(book, tables[0].Table));
            var complete = new SmartStory(c, periods, parts, tables, calculator.Shares, options.Value.FollowUp) { Planned = spec.Planned, Evidence = spec.Evidence, Records = records }.Write(state, SmartNarratives.Message(c, state));
            var narrative = text is null ? complete : SmartNarratives.Complete(c, text, complete, tables, outside ? tables.Select(t => t.Table).Where(t => !SmartNarratives.Seen(book, t)).Select(t => t.Title).ToList() : []);

            await stage(SmartStage.Preparing);
            if (ignored.Count > 0) spec = spec with { Missing = [.. spec.Missing, .. ignored.Except(spec.Missing)] };
            var report = Report(c, spec, choices, words, facts, tables, narrative, now, before, before is not null && (earlier is not null || c.Platform), sources, library.Count > 0);
            var stored = new SmartStored(report, c.Platform ? spec : spec with { Scope = spec.Scope with { School = c.SchoolId, Year = c.Year!.Id } }, user, c.SchoolId, fingerprint);
            // An answer in the chat is not a report of the history. The conversation remembers it, so that the next question can change it.
            if (chat) return new(SmartEventKind.Report) { Report = report, Stored = stored };
            var permanent = await history.AddAsync(stored, ct);
            // Who made a report of which school, and from what. Neither the request nor a figure is written to the log.
            log.LogInformation("AI report {Report} was made by {User} for school {School}: {Sources}, {Tables} tables, text {Writing}, permanent {Permanent}.", report.Id, user, c.SchoolId, sources, tables.Count, narrative.Writing, permanent);
            return new(SmartEventKind.Report) { Report = report };
        }
        finally { CultureInfo.CurrentUICulture = page; }
    }

    /// <summary>The filters of the request that this report does not have. Its figures are wider than the request, and the reader must know that.</summary>
    private static List<string> Unused(SmartScope s, ReportResult report, ReportContext c)
    {
        bool Lacks(ReportFilterType type) => report.View.Filters.All(f => f.Type != type);
        return new (bool Set, ReportFilterType Type, string Name)[]
        {
            (s.From is not null || s.To is not null, ReportFilterType.DateRange, c.T("التاريخ", "dates")), (s.Grades.Count > 0, ReportFilterType.Grade, c.T("الصف", "grade")), (s.Sections.Count > 0, ReportFilterType.Section, c.T("الشعبة", "section")),
            (s.Subjects.Count > 0, ReportFilterType.Subject, c.T("المادة", "subject")), (s.Teacher is not null, ReportFilterType.Teacher, c.T("المعلم", "teacher")), (s.Students.Count > 0, ReportFilterType.Student, c.T("الطالب", "student")),
            (c.Platform && s.School is not null, ReportFilterType.School, c.T("المدرسة", "school"))
        }.Where(x => x.Set && Lacks(x.Type)).Select(x => x.Name).ToList();
    }

    private static ReportQuery Query(SmartScope s, Guid? school, SmartPeriods periods) => new()
    {
        ComparedWith = periods.Before,
        School = school, Year = s.Year, From = s.From, To = s.To, Grade = s.Grades.Count == 1 ? s.Grades[0] : null, Section = s.Sections.Count == 1 ? s.Sections[0] : null, Subject = s.Subjects.Count == 1 ? s.Subjects[0] : null, Teacher = s.Teacher
    };

    /// <summary>The period before: the whole month before for a whole month, the same days of it for a month that is still running, else the same number of days.</summary>
    public static SmartScope? Before(SmartScope s)
    {
        if (s.From is not { } from || s.To is not { } to) return null;
        if (from.Day == 1 && from.Year == to.Year && from.Month == to.Month)
        {
            var month = from.AddMonths(-1);
            var whole = to.AddDays(1).Day == 1;
            return s with { From = month, To = whole ? from.AddDays(-1) : new DateOnly(month.Year, month.Month, Math.Min(to.Day, DateTime.DaysInMonth(month.Year, month.Month))) };
        }
        var days = to.DayNumber - from.DayNumber + 1;
        return s with { From = from.AddDays(-days), To = from.AddDays(-1) };
    }

    // ---- The finished report --------------------------------------------------------------------------------------------------------------------------------------

    private SmartReport Report(ReportContext c, SmartSpec spec, SmartChoices choices, string words, IReadOnlyList<ReportFact> facts, IReadOnlyList<SmartCalculated> tables, SmartNarrative narrative, SmartRecords now, SmartScope? before,
        bool compared, SmartSource sources, bool library)
    {
        var s = spec.Scope;
        string Day(DateOnly day) => ReportExport.Text(day, ReportValueKind.Date);
        string Dates(DateOnly? from, DateOnly? to) => $"{Day(from ?? choices.Start)} – {Day(to ?? (choices.End < choices.Today ? choices.End : choices.Today))}";
        var comma = c.T("، ", ", ");
        var filters = new List<SmartLine>();
        if (c.Year is not null) filters.Add(new(c.T("السنة الدراسية", "Academic year"), c.Year.Name));
        if (c.Platform && s.School is { } only) filters.Add(new(c.T("المدرسة", "School"), choices.Subjects.FirstOrDefault(x => x.Id == only)?.Label ?? "-"));
        if (s.Semester is { } semester) filters.Add(new(c.T("الفصل", "Semester"), semester == 1 ? c.T("الأول", "First") : c.T("الثاني", "Second")));
        void Names(string label, IReadOnlyList<Guid> ids, Func<Guid, string?> name) { if (ids.Count > 0) filters.Add(new(label, string.Join(comma, ids.Select(name)))); }
        Names(c.T("الصف", "Grade"), s.Grades, id => choices.Grades.FirstOrDefault(g => g.Id == id)?.Name);
        Names(c.T("الشعبة", "Section"), s.Sections, id => choices.Sections.FirstOrDefault(x => x.Id == id)?.Label);
        Names(c.T("المادة", "Subject"), s.Subjects, id => choices.Subjects.FirstOrDefault(x => x.Id == id)?.Label);
        Names(c.T("الطالب", "Student"), s.Students, id => choices.Students.FirstOrDefault(x => x.Id == id)?.Names[0]);
        if (s.Teacher is { } teacher) filters.Add(new(c.T("المعلم", "Teacher"), choices.Teachers.FirstOrDefault(t => t.Id == teacher)?.Label ?? "-"));
        // Without a first day the reports of the platform count everything since its beginning.
        var period = c.Platform && s.From is null ? c.T($"منذ البداية حتى {Day(s.To ?? choices.Today)}", $"From the beginning until {Day(s.To ?? choices.Today)}") : Dates(s.From, s.To);
        if (compared) filters.Add(new(c.T("مقارنة مع", "Compared with"), Dates(before!.From, before.To)));

        var (coverage, from) = (Coverage(c, now, sources), new List<string>());
        if (sources.HasFlag(SmartSource.Work)) from.Add(c.T("الواجبات والتسليمات وتقييماتها المنشورة", "Assignments, submissions and their released evaluations"));
        if (sources.HasFlag(SmartSource.Activity)) from.Add(c.T("تعليقات الطلبة في قنوات المدرسة وتسليماتهم", "Student comments in the school's channels and their submissions"));
        if (sources.HasFlag(SmartSource.Content)) from.Add(c.T("الواجبات والدروس والخطط والمنشورات التي نشرها المعلمون", "Assignments, lessons, lesson plans and posts published by teachers"));
        if (sources.HasFlag(SmartSource.Assessments)) from.Add(c.T("الاختبارات المدرسية وعلاماتها", "School assessments and their marks"));
        if (library) { from.AddRange(tables.Where(t => t.Block.Library is not null).Select(t => c.T($"تقرير أوربت: {t.Table.Title}", $"ORBIT report: {t.Table.Title}"))); if (coverage.Count == 0) coverage.Add(c.T($"سجلات: {tables.Sum(t => t.Table.Total)}", $"records: {tables.Sum(t => t.Table.Total)}")); }

        var limitations = new List<string>([.. spec.Missing, .. spec.Notes]);
        if (!now.ExamsRecorded) limitations.Add(c.T("لا توجد تقييمات مدرسية مسجلة في هذه النسخة من أوربت بعد.", "No school assessments are recorded in this ORBIT yet."));
        else if (sources.HasFlag(SmartSource.Assessments) && now.Exams.Count == 0) limitations.Add(c.T("لا توجد تقييمات مدرسية ضمن هذا النطاق.", "There are no school assessments in this scope."));
        if (s.Semester is not null) limitations.Add(c.T("الفصل محفوظ مع التقييمات المدرسية فقط.", "A semester is stored with school assessments only."));
        if (library && (s.Grades.Count > 1 || s.Sections.Count > 1 || s.Subjects.Count > 1)) limitations.Add(c.T("هذا التقرير يقبل صفًا أو شعبة أو مادة واحدة، لذلك لم تُضيّق نتائجه بالاختيارات المتعددة.", "This report accepts one grade, section or subject, so it was not narrowed to your several choices."));
        if (tables.Any(t => (c.Platform || t.Block.View is not null) && t.Block.Top is null && t.Table.Total > t.Table.Rows.Count)) limitations.Add(c.T($"تعرض الجداول أول {PlatformRows} سجلًا، والأرقام محسوبة من كل السجلات. القائمة الكاملة في التقارير الجاهزة.", $"The tables show the first {PlatformRows} records, and the figures count all of them. The complete lists are under the standard reports."));
        if (c.Teacher is not null) limitations.Add(c.T("يشمل التقرير الشعب والمواد المسندة إليك فقط.", "The report covers only the classes and subjects assigned to you."));
        limitations.Add(c.T("تصف الأرقام ما سُجل في أوربت فقط، ولا تفسر الأسباب. والتوصيات اقتراحات للمراجعة، ولا يُنفَّذ أي شيء تلقائيًا.", "The figures describe only what is recorded in ORBIT and do not explain causes. The recommendations are suggestions to consider; nothing is carried out automatically."));

        var definitions = spec.Blocks.SelectMany(b => b.Metrics).Distinct().Select(SmartMetrics.Of).Select(m => new SmartLine(c.T(m.Name.Ar, m.Name.En), c.T(m.Definition.Ar, m.Definition.En))).ToList();
        if (spec.Blocks.Any(b => b.Only == SmartOnly.FollowUp))
        {
            var rule = options.Value.FollowUp;
            definitions.Add(new(c.T("المتابعة الأكاديمية", "Academic follow-up"), c.T($"انتهى موعد {rule.MinimumAssignments} واجبات على الأقل وسُلّم أقل من {rule.SubmissionRateBelow}% منها، أو {rule.LateRateFrom}% على الأقل من التسليمات متأخرة. ليست تشخيصًا لصعوبات تعلم.",
                $"At least {rule.MinimumAssignments} assignments were due and less than {rule.SubmissionRateBelow}% were submitted, or at least {rule.LateRateFrom}% of the submissions were late. It is not a diagnosis of learning difficulties.")));
        }
        var title = !spec.Comprehensive ? string.Join(comma, tables.Take(c.Platform ? 3 : 1).Select(t => t.Table.Title))
            : c.Platform ? c.T("ملخص أداء المنصة", "Platform performance summary") : c.Teacher is not null ? c.T("ملخص أداء شعبي", "Summary of my classes") : c.T("ملخص أداء المدرسة", "School performance summary");
        return new SmartReport(Guid.NewGuid(), title, words, clock.GetUtcNow(), c.SchoolName, c.Arabic, period, filters, string.Join(comma, coverage), facts, tables.Select(t => t.Table with { Rows = t.Table.Rows.Select(r => Visible(r, t.Table.Columns)).ToList() }).ToList(),
            narrative, definitions, from, limitations) { Planned = spec.Planned, Missing = spec.Missing };
    }

    /// <summary>How much was read from each source, in the words of the report.</summary>
    private static List<string> Coverage(ReportContext c, SmartRecords now, SmartSource sources)
    {
        var read = new List<string>();
        void Add(SmartSource source, string arabic, string english, Func<int> count) { if (sources.HasFlag(source)) read.Add($"{c.T(arabic, english)}: {count()}"); }
        Add(SmartSource.Work, "واجبات منشورة", "published assignments", () => now.Work.Select(w => w.AssignmentId).Distinct().Count());
        Add(SmartSource.Activity, "أنشطة مسجلة", "recorded activities", () => now.Members.Sum(m => m.Submissions + m.Comments));
        Add(SmartSource.Content, "محتوى منشور", "published content", () => now.Content.Count);
        Add(SmartSource.Assessments, "تقييمات مدرسية", "school assessments", () => now.Exams.Count);
        return read;
    }

    /// <summary>Only what the columns show. Sorting values stay on the server.</summary>
    private static ReportRow Visible(ReportRow row, IReadOnlyList<ReportColumn> columns)
    {
        var keys = columns.SelectMany(x => new[] { x.Key, x.CountColumn, x.TotalColumn }.OfType<string>()).ToHashSet();
        return row with { Values = row.Values.Where(v => keys.Contains(v.Key)).ToDictionary(v => v.Key, v => v.Value) };
    }
}
