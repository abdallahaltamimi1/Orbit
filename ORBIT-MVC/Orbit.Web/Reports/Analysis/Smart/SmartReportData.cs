using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;
using static Orbit.Web.Data.ParticipationMetrics;

namespace Orbit.Web.Reports.Analysis.Smart;

/// <summary>Counts of one assignment in one class, or of one student. Released and Points give an average in which every evaluation has the same weight.</summary>
public sealed record WorkPart(Compliance Work, int Released, decimal Points);
/// <summary>One assignment in one class it was given to.</summary>
public sealed record WorkItem(Guid AssignmentId, Guid SectionId, Guid GradeId, Guid SubjectId, Guid? TeacherId, DateOnly Published, WorkPart Part)
{
    public string Title { get; init; } = "";
    public DateOnly? Due { get; init; }
    /// <summary>The deadline is still to come, so nothing can be missing yet.</summary>
    public bool Open { get; init; }
}
/// <summary>Counts of school assessments: results that should exist, results with a mark, and the published marks in percent.</summary>
public sealed record ExamPart(int Expected, int Recorded, int Published, decimal Points);
public sealed record ExamItem(Guid SectionId, Guid GradeId, Guid SubjectId, Guid TeacherId, DateOnly Day, ExamPart Part);
/// <param name="Kind">Assignment, Plan, Lesson or Post.</param>
public sealed record ContentItem(string Kind, Guid TeacherId, Guid SubjectId, DateOnly Day);
public sealed record Taught(Guid TeacherId, Guid SubjectId, Guid SectionId, Guid GradeId);
public sealed record ActivityDay(Guid SubjectId, DateOnly Day, Guid StudentId);

/// <summary>Everything one report needs for one period, already limited to the school and the scope. It holds counts and names, no texts of students or teachers.</summary>
public sealed class SmartRecords
{
    public IReadOnlyList<WorkItem> Work { get; init; } = [];
    public IReadOnlyDictionary<Guid, WorkPart> StudentWork { get; init; } = new Dictionary<Guid, WorkPart>();
    public IReadOnlyList<StudentInClass> Members { get; init; } = [];
    public IReadOnlyList<ActivityDay> Activities { get; init; } = [];
    public IReadOnlyList<ContentItem> Content { get; init; } = [];
    public IReadOnlyList<ExamItem> Exams { get; init; } = [];
    public IReadOnlyDictionary<Guid, ExamPart> StudentExams { get; init; } = new Dictionary<Guid, ExamPart>();
    /// <summary>Who teaches what in the scope, so that a teacher or subject without any record is still listed.</summary>
    public IReadOnlyList<Taught> Teaching { get; init; } = [];
    /// <summary>False when this ORBIT has no assessment tables yet.</summary>
    public bool ExamsRecorded { get; init; } = true;
}

/// <summary>
/// Reads the records of a report. Only fixed, parameterized queries: neither a person nor a model can add to them. Every query starts with the school of the
/// checked <see cref="ReportContext"/>, and for a teacher keeps only the classes and subjects of that teacher. Submissions and activity come from <see cref="ParticipationMetrics"/>, the one place where ORBIT counts them.
/// </summary>
public sealed class SmartReportData(OrbitIdentityContext db, ParticipationMetrics metrics, ExamGradeQueries exams)
{
    /// <summary>More combinations than this would mean one query for each; the person is asked to choose fewer.</summary>
    public const int MaxCombinations = 24;

    private sealed record Target(Guid AssignmentId, Guid SectionId, Guid GradeId, Guid SubjectId, Guid? TeacherId, Guid CreatedById, DateTimeOffset PublishedAt, string Title, DateTimeOffset? DueAt);
    private sealed record Shared(string Kind, Guid ItemId, Guid TeacherId, Guid UserId, Guid SubjectId, DateTimeOffset At);
    private sealed record Placed(Guid ItemId, Guid SectionId, Guid GradeId);
    private sealed record ExamRow(Guid AssessmentId, Guid SectionId, Guid GradeId, Guid SubjectId, Guid TeacherId, int Semester, DateTime ScheduledAt, Guid StudentId, bool Recorded, decimal? Percentage);

    public static int Combinations(SmartScope s) => Math.Max(1, s.Sections.Count > 0 ? s.Sections.Count : s.Grades.Count) * Math.Max(1, s.Subjects.Count);

    private sealed record Place(Guid Id, string Name, int? Level);

    /// <summary>
    /// What the words of a request may name. The ids are exactly the options the report service offered this manager; the database only adds other spellings,
    /// such as the English name of a subject on an Arabic page.
    /// </summary>
    public async Task<SmartChoices> ChoicesAsync(ReportContext c, IReadOnlyList<ReportFilter> filters, CancellationToken ct)
    {
        List<(Guid Id, string Label, Guid? Parent)> Options(ReportFilterType type) => filters.Where(f => f.Type == type).SelectMany(f => f.Options).Select(o => (Guid.Parse(o.Value), o.Label, Guid.TryParse(o.Parent, out var parent) ? parent : (Guid?)null)).ToList();
        var year = c.Year!;
        var levels = (await db.Set<Grade>().AsNoTracking().Where(g => g.SchoolId == c.SchoolId).Select(g => new Place(g.Id, g.Name, g.NumericLevel)).ToListAsync(ct)).ToDictionary(g => g.Id);
        var sections = (await db.Set<Section>().AsNoTracking().Where(s => s.SchoolId == c.SchoolId && s.AcademicYearId == year.Id).Select(s => new Place(s.Id, s.Name, null)).ToListAsync(ct)).ToDictionary(s => s.Id);
        var subjects = (await db.Set<SchoolSubject>().AsNoTracking().Where(s => s.SchoolId == c.SchoolId).Select(s => new { s.Id, s.Name, s.NameAr, s.NameEn }).ToListAsync(ct)).ToDictionary(s => s.Id);
        var (students, enrolled) = await StudentsAsync(c, year.Id, ct);
        return new SmartChoices(year.Id, year.StartDate, year.EndDate, ReportContext.LocalDate(c.UtcNow), c.SchoolName, c.Years.Select(y => new SmartNamed(y.Id, y.Name, [y.Name])).ToList(),
            Options(ReportFilterType.Grade).Select(g => new SmartGrade(g.Id, g.Label, levels[g.Id].Level)).ToList(),
            Options(ReportFilterType.Section).Select(s => new SmartSection(s.Id, sections[s.Id].Name, s.Parent!.Value, s.Label)).ToList(),
            Options(ReportFilterType.Subject).Select(s => new SmartNamed(s.Id, s.Label, new[] { s.Label, subjects[s.Id].Name, subjects[s.Id].NameAr, subjects[s.Id].NameEn }.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList()!)).ToList(),
            Options(ReportFilterType.Teacher).Select(t => new SmartNamed(t.Id, t.Label, [t.Label])).ToList()) { Audience = c.Teacher is null ? ReportAudience.School : ReportAudience.Teacher, Students = students, Enrolled = enrolled };
    }

    private sealed record Enrolled(Guid Id, string Name, Guid SectionId, string Class);

    /// <summary>The students who can be named in a request: those in a class of this school and year, and for a teacher only in the own classes.</summary>
    private async Task<(IReadOnlyList<SmartNamed> Students, IReadOnlyDictionary<Guid, int> Enrolled)> StudentsAsync(ReportContext c, Guid year, CancellationToken ct)
    {
        var rows = await db.Database.SqlQuery<Enrolled>($"""
            SELECT DISTINCT student.Id, student.FullName AS Name, p.SectionId, CONCAT(g.Name, N' ', x.Name) AS Class
            FROM dbo.EnrollmentPlacements p
            JOIN dbo.StudentEnrollments e ON e.Id = p.EnrollmentId AND e.SchoolId = p.SchoolId AND e.AcademicYearId = p.AcademicYearId
            JOIN dbo.Students student ON student.Id = e.StudentId
            JOIN dbo.Sections x ON x.Id = p.SectionId AND x.SchoolId = p.SchoolId
            JOIN dbo.Grades g ON g.Id = x.GradeId AND g.SchoolId = x.SchoolId
            WHERE p.SchoolId = {c.SchoolId} AND p.AcademicYearId = {year} AND p.EffectiveTo IS NULL
            """).ToListAsync(ct);
        var own = c.Teacher?.Classes.Where(t => t.YearId == year).Select(t => t.SectionId).ToHashSet();
        return (rows.Where(r => own is null || own.Contains(r.SectionId)).OrderBy(r => r.Name).DistinctBy(r => r.Id).Select(r => new SmartNamed(r.Id, $"{r.Name} · {r.Class}", [r.Name])).ToList(),
            rows.GroupBy(r => r.SectionId).ToDictionary(g => g.Key, g => g.Select(r => r.Id).Distinct().Count()));
    }

    /// <param name="students">Whether a table lists students; the work of each one is only read then.</param>
    public async Task<SmartRecords> LoadAsync(ReportContext c, SmartScope s, SmartSource sources, bool students, CancellationToken ct)
    {
        if (c.Year is not { } year) return new SmartRecords();
        var from = s.From is { } first ? ReportContext.StartOf(first) : DateTimeOffset.MinValue;
        var before = s.To is { } last ? ReportContext.StartOf(last.AddDays(1)) : DateTimeOffset.MaxValue;
        var (grades, sections, subjects, named) = (s.Grades.ToList(), s.Sections.ToList(), s.Subjects.ToList(), s.Students.ToList());
        bool InScope(Guid section, Guid grade) => (sections.Count == 0 || sections.Contains(section)) && (grades.Count == 0 || grades.Contains(grade));
        // A teacher's class counts only with the subject this teacher gives there: the mathematics of a colleague in the same class is not shown.
        bool Mine(Guid section, Guid subject) => c.Teacher is null || c.Teacher.Teaches(section, subject);

        var teaching = (await db.Database.SqlQuery<Taught>($"""
            SELECT DISTINCT a.SchoolTeacherId AS TeacherId, a.SubjectId, a.SectionId, x.GradeId
            FROM dbo.TeachingAssignments a JOIN dbo.Sections x ON x.Id = a.SectionId AND x.SchoolId = a.SchoolId AND x.AcademicYearId = a.AcademicYearId
            WHERE a.SchoolId = {c.SchoolId} AND a.AcademicYearId = {year.Id}
            """).ToListAsync(ct)).Where(t => InScope(t.SectionId, t.GradeId) && Mine(t.SectionId, t.SubjectId) && (subjects.Count == 0 || subjects.Contains(t.SubjectId)) && (s.Teacher is null || t.TeacherId == s.Teacher)).ToList();

        // Published assignments with the classes they were given to. Content counts them too.
        var targets = new List<Target>();
        if ((sources & (SmartSource.Work | SmartSource.Content)) != 0)
            targets = (await db.Database.SqlQuery<Target>($"""
                SELECT a.Id AS AssignmentId, target.SectionId, section.GradeId, a.SubjectId, roster.Id AS TeacherId, a.CreatedById, a.PublishedAt, a.Title, a.DueAt
                FROM dbo.EducationalAssignments a
                JOIN dbo.AssignmentSections target ON target.AssignmentId = a.Id
                JOIN dbo.Sections section ON section.Id = target.SectionId AND section.SchoolId = a.SchoolId AND section.AcademicYearId = a.AcademicYearId
                LEFT JOIN dbo.Teachers teacher ON teacher.UserId = a.CreatedById
                LEFT JOIN dbo.SchoolTeachers roster ON roster.TeacherId = teacher.Id AND roster.SchoolId = a.SchoolId
                WHERE a.SchoolId = {c.SchoolId} AND a.AcademicYearId = {year.Id} AND a.Status IN ('Published','Closed') AND a.PublishedAt >= {from} AND a.PublishedAt < {before}
                """).ToListAsync(ct)).Where(t => InScope(t.SectionId, t.GradeId) && Mine(t.SectionId, t.SubjectId) && (subjects.Count == 0 || subjects.Contains(t.SubjectId)) && (s.Teacher is null || t.TeacherId == s.Teacher)).ToList();

        var (work, studentWork) = (new List<WorkItem>(), new Dictionary<Guid, WorkPart>());
        if (sources.HasFlag(SmartSource.Work))
        {
            var rows = metrics.Opportunities(c.SchoolId, c.Now, c.Teacher?.UserId).Where(o => o.AcademicYearId == year.Id && o.PublishedAt >= from && o.PublishedAt < before);
            if (grades.Count > 0) rows = rows.Where(o => grades.Contains(o.GradeId));
            if (sections.Count > 0) rows = rows.Where(o => sections.Contains(o.SectionId));
            if (subjects.Count > 0) rows = rows.Where(o => subjects.Contains(o.SubjectId));
            if (named.Count > 0) rows = rows.Where(o => named.Contains(o.StudentId));
            if (s.Teacher is not null) { var own = targets.Select(t => t.AssignmentId).Distinct().ToList(); rows = rows.Where(o => own.Contains(o.AssignmentId)); }
            var counts = await CountAsync(rows, o => new { o.AssignmentId, o.SectionId }, ct);
            var results = (await rows.Where(o => o.Percentage != null).GroupBy(o => new { o.AssignmentId, o.SectionId }).Select(g => new { g.Key, Count = g.Count(), Sum = g.Sum(o => o.Percentage) }).ToListAsync(ct)).ToDictionary(g => g.Key, g => (g.Count, Sum: g.Sum ?? 0));
            work = targets.Select(t =>
            {
                var key = new { t.AssignmentId, t.SectionId };
                var result = results.GetValueOrDefault(key);
                return new WorkItem(t.AssignmentId, t.SectionId, t.GradeId, t.SubjectId, t.TeacherId, ReportContext.LocalDate(t.PublishedAt), new(counts.GetValueOrDefault(key) ?? Compliance.None, result.Count, result.Sum)) { Title = t.Title, Due = t.DueAt is { } due ? ReportContext.LocalDate(due) : null, Open = t.DueAt is null || t.DueAt >= c.Now };
            }).ToList();
            if (students)
            {
                var each = await CountAsync(rows, o => o.StudentId, ct);
                var own = (await rows.Where(o => o.Percentage != null).GroupBy(o => o.StudentId).Select(g => new { g.Key, Count = g.Count(), Sum = g.Sum(o => o.Percentage) }).ToListAsync(ct)).ToDictionary(g => g.Key, g => (g.Count, Sum: g.Sum ?? 0));
                studentWork = each.ToDictionary(e => e.Key, e => new WorkPart(e.Value, own.GetValueOrDefault(e.Key).Count, own.GetValueOrDefault(e.Key).Sum));
            }
        }

        var (members, activities) = (new List<StudentInClass>(), new List<ActivityDay>());
        if (students || sources.HasFlag(SmartSource.Activity))
        {
            // EngagementAsync knows one class and one subject at a time, so each chosen combination is asked for and the parts are put together.
            var places = sections.Count > 0 ? sections.Select(id => ((Guid?)null, (Guid?)id)) : grades.Count > 0 ? grades.Select(id => ((Guid?)id, (Guid?)null)) : [(null, null)];
            foreach (var (grade, section) in places)
                foreach (var subject in subjects.Count > 0 ? subjects.Select(id => (Guid?)id) : [null])
                {
                    var part = await metrics.EngagementAsync(new Scope(c.SchoolId, year.Id, c.Now, from, before, grade, section, subject, c.Teacher), ct);
                    members.AddRange(part.Rows.Where(m => named.Count == 0 || named.Contains(m.Class.StudentId)));
                    activities.AddRange(part.Activities.Where(a => named.Count == 0 || named.Contains(a.StudentId)).Select(a => new ActivityDay(a.SubjectId, ReportContext.LocalDate(a.At), a.StudentId)));
                }
        }

        var content = new List<ContentItem>();
        if (sources.HasFlag(SmartSource.Content))
        {
            // Of a teacher only what this teacher published.
            content.AddRange(targets.Where(t => t.TeacherId is not null && (c.Teacher is null || t.CreatedById == c.Teacher.UserId)).DistinctBy(t => t.AssignmentId).Select(t => new ContentItem("Assignment", t.TeacherId!.Value, t.SubjectId, ReportContext.LocalDate(t.PublishedAt))));
            // A channel can serve several classes, so an item counts when at least one of them is in the scope. It is still one item.
            var shared = await db.Database.SqlQuery<Shared>($"""
                SELECT item.Kind, item.ItemId, roster.Id AS TeacherId, item.UserId, channel.SubjectId, item.At
                FROM (
                    SELECT 'Plan' AS Kind, share.Id AS ItemId, share.SharedById AS UserId, share.ChannelId, share.SharedAt AS At
                    FROM dbo.LessonPlanShares share JOIN dbo.LessonPlans lesson ON lesson.Id = share.LessonPlanId AND lesson.DeletedAt IS NULL WHERE share.RevokedAt IS NULL
                    UNION ALL
                    SELECT CASE WHEN post.Kind = 'Lesson' THEN 'Lesson' ELSE 'Post' END, post.Id, post.AuthorId, post.ChannelId, post.CreatedAt
                    FROM dbo.ChannelPosts post WHERE post.DeletedAt IS NULL AND post.IsHidden = 0
                ) item
                JOIN dbo.Channels channel ON channel.Id = item.ChannelId AND channel.Kind = 'School' AND channel.SchoolId = {c.SchoolId} AND channel.AcademicYearId = {year.Id}
                JOIN dbo.Teachers teacher ON teacher.UserId = item.UserId
                JOIN dbo.SchoolTeachers roster ON roster.TeacherId = teacher.Id AND roster.SchoolId = channel.SchoolId
                WHERE item.At >= {from} AND item.At < {before}
                """).ToListAsync(ct);
            if (grades.Count + sections.Count > 0)
            {
                var channels = (await db.Database.SqlQuery<Placed>($"""
                    SELECT item.ItemId, x.Id AS SectionId, x.GradeId
                    FROM (SELECT share.Id AS ItemId, share.ChannelId FROM dbo.LessonPlanShares share UNION ALL SELECT post.Id, post.ChannelId FROM dbo.ChannelPosts post) item
                    JOIN dbo.ChannelSections target ON target.ChannelId = item.ChannelId AND target.SchoolId = {c.SchoolId} AND target.AcademicYearId = {year.Id}
                    JOIN dbo.Sections x ON x.Id = target.SectionId AND x.SchoolId = target.SchoolId
                    """).ToListAsync(ct)).Where(x => InScope(x.SectionId, x.GradeId)).Select(x => x.ItemId).ToHashSet();
                shared = shared.Where(x => channels.Contains(x.ItemId)).ToList();
            }
            content.AddRange(shared.Where(x => (c.Teacher is null || x.UserId == c.Teacher.UserId) && (subjects.Count == 0 || subjects.Contains(x.SubjectId)) && (s.Teacher is null || x.TeacherId == s.Teacher)).Select(x => new ContentItem(x.Kind, x.TeacherId, x.SubjectId, ReportContext.LocalDate(x.At))));
        }

        var (examItems, studentExams, ready) = (new List<ExamItem>(), new Dictionary<Guid, ExamPart>(), true);
        if (sources.HasFlag(SmartSource.Assessments) && (ready = await exams.Ready(ct)))
        {
            var rows = Exams(c.SchoolId, year.Id, c.UtcNow, from.UtcDateTime, before.UtcDateTime);
            if (grades.Count > 0) rows = rows.Where(x => grades.Contains(x.GradeId));
            if (sections.Count > 0) rows = rows.Where(x => sections.Contains(x.SectionId));
            if (subjects.Count > 0) rows = rows.Where(x => subjects.Contains(x.SubjectId));
            if (named.Count > 0) rows = rows.Where(x => named.Contains(x.StudentId));
            if (s.Teacher is { } teacher) rows = rows.Where(x => x.TeacherId == teacher);
            if (s.Semester is { } semester) rows = rows.Where(x => x.Semester == semester);
            if (c.Teacher is not null)
            {
                var own = (await rows.Select(x => new { x.AssessmentId, x.SectionId, x.SubjectId }).Distinct().ToListAsync(ct)).Where(x => Mine(x.SectionId, x.SubjectId)).Select(x => x.AssessmentId).ToList();
                rows = rows.Where(x => own.Contains(x.AssessmentId));
            }
            examItems = (await rows.GroupBy(x => new { x.AssessmentId, x.SectionId, x.GradeId, x.SubjectId, x.TeacherId, x.ScheduledAt })
                .Select(g => new { g.Key, Expected = g.Count(), Recorded = g.Count(x => x.Recorded), Published = g.Count(x => x.Percentage != null), Sum = g.Sum(x => x.Percentage) }).ToListAsync(ct))
                .Select(g => new ExamItem(g.Key.SectionId, g.Key.GradeId, g.Key.SubjectId, g.Key.TeacherId, ReportContext.LocalDate(g.Key.ScheduledAt), new(g.Expected, g.Recorded, g.Published, g.Sum ?? 0))).ToList();
            if (students)
                studentExams = (await rows.GroupBy(x => x.StudentId).Select(g => new { g.Key, Expected = g.Count(), Recorded = g.Count(x => x.Recorded), Published = g.Count(x => x.Percentage != null), Sum = g.Sum(x => x.Percentage) }).ToListAsync(ct))
                    .ToDictionary(g => g.Key, g => new ExamPart(g.Expected, g.Recorded, g.Published, g.Sum ?? 0));
        }
        return new SmartRecords { Work = work, StudentWork = studentWork, Members = members, Activities = activities, Content = content, Exams = examItems, StudentExams = studentExams, Teaching = teaching, ExamsRecorded = ready };
    }

    /// <summary>
    /// One row for each student who should have a result: in the class on the day of the assessment, the same rule as the mark sheet (ExamGradeQueries.Roster).
    /// Drafts and assessments that are still to come are left out. A mark in percent exists only after the school published it.
    /// </summary>
    private IQueryable<ExamRow> Exams(Guid school, Guid year, DateTime now, DateTime from, DateTime before) => db.Database.SqlQuery<ExamRow>($"""
        SELECT exam.Id AS AssessmentId, exam.SectionId, section.GradeId, exam.SubjectId, exam.SchoolTeacherId AS TeacherId, CAST(exam.SemesterNumber AS int) AS Semester, exam.ScheduledAt, e.StudentId,
               CAST(CASE WHEN mark.State = 'Recorded' AND mark.Score IS NOT NULL THEN 1 ELSE 0 END AS bit) AS Recorded,
               CAST(CASE WHEN exam.State = 'Published' AND mark.State = 'Recorded' AND exam.MaximumScore > 0 THEN 100.0 * mark.Score / exam.MaximumScore END AS decimal(12,6)) AS Percentage
        FROM dbo.ExamAssessments exam
        JOIN dbo.Sections section ON section.Id = exam.SectionId AND section.SchoolId = exam.SchoolId AND section.AcademicYearId = exam.AcademicYearId
        JOIN dbo.EnrollmentPlacements p ON p.SectionId = exam.SectionId AND p.SchoolId = exam.SchoolId AND p.AcademicYearId = exam.AcademicYearId
             AND p.EffectiveFrom <= exam.ScheduledAt AND (p.EffectiveTo IS NULL OR p.EffectiveTo > exam.ScheduledAt)
        JOIN dbo.StudentEnrollments e ON e.Id = p.EnrollmentId AND e.SchoolId = exam.SchoolId AND e.AcademicYearId = exam.AcademicYearId
             AND e.EnrolledAt <= exam.ScheduledAt AND (e.EndedAt IS NULL OR e.EndedAt > exam.ScheduledAt)
        LEFT JOIN dbo.ExamMarks mark ON mark.AssessmentId = exam.Id AND mark.EnrollmentId = e.Id
        WHERE exam.SchoolId = {school} AND exam.AcademicYearId = {year} AND exam.State <> 'Draft' AND exam.ScheduledAt <= {now} AND exam.ScheduledAt >= {from} AND exam.ScheduledAt < {before}
        """);
}
