using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

using static Orbit.Web.ServerText;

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

    /// <summary>The school's active grades that have a level, the only ones a student can be promoted into.</summary>
    public Task<List<GradeLevel>> GradeLevels(Guid school, CancellationToken ct) =>
        db.Set<Grade>().Where(g => g.SchoolId == school && g.Status == "Active" && g.NumericLevel != null)
            .Select(g => new GradeLevel(g.Id, g.Name, g.NumericLevel!.Value)).ToListAsync(ct);

    /// <summary>The one active grade a level higher. Null after the final grade, without a level, and when there is none or more than one.</summary>
    public static GradeLevel? NextGrade(byte? level, IEnumerable<GradeLevel> grades) =>
        level is null or FinalGrade ? null : grades.Where(g => g.Level == level + 1).Take(2).ToList() is [var only] ? only : null;

    /// <summary>
    /// What the page proposes for a student. It only fills in the form: the manager can change it, and <see cref="Prepare"/> checks whatever is sent.
    /// The proposed section has the same name as the present one, or is the only section of the grade. Otherwise the manager has to choose.
    /// </summary>
    public static Suggestion Suggest(SourceStudent student, IReadOnlyList<Destination> destinations, IReadOnlyList<GradeLevel> grades)
    {
        Guid? Match(Guid? grade)
        {
            var sections = destinations.Where(d => grade is not null && d.GradeId == grade).ToList();
            return (sections.FirstOrDefault(d => string.Equals(d.Section.Trim(), student.Section?.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? (sections.Count == 1 ? sections[0] : null))?.Id;
        }
        var next = NextGrade(student.NumericLevel, grades)?.Id;
        return new(Placed(student), student.NumericLevel == FinalGrade ? "Graduate" : "Promote", next, Match(next), Match(student.GradeId));
    }

    private static bool Placed(SourceStudent student) => student.PlacementCount == 1 && student.ActiveSection;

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
        var grades = await GradeLevels(school, ct);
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
            if (student is null || !Placed(student))
                error = Say("التسجيل أو الشعبة الحالية غير مؤهلين.", "The current enrollment or section is not eligible.");
            else if (decided.Contains(student.Id) || graduates.Contains(student.StudentId))
                error = Say("يوجد قرار سابق لهذا التسجيل أو حالة تخرّج سارية.", "This enrollment already has a decision, or the student has graduated.");
            else if (choice.Outcome is "Promote" or "Repeat")
            {
                error = (existing.Contains(student.StudentId), overlapping.Contains(student.StudentId)) switch
                {
                    (true, _) => Say("يوجد تسجيل في السنة المستهدفة.", "The student is already enrolled in the target year."),
                    (_, true) => Say("يوجد تسجيل متداخل.", "The student has an overlapping enrollment."),
                    _ => DestinationError(student, destination, choice.Outcome, grades)
                };
            }
            else if (choice.SectionId.HasValue) error = Say("هذا القرار لا يتطلب شعبة مستهدفة.", "This decision takes no target section.");
            else if (choice.Outcome == "Graduate")
                error = student.NumericLevel != FinalGrade ? Say("التخرّج متاح لطلبة الصف الثاني عشر فقط.", "Only students of grade twelve can graduate.")
                    : later.Contains(student.StudentId) ? Say("يوجد تسجيل لاحق يمنع التخرّج.", "A later enrollment prevents graduation.") : null;
            else error = choice.Outcome == "Exclude" ? null : Say("القرار غير صالح.", "The decision is not valid.");
            entries.Add(new Entry(choice, student, destination, error));
        }
        return new Plan(source, target, entries);
    }

    private static string? DestinationError(SourceStudent student, Destination? target, string outcome, IReadOnlyList<GradeLevel> grades)
    {
        var next = NextGrade(student.NumericLevel, grades);
        if (outcome == "Promote" && next is null) return Say("تسلسل الصف التالي غير متاح أو غير محدد.", "The next grade does not exist or is not clear.");
        if (target is null) return Say("اختر شعبة مستهدفة صالحة.", "Choose a valid target section.");
        return target.GradeId == (outcome == "Repeat" ? student.GradeId : next!.Id) ? null : Say("الشعبة المستهدفة لا تطابق الصف المطلوب.", "The target section does not belong to the required grade.");
    }

    public sealed record GradeLevel(Guid Id, string Name, byte Level);
    /// <param name="Eligible">False without one clear place in an active section: such a student cannot be decided yet.</param>
    public sealed record Suggestion(bool Eligible, string Outcome, Guid? NextGradeId, Guid? PromoteTo, Guid? RepeatIn);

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

