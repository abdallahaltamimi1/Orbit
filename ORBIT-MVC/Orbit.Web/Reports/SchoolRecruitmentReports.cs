using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Reports;

/// <summary>Vacancies with their application and interview counts, for a school manager and, over all schools, for the platform admin. A vacancy names a subject of ORBIT's common list, not of the school's own subjects.</summary>
public sealed class RecruitmentReport(OrbitIdentityContext db) : SchoolReport(db, "recruitment", ("الشواغر والتوظيف", "Vacancies and recruitment"),
    ("الشواغر مع عدد الطلبات والمقابلات في كل مرحلة.", "Vacancies with the number of applications and interviews at each stage."),
    ReportFilterType.Search, ReportFilterType.DateRange, ReportFilterType.Subject, ReportFilterType.Status)
{
    public override ReportAudience Audience => ReportAudience.School | ReportAudience.Admin;
    public override IReadOnlyList<ReportFilterType> Filters(ReportContext c) => c.Platform ? [ReportFilterType.School, .. base.Filters(c)] : base.Filters(c);

    private sealed record Vacancy(Guid Id, string School, string Title, Guid SubjectId, string Subject, string Employment, string Status, DateTimeOffset CreatedAt,
        int Applications, int Waiting, int Shortlisted, int Accepted, int Rejected, int Interviews);

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        var all = await Db.Database.SqlQuery<Vacancy>($"""
            SELECT o.Id, school.Name AS School, o.Title, o.SubjectId, CASE WHEN {c.Arabic} = 1 THEN COALESCE(NULLIF(subject.NameAr, N''), subject.NameEn) ELSE subject.NameEn END AS Subject,
                   o.Employment, o.Status, o.CreatedAt, counts.Applications, counts.Waiting, counts.Shortlisted, counts.Accepted, counts.Rejected,
                   (SELECT COUNT(*) FROM dbo.RecruitmentInterviews i WHERE i.OpportunityId = o.Id AND i.SchoolId = o.SchoolId AND i.Status <> 'Cancelled') AS Interviews
            FROM dbo.Opportunities o
            JOIN dbo.Schools school ON school.Id = o.SchoolId
            JOIN dbo.SubjectCatalog subject ON subject.Id = o.SubjectId
            CROSS APPLY (
                SELECT COUNT(*) AS Applications, COUNT(CASE WHEN a.Status IN ('Pending','Review') THEN 1 END) AS Waiting, COUNT(CASE WHEN a.Status = 'Shortlisted' THEN 1 END) AS Shortlisted,
                       COUNT(CASE WHEN a.Status = 'Accepted' THEN 1 END) AS Accepted, COUNT(CASE WHEN a.Status = 'Rejected' THEN 1 END) AS Rejected
                FROM dbo.Applications a WHERE a.OpportunityId = o.Id AND a.SchoolId = o.SchoolId
            ) counts
            WHERE ({c.OnlySchool} IS NULL OR o.SchoolId = {c.OnlySchool})
            """).ToListAsync(ct);
        var rows = all.Where(v => (c.Query.Subject is null || v.SubjectId == c.Query.Subject) && (c.Query.Status is null || v.Status == c.Query.Status) && c.InRange(ReportContext.LocalDate(v.CreatedAt)))
            .OrderByDescending(v => v.CreatedAt).ToList();
        return new ReportData
        {
            Recorded = all.Count > 0,
            Statuses = Options(c, "Draft", "Published", "Closed"),
            Measure = "applications",
            Columns =
            [
                .. SchoolColumn(c), new("title", c.T("الشاغر", "Vacancy")), new("subject", c.T("المادة", "Subject")), new("employment", c.T("نوع الدوام", "Employment")),
                new("status", c.T("الحالة", "Status"), ReportValueKind.Status), new("created", c.T("تاريخ الإنشاء", "Created on"), ReportValueKind.Date),
                new("applications", c.T("الطلبات", "Applications"), ReportValueKind.Number), new("waiting", c.T("بانتظار قرار", "Waiting for a decision"), ReportValueKind.Number),
                new("shortlisted", c.T("مرشحون", "Shortlisted"), ReportValueKind.Number), new("interviews", c.T("المقابلات", "Interviews"), ReportValueKind.Number),
                new("accepted", c.T("مقبولون", "Accepted"), ReportValueKind.Number), new("rejected", c.T("مرفوضون", "Rejected"), ReportValueKind.Number)
            ],
            Rows = rows.Select(v => Row(null, ("school", v.School), ("title", v.Title), ("subject", v.Subject), ("employment", Label(c, v.Employment)), ("status", Label(c, v.Status)), ("statusCode", v.Status),
                ("created", ReportContext.LocalDate(v.CreatedAt)), ("applications", v.Applications), ("waiting", v.Waiting), ("shortlisted", v.Shortlisted), ("interviews", v.Interviews),
                ("accepted", v.Accepted), ("rejected", v.Rejected))).ToList(),
            Facts =
            [
                new("vacancies", c.T("الشواغر", "Vacancies"), rows.Count), new("open", c.T("المنشورة", "Published"), rows.Count(v => v.Status == "Published")),
                new("applications", c.T("الطلبات", "Applications"), rows.Sum(v => v.Applications)), new("waiting", c.T("بانتظار قرار", "Waiting for a decision"), rows.Sum(v => v.Waiting)),
                new("interviews", c.T("المقابلات", "Interviews"), rows.Sum(v => v.Interviews)), new("accepted", c.T("مقبولون", "Accepted"), rows.Sum(v => v.Accepted))
            ],
            Charts = rows.Count == 0 ? [] : [.. Chart("stages", "bar", c.T("الطلبات حسب المرحلة", "Applications by stage"), c.T("المرحلة", "Stage"), c.T("الطلبات", "Applications"), c.T("طلب", "applications"),
                [c.T("بانتظار قرار", "Waiting"), c.T("مرشح", "Shortlisted"), c.T("مقبول", "Accepted"), c.T("مرفوض", "Rejected")],
                new ReportSeries(c.T("الطلبات", "Applications"), [rows.Sum(v => v.Waiting), rows.Sum(v => v.Shortlisted), rows.Sum(v => v.Accepted), rows.Sum(v => v.Rejected)]))],
            Notes = [c.T("الشواغر غير مرتبطة بسنة دراسية، لذلك تُختار الفترة بالتاريخ. المقابلات الملغاة غير محسوبة.", "Vacancies do not belong to an academic year, so the period is chosen by date. Cancelled interviews are not counted.")]
        };
    }
}

/// <summary>The applications the school received, or all schools for the platform admin, who does not see who applied. No contact details: they stay on the application page.</summary>
public sealed class ApplicationsReport(OrbitIdentityContext db) : SchoolReport(db, "applications", ("طلبات التوظيف", "Job applications"),
    ("الطلبات المستلمة وحالتها وموعد المقابلة.", "The applications received, their status and interview date."),
    ReportFilterType.Search, ReportFilterType.DateRange, ReportFilterType.Subject, ReportFilterType.Status)
{
    public override ReportAudience Audience => ReportAudience.School | ReportAudience.Admin;
    public override IReadOnlyList<ReportFilterType> Filters(ReportContext c) => c.Platform ? [ReportFilterType.School, .. base.Filters(c)] : base.Filters(c);

    private sealed record Application(Guid Id, string School, string Teacher, string Vacancy, Guid SubjectId, string Subject, string Qualification, int? Experience, string Status,
        DateTimeOffset CreatedAt, DateTimeOffset? InterviewAt);

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        var all = await Db.Database.SqlQuery<Application>($"""
            SELECT a.Id, school.Name AS School, a.TeacherName AS Teacher, o.Title AS Vacancy, o.SubjectId,
                   CASE WHEN {c.Arabic} = 1 THEN COALESCE(NULLIF(subject.NameAr, N''), subject.NameEn) ELSE subject.NameEn END AS Subject,
                   a.Qualification, CAST(a.ExperienceYears AS int) AS Experience, a.Status, a.CreatedAt,
                   (SELECT MAX(i.StartAt) FROM dbo.RecruitmentInterviews i WHERE i.ApplicationId = a.Id AND i.SchoolId = a.SchoolId AND i.Status <> 'Cancelled') AS InterviewAt
            FROM dbo.Applications a
            JOIN dbo.Schools school ON school.Id = a.SchoolId
            JOIN dbo.Opportunities o ON o.Id = a.OpportunityId AND o.SchoolId = a.SchoolId
            JOIN dbo.SubjectCatalog subject ON subject.Id = o.SubjectId
            WHERE ({c.OnlySchool} IS NULL OR a.SchoolId = {c.OnlySchool})
            """).ToListAsync(ct);
        var rows = all.Where(a => (c.Query.Subject is null || a.SubjectId == c.Query.Subject) && (c.Query.Status is null || a.Status == c.Query.Status) && c.InRange(ReportContext.LocalDate(a.CreatedAt)))
            .OrderByDescending(a => a.CreatedAt).ToList();
        string[] statuses = ["Pending", "Review", "Shortlisted", "Accepted", "Rejected"];
        return new ReportData
        {
            Recorded = all.Count > 0,
            Statuses = Options(c, statuses),
            Columns =
            [
                .. SchoolColumn(c), .. c.Platform ? Array.Empty<ReportColumn>() : [new("teacher", c.T("المتقدم", "Applicant"), ReportValueKind.Person)], new("vacancy", c.T("الشاغر", "Vacancy")), new("subject", c.T("المادة", "Subject")),
                new("qualification", c.T("المؤهل", "Qualification")), new("experience", c.T("سنوات الخبرة", "Years of experience"), ReportValueKind.Number),
                new("status", c.T("الحالة", "Status"), ReportValueKind.Status), new("applied", c.T("تاريخ التقديم", "Applied on"), ReportValueKind.Date),
                new("interview", c.T("المقابلة", "Interview"), ReportValueKind.Date)
            ],
            Rows = rows.Select(a => Row(c.Platform ? null : $"/applications/{a.Id}", ("school", a.School), ("teacher", c.Platform ? null : a.Teacher), ("vacancy", a.Vacancy), ("subject", a.Subject), ("qualification", a.Qualification), ("experience", a.Experience),
                ("status", Label(c, a.Status)), ("statusCode", a.Status), ("applied", ReportContext.LocalDate(a.CreatedAt)), ("interview", a.InterviewAt is { } at ? ReportContext.LocalDate(at) : null))).ToList(),
            Facts = [new("applications", c.T("الطلبات", "Applications"), rows.Count), .. statuses.Select(s => new ReportFact(s.ToLowerInvariant(), Label(c, s), rows.Count(a => a.Status == s)))],
            Notes = c.Platform ? [c.T("أسماء المتقدمين لا تظهر في تقارير المنصة. تراها المدرسة التي استلمت الطلب.", "Applicants' names are not shown in platform reports. The school that received the application sees them.")] : []
        };
    }
}
