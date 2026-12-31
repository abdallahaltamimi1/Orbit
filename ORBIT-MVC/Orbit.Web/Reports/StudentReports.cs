using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Reports;

/// <summary>
/// The signed-in student's own assignments, submissions and released evaluations, from the same rows as every other report
/// (<see cref="ParticipationMetrics.Opportunities(Guid, DateTimeOffset)"/>). It never compares with classmates: in a small class that would show their results.
/// </summary>
public sealed class MyProgressReport(OrbitIdentityContext db, ParticipationMetrics metrics) : SchoolReport(db, ReportKey, ("تقدمي", "My progress"),
    ("واجباتي وتسليمي وتقييماتي المنشورة.", "My assignments, submissions and released evaluations."),
    ReportFilterType.Year, ReportFilterType.DateRange, ReportFilterType.Subject)
{
    public const string ReportKey = "my-progress";
    public override ReportAudience Audience => ReportAudience.Student;

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        if (c.Student is not { } student || c.Year is not { } year) return new ReportData { Columns = [], Rows = [], Recorded = false };
        var (from, before) = (c.FromUtc, c.BeforeUtc);
        var work = metrics.Opportunities(c.SchoolId, c.Now).Where(o => o.StudentId == student && o.AcademicYearId == year.Id && o.PublishedAt >= from && o.PublishedAt < before);
        if (c.Query.Subject is { } chosen) work = work.Where(o => o.SubjectId == chosen);
        var own = await work.OrderByDescending(o => o.PublishedAt).ToListAsync(ct);
        var (ids, subjectIds) = (own.Select(o => o.AssignmentId).ToList(), own.Select(o => o.SubjectId).Distinct().ToList());
        var titles = await Db.Set<EducationalAssignment>().AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Title, ct);
        var names = (await Db.Set<SchoolSubject>().AsNoTracking().Where(s => s.SchoolId == c.SchoolId && subjectIds.Contains(s.Id)).ToListAsync(ct))
            .ToDictionary(s => s.Id, s => (c.Arabic ? s.NameAr : s.NameEn) is { Length: > 0 } name ? name : s.Name);
        var counts = await ParticipationMetrics.CountAsync(work, o => o.SubjectId, ct);
        var results = (await ParticipationMetrics.ResultsAsync(work, _ => 1, ct)).GetValueOrDefault(1) ?? ParticipationMetrics.Results.None;
        var subjects = names.OrderBy(n => n.Value, StringComparer.CurrentCulture).ToList();
        return new ReportData
        {
            Recorded = own.Count > 0 || Narrowed(c),
            Measure = "result",
            Columns =
            [
                new("title", c.T("الواجب", "Assignment")), new("subject", c.T("المادة", "Subject")), new("due", c.T("موعد التسليم", "Due on"), ReportValueKind.Date),
                new("submitted", c.T("تاريخ التسليم", "Submitted on"), ReportValueKind.Date), new("status", c.T("الحالة", "Status"), ReportValueKind.Status),
                new("result", c.T("التقييم المنشور", "Released evaluation"), ReportValueKind.Percent)
            ],
            Rows = own.Select(o => Row(null, ("title", titles.GetValueOrDefault(o.AssignmentId)), ("subject", names.GetValueOrDefault(o.SubjectId)), ("due", ReportContext.LocalDate(o.DueAt)),
                ("submitted", o.SubmittedAt is { } at ? ReportContext.LocalDate(at) : null), ("status", Label(c, AssignmentState(o))), ("statusCode", AssignmentState(o)),
                ("result", o.Percentage is { } value ? Math.Round(value, 1, MidpointRounding.AwayFromZero) : null))).ToList(),
            Facts = [new("assignments", c.T("الواجبات", "Assignments"), own.Count), .. WorkFacts(c, ParticipationMetrics.Compliance.Sum(counts.Values)), .. ResultFacts(c, results)],
            Charts = [.. Chart("rates", "bar", c.T("نسبة التسليم حسب المادة", "Submission rate by subject"), c.T("المادة", "Subject"), c.T("نسبة التسليم", "Submission rate"), "%",
                subjects.Select(s => s.Value).ToList(), new ReportSeries(c.T("نسبة التسليم", "Submission rate"), subjects.Select(s => counts.GetValueOrDefault(s.Key)?.SubmissionRate).ToList()))],
            Notes = [ExpectedNote(c), ResultNote(c)]
        };
    }
}
