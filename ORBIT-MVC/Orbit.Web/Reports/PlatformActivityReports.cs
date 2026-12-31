using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Reports;

/// <summary>What was done in a school, counted once for the monthly activity report and for the comparison of schools.</summary>
public abstract class PlatformWorkReport(OrbitIdentityContext db, string key, (string Ar, string En) title, (string Ar, string En) description, params ReportFilterType[] filters)
    : PlatformReport(db, key, title, description, filters)
{
    protected static readonly string[] Kinds = ["Assignment", "Submission", "Plan", "Lesson", "Post", "Comment", "Presentation"];

    // SchoolId is null for work outside any school, for example a teacher's private channel.
    private sealed record Counted(Guid? SchoolId, string Kind, DateTime Hour, int Number);
    protected sealed record Work(Guid? SchoolId, string Kind, DateOnly Day, int Number);

    /// <summary>
    /// Counted by the database per school, kind and hour, so the server never loads single submissions or comments. The hour is then turned into a
    /// day of Amman, whose clock is whole hours from UTC.
    /// </summary>
    protected async Task<List<Work>> WorkAsync(ReportContext c, CancellationToken ct) => (await Db.Database.SqlQuery<Counted>($"""
        SELECT done.SchoolId, done.Kind, done.[Hour], COUNT(*) AS Number FROM (
            SELECT item.SchoolId, item.Kind, DATEADD(hour, DATEDIFF(hour, '20000101', CONVERT(datetime2, SWITCHOFFSET(item.At, '+00:00'))), '20000101') AS [Hour] FROM (
                SELECT a.SchoolId, 'Assignment' AS Kind, a.PublishedAt AS At FROM dbo.EducationalAssignments a WHERE a.PublishedAt IS NOT NULL
                UNION ALL SELECT x.SchoolId, 'Submission', x.SubmittedAt FROM dbo.AssignmentSubmissions x
                UNION ALL SELECT t.SchoolId, 'Plan', p.CreatedAt FROM dbo.LessonPlans p LEFT JOIN dbo.TeachingAssignments t ON t.Id = p.TeachingAssignmentId WHERE p.DeletedAt IS NULL
                UNION ALL SELECT ch.SchoolId, 'Lesson', x.SharedAt FROM dbo.LessonPlanShares x JOIN dbo.LessonPlans p ON p.Id = x.LessonPlanId JOIN dbo.Channels ch ON ch.Id = x.ChannelId
                    WHERE x.RevokedAt IS NULL AND p.DeletedAt IS NULL
                UNION ALL SELECT ch.SchoolId, CASE WHEN x.Kind = 'Lesson' THEN 'Lesson' ELSE 'Post' END, x.CreatedAt FROM dbo.ChannelPosts x JOIN dbo.Channels ch ON ch.Id = x.ChannelId
                    WHERE x.DeletedAt IS NULL AND x.IsHidden = 0
                UNION ALL SELECT ch.SchoolId, 'Comment', x.CreatedAt FROM dbo.ChannelComments x JOIN dbo.ChannelPosts post ON post.Id = x.PostId JOIN dbo.Channels ch ON ch.Id = post.ChannelId
                    WHERE x.DeletedAt IS NULL AND post.DeletedAt IS NULL AND post.IsHidden = 0
                UNION ALL SELECT ch.SchoolId, 'Presentation', f.UploadedAt FROM dbo.ChannelPostFiles f JOIN dbo.ChannelPosts post ON post.Id = f.PostId JOIN dbo.Channels ch ON ch.Id = post.ChannelId
                    WHERE post.DeletedAt IS NULL AND post.IsHidden = 0 AND (f.DisplayName LIKE N'%.pptx' OR f.DisplayName LIKE N'%.ppt')
            ) item
        ) done WHERE {c.Query.School} IS NULL OR done.SchoolId = {c.Query.School}
        GROUP BY done.SchoolId, done.Kind, done.[Hour]
        """).ToListAsync(ct)).Select(x => new Work(x.SchoolId, x.Kind, ReportContext.LocalDate(x.Hour), x.Number)).ToList();

    protected static ReportColumn[] CountColumns(ReportContext c) => Kinds.Select(kind => new ReportColumn(CountKey(kind), Name(c, kind), ReportValueKind.Number)).ToArray();
    protected static (string Key, object? Value)[] Counts(IReadOnlyCollection<Work> work) => Kinds.Select(kind => (CountKey(kind), (object?)Sum(work, kind))).ToArray();
    protected static ReportFact[] CountFacts(ReportContext c, IReadOnlyCollection<Work> work) =>
        Kinds.Select(kind => Compared(c, CountKey(kind), Name(c, kind), inside => Sum(work.Where(w => inside(w.Day)), kind))).ToArray();
    protected static int Sum(IEnumerable<Work> work, string kind) => work.Where(w => w.Kind == kind).Sum(w => w.Number);

    private static string CountKey(string kind) => kind.ToLowerInvariant() + "s";
    protected static string Name(ReportContext c, string kind) => kind switch
    {
        "Assignment" => c.T("واجبات منشورة", "Assignments published"),
        "Submission" => c.T("تسليمات", "Submissions"),
        "Plan" => c.T("خطط دروس", "Lesson plans"),
        "Lesson" => c.T("دروس مشتركة", "Lessons shared"),
        "Post" => c.T("منشورات", "Posts"),
        "Comment" => c.T("تعليقات", "Comments"),
        _ => c.T("عروض مرفوعة", "Presentations uploaded")
    };

    protected static string CountNote(ReportContext c) => c.T(
        "كل رقم مستقل، ولا توجد درجة تفاعل واحدة تجمعها. العرض المرفوع هو ملف PowerPoint مرفق بمنشور قناة. العروض التي ينشئها المعلم بالذكاء الاصطناعي لا يحفظها ORBIT، فلا يمكن عدّها. المحذوف والمخفي غير محسوب.",
        "Each figure stands alone; there is no combined activity score. An uploaded presentation is a PowerPoint file attached to a channel post. Presentations a teacher generates with AI are not stored by ORBIT, so they cannot be counted. Deleted and hidden content is not counted.");
}

/// <summary>Assignments, lessons, presentations and channel activity per month, for one school or the whole platform.</summary>
public sealed class PlatformActivityReport(OrbitIdentityContext db) : PlatformWorkReport(db, "academic-activity", ("النشاط الأكاديمي", "Academic activity"),
    ("الواجبات والدروس والعروض ونشاط القنوات شهريًا.", "Assignments, lessons, presentations and channel activity per month."), ReportFilterType.School, ReportFilterType.DateRange)
{
    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        var all = await WorkAsync(c, ct);
        var work = all.Where(w => c.InRange(w.Day)).ToList();
        var months = Months(work.Select(w => w.Day));
        var byMonth = work.ToLookup(w => Month(w.Day));
        ReportSeries Line(string kind) => new(Name(c, kind), months.Select(m => (decimal?)Sum(byMonth[m], kind)).ToList());
        return new ReportData
        {
            Recorded = all.Count > 0,
            Columns = [new("month", c.T("الشهر", "Month")), .. CountColumns(c)],
            Rows = months.AsEnumerable().Reverse().Select(m => Row(null, [("month", m), .. Counts(byMonth[m].ToList())])).ToList(),
            Facts = CountFacts(c, all),
            Charts =
            [
                .. Chart("work", "line", c.T("الواجبات والتسليمات شهريًا", "Assignments and submissions per month"), c.T("الشهر", "Month"), c.T("العدد", "Number"), "", months, Line("Assignment"), Line("Submission")),
                .. Chart("lessons", "line", c.T("الدروس والعروض شهريًا", "Lessons and presentations per month"), c.T("الشهر", "Month"), c.T("العدد", "Number"), "", months, Line("Plan"), Line("Lesson"), Line("Presentation"))
            ],
            Notes =
            [
                c.Query.School is null ? c.T("يشمل العمل خارج المدارس، مثل قنوات المعلمين الخاصة.", "Work outside schools, such as teachers' own channels, is included.")
                    : c.T("العمل غير المرتبط بمدرسة لا يظهر هنا، مثل خطة درس بلا شعبة.", "Work that belongs to no school is not shown here, for example a lesson plan without a class."),
                CountNote(c), PeriodNote(c)
            ]
        };
    }
}

/// <summary>All schools side by side: size, activity and submission rate.</summary>
public sealed class SchoolsReport(OrbitIdentityContext db, ParticipationMetrics metrics) : PlatformWorkReport(db, "schools", ("المدارس ومقارنتها", "Schools and comparison"),
    ("حالة كل مدرسة وعدد طلبتها ومعلميها ونشاطها ونسبة التسليم.", "Each school's status, students, teachers, activity and submission rate."),
    ReportFilterType.Search, ReportFilterType.Status, ReportFilterType.DateRange)
{
    private const int InChart = 15;
    private sealed record Line(Guid Id, string Name, string Type, string Location, string Status, DateTime CreatedAt, int Students, int Teachers);

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        var all = await Db.Database.SqlQuery<Line>($"""
            SELECT s.Id, s.Name, s.Type, s.Location, s.Status, s.CreatedAt,
                   (SELECT COUNT(*) FROM dbo.SchoolStudents x WHERE x.SchoolId = s.Id AND x.Status = 'Enrolled') AS Students,
                   (SELECT COUNT(*) FROM dbo.SchoolTeachers x WHERE x.SchoolId = s.Id AND x.Status = 'Active') AS Teachers
            FROM dbo.Schools s
            """).ToListAsync(ct);
        var schools = all.Where(s => c.Query.Status is null || s.Status == c.Query.Status).OrderBy(s => s.Name, StringComparer.CurrentCulture).ThenBy(s => s.Id).ToList();
        var ids = schools.Select(s => (Guid?)s.Id).ToHashSet();
        var work = (await WorkAsync(c, ct)).Where(w => ids.Contains(w.SchoolId)).ToList();
        var bySchool = work.Where(w => c.InRange(w.Day)).ToLookup(w => w.SchoolId);

        // The same rows and the same counting as every other submission rate in ORBIT.
        var (from, before) = (c.FromUtc, c.BeforeUtc);
        var expected = metrics.PlatformOpportunities(c.Now).Where(o => o.PublishedAt >= from && o.PublishedAt < before);
        var rates = await ParticipationMetrics.CountAsync(expected, o => o.SchoolId, ct);
        var people = (await expected.Where(o => o.Due).GroupBy(o => o.SchoolId).Select(g => new { g.Key, Students = g.Select(o => o.StudentId).Distinct().Count() }).ToListAsync(ct)).ToDictionary(x => x.Key, x => x.Students);
        // With fewer than five students the rate of the school would be the work of a person somebody can name.
        ParticipationMetrics.Compliance? Shown(Guid school) => people.GetValueOrDefault(school) >= SmallGroupPrivacy.MinimumStudents ? rates[school] : null;
        var hidden = schools.Count(s => people.GetValueOrDefault(s.Id) is > 0 and < SmallGroupPrivacy.MinimumStudents);

        var largest = schools.Where(s => s.Students + s.Teachers > 0).OrderByDescending(s => s.Students).ThenBy(s => s.Name, StringComparer.CurrentCulture).Take(InChart).ToList();
        var rated = schools.Where(s => Shown(s.Id)?.SubmissionRate is not null).OrderByDescending(s => Shown(s.Id)!.SubmissionRate).ThenBy(s => s.Name, StringComparer.CurrentCulture).Take(InChart).ToList();
        return new ReportData
        {
            Recorded = all.Count > 0,
            Statuses = Words(c, "Approved", "Pending", "Rejected", "Suspended", "Archived"),
            Columns =
            [
                new("school", c.T("المدرسة", "School")), new("type", c.T("النوع", "Type")), new("location", c.T("الموقع", "Location")), new("status", c.T("الحالة", "Status"), ReportValueKind.Status),
                new("created", c.T("تاريخ الإنشاء", "Created on"), ReportValueKind.Date), new("students", c.T("الطلبة", "Students"), ReportValueKind.Number), new("teachers", c.T("المعلمون", "Teachers"), ReportValueKind.Number),
                .. CountColumns(c), new("rate", c.T("نسبة التسليم", "Submission rate"), ReportValueKind.Percent)
            ],
            Rows = schools.Select(s => Row($"/admin/schools/{s.Id}", [("school", s.Name), ("type", Word(c, s.Type)), ("location", s.Location), ("status", Word(c, s.Status)), ("statusCode", s.Status),
                ("created", ReportContext.LocalDate(s.CreatedAt)), ("students", s.Students), ("teachers", s.Teachers), .. Counts(bySchool[s.Id].ToList()), ("rate", Shown(s.Id)?.SubmissionRate)])).ToList(),
            Facts =
            [
                new("schools", c.T("المدارس", "Schools"), schools.Count), new("approved", Word(c, "Approved"), schools.Count(s => s.Status == "Approved")),
                new("students", c.T("الطلبة الملتحقون", "Enrolled students"), schools.Sum(s => s.Students)), new("teachers", c.T("المعلمون النشطون", "Active teachers"), schools.Sum(s => s.Teachers)),
                .. CountFacts(c, work)
            ],
            Charts =
            [
                .. Chart("size", "bar", c.T($"الطلبة والمعلمون (أكبر {InChart} مدرسة)", $"Students and teachers (largest {InChart} schools)"), c.T("المدرسة", "School"), c.T("العدد", "Number"), "", largest.Select(s => s.Name).ToList(),
                    new ReportSeries(c.T("الطلبة", "Students"), largest.Select(s => (decimal?)s.Students).ToList()), new ReportSeries(c.T("المعلمون", "Teachers"), largest.Select(s => (decimal?)s.Teachers).ToList())),
                .. Chart("rate", "bar", c.T($"نسبة التسليم (أعلى {InChart} مدرسة)", $"Submission rate (highest {InChart} schools)"), c.T("المدرسة", "School"), c.T("نسبة التسليم", "Submission rate"), "%", rated.Select(s => s.Name).ToList(),
                    new ReportSeries(c.T("نسبة التسليم", "Submission rate"), rated.Select(s => Shown(s.Id)!.SubmissionRate).ToList()))
            ],
            Notes =
            [
                c.T("عدد الطلبة والمعلمين والحالة كما هي الآن. النشاط ونسبة التسليم للفترة المختارة. قد يُحسب شخص مرتين في المجموع إذا كان في مدرستين.",
                    "Students, teachers and status are as of now. Activity and the submission rate are for the chosen period. A person who belongs to two schools counts in both, also in the totals."),
                c.T("نسبة التسليم تخص الواجبات المنشورة في الفترة والتي انتهى موعد تسليمها فقط، ومن كان في الشعبة عند نشرها، وهي النسبة نفسها في تقارير المدرسة.",
                    "The submission rate covers only assignments published in the period whose deadline has passed, and the students who were in the class when they were published. It is the same rate as in the school's own reports."),
                .. hidden == 0 ? Array.Empty<string>() : [c.T($"نسبة التسليم مخفية في {hidden} من المدارس لأن الواجبات المطلوبة تخص أقل من {SmallGroupPrivacy.MinimumStudents} طلبة.", $"The submission rate is hidden for {hidden} school(s), because fewer than {SmallGroupPrivacy.MinimumStudents} students had assignments due.")],
                CountNote(c), PeriodNote(c)
            ]
        };
    }
}
