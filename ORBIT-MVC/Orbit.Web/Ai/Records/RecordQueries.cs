using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Records;

/// <summary>
/// Read-only queries shared by several tools. They apply the RELEASE rules of the pages:
///   - assignment results: only the latest Published or Corrected entry of the evaluation audit (what the student sees), never a draft;
///   - exam marks: only assessments in the Published state;
///   - attendance: MonitoringRecords of kind Attendance (Present, Absent, Late), counted per student by the database.
/// Callers pass ids they have already resolved inside the person's own scope.
/// </summary>
public static class RecordQueries
{
    public sealed record ReleasedResult(Guid AssignmentId, Guid ChannelId, Guid SubjectId, string Title, string Subject, decimal MaximumScore, decimal Score, DateTimeOffset ReleasedAt);

    public static Task<List<ReleasedResult>> ReleasedAssignmentsAsync(OrbitIdentityContext db, Guid schoolId, Guid studentId, CancellationToken ct) =>
        db.Database.SqlQuery<ReleasedResult>($"""
            SELECT a.Id AS AssignmentId, a.ChannelId, a.SubjectId, a.Title, subject.Name AS Subject, a.MaximumScore,
                   latest.NewScore AS Score, latest.OccurredAt AS ReleasedAt
            FROM dbo.AssignmentSubmissions submission
            JOIN dbo.EducationalAssignments a ON a.Id = submission.AssignmentId AND a.SchoolId = submission.SchoolId AND a.Status <> 'Draft'
            JOIN dbo.SchoolSubjects subject ON subject.Id = a.SubjectId AND subject.SchoolId = a.SchoolId
            JOIN dbo.AssignmentEvaluations evaluation ON evaluation.SubmissionId = submission.Id
            CROSS APPLY (SELECT TOP 1 audit.NewScore, audit.OccurredAt FROM dbo.AssignmentEvaluationAudits audit
                         WHERE audit.EvaluationId = evaluation.Id AND audit.Action IN ('Published', 'Corrected')
                         ORDER BY audit.Revision DESC) latest
            WHERE submission.SchoolId = {schoolId} AND submission.StudentId = {studentId}
            ORDER BY latest.OccurredAt DESC
            """).ToListAsync(ct);

    public sealed record PublishedMark(Guid AssessmentId, Guid TeachingAssignmentId, Guid SubjectId, Guid SchoolTeacherId, string Subject, string Title, decimal MaximumScore,
        string State, decimal? Score, DateTimeOffset? PublishedAt);

    public static Task<List<PublishedMark>> PublishedMarksAsync(OrbitIdentityContext db, Guid schoolId, Guid enrollmentId, CancellationToken ct) =>
        db.Database.SqlQuery<PublishedMark>($"""
            SELECT exam.Id AS AssessmentId, exam.AssignmentId AS TeachingAssignmentId, exam.SubjectId, exam.SchoolTeacherId, subject.Name AS Subject, exam.Title, exam.MaximumScore,
                   mark.State, mark.Score, exam.PublishedAt
            FROM dbo.ExamMarks mark
            JOIN dbo.ExamAssessments exam ON exam.Id = mark.AssessmentId AND exam.SchoolId = mark.SchoolId AND exam.State = 'Published'
            JOIN dbo.SchoolSubjects subject ON subject.Id = exam.SubjectId AND subject.SchoolId = exam.SchoolId
            WHERE mark.SchoolId = {schoolId} AND mark.EnrollmentId = {enrollmentId}
            ORDER BY exam.PublishedAt DESC
            """).ToListAsync(ct);

    public sealed record AttendanceRow(Guid EnrollmentId, Guid SectionId, Guid? SubjectId, string Classification);

    /// <summary>Attendance records of one school and year between two dates (school-local days, inclusive).</summary>
    public static async Task<List<AttendanceRow>> AttendanceAsync(OrbitIdentityContext db, Guid schoolId, Guid yearId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(3));
        var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(3));
        return await db.Database.SqlQuery<AttendanceRow>($"""
            SELECT r.EnrollmentId, r.SectionId, r.SubjectId, r.Classification
            FROM dbo.MonitoringRecords r
            WHERE r.SchoolId = {schoolId} AND r.AcademicYearId = {yearId} AND r.Kind = 'Attendance'
              AND r.CreatedAt >= {start} AND r.CreatedAt < {end}
            """).ToListAsync(ct);
    }

    /// <summary>Present and late students were both at school. "-" when nothing was recorded, because that is not 0%.</summary>
    public static string AttendanceRate(int present, int absent, int late) =>
        present + absent + late == 0 ? "-" : RecordArgs.Number(Math.Round((present + late) * 100m / (present + absent + late), 1)) + "%";

    public static string Result(decimal? score, decimal maximum) =>
        score is null ? "-" : $"{RecordArgs.Number(score.Value)} / {RecordArgs.Number(maximum)}";

    public static string MarkState(string state, bool arabic) => state switch
    {
        "Recorded" => arabic ? "مرصودة" : "Recorded",
        "Absent" => arabic ? "غائب" : "Absent",
        "Missing" => arabic ? "غير مرصودة" : "Missing",
        _ => state
    };
}
