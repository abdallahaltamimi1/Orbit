using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

/// <summary>
/// The one place that calculates student participation, for Academic Monitoring and for the school reports.
/// Two things are measured and never mixed:
/// <list type="bullet">
/// <item>Compliance: of the assignments whose deadline has passed, how many did the students who had to do them submit?</item>
/// <item>Activity: what did students do on which day (a submission or a channel comment)?</item>
/// </list>
/// A student always counts in the class of that moment, and a student who left still counts for the time before.
/// Use of the AI tutor is private and is not part of this.
/// </summary>
public sealed class ParticipationMetrics(OrbitIdentityContext db, AcademicMonitoringQueries monitoring)
{
    /// <summary>A percentage with one decimal, halves rounded up as in Excel. Null when there is nothing to divide by: that is "no data", not 0%.</summary>
    public static decimal? Percent(int count, int total) => total == 0 ? null : Math.Round(100m * count / total, 1, MidpointRounding.AwayFromZero);

    /// <summary>Expected, Submitted and Late count assignments whose deadline has passed. Pending counts the ones not due yet, and Early how many of those are already submitted.</summary>
    public sealed record Compliance(int Expected, int Submitted, int Late, int Pending, int Early)
    {
        public static readonly Compliance None = new(0, 0, 0, 0, 0);
        public decimal? SubmissionRate => Percent(Submitted, Expected);
        public decimal? LateRate => Percent(Late, Submitted);
        public static Compliance Sum(IEnumerable<Compliance> parts) => parts.Aggregate(None, (a, b) =>
            new(a.Expected + b.Expected, a.Submitted + b.Submitted, a.Late + b.Late, a.Pending + b.Pending, a.Early + b.Early));
    }

    /// <summary>One student and one assignment the student had to do.</summary>
    public sealed record Opportunity(Guid SchoolId, Guid AssignmentId, Guid AcademicYearId, Guid SubjectId, DateTimeOffset PublishedAt, Guid SectionId, Guid GradeId, Guid StudentId,
        DateTimeOffset DueAt, DateTimeOffset? SubmittedAt, bool Due, bool Submitted, bool Late, decimal? Percentage);

    /// <summary>
    /// Every student and assignment that belong together: published or closed, and the student was in the class when it was published.
    /// A deadline has passed when a submission made now would be late, the same rule as when a student submits.
    /// </summary>
    public IQueryable<Opportunity> Opportunities(Guid schoolId, DateTimeOffset now) => PlatformOpportunities(now).Where(o => o.SchoolId == schoolId);

    /// <summary>The same rows for every school together. Only for the platform admin reports, which count them per school and never per student.</summary>
    public IQueryable<Opportunity> PlatformOpportunities(DateTimeOffset now) => db.Database.SqlQuery<Opportunity>($"""
        SELECT a.SchoolId, a.Id AS AssignmentId, a.AcademicYearId, a.SubjectId, a.PublishedAt, target.SectionId, section.GradeId, e.StudentId, a.DueAt, submission.SubmittedAt,
               CAST(CASE WHEN a.DueAt < {now} THEN 1 ELSE 0 END AS bit) AS Due,
               CAST(CASE WHEN submission.Id IS NULL THEN 0 ELSE 1 END AS bit) AS Submitted,
               COALESCE(submission.Late, CAST(0 AS bit)) AS Late,
               CAST(100.0 * released.NewScore / a.MaximumScore AS decimal(12,6)) AS Percentage
        FROM dbo.EducationalAssignments a
        JOIN dbo.AssignmentSections target ON target.AssignmentId = a.Id AND target.ChannelId = a.ChannelId
        JOIN dbo.Sections section ON section.Id = target.SectionId AND section.SchoolId = a.SchoolId AND section.AcademicYearId = a.AcademicYearId
        JOIN dbo.StudentEnrollments e ON e.SchoolId = a.SchoolId AND e.AcademicYearId = a.AcademicYearId
            AND e.EnrolledAt <= CONVERT(datetime2, SWITCHOFFSET(a.PublishedAt, '+00:00'))
            AND (e.EndedAt IS NULL OR e.EndedAt > CONVERT(datetime2, SWITCHOFFSET(a.PublishedAt, '+00:00')))
        CROSS APPLY (
            SELECT p.SectionId, COUNT(*) OVER () AS PlacementCount
            FROM dbo.EnrollmentPlacements p
            WHERE p.EnrollmentId = e.Id AND p.SchoolId = e.SchoolId AND p.AcademicYearId = e.AcademicYearId
              AND p.EffectiveFrom <= CONVERT(datetime2, SWITCHOFFSET(a.PublishedAt, '+00:00'))
              AND (p.EffectiveTo IS NULL OR p.EffectiveTo > CONVERT(datetime2, SWITCHOFFSET(a.PublishedAt, '+00:00')))
        ) placement
        LEFT JOIN dbo.AssignmentSubmissions submission ON submission.AssignmentId = a.Id AND submission.StudentId = e.StudentId
        LEFT JOIN dbo.AssignmentEvaluations evaluation ON evaluation.SubmissionId = submission.Id
        OUTER APPLY (
            SELECT TOP (1) audit.NewScore FROM dbo.AssignmentEvaluationAudits audit
            WHERE audit.EvaluationId = evaluation.Id AND audit.Action IN ('Published','Corrected')
            ORDER BY audit.Revision DESC
        ) released
        WHERE a.Status IN ('Published','Closed')
          AND placement.PlacementCount = 1 AND placement.SectionId = target.SectionId
        """);

    /// <summary>The same rows for one teacher: only the classes and subjects this person is assigned to, by the rule of Academic Monitoring. Without a teacher: the whole school.</summary>
    public IQueryable<Opportunity> Opportunities(Guid schoolId, DateTimeOffset now, Guid? teacherUserId)
    {
        var rows = Opportunities(schoolId, now);
        if (teacherUserId is not { } user) return rows;
        var teaching = monitoring.Teaching(schoolId, user, false);
        return rows.Where(o => teaching.Any(t => t.AcademicYearId == o.AcademicYearId && t.SectionId == o.SectionId && t.SubjectId == o.SubjectId));
    }

    /// <summary>Released assignment evaluations in percent, and the submissions that still wait for one. Not an official grade.</summary>
    public sealed record Results(int Released, decimal? Average, int Waiting)
    {
        public static readonly Results None = new(0, null, 0);
    }

    /// <summary>Every released evaluation has the same weight, whatever the maximum score of its assignment.</summary>
    public static async Task<Dictionary<TKey, Results>> ResultsAsync<TKey>(IQueryable<Opportunity> rows, Expression<Func<Opportunity, TKey>> key, CancellationToken ct) where TKey : notnull =>
        (await rows.GroupBy(key).Select(g => new { g.Key, Released = g.Count(x => x.Percentage != null), Average = g.Average(x => x.Percentage), Waiting = g.Count(x => x.Submitted && x.Percentage == null) })
            .ToListAsync(ct)).ToDictionary(x => x.Key, x => new Results(x.Released, x.Average is { } value ? Math.Round(value, 1, MidpointRounding.AwayFromZero) : null, x.Waiting));

    /// <summary>Counts opportunities per assignment, per student or per anything else. Every submission rate in ORBIT's reports comes from here.</summary>
    public static async Task<Dictionary<TKey, Compliance>> CountAsync<TKey>(IQueryable<Opportunity> rows, Expression<Func<Opportunity, TKey>> key, CancellationToken ct) where TKey : notnull =>
        (await rows.GroupBy(key).Select(g => new
        {
            g.Key, Expected = g.Count(x => x.Due), Submitted = g.Count(x => x.Due && x.Submitted), Late = g.Count(x => x.Due && x.Late),
            Pending = g.Count(x => !x.Due), Early = g.Count(x => !x.Due && x.Submitted)
        }).ToListAsync(ct)).ToDictionary(x => x.Key, x => new Compliance(x.Expected, x.Submitted, x.Late, x.Pending, x.Early));

    // ---- Compliance and activity together ---------------------------------------------------------------------------------------------

    /// <param name="From">The first moment of the period. For compliance it is compared with the day an assignment was published, for activity with the day it happened.</param>
    /// <param name="Before">The first moment after the period.</param>
    public sealed record Scope(Guid SchoolId, Guid YearId, DateTimeOffset Now, DateTimeOffset From, DateTimeOffset Before, Guid? GradeId, Guid? SectionId, Guid? SubjectId,
        TeacherScope? Teacher = null, Guid? StudentId = null);

    /// <summary>One class and subject a teacher is assigned to.</summary>
    public sealed record TaughtClass(Guid YearId, Guid SectionId, string Section, Guid GradeId, string Grade, int? Level, Guid SubjectId, string Subject);

    /// <summary>What a teacher may see. A student or an activity outside these classes and subjects does not exist for the reports of this teacher.</summary>
    public sealed record TeacherScope(Guid UserId, IReadOnlyList<TaughtClass> Classes)
    {
        /// <param name="subject">Null: any subject this teacher teaches in the class.</param>
        public bool Teaches(Guid? section, Guid? subject) => Classes.Any(t => t.SectionId == section && (subject is null || t.SubjectId == subject));
    }

    /// <summary>The time a student spent in one class. Without a class the section is null.</summary>
    public sealed record Membership(Guid EnrollmentId, Guid StudentId, string Name, string Code, string Status, DateTime EnrolledAt, DateTime? EndedAt,
        Guid? SectionId, string? Section, Guid? GradeId, string? Grade, int? Level, DateTime? EffectiveFrom, DateTime? EffectiveTo)
    {
        public DateTime Start => EffectiveFrom > EnrolledAt ? EffectiveFrom.Value : EnrolledAt;
        public DateTime? End => EffectiveTo is null || EndedAt < EffectiveTo ? EndedAt : EffectiveTo;
        public bool Overlaps(Scope s) => Start < s.Before.UtcDateTime && Start <= s.Now.UtcDateTime && (End is not { } end || end > s.From.UtcDateTime && end > Start);
    }

    /// <summary>One submission or one comment on the day it was made.</summary>
    public sealed record Activity(Guid StudentId, string Kind, DateTimeOffset At, Guid SubjectId);

    /// <summary>One student in one class. A student who changed class has one for each.</summary>
    public sealed record StudentInClass(Membership Class, Compliance Work, int Submissions, int Comments, DateTimeOffset? LastSubmission)
    {
        public bool Active => Submissions + Comments > 0;
    }

    public sealed record Engagement(IReadOnlyList<StudentInClass> Rows, IReadOnlyList<Activity> Activities)
    {
        public Compliance Work => Compliance.Sum(Rows.Select(r => r.Work));
        public int Students => Count(Rows);
        public int ActiveStudents => Count(Rows.Where(r => r.Active));
        /// <summary>Students, not rows: a student who changed class is one student.</summary>
        public static int Count(IEnumerable<StudentInClass> rows) => rows.Select(r => r.Class.StudentId).Distinct().Count();
    }

    public async Task<Engagement> EngagementAsync(Scope scope, CancellationToken ct)
    {
        var classes = (await db.Database.SqlQuery<Membership>($"""
            SELECT e.Id AS EnrollmentId, e.StudentId, student.FullName AS Name, member.StudentCode AS Code, e.Status, e.EnrolledAt, e.EndedAt,
                   s.Id AS SectionId, s.Name AS Section, g.Id AS GradeId, g.Name AS Grade, CAST(g.NumericLevel AS int) AS [Level], p.EffectiveFrom, p.EffectiveTo
            FROM dbo.StudentEnrollments e
            JOIN dbo.Students student ON student.Id = e.StudentId
            JOIN dbo.SchoolStudents member ON member.Id = e.SchoolStudentId AND member.SchoolId = e.SchoolId
            LEFT JOIN dbo.EnrollmentPlacements p ON p.EnrollmentId = e.Id AND p.SchoolId = e.SchoolId AND p.AcademicYearId = e.AcademicYearId
            LEFT JOIN dbo.Sections s ON s.Id = p.SectionId AND s.SchoolId = e.SchoolId
            LEFT JOIN dbo.Grades g ON g.Id = s.GradeId AND g.SchoolId = e.SchoolId
            WHERE e.SchoolId = {scope.SchoolId} AND e.AcademicYearId = {scope.YearId}
            """).ToListAsync(ct)).OrderBy(m => m.Start).ToLookup(m => m.StudentId);

        var opportunities = Opportunities(scope.SchoolId, scope.Now, scope.Teacher?.UserId).Where(o => o.AcademicYearId == scope.YearId && o.PublishedAt >= scope.From && o.PublishedAt < scope.Before);
        if (scope.SubjectId is { } subject) opportunities = opportunities.Where(o => o.SubjectId == subject);
        var work = await CountAsync(opportunities, o => new { o.StudentId, o.SectionId }, ct);

        var activities = await db.Database.SqlQuery<Activity>($"""
            SELECT item.StudentId, item.Kind, item.At, item.SubjectId FROM (
                SELECT submission.StudentId, 'Submission' AS Kind, submission.SubmittedAt AS At, a.SubjectId
                FROM dbo.AssignmentSubmissions submission JOIN dbo.EducationalAssignments a ON a.Id = submission.AssignmentId
                WHERE submission.SchoolId = {scope.SchoolId} AND submission.AcademicYearId = {scope.YearId}
                UNION ALL
                SELECT student.Id, 'Comment', comment.CreatedAt, channel.SubjectId
                FROM dbo.ChannelComments comment
                JOIN dbo.ChannelPosts post ON post.Id = comment.PostId
                JOIN dbo.Channels channel ON channel.Id = post.ChannelId AND channel.SchoolId = {scope.SchoolId} AND channel.AcademicYearId = {scope.YearId}
                JOIN dbo.Students student ON student.UserId = comment.AuthorId
                WHERE comment.DeletedAt IS NULL
            ) item WHERE item.At >= {scope.From} AND item.At < {scope.Before} AND ({scope.SubjectId} IS NULL OR item.SubjectId = {scope.SubjectId})
            """).ToListAsync(ct);

        // Who was in which class during the period, and which work and activity belong to that class.
        var members = new Dictionary<(Guid Student, Guid? Section), Membership>();
        var done = activities.Where(a => classes.Contains(a.StudentId)).Select(a => (Activity: a, Class: ClassAt(classes[a.StudentId], a.At.UtcDateTime)))
            .Where(d => scope.Teacher is null || scope.Teacher.Teaches(d.Class.SectionId, d.Activity.SubjectId)).ToList();
        foreach (var student in classes)
        {
            var during = student.Where(m => m.SectionId is not null && m.Overlaps(scope)).ToList();
            if (during.Count == 0 && NoClass(student.First()) is var none && none.Overlaps(scope)) during.Add(none);
            foreach (var member in during) members[(member.StudentId, member.SectionId)] = member;
        }
        foreach (var key in work.Keys) members.TryAdd((key.StudentId, key.SectionId), classes[key.StudentId].Last(m => m.SectionId == key.SectionId));
        foreach (var (_, member) in done) members.TryAdd((member.StudentId, member.SectionId), member);

        bool Chosen(Membership m) => (scope.GradeId is null || m.GradeId == scope.GradeId) && (scope.SectionId is null || m.SectionId == scope.SectionId) &&
            (scope.StudentId is null || m.StudentId == scope.StudentId) && (scope.Teacher is null || scope.Teacher.Teaches(m.SectionId, scope.SubjectId));
        var chosen = done.Where(d => Chosen(d.Class)).ToList();
        var perClass = chosen.ToLookup(d => (d.Class.StudentId, d.Class.SectionId), d => d.Activity);
        var rows = members.Values.Where(Chosen).Select(m =>
        {
            var own = perClass[(m.StudentId, m.SectionId)].ToList();
            var submissions = own.Where(a => a.Kind == "Submission").ToList();
            var compliance = m.SectionId is { } section ? work.GetValueOrDefault(new { m.StudentId, SectionId = section }) : null;
            return new StudentInClass(m, compliance ?? Compliance.None, submissions.Count, own.Count - submissions.Count, submissions.Count == 0 ? null : submissions.Max(a => a.At));
        }).ToList();
        return new Engagement(rows, chosen.Select(d => d.Activity).ToList());
    }

    /// <summary>The class at that moment. Something done between two classes, or after the last one, belongs to the class before it.</summary>
    private static Membership ClassAt(IEnumerable<Membership> student, DateTime at)
    {
        var placed = student.Where(m => m.SectionId is not null).ToList();
        return placed.LastOrDefault(m => m.Start <= at) ?? placed.FirstOrDefault() ?? NoClass(student.First());
    }

    private static Membership NoClass(Membership m) => m with { SectionId = null, Section = null, GradeId = null, Grade = null, Level = null, EffectiveFrom = null, EffectiveTo = null };
}
