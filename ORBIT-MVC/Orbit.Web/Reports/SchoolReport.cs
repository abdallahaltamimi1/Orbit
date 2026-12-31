using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Reports;

/// <summary>
/// The shared part of every school report: small helpers and the queries more than one report needs. Each query is limited to
/// <see cref="ReportContext.SchoolId"/>, which comes from the access check, so a report cannot read another school whatever the filters say.
/// </summary>
public abstract class SchoolReport(OrbitIdentityContext db, string key, (string Ar, string En) title, (string Ar, string En) description,
    params ReportFilterType[] filters) : IReport
{
    protected OrbitIdentityContext Db => db;
    public string Key => key;
    public string Title(ReportContext c) => c.T(title.Ar, title.En);
    public string Description(ReportContext c) => c.T(description.Ar, description.En);
    /// <summary>School managers only, unless a report says otherwise. A new report is therefore never open to teachers by accident.</summary>
    public virtual ReportAudience Audience => ReportAudience.School;
    /// <summary>A teacher sees the own work only, so choosing a teacher would mean nothing.</summary>
    public virtual IReadOnlyList<ReportFilterType> Filters(ReportContext c) => c.Teacher is null ? filters : filters.Where(f => f != ReportFilterType.Teacher).ToList();
    public abstract Task<ReportData> RunAsync(ReportContext c, CancellationToken ct);

    protected static ReportRow Row(string? url, params (string Key, object? Value)[] values) =>
        new(values.ToDictionary(v => v.Key, v => v.Value), url);

    /// <inheritdoc cref="ParticipationMetrics.Percent"/>
    protected static decimal? Percent(int count, int total) => ParticipationMetrics.Percent(count, total);

    /// <summary>An average with one decimal. Halves are rounded up, as Excel does (3.25 becomes 3.3), so a report and its file agree.</summary>
    protected static decimal? Average(int sum, int count) => count == 0 ? null : Math.Round((decimal)sum / count, 1, MidpointRounding.AwayFromZero);

    /// <summary>True when a filter may be the reason for an empty list. Then the report is Empty and not NotRecorded.</summary>
    protected static bool Narrowed(ReportContext c) => c.Query is not { From: null, To: null, Grade: null, Section: null, Subject: null, Teacher: null, Student: null, Status: null };

    protected static ReportOption[] Options(ReportContext c, params string[] codes) => [.. codes.Select(code => new ReportOption(code, Label(c, code)))];

    /// <summary>One chart: line for a change over time, bar for a comparison, stacked for parts of several totals, donut for the parts of one total. Returns no chart when there are no categories.</summary>
    protected static IEnumerable<ReportChart> Chart(string id, string type, string title, string xLabel, string yLabel, string unit,
        IReadOnlyList<string> categories, params ReportSeries[] series) =>
        categories.Count == 0 ? [] : [new ReportChart(id, title, type, xLabel, yLabel, unit, categories, series)];

    /// <summary>Which school a row belongs to. Only the platform admin sees more than one, so only the admin gets the column.</summary>
    protected static ReportColumn[] SchoolColumn(ReportContext c) => c.Platform ? [new("school", c.T("المدرسة", "School"))] : [];

    protected static string ClassName(string? grade, string? section, ReportContext c) =>
        grade is null ? c.T("بلا شعبة", "Not placed") : $"{grade} {section}";

    /// <summary>Sorts classes by grade level, then by name, so the students of one class stay together. A student without a class has none and comes last.</summary>
    protected static string? ClassOrder(int? level, string? grade, string? section) => grade is null ? null : $"{level ?? 99:00} {grade} {section}";

    protected static string Label(ReportContext c, string code) => code switch
    {
        "Enrolled" => c.T("ملتحق", "Enrolled"),
        "Completed" => c.T("مكتمل", "Completed"),
        "Withdrawn" => c.T("منسحب", "Withdrawn"),
        "TransferredOut" => c.T("منقول", "Transferred out"),
        "Active" => c.T("نشط", "Active"),
        "Inactive" => c.T("غير نشط", "Inactive"),
        "Archived" => c.T("مؤرشف", "Archived"),
        "Upcoming" => c.T("قادم", "Upcoming"),
        "Retired" => c.T("منتهٍ", "Ended"),
        "Draft" => c.T("مسودة", "Draft"),
        "Published" => c.T("منشور", "Published"),
        "Closed" => c.T("مغلق", "Closed"),
        "Pending" => c.T("قيد الانتظار", "Pending"),
        "Review" => c.T("قيد المراجعة", "In review"),
        "Shortlisted" => c.T("مرشح", "Shortlisted"),
        "Accepted" => c.T("مقبول", "Accepted"),
        "Rejected" => c.T("مرفوض", "Rejected"),
        "FullTime" => c.T("دوام كامل", "Full time"),
        "PartTime" => c.T("دوام جزئي", "Part time"),
        "Scheduled" => c.T("مجدول", "Scheduled"),
        "Cancelled" => c.T("ملغى", "Cancelled"),
        "Submitted" => c.T("سُلّم", "Submitted"),
        "Late" => c.T("سُلّم متأخرًا", "Submitted late"),
        "Missing" => c.T("لم يُسلّم", "Not submitted"),
        "Open" => c.T("لم يحن موعده", "Not due yet"),
        "Shared" => c.T("مشترك", "Shared"),
        "Stopped" => c.T("أوقفت مشاركته", "No longer shared"),
        _ => code
    };

    /// <summary>The state of one assignment for one student, as a code for <see cref="Label"/>.</summary>
    protected static string AssignmentState(ParticipationMetrics.Opportunity o) => o.Late ? "Late" : o.Submitted ? "Submitted" : o.Due ? "Missing" : "Open";

    // ---- Shared queries -------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Every enrollment of one academic year with its class: the current placement of an enrolled student, or the last one of a student whose
    /// year is finished. A student without a placement is kept, with no class.
    /// </summary>
    protected Task<List<Enrollment>> EnrollmentsAsync(ReportContext c, Guid yearId, CancellationToken ct) => db.Database.SqlQuery<Enrollment>($"""
        SELECT e.Id, e.StudentId, student.FullName AS Name, member.StudentCode AS Code, e.Status, e.EnrolledAt, e.EndedAt,
               s.Id AS SectionId, s.Name AS Section, g.Id AS GradeId, g.Name AS Grade, CAST(g.NumericLevel AS int) AS [Level]
        FROM dbo.StudentEnrollments e
        JOIN dbo.SchoolStudents member ON member.Id = e.SchoolStudentId AND member.SchoolId = e.SchoolId
        JOIN dbo.Students student ON student.Id = e.StudentId
        OUTER APPLY (
            SELECT TOP (1) p.SectionId FROM dbo.EnrollmentPlacements p
            WHERE p.EnrollmentId = e.Id AND p.SchoolId = e.SchoolId AND p.AcademicYearId = e.AcademicYearId
              AND (e.Status <> 'Enrolled' OR p.EffectiveTo IS NULL OR p.EffectiveTo > {c.UtcNow})
            ORDER BY CASE WHEN p.EffectiveFrom <= {c.UtcNow} THEN 0 ELSE 1 END, p.EffectiveFrom DESC, p.CreatedAt DESC
        ) placement
        LEFT JOIN dbo.Sections s ON s.Id = placement.SectionId AND s.SchoolId = e.SchoolId
        LEFT JOIN dbo.Grades g ON g.Id = s.GradeId AND g.SchoolId = e.SchoolId
        WHERE e.SchoolId = {c.SchoolId} AND e.AcademicYearId = {yearId}
        """).ToListAsync(ct);

    public sealed record Enrollment(Guid Id, Guid StudentId, string Name, string Code, string Status, DateTime EnrolledAt, DateTime? EndedAt,
        Guid? SectionId, string? Section, Guid? GradeId, string? Grade, int? Level)
    {
        /// <summary>Counted as a student of the class: enrolled now, or stayed until the year was completed.</summary>
        public bool Counts => Status is "Enrolled" or "Completed";
        public bool Matches(ReportQuery q) => (q.Grade is null || GradeId == q.Grade) && (q.Section is null || SectionId == q.Section);
    }

    /// <summary>Who teaches what to which class in one academic year.</summary>
    protected Task<List<Teaching>> TeachingAsync(ReportContext c, Guid yearId, CancellationToken ct) => db.Database.SqlQuery<Teaching>($"""
        SELECT a.Id, a.Status, a.CreatedAt, a.SchoolTeacherId AS TeacherId, t.FullName AS Teacher, a.SubjectId,
               COALESCE(CASE WHEN {c.Arabic} = 1 THEN NULLIF(subject.NameAr, N'') ELSE NULLIF(subject.NameEn, N'') END, subject.Name) AS Subject,
               s.Id AS SectionId, s.Name AS Section, g.Id AS GradeId, g.Name AS Grade, CAST(g.NumericLevel AS int) AS [Level]
        FROM dbo.TeachingAssignments a
        JOIN dbo.SchoolTeachers r ON r.Id = a.SchoolTeacherId AND r.SchoolId = a.SchoolId
        JOIN dbo.Teachers t ON t.Id = r.TeacherId
        JOIN dbo.SchoolSubjects subject ON subject.Id = a.SubjectId AND subject.SchoolId = a.SchoolId
        JOIN dbo.Sections s ON s.Id = a.SectionId AND s.SchoolId = a.SchoolId AND s.AcademicYearId = a.AcademicYearId
        JOIN dbo.Grades g ON g.Id = s.GradeId AND g.SchoolId = s.SchoolId
        WHERE a.SchoolId = {c.SchoolId} AND a.AcademicYearId = {yearId}
        """).ToListAsync(ct);

    public sealed record Teaching(Guid Id, string Status, DateTime CreatedAt, Guid TeacherId, string Teacher, Guid SubjectId, string Subject,
        Guid SectionId, string Section, Guid GradeId, string Grade, int? Level)
    {
        public bool Matches(ReportQuery q) => (q.Grade is null || GradeId == q.Grade) && (q.Section is null || SectionId == q.Section) &&
            (q.Subject is null || SubjectId == q.Subject) && (q.Teacher is null || TeacherId == q.Teacher);
    }

    /// <summary>The published timetable of one academic year. Drafts are not reported.</summary>
    protected Task<List<Period>> PeriodsAsync(ReportContext c, Guid yearId, CancellationToken ct) => db.Database.SqlQuery<Period>($"""
        SELECT o.CellId, CAST(o.DayNumber AS int) AS [Day], CAST(o.PeriodNumber AS int) AS Number, o.SchoolTeacherId AS TeacherId,
               cell.TeacherName AS Teacher, cell.SubjectId, cell.SubjectName AS Subject,
               s.Id AS SectionId, s.Name AS Section, g.Id AS GradeId, g.Name AS Grade, CAST(g.NumericLevel AS int) AS [Level]
        FROM dbo.PublishedTimetableOccupancy o
        JOIN dbo.TimetableCells cell ON cell.Id = o.CellId AND cell.SchoolId = o.SchoolId
        JOIN dbo.Sections s ON s.Id = o.SectionId AND s.SchoolId = o.SchoolId
        JOIN dbo.Grades g ON g.Id = s.GradeId AND g.SchoolId = s.SchoolId
        WHERE o.SchoolId = {c.SchoolId} AND o.AcademicYearId = {yearId}
        """).ToListAsync(ct);

    public sealed record Period(Guid CellId, int Day, int Number, Guid TeacherId, string Teacher, Guid SubjectId, string Subject,
        Guid SectionId, string Section, Guid GradeId, string Grade, int? Level);

    /// <summary>The same note wherever "expected" appears, so the figure always comes with its meaning.</summary>
    protected static string ExpectedNote(ReportContext c) => c.T(
        "نسبة التسليم تخص الواجبات التي انتهى موعد تسليمها فقط، والتسليمات محسوبة على الواجبات نفسها. الواجب مطلوب من الطالب إذا نُشر وهو في الشعبة، حتى لو غادر بعدها. ما لم يحن موعده يظهر وحده ولا يدخل في النسبة. الفترة المختارة هنا هي تاريخ نشر الواجب.",
        "The submission rate covers only assignments whose deadline has passed, and counts submissions of those same assignments. An assignment is expected from a student who was in the class when it was published, also if the student left later. Assignments not due yet are shown separately and are not in the rate. A chosen period means the day an assignment was published here.");

    // ---- Submission figures, the same names and rules in every report -----------------------------------------------------------------

    protected static ReportColumn[] WorkColumns(ReportContext c) =>
    [
        new("expected", c.T("مطلوب (انتهى موعده)", "Expected (deadline passed)"), ReportValueKind.Number), new("submitted", c.T("سُلّم منه", "Submitted of these"), ReportValueKind.Number),
        new("rate", c.T("نسبة التسليم", "Submission rate"), ReportValueKind.Percent, CountColumn: "submitted", TotalColumn: "expected"),
        new("late", c.T("متأخر", "Late"), ReportValueKind.Number), new("lateRate", c.T("نسبة التأخر", "Late submission rate"), ReportValueKind.Percent, CountColumn: "late", TotalColumn: "submitted"),
        new("pending", c.T("لم يحن موعده", "Not due yet"), ReportValueKind.Number), new("early", c.T("سُلّم قبل موعده", "Not due yet, already submitted"), ReportValueKind.Number)
    ];

    protected static (string Key, object? Value)[] WorkValues(ParticipationMetrics.Compliance w) =>
        [("expected", w.Expected), ("submitted", w.Submitted), ("rate", w.SubmissionRate), ("late", w.Late), ("lateRate", w.LateRate), ("pending", w.Pending), ("early", w.Early)];

    protected static ReportFact[] WorkFacts(ReportContext c, ParticipationMetrics.Compliance w) =>
    [
        new("rate", c.T("نسبة التسليم", "Submission rate"), w.SubmissionRate, ReportValueKind.Percent, c.T($"{w.Submitted} من {w.Expected}", $"{w.Submitted} of {w.Expected}")),
        new("lateRate", c.T("نسبة التأخر", "Late submission rate"), w.LateRate, ReportValueKind.Percent, c.T($"{w.Late} من {w.Submitted}", $"{w.Late} of {w.Submitted}")),
        new("pending", c.T("لم يحن موعده", "Not due yet"), w.Pending, Note: c.T($"سُلّم منها {w.Early}", $"{w.Early} already submitted"))
    ];

    /// <summary>The two numbers behind the submission rate, for the summary of the page.</summary>
    protected static ReportFact[] RequiredFacts(ReportContext c, ParticipationMetrics.Compliance w) =>
        [new("expected", c.T("التسليمات المطلوبة", "Required submissions"), w.Expected), new("submitted", c.T("التسليمات المستلمة", "Received submissions"), w.Submitted)];

    /// <summary>The parts of the required submissions, from the same counts as the rate. No chart when nothing was due: an empty circle would look like zero.</summary>
    protected static IEnumerable<ReportChart> SubmissionChart(ReportContext c, ParticipationMetrics.Compliance w) => w.Expected == 0 ? [] :
        Chart("submission", "donut", c.T("حالة التسليم", "Submission status"), c.T("الحالة", "Status"), c.T("التسليمات المطلوبة", "Required submissions"), c.T("تسليم", "submissions"),
            [c.T("تم التسليم", "Submitted"), c.T("لم يتم التسليم", "Not submitted")], new ReportSeries(c.T("التسليمات", "Submissions"), [w.Submitted, w.Expected - w.Submitted]));

    // ---- Released evaluations, for teachers only ---------------------------------------------------------------------------------------

    protected static ReportColumn[] ResultColumns(ReportContext c) =>
    [
        new("evaluated", c.T("تقييمات منشورة", "Released evaluations"), ReportValueKind.Number), new("average", c.T("متوسط التقييم", "Average evaluation"), ReportValueKind.Percent),
        new("waiting", c.T("تنتظر التقييم", "Waiting for evaluation"), ReportValueKind.Number)
    ];

    protected static (string Key, object? Value)[] ResultValues(ParticipationMetrics.Results r) => [("evaluated", r.Released), ("average", r.Average), ("waiting", r.Waiting)];

    protected static ReportFact[] ResultFacts(ReportContext c, ParticipationMetrics.Results r) =>
    [
        new("average", c.T("متوسط التقييم", "Average evaluation"), r.Average, ReportValueKind.Percent, c.T($"تقييمات منشورة: {r.Released}", $"released evaluations: {r.Released}")),
        new("waiting", c.T("تنتظر التقييم", "Waiting for evaluation"), r.Waiting)
    ];

    protected static string ResultNote(ReportContext c) => c.T(
        "متوسط التقييم من تقييمات الواجبات المنشورة للطلبة فقط، بالنسبة المئوية، ولكل تقييم الوزن نفسه. ليس علامة رسمية. التسليم الذي لم يُنشر تقييمه محسوب ضمن ما ينتظر التقييم.",
        "The average evaluation uses only assignment evaluations released to students, in percent, each with the same weight. It is not an official grade. A submission without a released evaluation counts as waiting.");
}
