using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class ExamGradeQueries(OrbitIdentityContext db)
{
    public const string MigrationId = "20261123094151_ExamsAndGradesFoundation";

    public async Task<bool> Ready(CancellationToken ct) =>
        (await db.Database.GetAppliedMigrationsAsync(ct)).Contains(MigrationId);

    public async Task<bool> AnnualReady(CancellationToken ct) => await db.Database.SqlQueryRaw<int>(
        "SELECT CASE WHEN OBJECT_ID(N'dbo.AnnualReportCards', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.AnnualReportSubjects', N'U') IS NOT NULL THEN 1 ELSE 0 END AS [Value]")
        .SingleAsync(ct) == 1;

    public IQueryable<ExamStudent> Roster(ExamAssessment assessment) =>
        from enrollment in db.Set<StudentEnrollment>()
        join placement in db.Set<EnrollmentPlacement>() on enrollment.Id equals placement.EnrollmentId
        join student in db.Set<StudentRecord>() on enrollment.StudentId equals student.Id
        where enrollment.SchoolId == assessment.SchoolId && enrollment.AcademicYearId == assessment.AcademicYearId &&
            placement.SchoolId == assessment.SchoolId && placement.AcademicYearId == assessment.AcademicYearId &&
            placement.SectionId == assessment.SectionId && enrollment.EnrolledAt <= assessment.ScheduledAt &&
            (enrollment.EndedAt == null || enrollment.EndedAt > assessment.ScheduledAt) &&
            placement.EffectiveFrom <= assessment.ScheduledAt &&
            (placement.EffectiveTo == null || placement.EffectiveTo > assessment.ScheduledAt)
        select new ExamStudent(enrollment.Id, placement.Id, student.FullName);

    public async Task<ReportPreview> Calculate(Guid schoolId, Guid yearId, byte semester, Guid enrollmentId, CancellationToken ct)
    {
        var policy = await db.Set<GradingPolicy>().AsNoTracking()
            .Where(row => row.SchoolId == schoolId && row.AcademicYearId == yearId &&
                row.SemesterNumber == semester && row.State == "Active")
            .OrderByDescending(row => row.VersionNumber).FirstOrDefaultAsync(ct);
        if (policy is null) return new("No active grading policy.", null, []);
        var categories = await db.Set<GradingCategory>().AsNoTracking()
            .Where(row => row.PolicyId == policy.Id).ToListAsync(ct);
        if (categories.Count == 0 || categories.Sum(row => row.WeightPercent) != 100m)
            return new("Grading policy weights must total 100%.", policy.Id, []);

        var targeted = await (from exam in db.Set<ExamAssessment>().AsNoTracking()
                              join placement in db.Set<EnrollmentPlacement>().AsNoTracking()
                                  on exam.SectionId equals placement.SectionId
                              where placement.EnrollmentId == enrollmentId &&
                                  placement.SchoolId == schoolId && placement.AcademicYearId == yearId &&
                                  exam.SchoolId == schoolId && exam.AcademicYearId == yearId &&
                                  exam.SemesterNumber == semester && exam.State != "Draft" &&
                                  placement.EffectiveFrom <= exam.ScheduledAt &&
                                  (placement.EffectiveTo == null || placement.EffectiveTo > exam.ScheduledAt)
                              select new { exam.Id, exam.State }).Distinct().ToListAsync(ct);
        if (targeted.Any(row => row.State != "Published"))
            return new("All assessments must be published before the report card.", policy.Id, []);

        var rows = await (from exam in db.Set<ExamAssessment>().AsNoTracking()
                          join mark in db.Set<ExamMark>().AsNoTracking() on exam.Id equals mark.AssessmentId
                          join category in db.Set<GradingCategory>().AsNoTracking() on exam.CategoryId equals category.Id
                          join subject in db.Set<SchoolSubject>().AsNoTracking() on exam.SubjectId equals subject.Id
                          where exam.SchoolId == schoolId && exam.AcademicYearId == yearId &&
                              exam.SemesterNumber == semester && exam.State == "Published" &&
                              mark.EnrollmentId == enrollmentId
                          select new ExamResult(exam.Id, exam.SubjectId, subject.Name, category.NormalizedName,
                              exam.MaximumScore, mark.State, mark.Score)).ToListAsync(ct);
        if (rows.Count == 0) return new("No published assessment results.", policy.Id, []);
        if (targeted.Any(exam => rows.All(row => row.AssessmentId != exam.Id)))
            return new("Every assessment needs an explicit mark.", policy.Id, []);

        var latest = categories.ToDictionary(row => row.NormalizedName, StringComparer.OrdinalIgnoreCase);
        var output = new List<SubjectResult>();
        foreach (var subject in rows.GroupBy(row => new { row.SubjectId, row.SubjectName }))
        {
            if (subject.Any(row => row.State != "Recorded" || row.Score is null))
                return new("Missing or absent marks must be resolved before publication.", policy.Id, []);
            if (subject.Any(row => !latest.ContainsKey(row.CategoryName)))
                return new("An assessment category is absent from the active policy.", policy.Id, []);
            decimal total = 0;
            foreach (var category in categories)
            {
                var items = subject.Where(row => string.Equals(row.CategoryName, category.NormalizedName,
                    StringComparison.OrdinalIgnoreCase)).ToList();
                if (items.Count == 0 || items.Sum(row => row.MaximumScore) <= 0)
                    return new("A required category has no published assessment data.", policy.Id, []);
                total += items.Sum(row => row.Score!.Value) / items.Sum(row => row.MaximumScore) * category.WeightPercent;
            }
            output.Add(new(subject.Key.SubjectId, subject.Key.SubjectName, decimal.Round(total, 2)));
        }
        return new(null, policy.Id, output.OrderBy(row => row.SubjectName).ToList());
    }

    public sealed record ExamStudent(Guid EnrollmentId, Guid PlacementId, string Name);
    private sealed record ExamResult(Guid AssessmentId, Guid SubjectId, string SubjectName, string CategoryName,
        decimal MaximumScore, string State, decimal? Score);
    public sealed record SubjectResult(Guid SubjectId, string SubjectName, decimal Percentage);
    public sealed record ReportPreview(string? Error, Guid? PolicyId, IReadOnlyList<SubjectResult> Subjects);

    public async Task<AnnualPreview> CalculateAnnual(Guid schoolId, Guid yearId, Guid enrollmentId, CancellationToken ct)
    {
        var cards = await db.Set<SemesterReportCard>().AsNoTracking()
            .Where(x => x.SchoolId == schoolId && x.AcademicYearId == yearId && x.EnrollmentId == enrollmentId)
            .OrderByDescending(x => x.VersionNumber).ToListAsync(ct);
        var first = cards.FirstOrDefault(x => x.SemesterNumber == 1);
        var second = cards.FirstOrDefault(x => x.SemesterNumber == 2);
        if (first is null || second is null)
            return new("Both published semester report cards are required.", first, second, [], []);
        var rows = await db.Set<SemesterReportSubject>().AsNoTracking()
            .Where(x => x.SchoolId == schoolId && x.AcademicYearId == yearId &&
                (x.ReportCardId == first.Id || x.ReportCardId == second.Id)).ToListAsync(ct);
        var one = rows.Where(x => x.ReportCardId == first.Id).ToDictionary(x => x.SubjectId);
        var two = rows.Where(x => x.ReportCardId == second.Id).ToDictionary(x => x.SubjectId);
        var incomplete = one.Keys.Union(two.Keys).Where(id => !one.ContainsKey(id) || !two.ContainsKey(id))
            .Select(id => one.GetValueOrDefault(id)?.SubjectName ?? two[id].SubjectName)
            .OrderBy(x => x).ToList();
        var subjects = one.Keys.Intersect(two.Keys).Select(id =>
            new AnnualSubjectResult(id, one[id].SubjectName, one[id].Percentage, two[id].Percentage,
                decimal.Round((one[id].Percentage + two[id].Percentage) / 2m, 2, MidpointRounding.AwayFromZero)))
            .OrderBy(x => x.SubjectName).ToList();
        var error = incomplete.Count > 0 ? "A subject is missing from one semester." :
            subjects.Count == 0 ? "No subject results are available." : null;
        return new(error, first, second, subjects, incomplete);
    }

    public sealed record AnnualSubjectResult(Guid SubjectId, string SubjectName, decimal Semester1,
        decimal Semester2, decimal Annual);
    public sealed record AnnualPreview(string? Error, SemesterReportCard? Semester1,
        SemesterReportCard? Semester2, IReadOnlyList<AnnualSubjectResult> Subjects,
        IReadOnlyList<string> IncompleteSubjects);
}
