using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

using Orbit.Web.Areas.School.Models.AcademicYears;

namespace Orbit.Web.Areas.School.Controllers;

[Area("School")]
[Authorize(Roles = "School")]
[AutoValidateAntiforgeryToken]
[Route("schools/{schoolId:guid}/academic-years")]
public sealed partial class AcademicYearsController(OrbitIdentityContext db, SchoolAccess access, UserManager<OrbitUser> users, SubscriptionEntitlements entitlements, AccountMail mail) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(Guid schoolId, Guid? year, string? tab, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        var years = await ReadYears(schoolId, ct);
        // Only what the page shows; nothing is activated here. The active year comes first in the list, so it is the default.
        var selected = year is null ? years.FirstOrDefault() : years.FirstOrDefault(row => row.Id == year);
        if (selected is null) return year is null ? View() : NotFound();
        // The year list keeps the open tab: choosing another year on the Teachers tab shows that year's teachers.
        if (tab is "roster" or "teachers" or "timetables" or "planning")
            return LocalRedirect($"/schools/{schoolId}/academic-years/{selected.Id}/{tab}");
        return View("Sections", await ReadGradesPage(schoolId, selected, ct) with { Years = years });
    }

    [HttpPost("save")]
    public async Task<IActionResult> Save(Guid schoolId, YearInput input, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        var name = input.Name?.Trim() ?? "";
        var normalized = name.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        FormValidation.CheckText(ModelState, nameof(input.Name), normalized, 100);
        if (name.Length > 100 && normalized.Length <= 100) ModelState.AddModelError(nameof(input.Name), FormValidation.Length(100));
        if (input.StartDate is null) ModelState.AddModelError(nameof(input.StartDate), FormValidation.Required);
        if (input.EndDate is null) ModelState.AddModelError(nameof(input.EndDate), FormValidation.Required);
        if (input.EndDate <= input.StartDate)
            ModelState.AddModelError(nameof(input.EndDate), Say("يجب أن يكون تاريخ النهاية بعد تاريخ البداية.", "The end date must be after the start date."));
        if (!ModelState.IsValid || input.StartDate is null || input.EndDate is null)
            return BadRequest(Say("اسم السنة الدراسية أو تواريخها غير صالحة.", "Invalid academic year name or dates."));
        var rows = await ReadYears(schoolId, ct);
        var old = input.Id is Guid id ? rows.SingleOrDefault(row => row.Id == id) : null;
        if (input.Id is not null && old is null) return NotFound();
        if (old is not null && (old.Status == "Archived" || Convert.ToHexString(old.Version) != input.Version))
            return Conflict(Say("السنة مؤرشفة أو تغيّرت. أعد تحميل الصفحة وحاول مجددًا.", "The year is archived or changed. Reload and retry."));
        if (old?.Status == "Active" && (old.Name != name ||
            (old.StartDate != input.StartDate || old.EndDate != input.EndDate) && !input.Confirmed))
            return Conflict(Say("اسم السنة النشطة للقراءة فقط. أكّد أي تغيير في التواريخ.", "An active year name is read-only. Confirm any date change."));
        if (rows.Any(row => row.Id != input.Id && (row.NormalizedName == normalized ||
            row.Status != "Archived" && row.StartDate <= input.EndDate && input.StartDate <= row.EndDate)))
            return Conflict(Say("الاسم مستخدم أو تتداخل التواريخ مع سنة أخرى غير مؤرشفة.", "The name already exists or overlaps another non-archived year."));

        var saved = input.Id;
        if (old is null)
        {
            var added = db.Add(new AcademicYear
            {
                SchoolId = schoolId,
                Name = name,
                NormalizedName = normalized,
                StartDate = input.StartDate.Value,
                EndDate = input.EndDate.Value
            });
            await db.SaveChangesAsync(ct);
            saved = added.Entity.Id;
        }
        else
        {
            var updated = await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE dbo.AcademicYears SET Name = {name}, NormalizedName = {normalized},
                    StartDate = {input.StartDate}, EndDate = {input.EndDate}, UpdatedAt = SYSUTCDATETIME()
                WHERE SchoolId = {schoolId} AND Id = {old.Id} AND Version = {old.Version}
                """, ct);
            if (updated != 1) return Conflict(Say("تغيّرت السنة. أعد تحميل الصفحة وحاول مجددًا.", "The year changed. Reload and retry."));
        }
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Index), new { schoolId, year = saved, tab = input.Tab });
    }

    [HttpPost("{yearId:guid}/activate")]
    public async Task<IActionResult> Activate(Guid schoolId, Guid yearId, string version, bool confirmed, CancellationToken ct, string? tab = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        var candidate = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (candidate is null) return NotFound();
        if (!confirmed || candidate.Status != "Upcoming" || Convert.ToHexString(candidate.Version) != version)
            return Conflict(Say("أكّد تفعيل السنة القادمة الحالية.", "Confirm activation of the current upcoming year."));
        // Activation archives the current year, and archived years are read-only: promotion (Active source -> Upcoming target) and
        // promotion corrections become impossible. So a new year is activated only once every student still enrolled in the current
        // year has a promotion decision (promote, repeat, graduate or exclude). A school with no enrolled students is not blocked.
        var undecided = await db.Database.SqlQuery<int>($"""
            SELECT COUNT(*) AS [Value]
            FROM dbo.StudentEnrollments enrollment
            JOIN dbo.AcademicYears activeYear ON activeYear.Id = enrollment.AcademicYearId AND activeYear.SchoolId = enrollment.SchoolId
            WHERE enrollment.SchoolId = {schoolId} AND activeYear.Status = 'Active' AND enrollment.Status = 'Enrolled'
              AND NOT EXISTS (SELECT 1 FROM dbo.PromotionDecisions decision
                              WHERE decision.SchoolId = enrollment.SchoolId AND decision.SourceEnrollmentId = enrollment.Id)
            """).SingleAsync(ct);
        if (undecided > 0)
            return Conflict(Say(
                $"لا يمكن تفعيل السنة الجديدة قبل ترفيع الطلاب: {undecided} طالبًا في السنة الحالية بلا قرار ترفيع. أكمل الترفيع من صفحة ترفيع الطلاب أولًا، لأن تفعيل السنة يؤرشف السنة الحالية ويجعلها للقراءة فقط.",
                $"Promote students before activating the new year: {undecided} students in the current year have no promotion decision. Complete promotion first, because activation archives the current year and makes it read-only."));
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.AcademicYears
            SET Status = 'Archived', ArchivedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME()
            WHERE SchoolId = {schoolId} AND Status = 'Active';

            UPDATE dbo.AcademicYears
            SET Status = 'Active', ActivatedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME()
            WHERE SchoolId = {schoolId} AND Id = {yearId} AND Status = 'Upcoming' AND Version = {candidate.Version};
            IF @@ROWCOUNT <> 1 THROW 51002, 'Year changed during activation.', 1;
            """, ct);
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Index), new { schoolId, year = yearId, tab });
    }

    /// <summary>The student roster without a chosen year opens the active year's roster (or the year list when no year is active).</summary>
    [HttpGet("roster")]
    public async Task<IActionResult> CurrentRoster(Guid schoolId, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        var active = (await ReadYears(schoolId, ct)).FirstOrDefault(year => year.Status == "Active");
        return LocalRedirect(active is null ? $"/schools/{schoolId}/academic-years" : $"/schools/{schoolId}/academic-years/{active.Id}/roster");
    }

    [HttpGet("{yearId:guid}/roster")]
    public async Task<IActionResult> Roster(Guid schoolId, Guid yearId, string? search, string? status, Guid? sectionId, int page, CancellationToken ct, Guid? gradeId = null)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        var years = await ReadYears(schoolId, ct);
        var year = years.SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        search = search?.Trim();
        if (search?.Length > 160 || page > 100000 ||
            status is not (null or "" or "Enrolled" or "Withdrawn" or "TransferredOut" or "Completed"))
            return BadRequest();
        page = Math.Max(1, page);
        const int pageSize = 20;
        var filterSections = await (from section in db.Set<Section>().AsNoTracking()
                                    join grade in db.Set<Grade>().AsNoTracking() on section.GradeId equals grade.Id
                                    where section.SchoolId == schoolId && grade.SchoolId == schoolId && section.AcademicYearId == yearId
                                    orderby grade.NumericLevel, grade.Name, section.Name, section.Id
                                    select new RosterSectionFilter(section.Id, grade.Id, grade.Name, section.Name)).ToListAsync(ct);
        // Switching grades can submit a section from the previous grade. Only reset known local choices.
        if (gradeId.HasValue && sectionId.HasValue && filterSections.Any(s => s.Id == sectionId && s.GradeId != gradeId))
            sectionId = null;
        var now = DateTime.UtcNow;
        var rows = await db.Database.SqlQuery<RosterRow>($"""
            SELECT enrollment.Id, enrollment.Version, student.FullName, schoolStudent.StudentCode, enrollment.Status,
                   placement.GradeNameSnapshot, placement.SectionNameSnapshot
            FROM dbo.StudentEnrollments enrollment
            JOIN dbo.SchoolStudents schoolStudent ON schoolStudent.SchoolId = enrollment.SchoolId
                AND schoolStudent.Id = enrollment.SchoolStudentId AND schoolStudent.StudentId = enrollment.StudentId
            JOIN dbo.Students student ON student.Id = enrollment.StudentId
            OUTER APPLY (
                SELECT TOP (1) p.GradeNameSnapshot, p.SectionNameSnapshot, p.SectionId
                FROM dbo.EnrollmentPlacements p
                WHERE p.SchoolId = enrollment.SchoolId AND p.AcademicYearId = enrollment.AcademicYearId
                  AND p.EnrollmentId = enrollment.Id AND p.EffectiveFrom <= {now}
                  AND (p.EffectiveTo IS NULL OR p.EffectiveTo > {now})
                ORDER BY p.EffectiveFrom DESC, p.Id
            ) placement
            WHERE enrollment.SchoolId = {schoolId} AND enrollment.AcademicYearId = {yearId}
              AND ({search} IS NULL OR {search} = N'' OR CHARINDEX({search}, student.FullName) > 0 OR CHARINDEX({search}, schoolStudent.StudentCode) > 0)
              AND ({status} IS NULL OR {status} = '' OR enrollment.Status = {status})
              AND ({sectionId} IS NULL OR placement.SectionId = {sectionId})
              AND ({gradeId} IS NULL OR EXISTS (
                  SELECT 1 FROM dbo.Sections s WHERE s.Id = placement.SectionId AND s.GradeId = {gradeId}
                    AND s.SchoolId = enrollment.SchoolId AND s.AcademicYearId = enrollment.AcademicYearId))
            ORDER BY enrollment.CreatedAt DESC, enrollment.Id DESC
            OFFSET {(page - 1) * pageSize} ROWS FETCH NEXT {pageSize + 1} ROWS ONLY
            """).ToListAsync(ct);
        var hasNext = rows.Count > pageSize;
        if (hasNext) rows.RemoveAt(pageSize);
        var visibleIds = rows.Select(row => row.Id).ToArray();
        var history = await db.Set<EnrollmentPlacement>().AsNoTracking()
            .Where(row => row.SchoolId == schoolId && row.AcademicYearId == yearId && visibleIds.Contains(row.EnrollmentId))
            .OrderByDescending(row => row.EffectiveFrom).ThenByDescending(row => row.Id)
            .Select(row => new PlacementHistory(row.EnrollmentId, row.GradeNameSnapshot, row.SectionNameSnapshot,
                row.EffectiveFrom, row.EffectiveTo, row.Reason)).ToListAsync(ct);
        var students = new List<RosterStudent>();
        var destinations = new List<PlacementTarget>();
        if (year.Status != "Archived")
        {
            students = await db.Database.SqlQuery<RosterStudent>($"""
                SELECT ss.Id, student.FullName, ss.StudentCode
                FROM dbo.SchoolStudents ss JOIN dbo.Students student ON student.Id = ss.StudentId
                WHERE ss.SchoolId = {schoolId} AND ss.Status = 'Enrolled'
                  AND NOT EXISTS (SELECT 1 FROM dbo.StudentEnrollments e
                      WHERE e.SchoolId = {schoolId} AND e.AcademicYearId = {yearId} AND e.StudentId = ss.StudentId)
                ORDER BY ss.CreatedAt DESC, ss.Id DESC
                """).ToListAsync(ct);
            destinations = await db.Database.SqlQuery<PlacementTarget>($"""
                SELECT section.Id, grade.Id AS GradeId, grade.Name AS GradeName, section.Name AS SectionName
                FROM dbo.Sections section JOIN dbo.Grades grade ON grade.SchoolId = section.SchoolId AND grade.Id = section.GradeId
                WHERE section.SchoolId = {schoolId} AND section.AcademicYearId = {yearId}
                  AND section.Status = 'Active' AND grade.Status = 'Active'
                ORDER BY section.CreatedAt DESC, section.Id DESC
                """).ToListAsync(ct);
        }
        return View(new RosterPage(year, years, rows, students, destinations, history.ToLookup(item => item.EnrollmentId),
            filterSections, search, status, sectionId, page, hasNext, gradeId));
    }

    [HttpPost("{yearId:guid}/roster/save")]
    public async Task<IActionResult> SaveEnrollment(Guid schoolId, Guid yearId, EnrollmentInput input, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Forbid();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        if (year.Status == "Archived") return Conflict(Say("السنة المؤرشفة للقراءة فقط.", "Archived years are read-only."));
        var reason = input.Reason?.Trim();
        var isMove = input.EnrollmentId.HasValue;
        if (!input.Confirmed) ModelState.AddModelError(nameof(input.Confirmed), ServerText.Say("أكّد عملية التسجيل.", "Confirm the enrollment."));
        if (input.GradeId == Guid.Empty) ModelState.AddModelError(nameof(input.GradeId), FormValidation.Select);
        if (input.SectionId == Guid.Empty) ModelState.AddModelError(nameof(input.SectionId), FormValidation.Select);
        if (isMove && string.IsNullOrEmpty(reason)) ModelState.AddModelError(nameof(input.Reason), FormValidation.Required);
        if (!isMove && (input.SchoolStudentId is null || input.SchoolStudentId == Guid.Empty))
            ModelState.AddModelError(nameof(input.SchoolStudentId), FormValidation.Select);
        if (!ModelState.IsValid || !input.Confirmed || input.SectionId == Guid.Empty || input.GradeId == Guid.Empty ||
            (isMove ? input.SchoolStudentId.HasValue || string.IsNullOrEmpty(reason) ||
                input.Version is not { Length: 16 } || !input.Version.All(Uri.IsHexDigit)
                : input.SchoolStudentId is null || input.SchoolStudentId == Guid.Empty))
            return BadRequest(Say("راجع بيانات التسجيل وأكّد العملية.", "Check the enrollment details and confirm."));

        var target = await ReadPlacementTarget(schoolId, yearId, input.GradeId, input.SectionId, ct);
        if (target is null) return this.FieldError(nameof(input.SectionId), Say("الصف والشعبة غير متاحين في هذه السنة الدراسية.", "The grade and section are not available in this academic year."));

        var enrollmentId = input.EnrollmentId ?? Guid.NewGuid();
        Guid? previous = null;
        var now = await db.Database.SqlQuery<DateTime>($"SELECT CAST(SYSUTCDATETIME() AS datetime2(3)) AS [Value]").SingleAsync(ct);
        if (isMove)
        {
            var enrollment = await db.Database.SqlQuery<EnrollmentState>($"""
                SELECT Status, EndedAt, Version FROM dbo.StudentEnrollments
                WHERE Id = {enrollmentId} AND SchoolId = {schoolId} AND AcademicYearId = {yearId}
                """).SingleOrDefaultAsync(ct);
            if (enrollment is null) return NotFound();
            if (enrollment.Status != "Enrolled" || enrollment.EndedAt is not null ||
                Convert.ToHexString(enrollment.Version) != input.Version)
                return Conflict(Say("التسجيل مغلق أو تغيّر. أعد تحميل الصفحة.", "The enrollment is closed or has changed. Reload the page."));

            var latest = await db.Database.SqlQuery<PlacementState>($"""
                SELECT TOP (1) Id, SectionId, EffectiveFrom, EffectiveTo
                FROM dbo.EnrollmentPlacements
                WHERE EnrollmentId = {enrollmentId} AND SchoolId = {schoolId} AND AcademicYearId = {yearId}
                ORDER BY EffectiveFrom DESC, Id DESC
                """).SingleOrDefaultAsync(ct);
            if (latest is not null)
            {
                if (latest.EffectiveFrom >= now || latest.EffectiveTo > now ||
                    latest.EffectiveTo is null && latest.SectionId == target.Id)
                    return Conflict(Say("الشعبة لم تتغير أو توجد شعبة مجدولة.", "The section did not change, or a section change is already scheduled."));
                previous = latest.Id;
                if (latest.EffectiveTo is null)
                    await db.Database.ExecuteSqlInterpolatedAsync($"""
                        UPDATE dbo.EnrollmentPlacements SET EffectiveTo = {now}
                        WHERE Id = {latest.Id} AND SchoolId = {schoolId} AND AcademicYearId = {yearId} AND EnrollmentId = {enrollmentId}
                        """, ct);
            }
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE dbo.StudentEnrollments SET UpdatedAt = {now}
                WHERE Id = {enrollmentId} AND SchoolId = {schoolId} AND AcademicYearId = {yearId}
                """, ct);
        }
        else
        {
            var student = await db.Database.SqlQuery<Guid>($"""
                SELECT StudentId AS [Value] FROM dbo.SchoolStudents
                WHERE Id = {input.SchoolStudentId} AND SchoolId = {schoolId} AND Status = 'Enrolled'
                """).SingleOrDefaultAsync(ct);
            if (student == Guid.Empty) return NotFound();
            if (await PromotionRules.Graduates(db, schoolId, year.StartDate).ContainsAsync(student, ct))
                return Conflict(Say("توجد حالة تخرّج سارية لهذا الطالب.", "This student already has an active graduation record."));
            if (await db.Database.SqlQuery<int>($"""
                SELECT 1 AS [Value] FROM dbo.StudentEnrollments
                WHERE SchoolId = {schoolId} AND AcademicYearId = {yearId}
                  AND (StudentId = {student} OR SchoolStudentId = {input.SchoolStudentId})
                """).AnyAsync(ct))
                return Conflict(Say("الطالب مسجل بالفعل في هذه السنة الدراسية.", "The student is already enrolled in this academic year."));
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT dbo.StudentEnrollments (Id, SchoolId, AcademicYearId, SchoolStudentId, StudentId, EnrolledAt)
                VALUES ({enrollmentId}, {schoolId}, {yearId}, {input.SchoolStudentId}, {student}, {now})
                """, ct);
        }

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT dbo.EnrollmentPlacements
                (SchoolId, AcademicYearId, EnrollmentId, SectionId, EffectiveFrom, PreviousPlacementId,
                 GradeNameSnapshot, SectionNameSnapshot, Reason, ActorId)
            VALUES ({schoolId}, {yearId}, {enrollmentId}, {target.Id}, {now}, {previous},
                {target.GradeName}, {target.SectionName}, {reason}, {actor})
            """, ct);
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Roster), new { schoolId, yearId });
    }

    private Task<PlacementTarget?> ReadPlacementTarget(Guid schoolId, Guid yearId, Guid gradeId, Guid sectionId, CancellationToken ct) =>
        db.Database.SqlQuery<PlacementTarget>($"""
            SELECT section.Id, grade.Id AS GradeId, grade.Name AS GradeName, section.Name AS SectionName
            FROM dbo.Sections section JOIN dbo.Grades grade ON grade.SchoolId = section.SchoolId AND grade.Id = section.GradeId
            WHERE section.Id = {sectionId} AND section.GradeId = {gradeId}
              AND section.SchoolId = {schoolId} AND section.AcademicYearId = {yearId}
              AND section.Status = 'Active' AND grade.Status = 'Active'
            """).SingleOrDefaultAsync(ct);







    private sealed record EnrollmentState(string Status, DateTime? EndedAt, byte[] Version);
    private sealed record PlacementState(Guid Id, Guid SectionId, DateTime EffectiveFrom, DateTime? EffectiveTo);



    private async Task<bool> LockAndAuthorize(Guid schoolId, CancellationToken ct)
    {
        // A school-row update lock serializes year writers for this tenant.
        var locked = await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.Schools WITH (UPDLOCK, HOLDLOCK) WHERE Id = {schoolId}
            """).AnyAsync(ct);
        return locked && await Allowed(schoolId, ct);
    }

    private Task<bool> Allowed(Guid schoolId, CancellationToken ct) =>
        Guid.TryParse(users.GetUserId(User), out var userId) ? access.IsManagerAsync(schoolId, userId, ct) : Task.FromResult(false);

    private Task<List<YearRow>> ReadYears(Guid schoolId, CancellationToken ct) =>
        db.Set<AcademicYear>().AsNoTracking()
            .Where(year => year.SchoolId == schoolId)
            // The active year first, then upcoming, then archived years; newest first within each.
            .OrderBy(year => year.Status == "Active" ? 0 : year.Status == "Archived" ? 2 : 1)
            .ThenByDescending(year => year.StartDate).ThenBy(year => year.Id)
            .Select(year => new YearRow(year.Id, year.Name, year.NormalizedName, year.StartDate, year.EndDate, year.Status, year.Version))
            .ToListAsync(ct);




}
