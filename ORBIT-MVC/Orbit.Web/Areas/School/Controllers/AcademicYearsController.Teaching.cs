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
        var arabic = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
        var customFieldsAvailable = await CustomSubjectFieldsAvailable(ct);
        var adopted = customFieldsAvailable
            ? await db.Database.SqlQuery<SubjectRow>($"""
                SELECT s.Id, s.Status, s.Version, s.CatalogSubjectId, s.Description,
                    COALESCE(c.NameAr, s.NameAr) AS NameAr,
                    COALESCE(c.NameEn, s.NameEn) AS NameEn,
                    CASE WHEN {arabic} = 1 THEN COALESCE(c.NameAr, s.NameAr, s.Name)
                         ELSE COALESCE(c.NameEn, s.NameEn, s.Name) END AS Name
                FROM dbo.SchoolSubjects s LEFT JOIN dbo.SubjectCatalog c ON c.Id = s.CatalogSubjectId
                WHERE s.SchoolId = {schoolId} ORDER BY s.CreatedAt DESC, s.Id DESC
                """).ToListAsync(ct)
            : await db.Database.SqlQuery<SubjectRow>($"""
                SELECT s.Id, s.Status, s.Version, s.CatalogSubjectId,
                    CAST(NULL AS nvarchar(250)) AS Description,
                    c.NameAr, c.NameEn,
                    CASE WHEN {arabic} = 1 THEN COALESCE(c.NameAr, s.Name)
                         ELSE COALESCE(c.NameEn, s.Name) END AS Name
                FROM dbo.SchoolSubjects s LEFT JOIN dbo.SubjectCatalog c ON c.Id = s.CatalogSubjectId
                WHERE s.SchoolId = {schoolId} ORDER BY s.CreatedAt DESC, s.Id DESC
                """).ToListAsync(ct);
        var catalog = await db.Database.SqlQuery<CatalogSubjectRow>($"""
            SELECT c.Id, COALESCE(c.NameAr, c.NameEn) AS NameAr, c.NameEn,
                CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.SchoolSubjects s
                    WHERE s.SchoolId = {schoolId} AND s.CatalogSubjectId = c.Id)
                    THEN 1 ELSE 0 END AS bit) AS Adopted
            FROM dbo.SubjectCatalog c WHERE c.IsActive = 1 ORDER BY c.NameEn, c.Id
            """).ToListAsync(ct);
        return View(new SubjectPage(adopted, catalog, customFieldsAvailable));
    }

    [HttpPost("/schools/{schoolId:guid}/subjects/adopt")]
    public async Task<IActionResult> AdoptSubject(Guid schoolId, Guid[]? catalogIds, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        if (catalogIds is null || catalogIds.Length is < 1 or > 50 || catalogIds.Contains(Guid.Empty) ||
            catalogIds.Distinct().Count() != catalogIds.Length)
            return BadRequest(Orbit.Web.ServerText.Say("اختر مادة واحدة أو أكثر من الدليل.", "Choose one or more subjects from the catalog."));
        var catalog = await db.Set<Orbit.Web.Data.SubjectCatalogEntry>().AsNoTracking()
            .Where(row => catalogIds.Contains(row.Id) && row.IsActive).ToListAsync(ct);
        if (catalog.Count != catalogIds.Length) return BadRequest(Orbit.Web.ServerText.Say("إحدى المواد غير متاحة في الدليل.", "One of the subjects is not available in the catalog."));
        var existing = await db.Database.SqlQuery<SubjectIdentityRow>($"""
            SELECT CatalogSubjectId, NormalizedName FROM dbo.SchoolSubjects WHERE SchoolId = {schoolId}
            """).ToListAsync(ct);
        var customNames = await CustomSubjectFieldsAvailable(ct)
            ? await db.Set<Orbit.Web.Data.SchoolSubject>().AsNoTracking()
                .Where(row => row.SchoolId == schoolId && row.CatalogSubjectId == null)
                .Select(row => new { row.Name, row.NameAr, row.NameEn }).ToListAsync(ct)
            : [];
        var newNames = new HashSet<string>();
        foreach (var subject in catalog)
        {
            var name = subject.NameAr ?? subject.NameEn;
            var normalized = NormalizeSubjectName(name);
            var aliases = new[] { subject.NameAr, subject.NameEn }.Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => NormalizeSubjectName(value!)).ToHashSet();
            if (normalized.Length is < 1 or > 160 || existing.Any(row =>
                    row.CatalogSubjectId == subject.Id || row.NormalizedName == normalized) ||
                !newNames.Add(normalized) || customNames.Any(row =>
                    new[] { row.Name, row.NameAr, row.NameEn }.Where(value => !string.IsNullOrWhiteSpace(value))
                    .Any(value => aliases.Contains(NormalizeSubjectName(value!)))))
                return Conflict(Orbit.Web.ServerText.Say("مادة معتمدة مسبقًا أو اسم مستخدم في المدرسة.", "A subject is already adopted or the name is used in the school."));
        }
        foreach (var subject in catalog)
        {
            var name = subject.NameAr ?? subject.NameEn;
            var normalized = NormalizeSubjectName(name);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT dbo.SchoolSubjects (SchoolId, CatalogSubjectId, Name, NormalizedName)
                VALUES ({schoolId}, {subject.Id}, {name}, {normalized})
                """, ct);
        }
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Subjects), new { schoolId });
    }

    [HttpPost("/schools/{schoolId:guid}/subjects/custom")]
    public async Task<IActionResult> CreateCustomSubject(Guid schoolId, CustomSubjectInput input, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        if (!await CustomSubjectFieldsAvailable(ct)) return Conflict(Orbit.Web.ServerText.Say("تتطلب المادة المخصصة تحديث قاعدة البيانات المعتمد.", "A custom subject needs the approved database update."));
        var name = input.Name?.Trim() ?? "";
        var translated = input.TranslatedName?.Trim();
        var description = input.Description?.Trim();
        if (!ModelState.IsValid || name.Length is < 1 or > 160 ||
            NormalizeSubjectName(name).Length > 160 ||
            translated?.Length > 160 || description?.Length > 250)
            return BadRequest(Orbit.Web.ServerText.Say("راجع اسم المادة ووصفها.", "Check the subject name and description."));
        if (await SubjectNameExists(schoolId, null, name, translated, ct))
            return Conflict(Orbit.Web.ServerText.Say("اسم المادة مستخدم بالفعل في المدرسة.", "This subject name is already used in the school."));
        var arabic = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
        db.Add(new Orbit.Web.Data.SchoolSubject
        {
            SchoolId = schoolId, Name = name, NormalizedName = NormalizeSubjectName(name),
            NameAr = arabic ? name : translated, NameEn = arabic ? translated : name,
            Description = description
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Subjects), new { schoolId });
    }

    [HttpPost("/schools/{schoolId:guid}/subjects/{subjectId:guid}/edit")]
    public async Task<IActionResult> EditCustomSubject(Guid schoolId, Guid subjectId, string version,
        CustomSubjectInput input, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        if (!await CustomSubjectFieldsAvailable(ct)) return Conflict(Orbit.Web.ServerText.Say("تتطلب المادة المخصصة تحديث قاعدة البيانات المعتمد.", "A custom subject needs the approved database update."));
        var subject = await db.Set<Orbit.Web.Data.SchoolSubject>()
            .SingleOrDefaultAsync(row => row.SchoolId == schoolId && row.Id == subjectId, ct);
        if (subject is null) return NotFound();
        if (subject.CatalogSubjectId is not null) return Forbid();
        if (!ValidVersion(version) || Convert.ToHexString(subject.Version) != version)
            return Conflict(Orbit.Web.ServerText.Say("تغيرت المادة. أعد تحميل الصفحة.", "The subject changed. Reload the page."));
        var name = input.Name?.Trim() ?? "";
        var translated = input.TranslatedName?.Trim();
        var description = input.Description?.Trim();
        if (!ModelState.IsValid || name.Length is < 1 or > 160 ||
            NormalizeSubjectName(name).Length > 160 ||
            translated?.Length > 160 || description?.Length > 250)
            return BadRequest(Orbit.Web.ServerText.Say("راجع اسم المادة ووصفها.", "Check the subject name and description."));
        if (await SubjectNameExists(schoolId, subjectId, name, translated, ct))
            return Conflict(Orbit.Web.ServerText.Say("اسم المادة مستخدم بالفعل في المدرسة.", "This subject name is already used in the school."));
        var arabic = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
        subject.Name = name;
        subject.NormalizedName = NormalizeSubjectName(name);
        subject.NameAr = arabic ? name : translated;
        subject.NameEn = arabic ? translated : name;
        subject.Description = description;
        subject.UpdatedAt = DateTime.UtcNow;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(Orbit.Web.ServerText.Say("تغيرت المادة. أعد تحميل الصفحة.", "The subject changed. Reload the page.")); }
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Subjects), new { schoolId });
    }

    private async Task<bool> CustomSubjectFieldsAvailable(CancellationToken ct) =>
        await db.Database.SqlQuery<int>($"""
            SELECT CASE WHEN COL_LENGTH('dbo.SchoolSubjects', 'NameAr') IS NOT NULL
                AND COL_LENGTH('dbo.SchoolSubjects', 'NameEn') IS NOT NULL
                AND COL_LENGTH('dbo.SchoolSubjects', 'Description') IS NOT NULL
                THEN 1 ELSE 0 END AS [Value]
            """).SingleAsync(ct) == 1;

    private static string NormalizeSubjectName(string name) =>
        name.Normalize(NormalizationForm.FormKC).Trim().ToLowerInvariant();

    private async Task<bool> SubjectNameExists(Guid schoolId, Guid? exceptId, string name,
        string? translated, CancellationToken ct)
    {
        var existing = await db.Set<Orbit.Web.Data.SchoolSubject>().AsNoTracking()
            .Where(row => row.SchoolId == schoolId && row.Id != exceptId)
            .Select(row => new { row.Name, row.NameAr, row.NameEn }).ToListAsync(ct);
        var requested = new[] { name, translated }.Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => NormalizeSubjectName(value!)).ToHashSet();
        if (existing.Any(row => new[] { row.Name, row.NameAr, row.NameEn }
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Any(value => requested.Contains(NormalizeSubjectName(value!))))) return true;
        var catalog = await db.Set<Orbit.Web.Data.SubjectCatalogEntry>().AsNoTracking()
            .Where(row => row.IsActive).Select(row => new { row.NameAr, row.NameEn }).ToListAsync(ct);
        return catalog.Any(row => new[] { row.NameAr, row.NameEn }
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Any(value => requested.Contains(NormalizeSubjectName(value!))));
    }

    [HttpPost("/schools/{schoolId:guid}/subjects/{subjectId:guid}/status")]
    public async Task<IActionResult> SubjectStatus(Guid schoolId, Guid subjectId, string? version, bool archive, bool confirmed, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        if (!ModelState.IsValid || !confirmed || !ValidVersion(version)) return BadRequest(Orbit.Web.ServerText.Say("أكّد تغيير حالة المادة وأعد تحميل الصفحة عند الحاجة.", "Confirm changing the subject status, and reload the page if needed."));
        var subject = await db.Database.SqlQuery<SubjectStatusRow>($"""
            SELECT Id, Name, Status, Version FROM dbo.SchoolSubjects WHERE SchoolId = {schoolId} AND Id = {subjectId}
            """).SingleOrDefaultAsync(ct);
        if (subject is null) return NotFound();
        var status = archive ? "Archived" : "Active";
        if (Convert.ToHexString(subject.Version) != version || subject.Status == status)
            return Conflict(Orbit.Web.ServerText.Say("حالة المادة تغيّرت. أعد تحميل الصفحة.", "The subject status changed. Reload the page."));
        if (archive && await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.TeachingAssignments a
            JOIN dbo.AcademicYears y ON y.SchoolId = a.SchoolId AND y.Id = a.AcademicYearId
            WHERE a.SchoolId = {schoolId} AND a.SubjectId = {subjectId} AND a.Status = 'Active' AND y.Status <> 'Archived'
            """).AnyAsync(ct))
            return Conflict(Orbit.Web.ServerText.Say("لا يمكن أرشفة مادة لها تكليفات تدريس نشطة.", "A subject with active teaching assignments cannot be archived."));
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.SchoolSubjects SET Status = {status}, UpdatedAt = SYSUTCDATETIME()
            WHERE SchoolId = {schoolId} AND Id = {subjectId} AND Version = {subject.Version}
            """, ct);
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Subjects), new { schoolId });
    }

    private sealed record SubjectStatusRow(Guid Id, string Name, string Status, byte[] Version);
    private sealed record SubjectIdentityRow(Guid? CatalogSubjectId, string NormalizedName);

    [HttpGet("{yearId:guid}/teachers")]
    public async Task<IActionResult> Teachers(Guid schoolId, Guid yearId, string? search, CancellationToken ct,
        string? status = null, bool? assigned = null)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        var years = await ReadYears(schoolId, ct);
        var year = years.SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        search = search?.Trim();
        if (search?.Length > 160) return BadRequest();
        if (status is not (null or "" or "Active" or "Inactive" or "Pending")) return BadRequest();
        var teachers = await db.Database.SqlQuery<TeacherRow>($"""
            SELECT roster.Id, teacher.FullName AS Name, roster.Status, roster.Version,
                   CAST(COALESCE(account.MustChangePassword, 0) AS bit) AS PendingFirstLogin
            FROM dbo.SchoolTeachers roster JOIN dbo.Teachers teacher ON teacher.Id = roster.TeacherId
            LEFT JOIN dbo.AspNetUsers account ON account.Id = teacher.UserId
            WHERE roster.SchoolId = {schoolId}
              AND ({search} IS NULL OR {search} = N'' OR CHARINDEX({search}, teacher.FullName) > 0)
            ORDER BY roster.CreatedAt DESC, roster.Id DESC
            """).ToListAsync(ct);
        teachers = status switch
        {
            "Active" => teachers.Where(t => t.Status == "Active" && !t.PendingFirstLogin).ToList(),
            "Pending" => teachers.Where(t => t.Status == "Active" && t.PendingFirstLogin).ToList(),
            "Inactive" => teachers.Where(t => t.Status != "Active").ToList(),
            _ => teachers
        };
        var arabic = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
        var assignments = await db.Database.SqlQuery<DirectoryAssignment>($"""
            SELECT a.SchoolTeacherId AS TeacherId,
                   COALESCE(NULLIF(CASE WHEN {arabic} = 1 THEN catalog.NameAr ELSE catalog.NameEn END, N''), subject.Name) AS Subject,
                   g.Name AS Grade, s.Name AS Section
            FROM dbo.TeachingAssignments a
            JOIN dbo.Sections s ON s.SchoolId = a.SchoolId AND s.AcademicYearId = a.AcademicYearId AND s.Id = a.SectionId
            JOIN dbo.Grades g ON g.SchoolId = s.SchoolId AND g.Id = s.GradeId
            JOIN dbo.SchoolSubjects subject ON subject.SchoolId = a.SchoolId AND subject.Id = a.SubjectId
            LEFT JOIN dbo.SubjectCatalog catalog ON catalog.Id = subject.CatalogSubjectId
            WHERE a.SchoolId = {schoolId} AND a.AcademicYearId = {yearId} AND a.Status = 'Active'
            ORDER BY subject.Name, g.NumericLevel, s.Name
            """).ToListAsync(ct);
        var byTeacher = assignments.ToLookup(a => a.TeacherId);
        if (assigned.HasValue)
            teachers = teachers.Where(t => byTeacher.Contains(t.Id) == assigned.Value).ToList();
        return View(new TeacherList(year, years, teachers, search)
        {
            Status = status,
            Assigned = assigned,
            Assignments = byTeacher
        });
    }

    [HttpGet("{yearId:guid}/teachers/{teacherId:guid}")]
    public async Task<IActionResult> TeacherDetails(Guid schoolId, Guid yearId, Guid teacherId, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        var teacher = await ReadTeacher(schoolId, teacherId, ct);
        if (year is null || teacher is null) return NotFound();
        var arabic = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
        var assignments = await db.Database.SqlQuery<AssignmentRow>($"""
            SELECT a.Id, a.Status, a.Version, s.GradeId, a.SectionId, a.SubjectId,
                   s.Name AS SectionName, g.Name AS GradeName,
                   COALESCE(NULLIF(CASE WHEN {arabic} = 1 THEN catalog.NameAr ELSE catalog.NameEn END, N''), subject.Name) AS SubjectName
            FROM dbo.TeachingAssignments a
            JOIN dbo.Sections s ON s.SchoolId = a.SchoolId AND s.AcademicYearId = a.AcademicYearId AND s.Id = a.SectionId
            JOIN dbo.Grades g ON g.SchoolId = s.SchoolId AND g.Id = s.GradeId
            JOIN dbo.SchoolSubjects subject ON subject.SchoolId = a.SchoolId AND subject.Id = a.SubjectId
            LEFT JOIN dbo.SubjectCatalog catalog ON catalog.Id = subject.CatalogSubjectId
            WHERE a.SchoolId = {schoolId} AND a.AcademicYearId = {yearId} AND a.SchoolTeacherId = {teacherId}
            ORDER BY a.CreatedAt DESC, a.Id DESC
            """).ToListAsync(ct);
        var writable = year.Status != "Archived" && teacher.Status == "Active";
        var subjects = writable ? await db.Database.SqlQuery<NamedOption>($"""
            SELECT s.Id, COALESCE(NULLIF(CASE WHEN {arabic} = 1 THEN c.NameAr ELSE c.NameEn END, N''), s.Name) AS Name
            FROM dbo.SchoolSubjects s LEFT JOIN dbo.SubjectCatalog c ON c.Id = s.CatalogSubjectId
            WHERE s.SchoolId = {schoolId} AND s.Status = 'Active'
            ORDER BY s.CreatedAt DESC, s.Id DESC
            """).ToListAsync(ct) : [];
        var sections = writable ? await db.Database.SqlQuery<PlacementTarget>($"""
            SELECT s.Id, g.Id AS GradeId, g.Name AS GradeName, s.Name AS SectionName
            FROM dbo.Sections s JOIN dbo.Grades g ON g.SchoolId = s.SchoolId AND g.Id = s.GradeId
            WHERE s.SchoolId = {schoolId} AND s.AcademicYearId = {yearId} AND s.Status = 'Active' AND g.Status = 'Active'
            ORDER BY g.NumericLevel, g.Name, s.Name, s.Id
            """).ToListAsync(ct) : [];
        var specialization = writable ? await db.Database.SqlQuery<string>($"""
            SELECT COALESCE(NULLIF(CASE WHEN {arabic} = 1 THEN c.NameAr ELSE c.NameEn END, N''), c.NameEn) AS [Value]
            FROM dbo.SchoolTeachers r JOIN dbo.Teachers t ON t.Id = r.TeacherId
            JOIN dbo.SubjectCatalog c ON c.Id = t.PrimarySubjectId
            WHERE r.SchoolId = {schoolId} AND r.Id = {teacherId}
            """).SingleOrDefaultAsync(ct) : null;
        var occupied = writable ? await db.Set<Orbit.Web.Data.TeachingAssignment>().AsNoTracking()
            .Where(a => a.SchoolId == schoolId && a.AcademicYearId == yearId && a.Status == "Active")
            .Select(a => new AssignedSection(a.SubjectId, a.SectionId, a.SchoolTeacherId == teacherId))
            .ToListAsync(ct) : [];
        return View(new TeacherDetail(year, teacher, assignments, subjects, sections, specialization, occupied));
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
        if (year.Status == "Archived") return Conflict(Orbit.Web.ServerText.Say("السنة المؤرشفة للقراءة فقط.", "Archived years are read-only."));
        var reason = input.Reason?.Trim();
        if (!ModelState.IsValid || !input.Confirmed ||
            (input.AssignmentId.HasValue && (!ValidVersion(input.Version) || string.IsNullOrEmpty(reason))) ||
            (input.Retire && !input.AssignmentId.HasValue))
            return BadRequest(Orbit.Web.ServerText.Say("راجع بيانات التكليف وأكّد العملية.", "Check the assignment details and confirm."));
        if (!input.Retire && teacher.Status != "Active") return Conflict(Orbit.Web.ServerText.Say("المعلم غير نشط في المدرسة.", "The teacher is not active in the school."));

        // Only additions can be batched. Replacement and retirement retain their version checks.
        if (input.TargetCount != 0 || input.Targets.Length != 0)
        {
            var error = await AddTeachingBatch(schoolId, yearId, teacherId, actor, input, ct);
            if (error is not null) return error;
            await transaction.CommitAsync(ct);
            return RedirectToAction(nameof(TeacherDetails), new { schoolId, yearId, teacherId });
        }

        AssignmentState? old = null;
        if (input.AssignmentId is Guid id)
        {
            old = await db.Database.SqlQuery<AssignmentState>($"""
                SELECT Id, Status, Version FROM dbo.TeachingAssignments
                WHERE SchoolId = {schoolId} AND AcademicYearId = {yearId} AND SchoolTeacherId = {teacherId} AND Id = {id}
                """).SingleOrDefaultAsync(ct);
            if (old is null) return NotFound();
            if (old.Status != "Active" || Convert.ToHexString(old.Version) != input.Version)
                return Conflict(Orbit.Web.ServerText.Say("التكليف تغيّر أو أُنهي. أعد تحميل الصفحة.", "The assignment changed or ended. Reload the page."));
            if (await HasClassDependencyTable("TimetableCells", ct) && await db.Database.SqlQuery<int>($"""
                SELECT 1 AS [Value] FROM dbo.TimetableCells
                WHERE SchoolId = {schoolId} AND AcademicYearId = {yearId} AND AssignmentId = {id}
                """).AnyAsync(ct))
                return Conflict(Orbit.Web.ServerText.Say("التكليف مرتبط بجدول دراسي. لا يمكن تعديله هنا.", "The assignment is linked to a timetable and cannot be changed here."));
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
                return BadRequest(Orbit.Web.ServerText.Say("اختر مادة معتمدة وصفًا وشعبة نشطة في هذه السنة.", "Choose an adopted subject and an active section in this year."));
            if (await db.Database.SqlQuery<int>($"""
                SELECT 1 AS [Value] FROM dbo.TeachingAssignments
                WHERE SchoolId = {schoolId} AND AcademicYearId = {yearId}
                  AND SectionId = {input.SectionId} AND SubjectId = {input.SubjectId} AND Status = 'Active'
                """).AnyAsync(ct))
                return Conflict(Orbit.Web.ServerText.Say("يوجد بالفعل معلم أساسي لهذه المادة والشعبة.", "This subject and section already have a main teacher."));
        }
        var writer = new Orbit.Web.Data.TeachingAssignmentWriter(db);
        if (old is not null) await writer.RetireAsync(schoolId, yearId, old.Id, old.Version, reason, actor, ct);
        if (!input.Retire) await writer.CreateAsync(schoolId, yearId, input.SectionId, input.SubjectId, teacherId, old?.Id, reason, actor, ct);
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
