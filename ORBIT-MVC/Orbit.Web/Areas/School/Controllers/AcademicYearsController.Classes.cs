using System.Data;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

using Orbit.Web.Areas.School.Models.AcademicYears;

namespace Orbit.Web.Areas.School.Controllers;

public sealed partial class AcademicYearsController
{
    [HttpGet("{yearId:guid}/sections")]
    public async Task<IActionResult> Sections(Guid schoolId, Guid yearId, string? search, Guid? gradeId, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        search = search?.Trim();
        if (search?.Length > 40) return BadRequest();
        var grades = await db.Set<Grade>().AsNoTracking()
            .Where(grade => grade.SchoolId == schoolId && grade.Status == "Active")
            .OrderByDescending(grade => grade.CreatedAt).ThenByDescending(grade => grade.Id)
            .Select(grade => new GradeRow(grade.Id, grade.Name, grade.Version)).ToListAsync(ct);
        var sections = await (
            from section in db.Set<Section>().AsNoTracking()
            join grade in db.Set<Grade>().AsNoTracking()
                on new { section.SchoolId, Id = section.GradeId } equals new { grade.SchoolId, grade.Id }
            where section.SchoolId == schoolId && section.AcademicYearId == yearId
                && (gradeId == null || section.GradeId == gradeId)
                && (search == null || search == "" || section.Name.Contains(search) || grade.Name.Contains(search))
            orderby section.CreatedAt descending, section.Id descending
            select new SectionRow(section.Id, section.GradeId, section.Name, grade.Name, section.Status, section.Version))
            .ToListAsync(ct);
        var counts = await ReadEnrollmentCounts(schoolId, yearId, ct);
        return View(new SectionPage(year, grades, sections, counts, search, gradeId));
    }

    [HttpPost("{yearId:guid}/sections/grades/save")]
    public async Task<IActionResult> SaveGrade(Guid schoolId, Guid yearId, Guid? id, string? name, string? version, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        if (year.Status == "Archived") return Conflict("السنة المؤرشفة للقراءة فقط.");
        var display = name?.Trim() ?? "";
        var normalized = display.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        if (!ModelState.IsValid || display.Length is < 1 or > 40 || normalized.Length > 40 ||
            id is not null && !IsClassVersion(version))
            return BadRequest("تحقق من اسم الصف وبياناته.");
        var grades = db.Set<Grade>().AsNoTracking().Where(grade => grade.SchoolId == schoolId);
        var grade = id is null ? null : await grades.SingleOrDefaultAsync(row => row.Id == id, ct);
        if (id is not null && grade is null) return NotFound();
        if (grade is not null && (grade.Status != "Active" || Convert.ToHexString(grade.Version) != version))
            return Conflict("الصف مؤرشف أو تغيّر.");
        if (grade is not null && await db.Set<Section>().AnyAsync(
            section => section.SchoolId == schoolId && section.GradeId == id && section.AcademicYearId != yearId, ct))
            return Conflict("لا يمكن تعديل صف مرتبط بسنة أخرى.");
        if (await grades.AnyAsync(row => row.Id != id && row.NormalizedName == normalized, ct))
            return Conflict("اسم الصف مستخدم في هذه المدرسة.");

        if (grade is null)
        {
            db.Add(new Grade { SchoolId = schoolId, Name = display, NormalizedName = normalized });
            await db.SaveChangesAsync(ct);
        }
        else if (await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.Grades SET Name = {display}, NormalizedName = {normalized}, UpdatedAt = SYSUTCDATETIME()
            WHERE SchoolId = {schoolId} AND Id = {grade.Id} AND Version = {grade.Version}
            """, ct) != 1)
            return Conflict("تغيّر الصف. أعد تحميل الصفحة.");
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Sections), new { schoolId, yearId });
    }

    [HttpPost("{yearId:guid}/sections/grades/{id:guid}/delete")]
    public Task<IActionResult> DeleteGrade(Guid schoolId, Guid yearId, Guid id, string? version, bool confirmed, CancellationToken ct) =>
        DeleteClass(schoolId, yearId, id, version, confirmed, isGrade: true, ct);

    [HttpPost("{yearId:guid}/sections/{id:guid}/delete")]
    public Task<IActionResult> DeleteSection(Guid schoolId, Guid yearId, Guid id, string? version, bool confirmed, CancellationToken ct) =>
        DeleteClass(schoolId, yearId, id, version, confirmed, isGrade: false, ct);

    private async Task<IActionResult> DeleteClass(Guid schoolId, Guid yearId, Guid id, string? version,
        bool confirmed, bool isGrade, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        if (year.Status == "Archived") return Conflict("السنة المؤرشفة للقراءة فقط.");
        if (!confirmed || !IsClassVersion(version)) return BadRequest("أكّد الحذف وأعد تحميل البيانات.");
        var stamp = Convert.FromHexString(version!);
        try
        {
            var deleted = isGrade
                ? await db.Set<Grade>().Where(row => row.SchoolId == schoolId && row.Id == id
                    && row.Status == "Active" && row.Version == stamp).ExecuteDeleteAsync(ct)
                : await db.Set<Section>().Where(row => row.SchoolId == schoolId && row.AcademicYearId == yearId && row.Id == id
                    && row.Status == "Active" && row.Version == stamp).ExecuteDeleteAsync(ct);
            if (deleted != 1) return Conflict("السجل غير متاح للحذف أو تغيّر.");
        }
        catch (Microsoft.Data.SqlClient.SqlException error) when (error.Number == 547)
        {
            return Conflict("لا يمكن حذف سجل مرتبط ببيانات أكاديمية.");
        }
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Sections), new { schoolId, yearId });
    }

    private static bool IsClassVersion(string? version) =>
        version is { Length: 16 } && version.All(Uri.IsHexDigit);

    private Task<bool> HasClassDependencyTable(string name, CancellationToken ct) =>
        db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM sys.tables WHERE schema_id = SCHEMA_ID('dbo') AND name = {name}
            """).AnyAsync(ct);

    private async Task<IReadOnlyDictionary<Guid, int>?> ReadEnrollmentCounts(Guid schoolId, Guid yearId, CancellationToken ct)
    {
        if (!await HasClassDependencyTable("EnrollmentPlacements", ct) ||
            !await HasClassDependencyTable("StudentEnrollments", ct)) return null;
        var now = DateTime.UtcNow;
        var rows = await db.Database.SqlQuery<EnrollmentCount>($"""
            SELECT placement.SectionId, COUNT(DISTINCT enrollment.Id) AS Count
            FROM dbo.EnrollmentPlacements placement
            JOIN dbo.StudentEnrollments enrollment ON enrollment.SchoolId = placement.SchoolId
                AND enrollment.AcademicYearId = placement.AcademicYearId AND enrollment.Id = placement.EnrollmentId
            WHERE placement.SchoolId = {schoolId} AND placement.AcademicYearId = {yearId}
                AND placement.EffectiveFrom <= {now} AND (placement.EffectiveTo IS NULL OR placement.EffectiveTo > {now})
                AND enrollment.Status = 'Enrolled' AND enrollment.EnrolledAt <= {now}
                AND (enrollment.EndedAt IS NULL OR enrollment.EndedAt > {now})
            GROUP BY placement.SectionId
            """).ToListAsync(ct);
        return rows.ToDictionary(row => row.SectionId, row => row.Count);
    }

    private sealed record EnrollmentCount(Guid SectionId, int Count);

    [HttpPost("{yearId:guid}/sections/create")]
    public async Task<IActionResult> CreateSections(Guid schoolId, Guid yearId, Guid? gradeId, byte? gradeLevel,
        string? codes, bool confirmed, CancellationToken ct)
    {
        if (!confirmed || !ModelState.IsValid || (gradeId.HasValue == gradeLevel.HasValue) || gradeLevel is < 1 or > 12)
            return BadRequest("Select a grade and confirm section creation.");
        var selectedCodes = (codes ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(code => code.ToUpperInvariant()).ToArray();
        if (selectedCodes.Length is < 1 or > 26 || selectedCodes.Distinct().Count() != selectedCodes.Length ||
            selectedCodes.Any(code => code.Length != 1 || code[0] is < 'A' or > 'Z'))
            return BadRequest("Enter distinct section codes A–Z, separated by commas.");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        if (year.Status == "Archived") return Conflict("Archived years are read-only.");
        var existingCodes = await db.Set<Section>().AsNoTracking()
            .Where(row => row.SchoolId == schoolId && row.AcademicYearId == yearId && row.Status == "Active")
            .Select(row => row.NormalizedName).ToListAsync(ct);
        var newCount = selectedCodes.Count(code => !existingCodes.Any(name =>
            name == code || name.Replace("ـ", "") == ArabicSections[code[0] - 'A']));
        if (!await entitlements.CanAddSections(schoolId, yearId, newCount, ct))
            return Conflict("بلغت المدرسة حد الشعب في باقتها.");
        if (gradeId is null)
        {
            var name = gradeLevel!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var matches = await db.Database.SqlQuery<GradeStatus>($"""
                SELECT Id, Status FROM dbo.Grades WHERE SchoolId = {schoolId} AND (NormalizedName = {name} OR NumericLevel = {gradeLevel})
                """).ToListAsync(ct);
            if (matches.Count > 1) return Conflict("يتعارض رقم الصف مع صف موجود.");
            var existing = matches.SingleOrDefault();
            if (existing?.Status == "Archived") return Conflict("Archived grades are read-only.");
            gradeId = existing?.Id ?? Guid.NewGuid();
            if (existing is null)
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT dbo.Grades (Id, SchoolId, Name, NormalizedName, NumericLevel)
                    VALUES ({gradeId}, {schoolId}, {name}, {name}, {gradeLevel})
                    """, ct);
        }
        else if (!await db.Database.SqlQuery<int>($"""
            SELECT 1 AS [Value] FROM dbo.Grades WHERE SchoolId = {schoolId} AND Id = {gradeId} AND Status = 'Active'
            """).AnyAsync(ct))
            return NotFound();

        var created = 0;
        foreach (var code in selectedCodes)
        {
            var alias = ArabicSections[code[0] - 'A'];
            created += await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT dbo.Sections (SchoolId, AcademicYearId, GradeId, Name, NormalizedName)
                SELECT {schoolId}, {yearId}, {gradeId}, {code}, {code}
                WHERE NOT EXISTS (SELECT 1 FROM dbo.Sections
                    WHERE SchoolId = {schoolId} AND AcademicYearId = {yearId} AND GradeId = {gradeId}
                    AND (NormalizedName = {code} OR REPLACE(NormalizedName, N'ـ', N'') = {alias}))
                """, ct);
        }
        if (created == 0) return Conflict("Those sections already exist.");
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Sections), new { schoolId, yearId });
    }

    [HttpPost("{yearId:guid}/sections/{sectionId:guid}/maintain")]
    public async Task<IActionResult> MaintainSection(Guid schoolId, Guid yearId, Guid sectionId,
        string? name, string? version, bool archive, bool confirmed, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        if (year.Status == "Archived") return Conflict("السنة المؤرشفة للقراءة فقط.");
        if (!ModelState.IsValid || version is not { Length: 16 } || !version.All(Uri.IsHexDigit))
            return BadRequest("أعد تحميل بيانات الشعبة.");
        var section = await db.Database.SqlQuery<SectionState>($"""
            SELECT GradeId, Status, Version FROM dbo.Sections
            WHERE Id = {sectionId} AND SchoolId = {schoolId} AND AcademicYearId = {yearId}
            """).SingleOrDefaultAsync(ct);
        if (section is null) return NotFound();
        if (section.Status != "Active" || Convert.ToHexString(section.Version) != version)
            return Conflict("الشعبة مؤرشفة أو تغيّرت. أعد تحميل الصفحة.");

        if (archive)
        {
            if (!confirmed) return BadRequest("أكّد أرشفة الشعبة.");
            if (await HasClassDependencyTable("EnrollmentPlacements", ct) && await db.Database.SqlQuery<int>($"""
                SELECT 1 AS [Value] FROM dbo.EnrollmentPlacements
                WHERE SchoolId = {schoolId} AND AcademicYearId = {yearId} AND SectionId = {sectionId}
                  AND (EffectiveTo IS NULL OR EffectiveTo > SYSUTCDATETIME())
                """).AnyAsync(ct))
                return Conflict("لا يمكن أرشفة شعبة لها تسجيلات قائمة أو مجدولة.");
            if (await HasClassDependencyTable("TeachingAssignments", ct) && await db.Database.SqlQuery<int>($"""
                SELECT 1 AS [Value] FROM dbo.TeachingAssignments
                WHERE SchoolId = {schoolId} AND AcademicYearId = {yearId} AND SectionId = {sectionId} AND Status = 'Active'
                """).AnyAsync(ct))
                return Conflict("لا يمكن أرشفة شعبة لها تكليفات تدريس نشطة.");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE dbo.Sections SET Status = 'Archived', UpdatedAt = SYSUTCDATETIME()
                WHERE Id = {sectionId} AND SchoolId = {schoolId} AND AcademicYearId = {yearId} AND Version = {section.Version}
                """, ct);
        }
        else
        {
            var display = name?.Trim() ?? "";
            var normalized = NormalizeSectionName(display);
            if (display.Length is < 1 or > 40 || normalized.Length is < 1 or > 40)
                return BadRequest("أدخل اسم شعبة من حرف واحد إلى ٤٠ حرفًا.");
            var siblings = await db.Database.SqlQuery<string>($"""
                SELECT NormalizedName AS [Value] FROM dbo.Sections
                WHERE SchoolId = {schoolId} AND AcademicYearId = {yearId} AND GradeId = {section.GradeId} AND Id <> {sectionId}
                """).ToListAsync(ct);
            if (siblings.Any(sibling => NormalizeSectionName(sibling) == normalized))
                return Conflict("اسم الشعبة مستخدم في هذا الصف والسنة.");
            try
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE dbo.Sections SET Name = {display}, NormalizedName = {normalized}, UpdatedAt = SYSUTCDATETIME()
                    WHERE Id = {sectionId} AND SchoolId = {schoolId} AND AcademicYearId = {yearId} AND Version = {section.Version}
                    """, ct);
            }
            catch (Microsoft.Data.SqlClient.SqlException error) when (error.Number is 2601 or 2627)
            {
                return Conflict("اسم الشعبة مستخدم في هذا الصف والسنة.");
            }
        }
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Sections), new { schoolId, yearId });
    }

    private static string NormalizeSectionName(string value)
    {
        var normalized = value.Normalize(NormalizationForm.FormKC).Trim().Replace("ـ", "").ToUpperInvariant();
        var alias = Array.IndexOf(ArabicSections, normalized);
        if (alias >= 0) return ((char)('A' + alias)).ToString();
        return normalized is [>= 'A' and <= 'Z'] ? normalized : normalized.ToLowerInvariant();
    }

    private sealed record SectionState(Guid GradeId, string Status, byte[] Version);

    private static readonly string[] ArabicSections =
        ["أ","ب","ج","د","ه","و","ز","ح","ط","ي","ك","ل","م","ن","س","ع","ف","ص","ق","ر","ش","ت","ث","خ","ذ","ض"];






}
