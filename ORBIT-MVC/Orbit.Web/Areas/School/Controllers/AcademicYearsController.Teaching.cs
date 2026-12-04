using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

using Orbit.Web.Areas.School.Models.AcademicYears;

namespace Orbit.Web.Areas.School.Controllers;

public sealed partial class AcademicYearsController
{
    [HttpGet("/schools/{schoolId:guid}/subjects")]
    public async Task<IActionResult> Subjects(Guid schoolId, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        var adopted = await db.Database.SqlQuery<SubjectRow>($"""
            SELECT Id, Name, Status, Version FROM dbo.SchoolSubjects
            WHERE SchoolId = {schoolId} ORDER BY CreatedAt DESC, Id DESC
            """).ToListAsync(ct);
        var available = await db.Database.SqlQuery<NamedOption>($"""
            SELECT c.Id, COALESCE(c.NameAr,c.NameEn) AS Name FROM dbo.SubjectCatalog c
            WHERE c.IsActive = 1 AND NOT EXISTS (
                SELECT 1 FROM dbo.SchoolSubjects s WHERE s.SchoolId = {schoolId} AND s.CatalogSubjectId = c.Id)
            ORDER BY Name, c.Id
            """).ToListAsync(ct);
        return View(new SubjectPage(adopted, available));
    }

    [HttpPost("/schools/{schoolId:guid}/subjects/adopt")]
    public async Task<IActionResult> AdoptSubject(Guid schoolId, Guid catalogId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        var name = await db.Database.SqlQuery<string>($"""
            SELECT COALESCE(NameAr,NameEn) AS [Value] FROM dbo.SubjectCatalog WHERE Id = {catalogId} AND IsActive = 1
            """).SingleOrDefaultAsync(ct);
        if (name is null) return BadRequest("المادة غير متاحة في الدليل.");
        var normalized = name.Normalize(NormalizationForm.FormKC).Trim().ToLowerInvariant();
        if (normalized.Length is < 1 or > 160) return BadRequest("اسم المادة في الدليل غير صالح.");
        var created = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT dbo.SchoolSubjects (SchoolId,CatalogSubjectId,Name,NormalizedName)
            SELECT {schoolId},{catalogId},{name},{normalized}
            WHERE NOT EXISTS (SELECT 1 FROM dbo.SchoolSubjects WHERE SchoolId = {schoolId}
              AND (CatalogSubjectId = {catalogId} OR NormalizedName = {normalized}))
            """, ct);
        if (created != 1) return Conflict("المادة معتمدة مسبقًا أو اسمها مستخدم.");
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Subjects), new { schoolId });
    }

    [HttpPost("/schools/{schoolId:guid}/subjects/{subjectId:guid}/status")]
    public async Task<IActionResult> SubjectStatus(Guid schoolId, Guid subjectId, string? version, bool archive, bool confirmed, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        if (!ModelState.IsValid || !confirmed || !ValidVersion(version)) return BadRequest("أكّد تغيير حالة المادة وأعد تحميل الصفحة عند الحاجة.");
        var subject = await db.Database.SqlQuery<SubjectRow>($"""
            SELECT Id, Name, Status, Version FROM dbo.SchoolSubjects WHERE SchoolId = {schoolId} AND Id = {subjectId}
            """).SingleOrDefaultAsync(ct);
        if (subject is null) return NotFound();
        var status = archive ? "Archived" : "Active";
        if (Convert.ToHexString(subject.Version) != version || subject.Status == status)
            return Conflict("حالة المادة تغيّرت. أعد تحميل الصفحة.");
        if (archive && await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.TeachingAssignments a
            JOIN dbo.AcademicYears y ON y.SchoolId = a.SchoolId AND y.Id = a.AcademicYearId
            WHERE a.SchoolId = {schoolId} AND a.SubjectId = {subjectId} AND a.Status = 'Active' AND y.Status <> 'Archived'
            """).AnyAsync(ct))
            return Conflict("لا يمكن أرشفة مادة لها تكليفات تدريس نشطة.");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.SchoolSubjects SET Status = {status}, UpdatedAt = SYSUTCDATETIME()
            WHERE SchoolId = {schoolId} AND Id = {subjectId} AND Version = {subject.Version}
            """, ct);
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Subjects), new { schoolId });
    }

    [HttpGet("{yearId:guid}/teachers")]
    public async Task<IActionResult> Teachers(Guid schoolId, Guid yearId, string? search, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        search = search?.Trim();
        if (search?.Length > 160) return BadRequest();
        var teachers = await db.Database.SqlQuery<TeacherRow>($"""
            SELECT roster.Id, teacher.FullName AS Name, roster.Status, roster.Version,
                   CAST(COALESCE(account.MustChangePassword, 0) AS bit) AS PendingFirstLogin
            FROM dbo.SchoolTeachers roster JOIN dbo.Teachers teacher ON teacher.Id = roster.TeacherId
            LEFT JOIN dbo.AspNetUsers account ON account.Id = teacher.UserId
            WHERE roster.SchoolId = {schoolId}
              AND ({search} IS NULL OR {search} = N'' OR CHARINDEX({search}, teacher.FullName) > 0)
            ORDER BY roster.CreatedAt DESC, roster.Id DESC
            """).ToListAsync(ct);
        return View(new TeacherList(year, teachers, search));
    }

    [HttpGet("{yearId:guid}/teachers/{teacherId:guid}")]
    public async Task<IActionResult> TeacherDetails(Guid schoolId, Guid yearId, Guid teacherId, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        var teacher = await ReadTeacher(schoolId, teacherId, ct);
        if (year is null || teacher is null) return NotFound();
        var assignments = await db.Database.SqlQuery<AssignmentRow>($"""
            SELECT a.Id, a.Status, a.Version, s.GradeId, a.SectionId, a.SubjectId,
                   s.Name AS SectionName, g.Name AS GradeName, subject.Name AS SubjectName
            FROM dbo.TeachingAssignments a
            JOIN dbo.Sections s ON s.SchoolId = a.SchoolId AND s.AcademicYearId = a.AcademicYearId AND s.Id = a.SectionId
            JOIN dbo.Grades g ON g.SchoolId = s.SchoolId AND g.Id = s.GradeId
            JOIN dbo.SchoolSubjects subject ON subject.SchoolId = a.SchoolId AND subject.Id = a.SubjectId
            WHERE a.SchoolId = {schoolId} AND a.AcademicYearId = {yearId} AND a.SchoolTeacherId = {teacherId}
            ORDER BY a.CreatedAt DESC, a.Id DESC
            """).ToListAsync(ct);
        var writable = year.Status != "Archived" && teacher.Status == "Active";
        var subjects = writable ? await db.Database.SqlQuery<NamedOption>($"""
            SELECT Id, Name FROM dbo.SchoolSubjects WHERE SchoolId = {schoolId} AND Status = 'Active'
            ORDER BY CreatedAt DESC, Id DESC
            """).ToListAsync(ct) : [];
        var sections = writable ? await db.Database.SqlQuery<PlacementTarget>($"""
            SELECT s.Id, g.Id AS GradeId, g.Name AS GradeName, s.Name AS SectionName
            FROM dbo.Sections s JOIN dbo.Grades g ON g.SchoolId = s.SchoolId AND g.Id = s.GradeId
            WHERE s.SchoolId = {schoolId} AND s.AcademicYearId = {yearId} AND s.Status = 'Active' AND g.Status = 'Active'
            ORDER BY s.CreatedAt DESC, s.Id DESC
            """).ToListAsync(ct) : [];
        return View(new TeacherDetail(year, teacher, assignments, subjects, sections));
    }

    [HttpPost("{yearId:guid}/teachers/{teacherId:guid}/assignments")]
    public async Task<IActionResult> SaveAssignment(Guid schoolId, Guid yearId, Guid teacherId, AssignmentInput input, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(User), out var actor)) return Forbid();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        var teacher = await ReadTeacher(schoolId, teacherId, ct);
        if (year is null || teacher is null) return NotFound();
        if (year.Status == "Archived") return Conflict("السنة المؤرشفة للقراءة فقط.");
        var reason = input.Reason?.Trim();
        if (!ModelState.IsValid || !input.Confirmed ||
            (input.AssignmentId.HasValue && (!ValidVersion(input.Version) || string.IsNullOrEmpty(reason))) ||
            (input.Retire && !input.AssignmentId.HasValue))
            return BadRequest("راجع بيانات التكليف وأكّد العملية.");
        if (!input.Retire && teacher.Status != "Active") return Conflict("المعلم غير نشط في المدرسة.");

        AssignmentState? old = null;
        if (input.AssignmentId is Guid id)
        {
            old = await db.Database.SqlQuery<AssignmentState>($"""
                SELECT Id, Status, Version FROM dbo.TeachingAssignments
                WHERE SchoolId = {schoolId} AND AcademicYearId = {yearId} AND SchoolTeacherId = {teacherId} AND Id = {id}
                """).SingleOrDefaultAsync(ct);
            if (old is null) return NotFound();
            if (old.Status != "Active" || Convert.ToHexString(old.Version) != input.Version)
                return Conflict("التكليف تغيّر أو أُنهي. أعد تحميل الصفحة.");
            if (await HasClassDependencyTable("TimetableCells", ct) && await db.Database.SqlQuery<int>($"""
                SELECT 1 AS [Value] FROM dbo.TimetableCells
                WHERE SchoolId = {schoolId} AND AcademicYearId = {yearId} AND AssignmentId = {id}
                """).AnyAsync(ct))
                return Conflict("التكليف مرتبط بجدول دراسي. لا يمكن تعديله هنا.");
        }

        if (!input.Retire)
        {
            if (!await db.Database.SqlQuery<int>($"""
                SELECT 1 AS [Value] FROM dbo.Sections s
                JOIN dbo.Grades g ON g.SchoolId = s.SchoolId AND g.Id = s.GradeId
                JOIN dbo.SchoolSubjects subject ON subject.SchoolId = s.SchoolId AND subject.Id = {input.SubjectId}
                WHERE s.SchoolId = {schoolId} AND s.AcademicYearId = {yearId}
                  AND s.Id = {input.SectionId} AND s.GradeId = {input.GradeId}
                  AND s.Status = 'Active' AND g.Status = 'Active' AND subject.Status = 'Active'
                """).AnyAsync(ct))
                return BadRequest("اختر مادة معتمدة وصفًا وشعبة نشطة في هذه السنة.");
            if (await db.Database.SqlQuery<int>($"""
                SELECT 1 AS [Value] FROM dbo.TeachingAssignments
                WHERE SchoolId = {schoolId} AND AcademicYearId = {yearId}
                  AND SectionId = {input.SectionId} AND SubjectId = {input.SubjectId} AND Status = 'Active'
                """).AnyAsync(ct))
                return Conflict("يوجد بالفعل معلم أساسي لهذه المادة والشعبة.");
        }
        if (old is not null)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE dbo.TeachingAssignments SET Status = 'Retired', UpdatedAt = SYSUTCDATETIME()
                WHERE SchoolId = {schoolId} AND AcademicYearId = {yearId} AND Id = {old.Id} AND Version = {old.Version};
                INSERT dbo.TeachingAssignmentHistory (SchoolId,AcademicYearId,AssignmentId,Action,Reason,ActorId)
                VALUES ({schoolId},{yearId},{old.Id},'Retired',{reason},{actor});
                """, ct);
            var oldTarget = old.Id.ToString("N");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE dbo.Channels SET Status = 'Archived', UpdatedAt = SYSUTCDATETIME()
                WHERE SchoolId = {schoolId} AND AcademicYearId = {yearId} AND Kind = 'School'
                    AND SchoolTargetKey = {oldTarget} AND Status = 'Active';
                """, ct);
        }
        if (!input.Retire)
        {
            var assignment = Guid.NewGuid();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT dbo.TeachingAssignments (Id,SchoolId,AcademicYearId,SectionId,SubjectId,SchoolTeacherId)
                VALUES ({assignment},{schoolId},{yearId},{input.SectionId},{input.SubjectId},{teacherId});
                INSERT dbo.TeachingAssignmentHistory (SchoolId,AcademicYearId,AssignmentId,ReplacesAssignmentId,Action,Reason,ActorId)
                VALUES ({schoolId},{yearId},{assignment},{(old == null ? (Guid?)null : old.Id)},'Created',{(string.IsNullOrEmpty(reason) ? null : reason)},{actor});
                """, ct);
            var channel = Guid.NewGuid();
            var target = assignment.ToString("N");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT dbo.Channels (Id,SchoolId,AcademicYearId,SubjectId,OwnerUserId,Kind,NameEn,NameAr,
                    SchoolTargetKey,IsPrivate,Status,CreatedAt,UpdatedAt)
                SELECT {channel},a.SchoolId,a.AcademicYearId,a.SubjectId,t.UserId,'School',
                    LEFT(CONCAT(subject.Name,N' · ',grade.Name,N' / ',section.Name),160),
                    LEFT(CONCAT(subject.Name,N' · ',grade.Name,N' / ',section.Name),160),
                    {target},1,'Active',SYSUTCDATETIME(),SYSUTCDATETIME()
                FROM dbo.TeachingAssignments a
                JOIN dbo.SchoolTeachers roster ON roster.Id=a.SchoolTeacherId AND roster.SchoolId=a.SchoolId AND roster.Status='Active'
                JOIN dbo.Teachers t ON t.Id=roster.TeacherId AND t.UserId IS NOT NULL
                JOIN dbo.SchoolSubjects subject ON subject.Id=a.SubjectId AND subject.SchoolId=a.SchoolId AND subject.Status='Active'
                JOIN dbo.Sections section ON section.Id=a.SectionId AND section.SchoolId=a.SchoolId AND section.AcademicYearId=a.AcademicYearId AND section.Status='Active'
                JOIN dbo.Grades grade ON grade.Id=section.GradeId AND grade.SchoolId=a.SchoolId AND grade.Status='Active'
                WHERE a.Id={assignment} AND a.SchoolId={schoolId} AND a.AcademicYearId={yearId} AND a.Status='Active';
                IF @@ROWCOUNT <> 1 THROW 51003, 'Channel target changed during assignment.', 1;
                INSERT dbo.ChannelSections (ChannelId,SchoolId,AcademicYearId,SectionId,SubjectId)
                VALUES ({channel},{schoolId},{yearId},{input.SectionId},{input.SubjectId});
                """, ct);
        }
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(TeacherDetails), new { schoolId, yearId, teacherId });
    }

    private Task<TeacherRow?> ReadTeacher(Guid schoolId, Guid teacherId, CancellationToken ct) =>
        db.Database.SqlQuery<TeacherRow>($"""
            SELECT roster.Id, teacher.FullName AS Name, roster.Status, roster.Version,
                   CAST(COALESCE(account.MustChangePassword, 0) AS bit) AS PendingFirstLogin
            FROM dbo.SchoolTeachers roster JOIN dbo.Teachers teacher ON teacher.Id = roster.TeacherId
            LEFT JOIN dbo.AspNetUsers account ON account.Id = teacher.UserId
            WHERE roster.SchoolId = {schoolId} AND roster.Id = {teacherId}
            """).SingleOrDefaultAsync(ct);

    private static bool ValidVersion(string? version) => version is { Length: 16 } && version.All(Uri.IsHexDigit);







    private sealed record AssignmentState(Guid Id, string Status, byte[] Version);

}
