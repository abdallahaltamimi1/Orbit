using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Records;

/// <summary>A tool with its fixed identity. Subclasses only implement the query.</summary>
public abstract class RecordTool(string name, AiRole role, string purpose, params RecordParameter[] parameters) : IRecordTool
{
    public string Name { get; } = name;
    public AiRole Role { get; } = role;
    public string Purpose { get; } = purpose;
    public IReadOnlyList<RecordParameter> Parameters { get; } = parameters;
    public virtual IReadOnlyList<string> Columns => [];
    public abstract Task<RecordOutcome> RunAsync(RecordContext context, RecordArguments arguments, CancellationToken ct);

    /// <summary>The answer when the caller no longer holds the role's scope (it is re-checked in the database on every call).</summary>
    protected static RecordOutcome NoAccess(RecordContext c) =>
        RecordOutcome.Ask("لا يمكن عرض هذه السجلات لحسابك حاليًا.", "These records are not available for your account right now.");

    /// <summary>A student without a class this year has no class records. Saying "no assignments" would sound as if somebody had looked.</summary>
    protected static RecordOutcome NotPlaced(RecordContext c) => c.SchoolId is null ? NoAccess(c) : RecordOutcome.Ask(
        "حسابك غير مرتبط بشعبة دراسية نشطة حاليًا، لذلك لا توجد سجلات صفية أعرضها. راجع إدارة مدرستك إذا كان يفترض أن تكون في شعبة.",
        "Your account is not in an active class at the moment, so there are no class records to show. Ask your school's administration if you should be in a class.");

    // Without one clear school (none or several) nobody has looked at the classes, so the answer says nothing about them.
    protected static RecordOutcome NothingTaught(RecordContext c) => c.SchoolId is null ? NoAccess(c) : RecordOutcome.Ask(
        "لا توجد شعب مسندة إليك في سنة دراسية نشطة حاليًا، لذلك لا توجد سجلات أعرضها.",
        "No classes are assigned to you in an active academic year at the moment, so there are no records to show.");

    protected static RecordOutcome NoYear(RecordContext c) => RecordOutcome.Ask("لا توجد سنة دراسية نشطة في مدرستك.", "Your school has no active academic year.");
}

/// <summary>
/// The caller's scope, re-read from the database on every call through the services the pages themselves use: an active platform admin
/// (<see cref="AiAdminAccess"/>), an active manager of an approved school (<see cref="SchoolAccess"/>), a teacher's own active teaching
/// assignments (<see cref="SchoolChannelAccess.Assignments"/>), and a student's own current placement (the same rule as the student timetable).
/// </summary>
public sealed class RecordScopes(OrbitIdentityContext db, SchoolAccess schools, SchoolChannelAccess channels, AiAdminAccess admins)
{
    public OrbitIdentityContext Db => db;
    public SchoolChannelAccess Channels => channels;

    public Task<bool> AdminAsync(RecordContext c, CancellationToken ct) =>
        c.Who.Role == AiRole.PlatformAdmin ? admins.IsActiveAdminAsync(c.UserId, ct) : Task.FromResult(false);

    public sealed record ManagerScope(Guid SchoolId, Guid? YearId, string? YearName);

    /// <summary>The manager's own school (from the server-resolved identity) and its active academic year; null when not an active manager.</summary>
    public async Task<ManagerScope?> ManagerAsync(RecordContext c, CancellationToken ct)
    {
        if (c.Who.Role != AiRole.SchoolAdmin || c.SchoolId is not { } school || !await schools.IsManagerAsync(school, c.UserId, ct)) return null;
        var year = await db.Set<AcademicYear>().AsNoTracking().Where(y => y.SchoolId == school && y.Status == "Active")
            .Select(y => new { y.Id, y.Name }).SingleOrDefaultAsync(ct);
        return new ManagerScope(school, year?.Id, year?.Name);
    }

    /// <summary>The teacher's own active assignments in their one school (active year, active section, grade and subject).</summary>
    public async Task<IReadOnlyList<SchoolChannelAccess.ChannelAssignment>> TeacherAsync(RecordContext c, CancellationToken ct)
    {
        if (c.Who.Role != AiRole.Teacher || c.SchoolId is not { } school) return [];
        return (await channels.Assignments(c.UserId, ct)).Where(a => a.SchoolId == school).ToList();
    }

    public sealed record StudentScope(Guid StudentId, Guid SchoolId, Guid YearId, Guid EnrollmentId, Guid SectionId, string Grade, string Section);

    /// <summary>The student's own current enrollment and single current placement in the active year of their school; null otherwise.</summary>
    /// <summary>
    /// A student's access to their OWN personal AI lessons. Unlike school records, these do not need a school: an independent student
    /// learns with ORBIT too. Re-checked on every call: the Student role, an active account and a student profile. The sessions are then
    /// read with the same rule as the learning page (StudentAiLearningService.HistoryAsync): this user, and the school the request runs in
    /// (none for an independent student), so an enrolled student never sees lessons made under another school.
    /// </summary>
    public async Task<bool> PersonalLearnerAsync(RecordContext c, CancellationToken ct) =>
        c.Who.Role == AiRole.Student && Guid.TryParse(c.Who.UserId, out var user) && user == c.UserId &&
        await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.Students student
            JOIN dbo.AspNetUsers account ON account.Id = student.UserId AND account.AccountStatus = 'Active'
            WHERE student.UserId = {c.UserId}
            """).AnyAsync(ct);

    public async Task<StudentScope?> StudentAsync(RecordContext c, CancellationToken ct)
    {
        if (c.Who.Role != AiRole.Student || c.SchoolId is not { } school) return null;
        var now = c.UtcNow;
        var rows = await db.Database.SqlQuery<StudentScope>($"""
            SELECT student.Id AS StudentId, e.SchoolId, e.AcademicYearId AS YearId, e.Id AS EnrollmentId, p.SectionId,
                   p.GradeNameSnapshot AS Grade, p.SectionNameSnapshot AS Section
            FROM dbo.Students student
            JOIN dbo.AspNetUsers account ON account.Id = student.UserId AND account.AccountStatus = 'Active'
            JOIN dbo.StudentEnrollments e ON e.StudentId = student.Id AND e.SchoolId = {school} AND e.Status = 'Enrolled'
                AND e.EndedAt IS NULL AND e.EnrolledAt <= {now}
            JOIN dbo.SchoolStudents member ON member.Id = e.SchoolStudentId AND member.SchoolId = e.SchoolId
                AND member.StudentId = student.Id AND member.Status = 'Enrolled'
            JOIN dbo.Schools s ON s.Id = e.SchoolId AND s.Status = 'Approved'
            JOIN dbo.AcademicYears y ON y.Id = e.AcademicYearId AND y.SchoolId = e.SchoolId AND y.Status = 'Active'
            JOIN dbo.EnrollmentPlacements p ON p.SchoolId = e.SchoolId AND p.AcademicYearId = e.AcademicYearId AND p.EnrollmentId = e.Id
                AND p.EffectiveFrom <= {now} AND (p.EffectiveTo IS NULL OR p.EffectiveTo > {now})
            JOIN dbo.Sections section ON section.Id = p.SectionId AND section.SchoolId = e.SchoolId
                AND section.AcademicYearId = e.AcademicYearId AND section.Status = 'Active'
            WHERE student.UserId = {c.UserId}
            """).ToListAsync(ct);
        return rows.Count == 1 ? rows[0] : null;   // no placement, or an ambiguous one, gives no access (same as the timetable page)
    }

    /// <summary>The students currently placed in the given sections of one school (names only, for scope checks and choices).</summary>
    public async Task<List<PlacedStudent>> PlacedStudentsAsync(Guid schoolId, IReadOnlyCollection<Guid> sectionIds, DateTime now, CancellationToken ct)
    {
        if (sectionIds.Count == 0) return [];
        var all = await db.Database.SqlQuery<PlacedStudent>($"""
            SELECT e.Id AS EnrollmentId, p.Id AS PlacementId, p.SectionId, student.Id AS StudentId, student.FullName AS Name,
                   member.StudentCode AS Code, CONCAT(g.Name, N' ', s.Name) AS Class
            FROM dbo.EnrollmentPlacements p
            JOIN dbo.StudentEnrollments e ON e.Id = p.EnrollmentId AND e.SchoolId = p.SchoolId AND e.AcademicYearId = p.AcademicYearId
            JOIN dbo.SchoolStudents member ON member.Id = e.SchoolStudentId AND member.SchoolId = e.SchoolId
                AND member.StudentId = e.StudentId AND member.Status = 'Enrolled'
            JOIN dbo.Students student ON student.Id = e.StudentId
            JOIN dbo.AcademicYears y ON y.Id = p.AcademicYearId AND y.SchoolId = p.SchoolId AND y.Status = 'Active'
            JOIN dbo.Sections s ON s.Id = p.SectionId AND s.SchoolId = p.SchoolId AND s.AcademicYearId = p.AcademicYearId AND s.Status = 'Active'
            JOIN dbo.Grades g ON g.Id = s.GradeId AND g.SchoolId = s.SchoolId AND g.Status = 'Active'
            WHERE p.SchoolId = {schoolId} AND e.Status = 'Enrolled' AND e.EndedAt IS NULL AND e.EnrolledAt <= {now}
              AND p.EffectiveFrom <= {now} AND (p.EffectiveTo IS NULL OR p.EffectiveTo > {now})
            ORDER BY student.FullName, student.Id
            """).ToListAsync(ct);
        return all.Where(x => sectionIds.Contains(x.SectionId)).ToList();
    }

    /// <summary>The names of the people ORBIT knows (students, teachers, accounts), for the answer check only: no model ever receives this list.</summary>
    public Task<List<string>> KnownPersonNamesAsync(CancellationToken ct) => db.Database.SqlQuery<string>($"""
        SELECT FullName AS [Value] FROM dbo.Students UNION SELECT FullName FROM dbo.Teachers UNION SELECT DisplayName FROM dbo.AspNetUsers
        """).ToListAsync(ct);

    public sealed record PlacedStudent(Guid EnrollmentId, Guid PlacementId, Guid SectionId, Guid StudentId, string Name, string Code, string Class);

    /// <summary>Dates are shown in the school's time zone (ORBIT schools default to Asia/Amman).</summary>
    public static string LocalDate(DateTimeOffset value)
    {
        try { return RecordArgs.Date(TimeZoneInfo.ConvertTime(value, TimeZoneInfo.FindSystemTimeZoneById("Asia/Amman")).DateTime); }
        catch (TimeZoneNotFoundException) { return RecordArgs.Date(value.UtcDateTime); }
    }

    /// <summary>
    /// The school day that words such as "Sunday", "اليوم" or "tomorrow" mean: 0 is Sunday, 4 is Thursday, 5 and 6 are the weekend. Null when they name no day.
    /// "Today" is the day in Amman, not on the server.
    /// </summary>
    public static int? DayNumber(string words, DateTime utcNow)
    {
        var today = (int)TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), AmmanTime.Zone).DayOfWeek;
        var said = new Chat.ChatWords(words);
        if (said.Has(["today", "اليوم", "هاليوم"])) return today;
        if (said.Has(["tomorrow", "بكرا", "بكره", "غدا "])) return (today + 1) % 7;
        string[][] names = [["sunday", "أحد "], ["monday", "اثنين", "اتنين", "تنين"], ["tuesday", "ثلاثاء", "تلاتا"], ["wednesday", "أربعاء", "أربعا "], ["thursday", "خميس"], ["friday", "جمعة"], ["saturday", "سبت"]];
        var day = Array.FindIndex(names, name => said.Has(name));
        return day < 0 ? null : day;
    }

    public static string Day(int day, bool arabic) => (arabic
        ? new[] { "الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة", "السبت" }
        : new[] { "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday" }).ElementAtOrDefault(day) ?? day.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
