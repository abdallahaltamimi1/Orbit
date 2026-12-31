using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Reports;

/// <summary>
/// How the AI features are used, for the AI reports of the platform admin. It reads the usage log only, which holds a status and a time and never a question or an
/// answer. People are counted and never listed: what one person asks the assistant is private.
/// </summary>
public sealed class AiUsageReport(OrbitIdentityContext db) : PlatformReport(db, "ai-usage", ("استخدام الذكاء الاصطناعي", "AI usage"),
    ("عدد طلبات الذكاء الاصطناعي ونتائجها حسب الدور ونوع الخدمة.", "How many AI requests were made and answered, by role and kind of service."), ReportFilterType.School, ReportFilterType.DateRange)
{
    private sealed record Use(Guid UserId, string Role, string Task, bool Answered, int Milliseconds, DateOnly Day);

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        var all = (await Db.Set<AiUsageRecord>().AsNoTracking().Where(u => c.Query.School == null || u.SchoolId == c.Query.School)
            .Select(u => new { u.UserId, u.Role, u.Task, u.Status, u.ElapsedMilliseconds, u.At }).ToListAsync(ct))
            .Select(u => new Use(u.UserId, u.Role, u.Task, u.Status == "Grounded", u.ElapsedMilliseconds, ReportContext.LocalDate(u.At))).ToList();
        var rows = all.Where(u => c.InRange(u.Day)).ToList();
        var months = Months(rows.Select(u => u.Day));
        string[] roles = ["Student", "Teacher", "SchoolAdmin", "PlatformAdmin"];
        IEnumerable<Use> In(Func<DateOnly, bool> inside) => all.Where(u => inside(u.Day));
        return new ReportData
        {
            Recorded = all.Count > 0,
            Columns =
            [
                new("service", c.T("الخدمة", "Service")), new("requests", c.T("الطلبات", "Requests"), ReportValueKind.Number),
                new("rate", c.T("نسبة الطلبات المجابة", "Answered requests"), ReportValueKind.Percent, CountColumn: "answered", TotalColumn: "requests"),
                new("people", c.T("المستخدمون", "People"), ReportValueKind.Number), new("seconds", c.T("متوسط زمن الرد (ثانية)", "Average response time (seconds)"), ReportValueKind.Number)
            ],
            Rows = rows.GroupBy(u => u.Task).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => Row(null, ("service", Service(c, g.Key)), ("requests", g.Count()), ("answered", g.Count(u => u.Answered)),
                ("rate", Percent(g.Count(u => u.Answered), g.Count())), ("people", g.Select(u => u.UserId).Distinct().Count()), ("seconds", Seconds(g)))).ToList(),
            Facts =
            [
                Compared(c, "requests", c.T("طلبات الذكاء الاصطناعي", "AI requests"), inside => In(inside).Count()),
                Compared(c, "people", c.T("مستخدمو الذكاء الاصطناعي", "People who used AI"), inside => In(inside).Select(u => u.UserId).Distinct().Count()),
                Compared(c, "rate", c.T("نسبة الطلبات المجابة", "Answered requests"), inside => Percent(In(inside).Count(u => u.Answered), In(inside).Count()), ReportValueKind.Percent),
                Compared(c, "seconds", c.T("متوسط زمن الرد (ثانية)", "Average response time (seconds)"), inside => Seconds(In(inside))),
                .. roles.Select(role => Compared(c, "role" + role, c.T("طلبات: ", "Requests by: ") + Role(c, role), inside => In(inside).Count(u => u.Role == role)))
            ],
            Charts = [.. Chart("ai-requests", "line", c.T("طلبات الذكاء الاصطناعي شهريًا", "AI requests per month"), c.T("الشهر", "Month"), c.T("الطلبات", "Requests"), "", months,
                roles.Select(role => new ReportSeries(Role(c, role), months.Select(m => (decimal?)rows.Count(u => u.Role == role && Month(u.Day) == m)).ToList())).ToArray())],
            Notes = [c.T("لا يقرأ التقرير نص أي سؤال أو إجابة، ولا يسمي أي مستخدم.", "The report reads no question and no answer, and it names no user."), PeriodNote(c)]
        };
    }

    private static decimal? Seconds(IEnumerable<Use> uses) => uses.Where(u => u.Milliseconds > 0).Select(u => (decimal?)u.Milliseconds).Average() is { } average ? Math.Round(average / 1000, 1, MidpointRounding.AwayFromZero) : null;

    private static string Role(ReportContext c, string role) => role switch
    {
        "Student" => c.T("الطلبة", "Students"), "Teacher" => c.T("المعلمون", "Teachers"), "SchoolAdmin" => c.T("إدارات المدارس", "School managers"), _ => c.T("إدارة المنصة", "Platform admins")
    };

    private static string Service(ReportContext c, string task) => task switch
    {
        "Chat" => c.T("المساعد", "Assistant"), "Tutor" => c.T("المعلم الذكي", "AI tutor"), "TeacherLessonPlan" => c.T("تحضير الدروس", "Lesson preparation"), "ReportAnalysis" => c.T("تحليل التقارير", "Report analysis"),
        "PracticeQuestions" => c.T("أسئلة تدريبية", "Practice questions"), "Summarize" => c.T("التلخيص", "Summaries"), "Explain" => c.T("الشرح", "Explanations"), "Hint" => c.T("التلميحات", "Hints"),
        "AnswerQuestion" => c.T("إجابة الأسئلة", "Question answering"), "Recruitment" => c.T("مقارنة المتقدمين", "Applicant comparison"), _ => task
    };
}
