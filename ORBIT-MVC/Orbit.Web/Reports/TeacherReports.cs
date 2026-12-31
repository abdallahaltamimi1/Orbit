using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Reports;

// The two reports only a teacher has. The assignments and engagement reports of a teacher are the school's own reports, run with the teacher's
// classes and subjects (ReportContext.Teacher), so both roles get their figures from the same calculation.

/// <summary>Each class and subject of the teacher: students, assignments, submission and released evaluations.</summary>
public sealed class MyClassesReport(OrbitIdentityContext db, ParticipationMetrics metrics) : ParticipationBase(db, metrics, "my-classes", ("شعبي وموادي", "My classes"),
    ("الطلبة والواجبات والتسليم والتقييم في كل شعبة ومادة تدرّسها.", "Students, assignments, submission and evaluation in each class and subject you teach."),
    ReportFilterType.Search, ReportFilterType.Year, ReportFilterType.DateRange, ReportFilterType.Grade, ReportFilterType.Section, ReportFilterType.Subject)
{
    public override ReportAudience Audience => ReportAudience.Teacher;

    private sealed record Given(Guid Id, Guid SectionId, Guid SubjectId);

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        if (c.Year is not { } year || c.Teacher is not { } teacher) return Nothing;
        var engagement = await EngagementAsync(c, year, ct);
        var taught = c.Taught.OrderBy(t => t.Level ?? int.MaxValue).ThenBy(t => t.Grade).ThenBy(t => t.Section).ThenBy(t => t.Subject).ToList();
        var (from, before) = (c.FromUtc, c.BeforeUtc);
        // Counted from the assignments themselves, so one that was given to a class without students is not forgotten.
        var given = (await Db.Database.SqlQuery<Given>($"""
            SELECT a.Id, target.SectionId, a.SubjectId FROM dbo.EducationalAssignments a JOIN dbo.AssignmentSections target ON target.AssignmentId = a.Id
            WHERE a.SchoolId = {c.SchoolId} AND a.AcademicYearId = {year.Id} AND a.Status IN ('Published','Closed') AND a.PublishedAt >= {from} AND a.PublishedAt < {before}
            """).ToListAsync(ct)).Where(g => taught.Any(t => t.SectionId == g.SectionId && t.SubjectId == g.SubjectId)).ToList();
        var work = Metrics.Opportunities(c.SchoolId, c.Now, teacher.UserId).Where(o => o.AcademicYearId == year.Id && o.PublishedAt >= from && o.PublishedAt < before);
        if (c.Query.Grade is { } grade) work = work.Where(o => o.GradeId == grade);
        if (c.Query.Section is { } section) work = work.Where(o => o.SectionId == section);
        if (c.Query.Subject is { } subject) work = work.Where(o => o.SubjectId == subject);
        var counts = await ParticipationMetrics.CountAsync(work, o => new { o.SectionId, o.SubjectId }, ct);
        var results = await ParticipationMetrics.ResultsAsync(work, o => new { o.SectionId, o.SubjectId }, ct);
        var total = (await ParticipationMetrics.ResultsAsync(work, _ => 1, ct)).GetValueOrDefault(1) ?? ParticipationMetrics.Results.None;
        var rows = taught.Select(t => (Class: t, Name: ClassName(t.Grade, t.Section, c), Students: engagement.Rows.Count(r => r.Class.SectionId == t.SectionId),
            Assignments: given.Count(g => g.SectionId == t.SectionId && g.SubjectId == t.SubjectId),
            Work: counts.GetValueOrDefault(new { t.SectionId, t.SubjectId }) ?? ParticipationMetrics.Compliance.None,
            Results: results.GetValueOrDefault(new { t.SectionId, t.SubjectId }) ?? ParticipationMetrics.Results.None)).ToList();
        var names = rows.Select(r => $"{r.Name} · {r.Class.Subject}").ToList();
        var summed = ParticipationMetrics.Compliance.Sum(rows.Select(r => r.Work));
        return new ReportData
        {
            Measure = "rate",
            Columns =
            [
                new("class", c.T("الشعبة", "Class"), SortBy: "classOrder"), new("subject", c.T("المادة", "Subject")), new("students", c.T("الطلبة", "Students"), ReportValueKind.Number),
                new("assignments", c.T("الواجبات", "Assignments"), ReportValueKind.Number), .. WorkColumns(c), .. ResultColumns(c)
            ],
            Rows = rows.Select(r => Row(null, [("class", r.Name), ("classOrder", ClassOrder(r.Class.Level, r.Class.Grade, r.Class.Section)), ("subject", r.Class.Subject), ("students", r.Students),
                ("assignments", r.Assignments), .. WorkValues(r.Work), .. ResultValues(r.Results)])).ToList(),
            Facts =
            [
                new("classes", c.T("الشعب", "Classes"), taught.Select(t => t.SectionId).Distinct().Count()), new("subjects", c.T("المواد", "Subjects"), taught.Select(t => t.SubjectId).Distinct().Count()),
                new("students", c.T("الطلبة", "Students"), engagement.Students), new("assignments", c.T("الواجبات", "Assignments"), given.Select(g => g.Id).Distinct().Count()),
                .. RequiredFacts(c, summed), .. WorkFacts(c, summed), .. ResultFacts(c, total)
            ],
            Charts =
            [
                .. Chart("rates", "bar", c.T("نسبة التسليم حسب الشعبة والمادة", "Submission rate by class and subject"), c.T("الشعبة والمادة", "Class and subject"), c.T("نسبة التسليم", "Submission rate"), "%",
                    names, new ReportSeries(c.T("نسبة التسليم", "Submission rate"), rows.Select(r => r.Work.SubmissionRate).ToList())),
                .. SubmissionChart(c, summed),
                .. Chart("results", "bar", c.T("متوسط التقييم حسب الشعبة والمادة", "Average evaluation by class and subject"), c.T("الشعبة والمادة", "Class and subject"), c.T("متوسط التقييم", "Average evaluation"), "%",
                    names, new ReportSeries(c.T("متوسط التقييم", "Average evaluation"), rows.Select(r => r.Results.Average).ToList()))
            ],
            Notes = [ExpectedNote(c), ResultNote(c), c.T("عدد الطلبة يشمل من غادر الشعبة خلال السنة. الواجب المعطى لأكثر من شعبة محسوب في كل شعبة، ومرة واحدة في المجموع.",
                "The number of students includes those who left the class during the year. An assignment given to several classes counts in each class, and once in the total.")]
        };
    }
}

/// <summary>One student in the classes and subjects of this teacher: every assignment, the activity by week and the released evaluations.</summary>
public sealed class StudentReport(OrbitIdentityContext db, ParticipationMetrics metrics) : ParticipationBase(db, metrics, ReportKey, ("تقرير طالب", "Individual student"),
    ("واجبات طالب واحد وتسليمه ومشاركته وتقييماته المنشورة في موادك.", "One student's assignments, submissions, engagement and released evaluations in your subjects."),
    ReportFilterType.Search, ReportFilterType.Year, ReportFilterType.DateRange, ReportFilterType.Grade, ReportFilterType.Section, ReportFilterType.Subject, ReportFilterType.Student)
{
    public const string ReportKey = "student";
    public override ReportAudience Audience => ReportAudience.Teacher;

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        if (c.Year is not { } year || c.Teacher is not { } teacher) return Nothing;
        if (c.Query.Student is not { } student) return new ReportData { Columns = Columns(c), Rows = [], Notes = [c.T("اختر طالبًا لعرض تقريره.", "Choose a student to see the report.")] };
        var engagement = await EngagementAsync(c, year, ct);
        var (from, before) = (c.FromUtc, c.BeforeUtc);
        var work = Metrics.Opportunities(c.SchoolId, c.Now, teacher.UserId).Where(o => o.AcademicYearId == year.Id && o.PublishedAt >= from && o.PublishedAt < before);
        if (c.Query.Grade is { } grade) work = work.Where(o => o.GradeId == grade);
        if (c.Query.Section is { } section) work = work.Where(o => o.SectionId == section);
        if (c.Query.Subject is { } subject) work = work.Where(o => o.SubjectId == subject);
        var own = await work.Where(o => o.StudentId == student).OrderByDescending(o => o.PublishedAt).ToListAsync(ct);
        var (assignments, sections) = (own.Select(o => o.AssignmentId).ToList(), own.Select(o => o.SectionId).Distinct().ToList());
        var titles = await Db.Set<EducationalAssignment>().AsNoTracking().Where(a => assignments.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Title, ct);
        // The class is compared on the same assignments, so a student who joined late is not measured against work given before.
        var ownClass = await ParticipationMetrics.CountAsync(work.Where(o => assignments.Contains(o.AssignmentId) && sections.Contains(o.SectionId)), o => o.SubjectId, ct);
        var classWork = ParticipationMetrics.Compliance.Sum(ownClass.Values);
        var mine = await ParticipationMetrics.CountAsync(work.Where(o => o.StudentId == student), o => o.SubjectId, ct);
        var results = (await ParticipationMetrics.ResultsAsync(work.Where(o => o.StudentId == student), _ => 1, ct)).GetValueOrDefault(1) ?? ParticipationMetrics.Results.None;
        var subjects = c.Teacher.Classes.Where(t => mine.ContainsKey(t.SubjectId)).GroupBy(t => t.SubjectId).Select(g => (Id: g.Key, Name: g.First().Subject)).OrderBy(s => s.Name).ToList();
        var classes = c.Teacher.Classes.GroupBy(t => t.SectionId).ToDictionary(g => g.Key, g => ClassName(g.First().Grade, g.First().Section, c));
        var names = c.Teacher.Classes.GroupBy(t => t.SubjectId).ToDictionary(g => g.Key, g => g.First().Subject);
        var weeks = engagement.Activities.ToLookup(a => WeekStart(ReportContext.LocalDate(a.At)));
        var evaluated = own.Where(o => o.Percentage is not null).Reverse().ToList();
        var place = engagement.Rows.OrderBy(r => r.Class.Start).Select(r => r.Class).ToList();
        var (submissions, comments) = (engagement.Rows.Sum(r => r.Submissions), engagement.Rows.Sum(r => r.Comments));
        static decimal? Rounded(decimal? value) => value is { } number ? Math.Round(number, 1, MidpointRounding.AwayFromZero) : null;
        return new ReportData
        {
            Columns = Columns(c),
            Rows = own.Select(o => Row(null, ("title", titles.GetValueOrDefault(o.AssignmentId)), ("subject", names.GetValueOrDefault(o.SubjectId)), ("class", classes.GetValueOrDefault(o.SectionId)),
                ("published", ReportContext.LocalDate(o.PublishedAt)), ("due", ReportContext.LocalDate(o.DueAt)), ("submitted", o.SubmittedAt is { } at ? ReportContext.LocalDate(at) : null),
                ("status", Label(c, AssignmentState(o))), ("statusCode", AssignmentState(o)), ("result", Rounded(o.Percentage)))).ToList(),
            Facts = place.Count == 0 ? [] :
            [
                new("student", c.T("الطالب", "Student"), place[^1].Name, ReportValueKind.Person), new("class", c.T("الشعبة", "Class"), string.Join(c.T("، ", ", "), place.Select(p => ClassName(p.Grade, p.Section, c)).Distinct()), ReportValueKind.Text),
                new("enrollment", c.T("الحالة", "Status"), Label(c, place[^1].Status), ReportValueKind.Status), .. WorkFacts(c, engagement.Work),
                new("classRate", c.T("نسبة التسليم في الشعبة", "Submission rate of the class"), classWork.SubmissionRate, ReportValueKind.Percent, c.T("للواجبات نفسها", "for the same assignments")),
                new("submissions", c.T("كل التسليمات بحسب يوم التسليم", "All submissions by day submitted"), submissions), new("comments", c.T("التعليقات", "Comments"), comments), .. ResultFacts(c, results)
            ],
            Charts =
            [
                .. Chart("compare", "bar", c.T("نسبة التسليم مقارنة بالشعبة", "Submission rate compared with the class"), c.T("المادة", "Subject"), c.T("نسبة التسليم", "Submission rate"), "%", subjects.Select(s => s.Name).ToList(),
                    new ReportSeries(c.T("الطالب", "Student"), subjects.Select(s => mine[s.Id].SubmissionRate).ToList()), new ReportSeries(c.T("الشعبة", "Class"), subjects.Select(s => ownClass.GetValueOrDefault(s.Id)?.SubmissionRate).ToList())),
                .. Chart("results", "line", c.T("التقييمات المنشورة بترتيب نشر الواجب", "Released evaluations in the order the assignments were published"), c.T("الواجب", "Assignment"), c.T("التقييم", "Evaluation"), "%",
                    evaluated.Select(o => titles.GetValueOrDefault(o.AssignmentId) ?? "").ToList(), new ReportSeries(c.T("التقييم", "Evaluation"), evaluated.Select(o => Rounded(o.Percentage)).ToList())),
                .. ActivityChart(c, Weeks(weeks.Select(w => w.Key).ToList()).Select(w => (w, weeks[w].Count(a => a.Kind == "Submission"), weeks[w].Count(a => a.Kind == "Comment"))).ToList())
            ],
            Notes = [ExpectedNote(c), ResultNote(c), c.T("التسليمات والتعليقات في الرسم الأسبوعي بحسب يوم حدوثها. الأسبوع يبدأ يوم الأحد.", "The weekly chart counts submissions and comments by the day they were made. Weeks start on Sunday."),
                c.T("هذا التقرير لا يحتوي على استخدام المساعد الذكي أو محادثاته أو أخطاء الطالب فيه. هذه البيانات خاصة بالطالب.", "This report holds nothing about the AI tutor: not its use, its conversations or the student's mistakes there. That is private to the student.")]
        };
    }

    private static ReportColumn[] Columns(ReportContext c) =>
    [
        new("title", c.T("الواجب", "Assignment")), new("subject", c.T("المادة", "Subject")), new("class", c.T("الشعبة", "Class")), new("published", c.T("تاريخ النشر", "Published on"), ReportValueKind.Date),
        new("due", c.T("موعد التسليم", "Due on"), ReportValueKind.Date), new("submitted", c.T("تاريخ التسليم", "Submitted on"), ReportValueKind.Date), new("status", c.T("الحالة", "Status"), ReportValueKind.Status),
        new("result", c.T("التقييم المنشور", "Released evaluation"), ReportValueKind.Percent)
    ];
}
