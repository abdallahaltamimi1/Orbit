using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Reports;

/// <summary>Published assignments with how many of the expected students submitted.</summary>
public sealed class AssignmentsReport(OrbitIdentityContext db, ParticipationMetrics metrics) : SchoolReport(db, "assignments", ("الواجبات", "Assignments"),
    ("الواجبات المنشورة ونسبة التسليم والمتأخر منها.", "Published assignments with their submission rate and late submissions."),
    ReportFilterType.Search, ReportFilterType.Year, ReportFilterType.DateRange, ReportFilterType.Grade, ReportFilterType.Section, ReportFilterType.Subject, ReportFilterType.Teacher, ReportFilterType.Status)
{
    public override ReportAudience Audience => ReportAudience.School | ReportAudience.Teacher;

    private sealed record Assignment(Guid Id, Guid ChannelId, Guid CreatedById, string Title, Guid SubjectId, string Subject, Guid? TeacherId, string Teacher, string Status, DateTimeOffset PublishedAt, DateTimeOffset DueAt, int Evaluated);

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        if (c.Year is not { } year) return NoYear;
        var all = await Db.Database.SqlQuery<Assignment>($"""
            SELECT a.Id, a.ChannelId, a.CreatedById, a.Title, a.SubjectId, COALESCE(CASE WHEN {c.Arabic} = 1 THEN NULLIF(subject.NameAr, N'') ELSE NULLIF(subject.NameEn, N'') END, subject.Name) AS Subject,
                   roster.Id AS TeacherId, COALESCE(teacher.FullName, account.DisplayName) AS Teacher, a.Status, a.PublishedAt, a.DueAt,
                   (SELECT COUNT(*) FROM dbo.AssignmentSubmissions s JOIN dbo.AssignmentEvaluations e ON e.SubmissionId = s.Id
                    WHERE s.AssignmentId = a.Id AND e.ReleasedAt IS NOT NULL) AS Evaluated
            FROM dbo.EducationalAssignments a
            JOIN dbo.SchoolSubjects subject ON subject.Id = a.SubjectId AND subject.SchoolId = a.SchoolId
            JOIN dbo.AspNetUsers account ON account.Id = a.CreatedById
            LEFT JOIN dbo.Teachers teacher ON teacher.UserId = a.CreatedById
            LEFT JOIN dbo.SchoolTeachers roster ON roster.TeacherId = teacher.Id AND roster.SchoolId = a.SchoolId
            WHERE a.SchoolId = {c.SchoolId} AND a.AcademicYearId = {year.Id} AND a.Status IN ('Published','Closed')
            """).ToListAsync(ct);
        var (q, teacher) = (c.Query, c.Teacher);
        // An assignment can go to several classes; with a class filter only that class is counted, and assignments of other classes are left out.
        var targets = await Db.Database.SqlQuery<Target>($"""
            SELECT target.AssignmentId, target.SectionId, a.SubjectId, s.GradeId, CONCAT(g.Name, N' ', s.Name) AS Class
            FROM dbo.AssignmentSections target
            JOIN dbo.EducationalAssignments a ON a.Id = target.AssignmentId AND a.SchoolId = {c.SchoolId} AND a.AcademicYearId = {year.Id}
            JOIN dbo.Sections s ON s.Id = target.SectionId AND s.SchoolId = a.SchoolId
            JOIN dbo.Grades g ON g.Id = s.GradeId AND g.SchoolId = s.SchoolId
            """).ToListAsync(ct);
        // For a teacher, the classes and assignments of other teachers' work do not exist from here on.
        if (teacher is not null)
        {
            targets = targets.Where(t => teacher.Teaches(t.SectionId, t.SubjectId)).ToList();
            var own = targets.Select(t => t.AssignmentId).ToHashSet();
            all = all.Where(a => own.Contains(a.Id)).ToList();
        }
        var classes = targets.Where(t => (q.Grade is null || t.GradeId == q.Grade) && (q.Section is null || t.SectionId == q.Section)).ToLookup(t => t.AssignmentId);
        var opportunities = metrics.Opportunities(c.SchoolId, c.Now, teacher?.UserId).Where(r => r.AcademicYearId == year.Id);
        if (q.Grade is { } grade) opportunities = opportunities.Where(r => r.GradeId == grade);
        if (q.Section is { } section) opportunities = opportunities.Where(r => r.SectionId == section);
        var counts = await ParticipationMetrics.CountAsync(opportunities, r => r.AssignmentId, ct);
        var results = teacher is null ? [] : await ParticipationMetrics.ResultsAsync(opportunities, r => r.AssignmentId, ct);
        ParticipationMetrics.Results Result(Assignment a) => results.GetValueOrDefault(a.Id) ?? ParticipationMetrics.Results.None;
        var rows = all.Where(a => classes[a.Id].Any() && (q.Subject is null || a.SubjectId == q.Subject) && (q.Teacher is null || a.TeacherId == q.Teacher) &&
                (q.Status is null || a.Status == q.Status) && c.InRange(ReportContext.LocalDate(a.PublishedAt)))
            .OrderByDescending(a => a.PublishedAt).Select(a => (Assignment: a, Work: counts.GetValueOrDefault(a.Id) ?? ParticipationMetrics.Compliance.None)).ToList();
        var shown = rows.Select(r => r.Assignment.Id).ToHashSet();
        var allResults = teacher is null ? ParticipationMetrics.Results.None : (await ParticipationMetrics.ResultsAsync(opportunities.Where(r => shown.Contains(r.AssignmentId)), _ => 1, ct)).GetValueOrDefault(1) ?? ParticipationMetrics.Results.None;
        // The newest ones, oldest first, so that the chart stays readable.
        var latest = rows.Take(LatestInChart).Reverse().ToList();
        var bySubject = rows.GroupBy(r => r.Assignment.Subject).OrderBy(g => g.Key).ToList();
        var total = ParticipationMetrics.Compliance.Sum(rows.Select(r => r.Work));
        // One assignment is either due or not, so the numbers of the other kind do not exist: empty, not zero.
        (string Key, object? Value)[] Work(Assignment a, ParticipationMetrics.Compliance w) =>
            [.. WorkValues(w).Select(v => (v.Key is "pending" or "early") == (a.DueAt < c.Now) ? (v.Key, null) : v)];
        return new ReportData
        {
            Recorded = all.Count > 0,
            Statuses = Options(c, "Published", "Closed"),
            Measure = "rate",
            Columns =
            [
                new("title", c.T("الواجب", "Assignment")), new("subject", c.T("المادة", "Subject")), new("teacher", c.T("المعلم", "Teacher"), ReportValueKind.Person),
                new("classes", c.T("الشعب", "Classes")), new("published", c.T("تاريخ النشر", "Published on"), ReportValueKind.Date), new("due", c.T("موعد التسليم", "Due on"), ReportValueKind.Date),
                .. WorkColumns(c),
                .. teacher is null ? [new ReportColumn("evaluated", c.T("تقييمات منشورة", "Released evaluations"), ReportValueKind.Number)] : ResultColumns(c), new("status", c.T("الحالة", "Status"), ReportValueKind.Status)
            ],
            Rows = rows.Select(r => Row(Url(c, r.Assignment), [("title", r.Assignment.Title), ("subject", r.Assignment.Subject), ("teacher", r.Assignment.Teacher),
                ("classes", string.Join(c.T("، ", ", "), classes[r.Assignment.Id].Select(t => t.Class).Order())), ("published", ReportContext.LocalDate(r.Assignment.PublishedAt)),
                ("due", ReportContext.LocalDate(r.Assignment.DueAt)), .. Work(r.Assignment, r.Work),
                .. teacher is null ? [("evaluated", r.Assignment.Evaluated)] : ResultValues(Result(r.Assignment)), ("status", Label(c, r.Assignment.Status)), ("statusCode", r.Assignment.Status)])).ToList(),
            Facts =
            [
                new("assignments", c.T("الواجبات", "Assignments"), rows.Count), new("expected", c.T("تسليمات مطلوبة", "Expected submissions"), total.Expected),
                new("submitted", c.T("تسليمات مستلمة", "Received submissions"), total.Submitted),
                new("missing", c.T("تسليمات ناقصة", "Missing submissions"), total.Expected - total.Submitted), new("late", c.T("تسليمات متأخرة", "Late submissions"), total.Late), .. WorkFacts(c, total),
                .. teacher is null ? [] : ResultFacts(c, allResults)
            ],
            Charts = [.. Chart("state", "stacked", c.T("حالة التسليم حسب المادة", "Submission status by subject"), c.T("المادة", "Subject"), c.T("تسليمات انتهى موعدها", "Submissions past their deadline"), "",
                bySubject.Select(g => g.Key).ToList(), States(c, bySubject.Select(g => ParticipationMetrics.Compliance.Sum(g.Select(r => r.Work))).ToList())),
                .. Chart("by-subject", "bar", c.T("نسبة التسليم حسب المادة", "Submission rate by subject"), c.T("المادة", "Subject"), c.T("نسبة التسليم", "Submission rate"), "%",
                bySubject.Select(g => g.Key).ToList(), new ReportSeries(c.T("نسبة التسليم", "Submission rate"), bySubject.Select(g => ParticipationMetrics.Compliance.Sum(g.Select(r => r.Work)).SubmissionRate).ToList())),
                .. SubmissionChart(c, total),
                .. teacher is null ? [] : Chart("by-assignment", "bar", c.T($"أداء آخر {LatestInChart} واجبًا", $"Performance of the latest {LatestInChart} assignments"), c.T("الواجب", "Assignment"), c.T("النسبة", "Rate"), "%",
                    latest.Select(r => r.Assignment.Title).ToList(), new ReportSeries(c.T("نسبة التسليم", "Submission rate"), latest.Select(r => r.Work.SubmissionRate).ToList()),
                    new ReportSeries(c.T("متوسط التقييم", "Average evaluation"), latest.Select(r => Result(r.Assignment).Average).ToList()))],
            Notes = [ExpectedNote(c), teacher is not null ? ResultNote(c) : c.T("عدد التقييمات المنشورة يشمل كل شعب الواجب. لا تعرض هذه الصفحة علامات.", "Released evaluations cover all classes of the assignment. This report shows no marks.")]
        };
    }

    /// <summary>A manager reads the channel of the assignment. Only the teacher who made it is sure to have its page.</summary>
    private static string? Url(ReportContext c, Assignment a) => c.Teacher is null ? $"/channel-workspace/{a.ChannelId}" : a.CreatedById == c.Teacher.UserId ? $"/school-channels/{a.ChannelId}/assignments/{a.Id}" : null;

    private sealed record Target(Guid AssignmentId, Guid SectionId, Guid SubjectId, Guid GradeId, string Class);
    private static ReportSeries[] States(ReportContext c, List<ParticipationMetrics.Compliance> work) =>
    [
        new(c.T("في الموعد", "On time"), work.Select(w => (decimal?)(w.Submitted - w.Late)).ToList()), new(c.T("متأخر", "Late"), work.Select(w => (decimal?)w.Late).ToList()),
        new(c.T("ناقص", "Missing"), work.Select(w => (decimal?)(w.Expected - w.Submitted)).ToList())
    ];
    private const int LatestInChart = 15;
    private static ReportData NoYear => new() { Columns = [], Rows = [], Recorded = false };
}

/// <summary>Lessons teachers shared with the school's channels: lesson plans and lesson posts.</summary>
public sealed class SharedLessonsReport(OrbitIdentityContext db) : SchoolReport(db, "shared-lessons", ("الدروس المشتركة", "Shared lessons"),
    ("الخطط والدروس التي شاركها المعلمون في قنوات المدرسة.", "Lesson plans and lessons that teachers shared in the school's channels."),
    ReportFilterType.Search, ReportFilterType.Year, ReportFilterType.DateRange, ReportFilterType.Grade, ReportFilterType.Section, ReportFilterType.Subject, ReportFilterType.Teacher, ReportFilterType.Status)
{
    private sealed record Lesson(string Source, string Title, Guid UserId, Guid? TeacherId, string Teacher, Guid ChannelId, string Channel, string Subject, DateTimeOffset SharedAt, DateTimeOffset? StoppedAt);

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        var (q, year) = (c.Query, c.Year?.Id ?? Guid.Empty);
        var all = await Db.Database.SqlQuery<Lesson>($"""
            SELECT item.Source, item.Title, item.UserId, roster.Id AS TeacherId, COALESCE(teacher.FullName, account.DisplayName) AS Teacher, channel.Id AS ChannelId,
                   CASE WHEN {c.Arabic} = 1 THEN COALESCE(NULLIF(channel.NameAr, N''), channel.NameEn) ELSE channel.NameEn END AS Channel,
                   COALESCE(CASE WHEN {c.Arabic} = 1 THEN NULLIF(subject.NameAr, N'') ELSE NULLIF(subject.NameEn, N'') END, subject.Name) AS Subject, item.SharedAt, item.StoppedAt
            FROM (
                SELECT 'Plan' AS Source, lesson.Title, share.SharedById AS UserId, share.ChannelId, share.SharedAt, share.RevokedAt AS StoppedAt
                FROM dbo.LessonPlanShares share JOIN dbo.LessonPlans lesson ON lesson.Id = share.LessonPlanId AND lesson.DeletedAt IS NULL
                UNION ALL
                SELECT 'Post', post.Title, post.AuthorId, post.ChannelId, post.CreatedAt, NULL
                FROM dbo.ChannelPosts post WHERE post.Kind = 'Lesson' AND post.DeletedAt IS NULL AND post.IsHidden = 0
            ) item
            JOIN dbo.Channels channel ON channel.Id = item.ChannelId AND channel.Kind = 'School' AND channel.SchoolId = {c.SchoolId} AND channel.AcademicYearId = {year}
            JOIN dbo.SchoolSubjects subject ON subject.Id = channel.SubjectId AND subject.SchoolId = channel.SchoolId
            JOIN dbo.AspNetUsers account ON account.Id = item.UserId
            LEFT JOIN dbo.Teachers teacher ON teacher.UserId = item.UserId
            LEFT JOIN dbo.SchoolTeachers roster ON roster.TeacherId = teacher.Id AND roster.SchoolId = channel.SchoolId
            WHERE ({q.Subject} IS NULL OR channel.SubjectId = {q.Subject})
              AND (({q.Grade} IS NULL AND {q.Section} IS NULL) OR EXISTS (
                  SELECT 1 FROM dbo.ChannelSections target JOIN dbo.Sections s ON s.Id = target.SectionId AND s.SchoolId = target.SchoolId
                  WHERE target.ChannelId = channel.Id AND ({q.Grade} IS NULL OR s.GradeId = {q.Grade}) AND ({q.Section} IS NULL OR s.Id = {q.Section})))
            """).ToListAsync(ct);
        string State(Lesson lesson) => lesson.StoppedAt is null ? "Shared" : "Stopped";
        var rows = all.Where(l => (q.Teacher is null || l.TeacherId == q.Teacher) && (q.Status is null || State(l) == q.Status) && c.InRange(ReportContext.LocalDate(l.SharedAt)))
            .OrderByDescending(l => l.SharedAt).ToList();
        var bySubject = rows.GroupBy(l => l.Subject).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).ToList();
        return new ReportData
        {
            // With a subject or class filter an empty list may only mean "none here", so it is reported as empty, not as never recorded.
            Recorded = all.Count > 0 || Narrowed(c),
            Statuses = Options(c, "Shared", "Stopped"),
            Columns =
            [
                new("title", c.T("الدرس", "Lesson")), new("source", c.T("النوع", "Type")), new("teacher", c.T("المعلم", "Teacher"), ReportValueKind.Person),
                new("subject", c.T("المادة", "Subject")), new("channel", c.T("القناة", "Channel")), new("shared", c.T("تاريخ المشاركة", "Shared on"), ReportValueKind.Date),
                new("status", c.T("الحالة", "Status"), ReportValueKind.Status)
            ],
            Rows = rows.Select(l => Row($"/channel-workspace/{l.ChannelId}", ("title", l.Title), ("source", l.Source == "Plan" ? c.T("خطة درس", "Lesson plan") : c.T("درس في القناة", "Channel lesson")),
                ("teacher", l.Teacher), ("subject", l.Subject), ("channel", l.Channel), ("shared", ReportContext.LocalDate(l.SharedAt)), ("status", Label(c, State(l))), ("statusCode", State(l)))).ToList(),
            Facts =
            [
                new("lessons", c.T("الدروس", "Lessons"), rows.Count), new("plans", c.T("خطط دروس", "Lesson plans"), rows.Count(l => l.Source == "Plan")),
                new("posts", c.T("دروس في القنوات", "Channel lessons"), rows.Count(l => l.Source == "Post")), new("teachers", c.T("معلمون شاركوا", "Teachers who shared"), rows.Select(l => l.UserId).Distinct().Count())
            ],
            Charts = [.. Chart("by-subject", "bar", c.T("الدروس حسب المادة", "Lessons by subject"), c.T("المادة", "Subject"), c.T("الدروس", "Lessons"), c.T("درس", "lessons"),
                bySubject.Select(g => g.Key).ToList(), new ReportSeries(c.T("الدروس", "Lessons"), bySubject.Select(g => (decimal?)g.Count()).ToList()))],
            Notes = [c.T("تظهر الدروس المشتركة في قنوات المدرسة فقط. مسودات المعلمين ودروسهم الخاصة لا تظهر. الدرس المشترك في قناتين يُحسب مرة في كل قناة.",
                "Only lessons shared in the school's channels appear. Teachers' drafts and private lessons do not. A lesson shared in two channels is counted once in each.")]
        };
    }
}

/// <summary>The shared part of the three engagement reports. All their figures about submissions and activity come from <see cref="ParticipationMetrics"/>.</summary>
public abstract class ParticipationBase(OrbitIdentityContext db, ParticipationMetrics metrics, string key, (string Ar, string En) title, (string Ar, string En) description, params ReportFilterType[] filters)
    : SchoolReport(db, key, title, description, filters)
{
    protected ParticipationMetrics Metrics => metrics;

    /// <summary>That a student opened an AI tutor lesson, and when. Only for <see cref="SmallGroupPrivacy"/>: it never becomes a row or a figure about one student.</summary>
    protected sealed record TutorUse(Enrollment Student, DateTimeOffset At);
    private sealed record Opened(Guid StudentId, DateTimeOffset At);

    protected Task<ParticipationMetrics.Engagement> EngagementAsync(ReportContext c, ReportYear year, CancellationToken ct) =>
        metrics.EngagementAsync(new(c.SchoolId, year.Id, c.Now, c.FromUtc, c.BeforeUtc, c.Query.Grade, c.Query.Section, c.Query.Subject, c.Teacher, c.Query.Student), ct);

    /// <summary>The same three figures, by the same rule, at the top of each of the three reports.</summary>
    protected static ReportFact[] ActivityFacts(ReportContext c, ParticipationMetrics.Engagement e) =>
    [
        new("students", c.T("الطلبة", "Students"), e.Students), new("active", c.T("الطلبة النشطون", "Active students"), e.ActiveStudents),
        new("activeRate", c.T("نسبة الطلبة النشطين", "Active student rate"), Percent(e.ActiveStudents, e.Students), ReportValueKind.Percent, c.T($"{e.ActiveStudents} من {e.Students}", $"{e.ActiveStudents} of {e.Students}")),
        new("comments", c.T("التعليقات", "Comments"), e.Rows.Sum(r => r.Comments))
    ];

    protected async Task<List<Enrollment>> CountedStudentsAsync(ReportContext c, ReportYear year, CancellationToken ct) => (await EnrollmentsAsync(c, year.Id, ct)).Where(s => s.Counts).ToList();

    /// <summary>All AI tutor lessons of the school's students in the year. They carry no academic year, so the year's own dates limit them.</summary>
    protected async Task<List<TutorUse>> TutorUseAsync(ReportContext c, ReportYear year, IEnumerable<Enrollment> enrolled, CancellationToken ct)
    {
        var students = enrolled.GroupBy(s => s.StudentId).ToDictionary(g => g.Key, g => g.First());
        var (start, end) = (year.FromUtc, year.BeforeUtc);
        var opened = await Db.Database.SqlQuery<Opened>($"""
            SELECT student.Id AS StudentId, lesson.CreatedAt AS At
            FROM ai.LearningSessions lesson JOIN dbo.Students student ON student.UserId = lesson.StudentUserId
            WHERE lesson.SchoolId = {c.SchoolId} AND lesson.CreatedAt >= {start} AND lesson.CreatedAt < {end}
            """).ToListAsync(ct);
        return opened.Where(o => students.ContainsKey(o.StudentId)).Select(o => new TutorUse(students[o.StudentId], o.At)).ToList();
    }

    /// <summary>The number of tutor lessons of the school, one grade or one class, in steps of five; null when the group is too small to show.</summary>
    protected static int? TutorLessons(IReadOnlyCollection<TutorUse> all, Guid? grade, Guid? section) =>
        SmallGroupPrivacy.MayShow(all.Select(u => new GroupMember(u.Student.StudentId, u.Student.GradeId, u.Student.SectionId, true)).ToList(), grade, section)
            ? SmallGroupPrivacy.AtLeast(all.Count(u => (grade is null || u.Student.GradeId == grade) && (section is null || u.Student.SectionId == section))) : null;

    protected static string TutorColumn(ReportContext c) => c.T("دروس مع المساعد الذكي (على الأقل)", "AI tutor lessons (at least)");
    /// <summary>Not for teachers: the protection of small groups was checked for whole classes of a school, not for the classes of one teacher.</summary>
    protected static ReportColumn[] TutorColumns(ReportContext c) => c.Teacher is null ? [new("lessons", TutorColumn(c), ReportValueKind.Number)] : [];
    protected static string TutorNote(ReportContext c) => c.T(
        $"استخدام المساعد الذكي خاص بالطالب، لذلك لا يظهر لأي طالب باسمه. عدد الدروس للمجموعة فقط، بخطوات من خمسة، ويُخفى إذا استخدمه أقل من {SmallGroupPrivacy.MinimumStudents} طلبة أو أمكن استنتاج مجموعة صغيرة.",
        $"Use of the AI tutor is private, so it is never shown for a named student. The number of lessons is for the group only, in steps of five, and is hidden when fewer than {SmallGroupPrivacy.MinimumStudents} students used it or when a small group could be worked out.");

    protected static string ActivityNote(ReportContext c) => c.T(
        "الطالب النشط سلّم واجبًا أو كتب تعليقًا في قناة خلال الفترة، بحسب يوم التسليم أو التعليق. هذا يختلف عن نسبة التسليم، ولا يقيس التحصيل ولا الحضور. يُحسب الطالب في الشعبة التي كان فيها وقتها، ويشمل ذلك من غادر المدرسة بعدها.",
        "An active student submitted an assignment or wrote a channel comment in the period, by the day it was done. This is not the submission rate, and it does not measure achievement or attendance. A student counts in the class of that time, including students who left the school later.");

    /// <summary>Every week from the first to the last date, also the empty ones between them.</summary>
    protected static List<DateOnly> Weeks(IReadOnlyCollection<DateOnly> starts)
    {
        var weeks = new List<DateOnly>();
        if (starts.Count > 0)
            for (var week = starts.Min(); week <= starts.Max(); week = week.AddDays(7)) weeks.Add(week);
        return weeks;
    }

    /// <summary>The Sunday on or before the date: the school week in Jordan starts on Sunday.</summary>
    protected static DateOnly WeekStart(DateOnly date) => date.AddDays(-(int)date.DayOfWeek);

    protected static IEnumerable<ReportChart> ActivityChart(ReportContext c, IReadOnlyList<(DateOnly Week, int Submissions, int Comments)> weeks) =>
        Chart("activities", "stacked", c.T("المشاركات أسبوعيًا", "Activities per week"), c.T("الأسبوع", "Week"), c.T("المشاركات", "Activities"), "",
            weeks.Select(r => $"{r.Week:yyyy-MM-dd}").ToList(), new ReportSeries(c.T("تسليمات", "Submissions"), weeks.Select(r => (decimal?)r.Submissions).ToList()),
            new ReportSeries(c.T("تعليقات", "Comments"), weeks.Select(r => (decimal?)r.Comments).ToList()));

    /// <summary>The report of one student, for a teacher who may see it.</summary>
    protected static string StudentUrl(ReportContext c, Guid studentId) => $"/teacher/reports/{StudentReport.ReportKey}?school={c.SchoolId}&year={c.Year!.Id}&student={studentId}";

    protected static ReportData Nothing => new() { Columns = [], Rows = [], Recorded = false };
}

/// <summary>Submissions and activity of each student, with the students who left during the year.</summary>
public sealed class ParticipationReport(OrbitIdentityContext db, ParticipationMetrics metrics) : ParticipationBase(db, metrics, "participation", ("مشاركة الطلاب", "Student Engagement"),
    ("تسليم الواجبات والتعليقات لكل طالب.", "Submitted assignments and comments of each student."),
    ReportFilterType.Search, ReportFilterType.Year, ReportFilterType.DateRange, ReportFilterType.Grade, ReportFilterType.Section, ReportFilterType.Subject)
{
    public override ReportAudience Audience => ReportAudience.School | ReportAudience.Teacher;
    // A teacher has a report of one student. A manager chooses the student here, after the class.
    public override IReadOnlyList<ReportFilterType> Filters(ReportContext c) => c.Teacher is null ? [.. base.Filters(c), ReportFilterType.Student] : base.Filters(c);

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        if (c.Year is not { } year) return Nothing;
        var engagement = await EngagementAsync(c, year, ct);
        // A student who changed class is one row here, shown with the last class.
        var rows = engagement.Rows.GroupBy(r => r.Class.StudentId).Select(g => (Student: g.OrderBy(r => r.Class.Start).Last().Class, Work: ParticipationMetrics.Compliance.Sum(g.Select(r => r.Work)),
                Submissions: g.Sum(r => r.Submissions), Comments: g.Sum(r => r.Comments), Last: g.Max(r => r.LastSubmission)))
            .OrderByDescending(r => r.Work.SubmissionRate ?? -1).ThenByDescending(r => r.Submissions + r.Comments).ThenBy(r => r.Student.Name).ToList();
        // Equal, fixed groups, so the chart shows how submission is spread without naming anyone.
        (string Name, Func<decimal, bool> In)[] bands = [("0%", p => p == 0), ("1-49%", p => p > 0 && p < 50), ("50-79%", p => p >= 50 && p < 80), ("80-100%", p => p >= 80)];
        var rates = rows.Select(r => r.Work.SubmissionRate).OfType<decimal>().ToList();
        return new ReportData
        {
            Recorded = rows.Any(r => r.Work != ParticipationMetrics.Compliance.None || r.Submissions + r.Comments > 0) || Narrowed(c),
            Measure = "rate",
            Columns =
            [
                new("name", c.T("الطالب", "Student"), ReportValueKind.Person), new("class", c.T("الشعبة", "Class"), SortBy: "classOrder"), new("status", c.T("الحالة", "Status"), ReportValueKind.Status),
                .. WorkColumns(c), new("comments", c.T("تعليقات", "Comments"), ReportValueKind.Number), new("last", c.T("آخر تسليم", "Last submission"), ReportValueKind.Date)
            ],
            Rows = rows.Select(r => Row(c.Teacher is null ? $"/schools/{c.SchoolId}/academic-years/{year.Id}/roster/{r.Student.EnrollmentId}" : StudentUrl(c, r.Student.StudentId), [("name", r.Student.Name), ("class", ClassName(r.Student.Grade, r.Student.Section, c)),
                ("classOrder", ClassOrder(r.Student.Level, r.Student.Grade, r.Student.Section)), ("status", Label(c, r.Student.Status)), ("statusCode", r.Student.Status),
                .. WorkValues(r.Work), ("comments", r.Comments), ("last", r.Last is { } at ? ReportContext.LocalDate(at) : null)])).ToList(),
            Facts = [.. ActivityFacts(c, engagement), .. RequiredFacts(c, engagement.Work), .. WorkFacts(c, engagement.Work)],
            Charts = rates.Count == 0 ? [] : [.. Chart("spread", "bar", c.T("توزيع نسبة التسليم", "Spread of the submission rate"), c.T("نسبة التسليم", "Submission rate"), c.T("الطلبة", "Students"), c.T("طالب", "students"),
                bands.Select(b => b.Name).ToList(), new ReportSeries(c.T("الطلبة", "Students"), bands.Select(b => (decimal?)rates.Count(b.In)).ToList())), .. SubmissionChart(c, engagement.Work)],
            Notes = [ActivityNote(c), ExpectedNote(c)]
        };
    }
}

/// <summary>The same figures, added up per class.</summary>
public sealed class ClassEngagementReport(OrbitIdentityContext db, ParticipationMetrics metrics) : ParticipationBase(db, metrics, "class-engagement", ("مقارنة تفاعل الشعب", "Section Engagement Comparison"),
    ("مقارنة التسليم والنشاط بين الشعب.", "Submission and activity compared between classes."),
    ReportFilterType.Search, ReportFilterType.Year, ReportFilterType.DateRange, ReportFilterType.Grade, ReportFilterType.Subject)
{
    public override ReportAudience Audience => ReportAudience.School | ReportAudience.Teacher;

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        if (c.Year is not { } year) return Nothing;
        var engagement = await EngagementAsync(c, year, ct);
        // Tutor lessons have no school subject, and two periods that differ by a day would show that day. So they are shown for the whole year only.
        var tutor = c.Teacher is null && c.Query is { Subject: null, From: null, To: null } ? await TutorUseAsync(c, year, await CountedStudentsAsync(c, year, ct), ct) : [];
        // Students without a class have a row of their own, so the rows add up to the totals of the other two reports.
        var rows = engagement.Rows.GroupBy(r => (r.Class.SectionId, r.Class.Grade, r.Class.Section, r.Class.Level)).OrderBy(g => g.Key.Level ?? int.MaxValue).ThenBy(g => g.Key.Grade).ThenBy(g => g.Key.Section)
            .Select(g => (g.Key.SectionId, Name: ClassName(g.Key.Grade, g.Key.Section, c), Order: ClassOrder(g.Key.Level, g.Key.Grade, g.Key.Section), Students: g.Count(), Active: g.Count(r => r.Active),
                Work: ParticipationMetrics.Compliance.Sum(g.Select(r => r.Work)), Comments: g.Sum(r => r.Comments), Lessons: g.Key.SectionId is null ? null : TutorLessons(tutor, null, g.Key.SectionId))).ToList();
        var classes = rows.Where(r => r.SectionId is not null).ToList();
        return new ReportData
        {
            Recorded = rows.Any(r => r.Work != ParticipationMetrics.Compliance.None || r.Active > 0) || Narrowed(c),
            Measure = "rate",
            Columns =
            [
                new("class", c.T("الشعبة", "Class"), SortBy: "classOrder"), new("students", c.T("الطلبة", "Students"), ReportValueKind.Number), new("active", c.T("الطلبة النشطون", "Active students"), ReportValueKind.Number),
                new("activeRate", c.T("نسبة الطلبة النشطين", "Active student rate"), ReportValueKind.Percent, CountColumn: "active", TotalColumn: "students"),
                .. WorkColumns(c), new("comments", c.T("تعليقات", "Comments"), ReportValueKind.Number), .. TutorColumns(c)
            ],
            Rows = rows.Select(r => Row(null, [("class", r.Name), ("classOrder", r.Order), ("students", r.Students), ("active", r.Active), ("activeRate", Percent(r.Active, r.Students)),
                .. WorkValues(r.Work), ("comments", r.Comments), ("lessons", r.Lessons)])).ToList(),
            Facts = [new("classes", c.T("الشعب", "Classes"), classes.Count), .. ActivityFacts(c, engagement), .. RequiredFacts(c, engagement.Work), .. WorkFacts(c, engagement.Work)],
            Charts = [.. Chart("rates", "bar", c.T("مقارنة الشعب", "Comparison of the classes"), c.T("الشعبة", "Class"), c.T("النسبة", "Rate"), "%", classes.Select(r => r.Name).ToList(),
                new ReportSeries(c.T("نسبة التسليم", "Submission rate"), classes.Select(r => r.Work.SubmissionRate).ToList()),
                new ReportSeries(c.T("نسبة الطلبة النشطين", "Active student rate"), classes.Select(r => Percent(r.Active, r.Students)).ToList())), .. SubmissionChart(c, engagement.Work)],
            Notes = [ActivityNote(c), ExpectedNote(c), c.T("الطالب الذي غيّر شعبته محسوب في كل شعبة عن فترته فيها، ومرة واحدة في المجموع. النسبة الفارغة تعني أنه لا يوجد واجب انتهى موعده.", "A student who changed class counts in each class for the time spent there, and once in the total. An empty rate means that no deadline has passed yet."),
                .. c.Teacher is not null ? [] : new[] { TutorNote(c), c.T("دروس المساعد الذكي للسنة كلها وبحسب الشعبة الحالية، ولا تظهر عند اختيار مادة أو فترة.", "AI tutor lessons are for the whole year and by the current class, and are not shown when a subject or a period is chosen.") }]
        };
    }
}

/// <summary>Activity week by week: what was done when. Not a submission rate, which follows the assignments.</summary>
public sealed class ParticipationTrendReport(OrbitIdentityContext db, ParticipationMetrics metrics) : ParticipationBase(db, metrics, "participation-trend", ("تطور تفاعل الطلاب", "Student Engagement Trends"),
    ("ما سلّمه الطلبة وكتبوه في كل أسبوع، بحسب يوم حدوثه.", "What students submitted and wrote in each week, by the day it was done."),
    ReportFilterType.Year, ReportFilterType.DateRange, ReportFilterType.Grade, ReportFilterType.Section)
{
    public override ReportAudience Audience => ReportAudience.School | ReportAudience.Teacher;
    /// <summary>A manager's trend includes tutor lessons, which have no subject. A teacher's does not, so it can be narrowed to one.</summary>
    public override IReadOnlyList<ReportFilterType> Filters(ReportContext c) => c.Teacher is null ? base.Filters(c) : [.. base.Filters(c), ReportFilterType.Subject];

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        if (c.Year is not { } year) return Nothing;
        var engagement = await EngagementAsync(c, year, ct);
        var moments = engagement.Activities.Select(a => (a.StudentId, a.Kind, Week: WeekStart(ReportContext.LocalDate(a.At)))).ToList();
        // Tutor lessons are always counted for whole weeks: a period of single days would show what one student did on one day.
        var tutor = (c.Teacher is null ? await TutorUseAsync(c, year, await CountedStudentsAsync(c, year, ct), ct) : []).GroupBy(u => WeekStart(ReportContext.LocalDate(u.At)))
            .Where(g => (c.Query.From is not { } first || g.Key.AddDays(6) >= first) && (c.Query.To is not { } last || g.Key <= last))
            .Select(g => (Week: g.Key, Lessons: TutorLessons(g.ToList(), c.Query.Grade, c.Query.Section))).Where(w => w.Lessons is not null).ToDictionary(w => w.Week, w => w.Lessons);
        var weeks = Weeks(moments.Select(m => m.Week).Concat(tutor.Keys).ToList());
        var byWeek = moments.ToLookup(m => m.Week);
        var rows = weeks.Select(w => (Week: w, Submissions: byWeek[w].Count(m => m.Kind == "Submission"), Comments: byWeek[w].Count(m => m.Kind == "Comment"), Lessons: tutor.GetValueOrDefault(w),
            Active: byWeek[w].Select(m => m.StudentId).Distinct().Count())).ToList();
        return new ReportData
        {
            Recorded = weeks.Count > 0 || Narrowed(c),
            Measure = "active",
            Columns =
            [
                new("week", c.T("الأسبوع الذي يبدأ في", "Week starting"), ReportValueKind.Date), new("active", c.T("الطلبة النشطون", "Active students"), ReportValueKind.Number),
                new("submissions", c.T("تسليمات", "Submissions"), ReportValueKind.Number), new("comments", c.T("تعليقات", "Comments"), ReportValueKind.Number),
                .. TutorColumns(c)
            ],
            Rows = rows.Select(r => Row(null, ("week", r.Week), ("active", r.Active), ("submissions", r.Submissions), ("comments", r.Comments), ("lessons", r.Lessons))).ToList(),
            Facts =
            [
                new("weeks", c.T("الأسابيع", "Weeks"), rows.Count), .. ActivityFacts(c, engagement),
                new("submissions", c.T("كل التسليمات بحسب يوم التسليم", "All submissions by day submitted"), rows.Sum(r => r.Submissions))
            ],
            Charts =
            [
                .. Chart("active", "line", c.T("الطلبة النشطون أسبوعيًا", "Active students per week"), c.T("الأسبوع", "Week"), c.T("الطلبة", "Students"), c.T("طالب", "students"),
                    rows.Select(r => $"{r.Week:yyyy-MM-dd}").ToList(), new ReportSeries(c.T("الطلبة النشطون", "Active students"), rows.Select(r => (decimal?)r.Active).ToList())),
                .. ActivityChart(c, rows.Select(r => (r.Week, r.Submissions, r.Comments)).ToList())
            ],
            Notes = [ActivityNote(c), c.T("هذا التقرير يعدّ كل تسليم في يومه، حتى لواجب لم يحن موعده. لذلك قد يختلف عدد التسليمات عن التقارير التي تحسب نسبة التسليم.", "This report counts every submission on its own day, also for an assignment that is not due yet. So the number of submissions can differ from the reports with a submission rate."),
                c.T("الأسبوع يبدأ يوم الأحد. الأسبوع الذي لا مشاركة فيه يظهر صفرًا، وقد يكون عطلة.", "Weeks start on Sunday. A week without activity is shown as zero and may be a holiday."),
                .. c.Teacher is not null ? [] : new[] { TutorNote(c), c.T("دروس المساعد الذكي محسوبة للأسبوع كاملًا حتى لو بدأت الفترة المختارة أو انتهت خلاله.", "AI tutor lessons are counted for the whole week, even when the chosen period starts or ends inside it.") }]
        };
    }
}

/// <summary>
/// Practice results per lesson from the AI tutor, added up for all students. No student is named and nothing a student wrote is shown.
/// The results of a small group are left out here, where they are calculated (<see cref="SmallGroupPrivacy"/>), so no page, file or analysis can receive them.
/// </summary>
public sealed class LearningTopicsReport(OrbitIdentityContext db) : SchoolReport(db, "learning-topics", ("صعوبات التعلم حسب الدرس", "Learning difficulty by lesson"),
    ("نتائج التدريب مع المساعد الذكي لكل درس، مجمعة لكل الطلبة.", "AI tutor practice results of each lesson, added up for all students."),
    // No date range: two ranges that differ by one day would show what one student did on that day.
    ReportFilterType.Search, ReportFilterType.Year, ReportFilterType.Grade, ReportFilterType.Section)
{
    private sealed record Session(Guid StudentId, Guid NodeId, string Lesson, string Subject, int Correct, int Attempts, bool Completed);

    public override async Task<ReportData> RunAsync(ReportContext c, CancellationToken ct)
    {
        if (c.Year is not { } year) return new ReportData { Columns = [], Rows = [], Recorded = false };
        var enrolled = (await EnrollmentsAsync(c, year.Id, ct)).Where(s => s.Counts).GroupBy(s => s.StudentId).ToDictionary(g => g.Key, g => g.First());
        var (start, end) = (year.FromUtc, year.BeforeUtc);
        var all = await Db.Database.SqlQuery<Session>($"""
            SELECT student.Id AS StudentId, node.Id AS NodeId, CASE WHEN {c.Arabic} = 1 THEN node.NameAr ELSE node.NameEn END AS Lesson, lesson.SubjectCode AS Subject,
                   CAST(CASE WHEN lesson.CompletedAt IS NULL THEN 0 ELSE 1 END AS bit) AS Completed, lesson.CorrectCount AS Correct, lesson.AttemptCount AS Attempts
            FROM ai.LearningSessions lesson
            JOIN dbo.Students student ON student.UserId = lesson.StudentUserId
            JOIN ai.CurriculumNodes node ON node.Id = lesson.CurriculumNodeId
            WHERE lesson.SchoolId = {c.SchoolId} AND lesson.CreatedAt >= {start} AND lesson.CreatedAt < {end}
            """).ToListAsync(ct);
        all = all.Where(s => enrolled.ContainsKey(s.StudentId)).ToList();
        var chosen = all.Where(s => enrolled[s.StudentId].Matches(c.Query)).ToLookup(s => s.NodeId);
        // Every lesson of the school is listed whatever class is chosen: a shorter list would tell which lessons a small class worked on.
        var rows = all.GroupBy(s => (s.NodeId, s.Lesson, s.Subject)).Select(g =>
        {
            var members = g.Select(s => new GroupMember(s.StudentId, enrolled[s.StudentId].GradeId, enrolled[s.StudentId].SectionId, s.Attempts > 0)).ToList();
            var mine = SmallGroupPrivacy.MayShow(members, c.Query.Grade, c.Query.Section) ? chosen[g.Key.NodeId].ToList() : [];
            // Rounded here, where they are calculated, so no page, file or analysis ever receives the exact numbers.
            return (g.Key.Lesson, g.Key.Subject, Students: SmallGroupPrivacy.AtLeast(mine.Select(s => s.StudentId).Distinct().Count()), Sessions: SmallGroupPrivacy.AtLeast(mine.Count),
                Completed: SmallGroupPrivacy.AtLeast(mine.Count(s => s.Completed)), Attempts: SmallGroupPrivacy.AtLeast(mine.Sum(s => s.Attempts)), Rate: SmallGroupPrivacy.RoundedRate(mine.Sum(s => s.Correct), mine.Sum(s => s.Attempts)));
        }).OrderBy(r => r.Rate ?? 101).ThenBy(r => r.Lesson, StringComparer.CurrentCulture).ToList();
        var rated = rows.Where(r => r.Rate is not null).ToList();
        return new ReportData
        {
            Recorded = all.Count > 0,
            Measure = "rate",
            Columns =
            [
                new("lesson", c.T("الدرس", "Lesson")), new("subject", c.T("المادة", "Subject")), new("students", c.T("الطلبة (على الأقل)", "Students (at least)"), ReportValueKind.Number),
                new("sessions", c.T("الجلسات (على الأقل)", "Sessions (at least)"), ReportValueKind.Number), new("completed", c.T("جلسات مكتملة (على الأقل)", "Completed sessions (at least)"), ReportValueKind.Number),
                new("attempts", c.T("محاولات الإجابة (على الأقل)", "Answer attempts (at least)"), ReportValueKind.Number), new("rate", c.T("الصحيح من المحاولات (تقريبًا)", "Correct per attempt (about)"), ReportValueKind.Percent)
            ],
            Rows = rows.Select(r => Row(null, ("lesson", r.Lesson), ("subject", r.Subject), ("students", r.Students), ("sessions", r.Sessions), ("completed", r.Completed), ("attempts", r.Attempts), ("rate", r.Rate))).ToList(),
            Facts = [new("lessons", c.T("الدروس", "Lessons"), rows.Count),
                new("students", c.T("الطلبة (على الأقل)", "Students (at least)"), SmallGroupPrivacy.AtLeast(chosen.SelectMany(g => g).Select(s => s.StudentId).Distinct().Count())),
                // The sum of the numbers in the table: a total of all lessons would give the hidden ones away.
                new("attempts", c.T("محاولات الإجابة في الدروس المعروضة (على الأقل)", "Answer attempts in the lessons shown (at least)"), rows.Any(r => r.Attempts is not null) ? rows.Sum(r => r.Attempts) : null)],
            Charts = [.. Chart("rates", "bar", c.T("الصحيح من المحاولات حسب الدرس (تقريبًا)", "Correct per attempt by lesson (about)"), c.T("الدرس", "Lesson"), c.T("النسبة", "Rate"), "%",
                rated.Select(r => r.Lesson).ToList(), new ReportSeries(c.T("الصحيح من المحاولات", "Correct per attempt"), rated.Select(r => (decimal?)r.Rate).ToList()))],
            Notes =
            [
                c.T("هذا تدريب مع المساعد الذكي وليس علامة رسمية. السؤال الذي يُجاب بعد محاولتين يخفض النسبة، فهي تقدير للصعوبة.", "This is practice with the AI tutor, not an official grade. A question solved on the second try lowers the rate, so it is an estimate of difficulty."),
                c.T($"حمايةً لخصوصية الطلبة تُخفى نتائج الدرس إذا كان عدد الطلبة أقل من {SmallGroupPrivacy.MinimumStudents}، أو إذا أمكن استنتاج نتائج مجموعة صغيرة منها. عندها اختر صفًا كاملًا أو المدرسة كلها.",
                    $"To protect students, the results of a lesson are hidden for fewer than {SmallGroupPrivacy.MinimumStudents} students, or when they would give away the results of such a small group. Then choose a whole grade or the whole school."),
                c.T("الأعداد بخطوات من خمسة والنسبة مقربة إلى أقرب 10%: 90% تعني 90% تقريبًا أو أكثر، و10% تعني 10% تقريبًا أو أقل. بهذا لا تكشف المقارنة بين يومين نتيجة طالب واحد.",
                    "Numbers are in steps of five and the rate is rounded to 10%: 90% means about 90% or more, and 10% means about 10% or less. So comparing two days does not show the result of one student."),
                c.T($"لا تُعرض نسبة لأقل من {SmallGroupPrivacy.EnoughAnswers} محاولات.", $"No rate is shown for fewer than {SmallGroupPrivacy.EnoughAnswers} attempts."),
                c.T("هذا التقرير على مستوى الدرس. المفاهيم داخل الدرس ليست جزءًا منه بعد.", "This report is per lesson. Concepts inside a lesson are not part of it yet.")
            ]
        };
    }
}
