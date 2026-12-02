using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Orbit.Web.Data;

public sealed class StudentPromotionPlan(OrbitIdentityContext db)
{
    public const int PageSize = 40;
    public const int FinalGrade = 12;

    public IQueryable<AcademicYear> Years(Guid school) =>
        db.Set<AcademicYear>().AsNoTracking().Where(y => y.SchoolId == school);

    public IQueryable<SourceStudent> Students(Guid school, Guid year, DateTime now) =>
        db.Database.SqlQuery<SourceStudent>($"""
            SELECT e.Id, e.StudentId, e.SchoolStudentId, student.FullName AS Name, member.StudentCode,
                p.Id AS PlacementId, p.EffectiveFrom, p.EffectiveTo, s.Id AS SectionId, s.Name AS Section,
                g.Id AS GradeId, g.Name AS Grade, g.NumericLevel, p.PlacementCount,
                e.Version AS EnrollmentVersion, member.Version AS MembershipVersion,
                s.Version AS SectionVersion, g.Version AS GradeVersion,
                CAST(CASE WHEN s.Status='Active' AND g.Status='Active' THEN 1 ELSE 0 END AS bit) AS ActiveSection
            FROM dbo.StudentEnrollments e
            JOIN dbo.SchoolStudents member ON member.Id=e.SchoolStudentId AND member.SchoolId=e.SchoolId
                AND member.StudentId=e.StudentId AND member.Status='Enrolled'
            JOIN dbo.Students student ON student.Id=e.StudentId
            OUTER APPLY (
                SELECT TOP (1) p.Id,p.SectionId,p.EffectiveFrom,p.EffectiveTo,COUNT(*) OVER () AS PlacementCount
                FROM dbo.EnrollmentPlacements p
                WHERE p.EnrollmentId=e.Id AND p.SchoolId=e.SchoolId AND p.AcademicYearId=e.AcademicYearId
                    AND p.EffectiveFrom <= {now} AND (p.EffectiveTo IS NULL OR p.EffectiveTo > {now})
                ORDER BY p.EffectiveFrom DESC,p.Id
            ) p
            LEFT JOIN dbo.Sections s ON s.Id=p.SectionId AND s.SchoolId=e.SchoolId AND s.AcademicYearId=e.AcademicYearId
            LEFT JOIN dbo.Grades g ON g.Id=s.GradeId AND g.SchoolId=e.SchoolId
            WHERE e.SchoolId={school} AND e.AcademicYearId={year} AND e.Status='Enrolled'
                AND e.EndedAt IS NULL AND e.EnrolledAt <= {now}
            """);

    public IQueryable<Destination> Destinations(Guid school, Guid year) =>
        from section in db.Set<Section>()
        join grade in db.Set<Grade>() on section.GradeId equals grade.Id
        where section.SchoolId == school && section.AcademicYearId == year &&
            section.Status == "Active" && grade.Status == "Active"
        orderby grade.NumericLevel, grade.Name, section.Name, section.Id
        select new Destination(section.Id, grade.Id, grade.NumericLevel, grade.Name, section.Name, section.Version, grade.Version);

    public static bool ValidYears(AcademicYear? source, AcademicYear? target) =>
        source is { Status: "Active" } && target is { Status: "Upcoming" } && target.StartDate > source.EndDate;

    public async Task<Plan?> Prepare(Guid school, Guid sourceId, Guid targetId, IReadOnlyList<Choice> choices, CancellationToken ct)
    {
        var years = await Years(school).Where(y => y.Id == sourceId || y.Id == targetId).ToListAsync(ct);
        var source = years.SingleOrDefault(y => y.Id == sourceId);
        var target = years.SingleOrDefault(y => y.Id == targetId);
        if (source is null || target is null || !ValidYears(source, target)) return null;
        var keys = choices.Select(choice => choice.EnrollmentId).ToArray();
        var students = (await Students(school, source.Id, DateTime.UtcNow).Where(row => keys.Contains(row.Id))
            .ToListAsync(ct)).ToDictionary(row => row.Id);
        var studentIds = students.Values.Select(row => row.StudentId).ToArray();
        var destinations = (await Destinations(school, target.Id).ToListAsync(ct)).ToDictionary(row => row.Id);
        var grades = (await db.Set<Grade>().Where(g => g.SchoolId == school && g.Status == "Active" && g.NumericLevel != null)
            .Select(g => new { g.Id, Level = g.NumericLevel!.Value }).ToListAsync(ct)).ToLookup(g => (int)g.Level, g => g.Id);
        var decided = (await db.Set<PromotionDecision>().Where(row => row.SchoolId == school && keys.Contains(row.SourceEnrollmentId))
            .Select(row => row.SourceEnrollmentId).ToListAsync(ct)).ToHashSet();
        var existing = (await db.Set<StudentEnrollment>().Where(row => row.SchoolId == school &&
            row.AcademicYearId == target.Id && studentIds.Contains(row.StudentId)).Select(row => row.StudentId).ToListAsync(ct)).ToHashSet();
        var graduates = (await PromotionRules.Graduates(db, school, source.StartDate).Where(id => studentIds.Contains(id))
            .ToListAsync(ct)).ToHashSet();
        var later = (await (from enrollment in db.Set<StudentEnrollment>()
                            join year in db.Set<AcademicYear>() on enrollment.AcademicYearId equals year.Id
                            where studentIds.Contains(enrollment.StudentId) && year.StartDate > source.EndDate
                            select enrollment.StudentId).Distinct().ToListAsync(ct)).ToHashSet();
        var overlapping = (await (from enrollment in db.Set<StudentEnrollment>()
                                  join year in db.Set<AcademicYear>() on enrollment.AcademicYearId equals year.Id
                                  where enrollment.SchoolId != school && studentIds.Contains(enrollment.StudentId) &&
                                      enrollment.Status == "Enrolled" && enrollment.EndedAt == null &&
                                      year.StartDate <= target.EndDate && year.EndDate >= target.StartDate
                                  select enrollment.StudentId).Distinct().ToListAsync(ct)).ToHashSet();

        var entries = new List<Entry>();
        foreach (var choice in choices.OrderBy(c => c.EnrollmentId))
        {
            students.TryGetValue(choice.EnrollmentId, out var student);
            destinations.TryGetValue(choice.SectionId ?? Guid.Empty, out var destination);
            string? error;
            if (student is null || student.PlacementCount != 1 || !student.ActiveSection)
                error = "التسجيل أو الشعبة الحالية غير مؤهلين.";
            else if (decided.Contains(student.Id) || graduates.Contains(student.StudentId))
                error = "يوجد قرار سابق لهذا التسجيل أو حالة تخرّج سارية.";
            else if (choice.Outcome is "Promote" or "Repeat")
            {
                error = (existing.Contains(student.StudentId), overlapping.Contains(student.StudentId)) switch
                {
                    (true, _) => "يوجد تسجيل في السنة المستهدفة.",
                    (_, true) => "يوجد تسجيل متداخل.",
                    _ => DestinationError(student, destination, choice.Outcome, grades)
                };
            }
            else if (choice.SectionId.HasValue) error = "هذا القرار لا يتطلب شعبة مستهدفة.";
            else if (choice.Outcome == "Graduate")
                error = student.NumericLevel != FinalGrade ? "التخرّج متاح لطلبة الصف الثاني عشر فقط."
                    : later.Contains(student.StudentId) ? "يوجد تسجيل لاحق يمنع التخرّج." : null;
            else error = choice.Outcome == "Exclude" ? null : "القرار غير صالح.";
            entries.Add(new Entry(choice, student, destination, error));
        }
        return new Plan(source, target, entries);
    }

    private static string? DestinationError(SourceStudent student, Destination? target, string outcome, ILookup<int, Guid> grades)
    {
        if (outcome == "Promote" && (student.NumericLevel is null or FinalGrade || grades[student.NumericLevel.Value + 1].Count() != 1))
            return "تسلسل الصف التالي غير متاح أو غير محدد.";
        if (target is null) return "اختر شعبة مستهدفة صالحة.";
        var wanted = outcome == "Repeat" ? student.GradeId : grades[student.NumericLevel!.Value + 1].Single();
        return target.GradeId == wanted ? null : "الشعبة المستهدفة لا تطابق الصف المطلوب.";
    }

    public sealed record Choice(Guid EnrollmentId, string Outcome, Guid? SectionId);
    public sealed record SourceStudent(Guid Id, Guid StudentId, Guid SchoolStudentId, string Name, string StudentCode,
        Guid? PlacementId, DateTime? EffectiveFrom, DateTime? EffectiveTo, Guid? SectionId, string? Section,
        Guid? GradeId, string? Grade, byte? NumericLevel, int? PlacementCount, byte[] EnrollmentVersion,
        byte[] MembershipVersion, byte[]? SectionVersion, byte[]? GradeVersion, bool ActiveSection);
    public sealed record Destination(Guid Id, Guid GradeId, byte? NumericLevel, string Grade, string Section, byte[] Version, byte[] GradeVersion);
    public sealed record Entry(Choice Choice, SourceStudent? Student, Destination? Destination, string? Error);
    public sealed record Plan(AcademicYear Source, AcademicYear Target, List<Entry> Entries)
    {
        public bool Ready => Entries.Count > 0 && Entries.All(row => row.Error is null);
        public string Fingerprint() => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { Source.Version, TargetVersion = Target.Version, Entries })));
    }
}

