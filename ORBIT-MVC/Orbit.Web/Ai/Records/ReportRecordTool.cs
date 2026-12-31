using Microsoft.Extensions.Options;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Reports;
using Orbit.Web.Routing;

namespace Orbit.Web.Ai.Records;

/// <summary>One report of ORBIT that the assistant may read as a table.</summary>
/// <param name="Filters">The filters a question may name. Each one is also the name of a filter of that report; "period" stands for its dates.</param>
public sealed record ReportSource(string Tool, AiRole Role, string Report, string Purpose, string[] Columns, params string[] Filters);

/// <summary>
/// ADAPTER: lets the assistant read a report through <see cref="ReportService"/>. Nothing is calculated here and no permission is decided here: the report service checks the
/// person, the school, the plan and every filter exactly as it does for the report page, so the chat and the page can never show different figures.
/// </summary>
public sealed class ReportRecordTool(ReportSource source, IServiceProvider services, IOptions<RecordOptions> options) : IRecordTool
{
    private const string Period = RecordPeriod.Name, Search = "search";

    /// <summary>What is offered to whom. To add a report, add one line; the service refuses a role that the report is not for.</summary>
    public static readonly IReadOnlyList<ReportSource> All =
    [
        new("platform.vacancies", AiRole.PlatformAdmin, "recruitment", "Vacancies of all schools with their number of applications, waiting, shortlisted, interviews, accepted and rejected.",
            ["school", "title", "subject", "employment", "status", "created", "applications", "waiting", "shortlisted", "interviews", "accepted", "rejected"], "status", "school", "subject", Search, Period),
        new("platform.job_applications", AiRole.PlatformAdmin, "applications", "Job applications on the whole platform by status and vacancy, without the applicants' names.",
            ["school", "vacancy", "subject", "qualification", "experience", "status", "applied", "interview"], "status", "school", "subject", Search, Period),
        new("platform.school_requests", AiRole.PlatformAdmin, "school-requests", "School registration requests: status, dates, days until the decision, information requests and schools that must still reply.",
            ["school", "type", "location", "status", "requested", "decided", "days", "questions", "unanswered"], "status", Search, Period),
        new("platform.subscriptions", AiRole.PlatformAdmin, "subscriptions", "Subscriptions and plans of schools and teachers: paid, free, expiring soon or expired, end date, days left, automatic renewal.",
            ["owner", "kind", "plan", "status", "started", "ends", "daysLeft", "renews"], "status", "plan", Search),
        new("platform.payments", AiRole.PlatformAdmin, "payments", "Payments and revenue: paid, failed and refunded payments with amounts, buyers and dates.",
            ["date", "invoice", "buyer", "kind", "purpose", "provider", "mode", "status", "amount", "refunded", "currency"], "status", "provider", Search, Period),
        new("platform.audit_log", AiRole.PlatformAdmin, "audit-log", "Administration and security log: who did what and when, for example role, account, school or moderation changes.",
            ["date", "time", "actor", "category", "action", "entity", "reason"], "category", Search, Period),
        new("platform.growth", AiRole.PlatformAdmin, "platform-growth", "Growth per month: new accounts, students, teachers and schools, and active students and teachers.",
            ["month", "accounts", "students", "teachers", "managers", "schools", "total", "activeStudents", "activeTeachers"], Period),
        new("platform.school_activity", AiRole.PlatformAdmin, "schools", "Comparison of schools by students, teachers, assignments, lessons, channel activity and submission rate.",
            ["school", "type", "location", "status", "created", "students", "teachers", "rate"], "status", Search, Period),
        new("platform.ai_usage", AiRole.PlatformAdmin, AiUsage, "Use of the AI features: requests, answered share, number of people and response time per service and role.",
            ["service", "requests", "rate", "people", "seconds"], "school", Period),

        new("school.enrollment", AiRole.SchoolAdmin, "students", "All student records of the school with status: enrolled, not placed in a class, withdrawn, transferred, completed.",
            ["name", "code", "grade", "section", "status", "enrolled", "ended"], "status", "grade", Search),
        new("school.registrations", AiRole.SchoolAdmin, "registrations", "New registrations, withdrawals and transfers of students per month.", ["month", "joined", "withdrawn", "transferred", "completed"], Period),
        new("school.workload", AiRole.SchoolAdmin, "workload", "Teacher workload: weekly periods, teaching days, classes, subjects and students of each teacher.",
            ["teacher", "periods", "days", "classes", "timetabled", "subjects", "students"], "subject", "teacher", Search),
        new("school.years", AiRole.SchoolAdmin, "years", "Comparison of academic years: students, change, classes, teachers, promoted, repeating and graduated.",
            ["year", "status", "start", "end", "students", "change", "withdrawn", "transferred", "sections", "teachers", "assignments", "promoted", "repeated", "graduated"]),
        new("school.assignments", AiRole.SchoolAdmin, "assignments", "Assignments of the whole school: teacher, subject, classes, dates, submissions, late submissions and submission rate.",
            ["title", "subject", "teacher", "classes", "published", "due", "expected", "submitted", "rate", "late", "lateRate", "pending", "evaluated", "status"], "status", "grade", "section", "subject", "teacher", Search, Period),
        new("school.class_engagement", AiRole.SchoolAdmin, "class-engagement", "Engagement of each class: active students, submission rate, late rate and comments.",
            ["class", "students", "active", "activeRate", "expected", "submitted", "rate", "late", "lateRate", "comments"], "grade", "subject", Period),
        new("school.student_engagement", AiRole.SchoolAdmin, "participation", "Engagement of each student: expected and submitted assignments, submission rate, late work, comments, last submission.",
            ["name", "class", "status", "expected", "submitted", "rate", "late", "lateRate", "comments", "last"], "grade", "section", "subject", Search, Period),
        new("school.channel_activity", AiRole.SchoolAdmin, "channel-activity", "Activity of the school's class channels: posts, lessons, comments, students commenting and last activity.",
            ["channel", "status", "posts", "lessons", "comments", "students", "last"], Search, Period),
        new("school.shared_lessons", AiRole.SchoolAdmin, "shared-lessons", "Lessons that teachers shared with classes: teacher, subject, channel and date.",
            ["title", "source", "teacher", "subject", "channel", "shared", "status"], "status", "subject", "teacher", Search, Period),
        new("school.vacancies", AiRole.SchoolAdmin, "recruitment", "The school's vacancies (draft, published, closed) with their number of applications, waiting, shortlisted, interviews, accepted and rejected. How many applicants were accepted or rejected is school.applicants.",
            ["title", "subject", "employment", "status", "created", "applications", "waiting", "shortlisted", "interviews", "accepted", "rejected"], "status", "subject", Search, Period),
        new("school.applicants", AiRole.SchoolAdmin, "applications", "People who applied for the school's vacancies: status, vacancy, qualification, experience, date and interview.",
            ["teacher", "vacancy", "subject", "qualification", "experience", "status", "applied", "interview"], "status", "subject", Search, Period),

        new("teacher.class_results", AiRole.Teacher, "my-classes", "The teacher's own classes compared: students, assignments, submission rate, late work, average evaluation and work waiting for evaluation.",
            ["class", "subject", "students", "assignments", "expected", "submitted", "rate", "late", "lateRate", "evaluated", "average", "waiting"], "section", "subject", Period),
        new("teacher.student_engagement", AiRole.Teacher, "participation", "Students of the teacher's own classes: expected and submitted assignments, submission rate, late work, comments, last submission.",
            ["name", "class", "status", "expected", "submitted", "rate", "late", "lateRate", "comments", "last"], "section", "subject", Search, Period),

        new("student.submission_rate", AiRole.Student, "my-progress", "The student's own submission rate, late submissions and average evaluation over all assignments, or for one subject.",
            ["title", "subject", "due", "submitted", "status", "result"], "subject", Period)
    ];

    private const string AiUsage = "ai-usage";

    private static readonly Dictionary<string, string> Meanings = new()
    {
        ["status"] = "a status word (optional)", ["school"] = "a school name (optional)", ["subject"] = "a subject (optional)", ["grade"] = "a grade (optional)", ["section"] = "a class (optional)",
        ["teacher"] = "a teacher's name (optional)", ["plan"] = "a plan name (optional)", ["provider"] = "a way of paying (optional)", ["category"] = "a kind of change (optional)", [Search] = "words to look for in the table (optional)"
    };

    public string Name => source.Tool;
    public AiRole Role => source.Role;
    public string Purpose => source.Purpose;
    public IReadOnlyList<string> Columns => source.Columns;
    public IReadOnlyList<RecordParameter> Parameters { get; } = source.Filters.Select(f => f == Period ? RecordPeriod.Parameter : new RecordParameter(f, Meanings[f])).ToList();

    public async Task<RecordOutcome> RunAsync(RecordContext c, RecordArguments a, CancellationToken ct)
    {
        using var language = new RecordLanguage(c);
        if (c.Who.Role != Role || services.GetService<ReportService>() is not { } reports) return NotOpen();
        var (period, ask) = RecordPeriod.Read(c, a);
        if (ask is not null) return ask;
        var audience = Role switch { AiRole.PlatformAdmin => ReportAudience.Admin, AiRole.Teacher => ReportAudience.Teacher, AiRole.Student => ReportAudience.Student, _ => ReportAudience.School };
        // A manager or teacher without one clear school has no school here, and must not get the first one of several.
        if (audience != ReportAudience.Admin && c.SchoolId is null) return NotOpen();
        ReportQuery Query() => new() { School = audience == ReportAudience.Admin ? null : c.SchoolId, From = period?.From, To = period?.To, Search = a[Search] is { Length: <= 100 } words ? words : null };
        IReport? own = source.Report == AiUsage ? services.GetService<AiUsageReport>() : null;

        var query = Query();
        var (result, _) = await reports.RunAsync(c.UserId, source.Report, query, ct, audience, own);
        if (result is null) return NotOpen();

        // The words of a filter are looked up among the choices the report offers this person, never anywhere else.
        var chosen = new List<string>();
        foreach (var name in source.Filters.Where(f => f is not (Period or Search) && a[f] is not null))
        {
            var filter = result.View.Filters.FirstOrDefault(f => f.Name == name);
            var choices = filter?.Options ?? [];
            var match = Pick(a[name]!, choices, out var candidates);
            if (match is null) return RecordArgs.AskChoice(c, What(name).Ar, What(name).En, (candidates.Count > 0 ? candidates : choices).Select(o => o.Label), candidates.Count > 0 ? null : a[name]);
            Set(query, name, match.Value);
            chosen.Add(match.Label);
        }
        if (chosen.Count > 0)
        {
            var (narrowed, _) = await reports.RunAsync(c.UserId, source.Report, query, ct, audience, own);
            if (narrowed is null) return RecordOutcome.Ask("لا يمكن الجمع بين هذه الخيارات في هذا التقرير. جرّب خيارًا واحدًا.", "These choices do not fit together in this report. Try one of them.");
            result = narrowed;
        }
        if (!result.Data.Recorded)
            return RecordOutcome.Ask($"لا توجد بيانات مسجلة في أوربت عن «{result.View.Title}» حتى الآن، لذلك لا أعرض أرقامًا.", $"ORBIT has no recorded data for \"{result.View.Title}\" yet, so I show no figures.");

        var columns = result.Data.Columns.Select(x => new RecordColumn(x.Key, x.Label, x.Label, Kind(x.Kind))).ToList();
        var searched = query.Search is not null;
        // The figures of a report count every row. After a search they would look like the figures of the rows that were found.
        var facts = searched ? [new RecordFact("matching", "المطابق", "Matching", RecordArgs.Number(result.AllRows.Count))]
            : result.Data.Facts.Select(f => new RecordFact(f.Key, f.Label, f.Label, ReportExport.Text(f.Value, f.Kind) + (f.Note is null ? "" : $" ({f.Note})"), Kind(f.Kind))).ToList();
        var scope = string.Join(" · ", ((string?[])[result.View.Scope, period?.Text, .. chosen, query.Search]).Where(x => !string.IsNullOrEmpty(x)));
        var outcome = RecordTable.Of(this, c, a, options.Value.PageSize, (result.View.Title, result.View.Title), columns, result.AllRows,
            row => columns.Select((x, i) => ReportExport.Text(row.Values.GetValueOrDefault(x.Key), result.Data.Columns[i].Kind)).ToArray(), facts, Links(result), (scope, scope));
        return outcome with { Result = outcome.Result! with { Notes = result.View.Notes } };
    }

    private IReadOnlyList<ChatLink> Links(ReportResult result)
    {
        // The usage of the AI has no report page of its own, and a student has none at all.
        if (source.Report == AiUsage) return [new(result.View.Title, "/admin/ai")];
        if (Role == AiRole.Student) return [new(result.Context.T("الواجبات", "Assignments"), "/school-channels")];
        var folder = Role switch { AiRole.PlatformAdmin => "/admin", AiRole.Teacher => "/teacher", _ => "" };
        return [new(result.View.Title, $"{folder}/reports/{source.Report}" + (Role == AiRole.PlatformAdmin ? "" : $"?school={result.Context.SchoolId}"))];
    }

    private static RecordOutcome NotOpen() => RecordOutcome.Ask("هذه البيانات غير متاحة لحسابك أو لباقة مدرستك حاليًا.", "This is not available for your account or your school's plan right now.");

    private static RecordValueKind Kind(ReportValueKind kind) => kind switch
    {
        ReportValueKind.Person => RecordValueKind.Person, ReportValueKind.Number or ReportValueKind.Percent => RecordValueKind.Number,
        ReportValueKind.Date => RecordValueKind.Date, ReportValueKind.Status => RecordValueKind.Status, _ => RecordValueKind.Text
    };

    /// <summary>One choice for the person's words. A status is also found by its English code ("expired") on an Arabic page.</summary>
    private static ReportOption? Pick(string words, IReadOnlyList<ReportOption> choices, out IReadOnlyList<ReportOption> candidates)
    {
        var (match, close) = RecordArgs.Resolve(words, choices, o => o.Label);
        candidates = close;
        if (match is not null) return match;
        var key = RecordArgs.Key(words).ToLowerInvariant();
        if (choices.FirstOrDefault(o => !Guid.TryParse(o.Value, out _) && o.Value.Equals(key, StringComparison.OrdinalIgnoreCase)) is { } code) return code;
        // "transferred" for the state that the report calls "TransferredOut".
        if (key.Length >= 5 && choices.Where(o => !Guid.TryParse(o.Value, out _) && o.Value.StartsWith(key, StringComparison.OrdinalIgnoreCase)).ToList() is [var begun]) return begun;
        // "المقبولين" and "مقبول", "rejected ones" and "Rejected": the word of the choice is inside the words of the person, or shares its beginning.
        var loose = choices.Where(o => new[] { o.Label, o.Value }.Select(RecordArgs.Key).Any(k => k.Length >= 4 && (key.Contains(k.ToLowerInvariant(), StringComparison.Ordinal) || key.Contains(k[..^1].ToLowerInvariant(), StringComparison.Ordinal) && k.Length >= 5))).ToList();
        return loose.Count == 1 ? loose[0] : null;
    }

    private static void Set(ReportQuery query, string name, string value)
    {
        switch (name)
        {
            case "status": query.Status = value; break;
            case "plan": query.Plan = value; break;
            case "provider": query.Provider = value; break;
            case "category": query.Category = value; break;
            case "school": query.School = Guid.Parse(value); break;
            case "grade": query.Grade = Guid.Parse(value); break;
            case "section": query.Section = Guid.Parse(value); break;
            case "subject": query.Subject = Guid.Parse(value); break;
            case "teacher": query.Teacher = Guid.Parse(value); break;
        }
    }

    private static (string Ar, string En) What(string name) => name switch
    {
        "status" => ("الحالة", "status"), "plan" => ("الباقة", "plan"), "provider" => ("طريقة الدفع", "way of paying"), "category" => ("النوع", "kind"), "school" => ("المدرسة", "school"),
        "grade" => ("الصف", "grade"), "section" => ("الشعبة", "class"), "subject" => ("المادة", "subject"), _ => ("المعلم", "teacher")
    };
}
