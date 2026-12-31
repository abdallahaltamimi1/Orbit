using System.Data;
using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

using Orbit.Web.Areas.School.Models.AcademicYears;

namespace Orbit.Web.Areas.School.Controllers;

public sealed partial class AcademicYearsController
{
    [HttpGet("{yearId:guid}/sections")]
    public async Task<IActionResult> Sections(Guid schoolId, Guid yearId, CancellationToken ct)
    {
        if (!await Allowed(schoolId, ct)) return Forbid();
        var years = await ReadYears(schoolId, ct);
        var year = years.SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        return View(await ReadGradesPage(schoolId, year, ct) with { Years = years });
    }

    /// <summary>
    /// Reads everything the page needs in a few small queries: the school's grades, this year's sections, how many
    /// students sit in each section, and which grades and sections other records depend on (so they cannot be removed).
    /// </summary>
    private async Task<GradesPage> ReadGradesPage(Guid schoolId, YearRow year, CancellationToken ct)
    {
        var schoolGrades = await db.Set<Grade>().AsNoTracking().Where(grade => grade.SchoolId == schoolId).ToListAsync(ct);
        var sections = await db.Set<Section>().AsNoTracking()
            .Where(section => section.SchoolId == schoolId && section.AcademicYearId == year.Id).ToListAsync(ct);
        var gradesUsedInOtherYears = (await db.Set<Section>().AsNoTracking()
            .Where(section => section.SchoolId == schoolId && section.AcademicYearId != year.Id)
            .Select(section => section.GradeId).Distinct().ToListAsync(ct)).ToHashSet();
        var studentCounts = await ReadEnrollmentCounts(schoolId, year.Id, ct);
        var sectionsWithRecords = await ReadSectionsWithDependentRecords(schoolId, year.Id, ct);

        // Academic order: grades 1-12 first (by level), then custom grades alphabetically.
        var cards = schoolGrades.Where(grade => grade.Status == "Active")
            .OrderBy(grade => OwnLevel(grade) ?? 255).ThenBy(grade => grade.Name, StringComparer.CurrentCulture)
            .Select(grade =>
            {
                var gradeSections = sections.Where(section => section.GradeId == grade.Id)
                    .OrderBy(section => section.NormalizedName, StringComparer.Ordinal)
                    .Select(section => new SectionCard(section.Id, section.Name, section.NormalizedName, section.Status, section.Version,
                        studentCounts?.GetValueOrDefault(section.Id) ?? 0,
                        CanDelete: section.Status == "Active" && !sectionsWithRecords.Contains(section.Id)))
                    .ToList();
                var usedInOtherYears = gradesUsedInOtherYears.Contains(grade.Id);
                return new GradeCard(grade.Id, grade.Name, OwnLevel(grade), grade.Version,
                    CanRename: !usedInOtherYears, CanDelete: !usedInOtherYears && gradeSections.Count == 0, gradeSections);
            }).ToList();
        var existingLevels = schoolGrades.Select(OwnLevel).Where(level => level is not null).Select(level => (int)level!.Value).ToHashSet();
        return new GradesPage(year, cards, existingLevels, CountsAvailable: studentCounts is not null);
    }

    /// <summary>The standard level (1-12) a grade stands for: its stored level, or the one its name spells out.</summary>
    private static byte? OwnLevel(Grade grade) => grade.NumericLevel ?? GradeNames.FindStandardLevel(grade.Name);

    /// <summary>True when the stored grade is the same grade as the typed one: same key, same standard level, or the same spelling.</summary>
    private static bool IsSameGrade(Grade stored, string typedName, string typedKey, byte? typedLevel) =>
        stored.NormalizedName == typedKey
        || typedLevel is not null && OwnLevel(stored) == typedLevel
        || GradeNames.SpellingKey(stored.Name) == GradeNames.SpellingKey(typedName);

    /// <summary>Sections that other records (placements, teaching, timetables, channels, invitations) point at.</summary>
    private async Task<HashSet<Guid>> ReadSectionsWithDependentRecords(Guid schoolId, Guid yearId, CancellationToken ct) =>
        (await db.Database.SqlQuery<Guid>($"""
            SELECT section.Id AS [Value] FROM dbo.Sections section
            WHERE section.SchoolId = {schoolId} AND section.AcademicYearId = {yearId} AND (
                EXISTS (SELECT 1 FROM dbo.EnrollmentPlacements x WHERE x.SchoolId = section.SchoolId AND x.SectionId = section.Id)
                OR EXISTS (SELECT 1 FROM dbo.TeachingAssignments x WHERE x.SchoolId = section.SchoolId AND x.SectionId = section.Id)
                OR EXISTS (SELECT 1 FROM dbo.TimetableRevisions x WHERE x.SchoolId = section.SchoolId AND x.SectionId = section.Id)
                OR EXISTS (SELECT 1 FROM dbo.ChannelSections x WHERE x.SchoolId = section.SchoolId AND x.SectionId = section.Id)
                OR EXISTS (SELECT 1 FROM dbo.StudentLinkInvitations x WHERE x.SchoolId = section.SchoolId AND x.SectionId = section.Id))
            """).ToListAsync(ct)).ToHashSet();

    /// <summary>Picks the Arabic or English text for a server message, because these controllers have no localizer.</summary>
    private static string Say(string arabic, string english) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" ? arabic : english;

    private static Grade NewGrade(Guid schoolId, string typedName)
    {
        // A standard name (Arabic or English) always becomes the standard grade: Arabic name, level and level key.
        var level = GradeNames.FindStandardLevel(typedName);
        return new Grade
        {
            SchoolId = schoolId,
            Name = level is null ? typedName : GradeNames.StandardName(level.Value, arabic: true),
            NormalizedName = GradeNames.NormalizedKey(typedName),
            NumericLevel = level
        };
    }

    [HttpPost("{yearId:guid}/sections/grades/save")]
    public async Task<IActionResult> SaveGrade(Guid schoolId, Guid yearId, Guid? id, string? name, string? version, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        if (year.Status == "Archived") return Conflict(Say("السنة المؤرشفة للقراءة فقط.", "Archived years are read-only."));
        var display = name?.Trim() ?? "";
        var normalized = GradeNames.NormalizedKey(display);
        if (!ModelState.IsValid || display.Length is < 1 or > 40 || normalized.Length > 40 ||
            id is not null && !IsClassVersion(version))
            return BadRequest(Say("تحقق من اسم الصف وبياناته.", "Check the grade name."));
        var schoolGrades = await db.Set<Grade>().AsNoTracking().Where(grade => grade.SchoolId == schoolId).ToListAsync(ct);
        var grade = id is null ? null : schoolGrades.SingleOrDefault(row => row.Id == id);
        if (id is not null && grade is null) return NotFound();
        if (grade is not null && (grade.Status != "Active" || Convert.ToHexString(grade.Version) != version))
            return Conflict(Say("الصف مؤرشف أو تغيّر.", "The grade is archived or has changed."));
        if (grade is not null && await db.Set<Section>().AnyAsync(
            section => section.SchoolId == schoolId && section.GradeId == id && section.AcademicYearId != yearId, ct))
            return Conflict(Say("لا يمكن تعديل صف مرتبط بسنة أخرى.", "A grade used in another academic year cannot be edited."));

        // "Grade 1", "الصف الأول" and "1" are the same grade: duplicates are judged by level, not only by spelling.
        var typedLevel = GradeNames.FindStandardLevel(display);
        if (grade is not null && typedLevel is not null && typedLevel != OwnLevel(grade))
            return Conflict(Say("هذا اسم صف قياسي آخر. أضفه من قائمة الصفوف الجاهزة.", "That is the standard name of another grade. Add it from the ready grades."));
        if (schoolGrades.Any(row => row.Id != id && IsSameGrade(row, display, normalized, typedLevel)))
            return Conflict(Say("هذا الصف موجود بالفعل في المدرسة.", "This grade already exists in the school."));

        if (grade is null)
        {
            db.Add(NewGrade(schoolId, display));
            await db.SaveChangesAsync(ct);
        }
        else if (await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.Grades SET Name = {display}, NormalizedName = {normalized}, UpdatedAt = SYSUTCDATETIME()
            WHERE SchoolId = {schoolId} AND Id = {grade.Id} AND Version = {grade.Version}
            """, ct) != 1)
            return Conflict(Say("تغيّر الصف. أعد تحميل الصفحة.", "The grade has changed. Reload the page."));
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Sections), new { schoolId, yearId });
    }

    /// <summary>
    /// Adds several standard grades at once (the checkbox grid), or one grade with a custom name.
    /// Grades the school already has are skipped; if nothing new is left the request is a conflict.
    /// </summary>
    [HttpPost("{yearId:guid}/sections/grades/create")]
    public async Task<IActionResult> CreateGrades(Guid schoolId, Guid yearId, int[]? levels, string? customName, CancellationToken ct)
    {
        var wantedLevels = (levels ?? []).Distinct().OrderBy(level => level).ToList();
        var custom = customName?.Trim() ?? "";
        // Exactly one source: the ticked standard grades OR one custom name.
        if (!ModelState.IsValid || (wantedLevels.Count > 0) == (custom.Length > 0) || custom.Length > 40 ||
            wantedLevels.Any(level => level < GradeNames.FirstLevel || level > GradeNames.LastLevel))
            return BadRequest(Say("اختر صفوفًا جاهزة أو أدخل اسمًا مخصصًا (حتى 40 حرفًا).", "Choose ready grades or enter one custom name (up to 40 characters)."));

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        if (year.Status == "Archived") return Conflict(Say("السنة المؤرشفة للقراءة فقط.", "Archived years are read-only."));

        var typedNames = custom.Length > 0 ? [custom] : wantedLevels.Select(level => level.ToString(CultureInfo.InvariantCulture)).ToList();
        var schoolGrades = await db.Set<Grade>().AsNoTracking().Where(grade => grade.SchoolId == schoolId).ToListAsync(ct);
        var created = 0;
        foreach (var typedName in typedNames)
        {
            var grade = NewGrade(schoolId, typedName);
            if (schoolGrades.Any(row => IsSameGrade(row, typedName, grade.NormalizedName, grade.NumericLevel))) continue;
            db.Add(grade);
            created++;
        }
        if (created == 0) return Conflict(Say("هذه الصفوف موجودة بالفعل.", "These grades already exist."));
        await db.SaveChangesAsync(ct);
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
        if (year.Status == "Archived") return Conflict(Say("السنة المؤرشفة للقراءة فقط.", "Archived years are read-only."));
        if (!confirmed || !IsClassVersion(version)) return BadRequest(Say("أكّد الحذف وأعد تحميل البيانات.", "Confirm the deletion and reload the data."));
        var stamp = Convert.FromHexString(version!);
        try
        {
            var deleted = isGrade
                ? await db.Set<Grade>().Where(row => row.SchoolId == schoolId && row.Id == id
                    && row.Status == "Active" && row.Version == stamp).ExecuteDeleteAsync(ct)
                : await db.Set<Section>().Where(row => row.SchoolId == schoolId && row.AcademicYearId == yearId && row.Id == id
                    && row.Status == "Active" && row.Version == stamp).ExecuteDeleteAsync(ct);
            if (deleted != 1) return Conflict(Say("السجل غير متاح للحذف أو تغيّر.", "The record can no longer be deleted or has changed."));
        }
        catch (Microsoft.Data.SqlClient.SqlException error) when (error.Number == 547)
        {
            return Conflict(isGrade ? Say("لا يمكن حذف صف له شعب. احذف شعبه أولًا.", "A grade that has sections cannot be deleted. Remove its sections first.") : Say("لا يمكن حذف شعبة مرتبطة بطلبة أو جداول أو تكليفات. يمكنك أرشفتها بدلًا من ذلك.", "A section linked to students, timetables or teaching cannot be deleted. Archive it instead."));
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

    /// <summary>
    /// Creates sections for one grade in one year: several A-Z codes at once (the checkbox grid) or one custom name.
    /// Duplicates inside the same grade and year are skipped; if nothing new is left the request is a conflict.
    /// </summary>
    [HttpPost("{yearId:guid}/sections/create")]
    public async Task<IActionResult> CreateSections(Guid schoolId, Guid yearId, Guid? gradeId, byte? gradeLevel,
        string[]? codes, string? customName, bool confirmed, CancellationToken ct)
    {
        if (!confirmed || !ModelState.IsValid || (gradeId.HasValue == gradeLevel.HasValue) || gradeLevel is < 1 or > 12)
            return BadRequest(Say("اختر صفًا وأكّد إنشاء الشعب.", "Select a grade and confirm section creation."));
        // The checkbox grid sends one "codes" value per ticked tile; an old-style "A,B,C" value still works.
        var selectedCodes = (codes ?? []).SelectMany(value => value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Select(code => code.ToUpperInvariant()).ToArray();
        var custom = customName?.Trim() ?? "";
        var usesCustom = custom.Length > 0;
        // Exactly one source: the ticked A-Z codes OR one custom name.
        if (usesCustom && (selectedCodes.Length > 0 || custom.Length > 40 || NormalizeSectionName(custom).Length is < 1 or > 40))
            return BadRequest(Say("أدخل اسم شعبة واحدًا من حرف إلى ٤٠ حرفًا.", "Enter one section name of 1 to 40 characters."));
        if (!usesCustom && (selectedCodes.Length is < 1 or > 26 || selectedCodes.Distinct().Count() != selectedCodes.Length ||
            selectedCodes.Any(code => code.Length != 1 || code[0] is < 'A' or > 'Z')))
            return BadRequest(Say("اختر شعبًا من A إلى Z.", "Choose distinct section codes A–Z."));

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        if (year.Status == "Archived") return Conflict(Say("السنة المؤرشفة للقراءة فقط.", "Archived years are read-only."));
        if (gradeId is null)
        {
            var name = gradeLevel!.Value.ToString(CultureInfo.InvariantCulture);
            var matches = await db.Database.SqlQuery<GradeStatus>($"""
                SELECT Id, Status FROM dbo.Grades WHERE SchoolId = {schoolId} AND (NormalizedName = {name} OR NumericLevel = {gradeLevel})
                """).ToListAsync(ct);
            if (matches.Count > 1) return Conflict(Say("يتعارض رقم الصف مع صف موجود.", "The grade number conflicts with an existing grade."));
            var existing = matches.SingleOrDefault();
            if (existing?.Status == "Archived") return Conflict(Say("الصف مؤرشف للقراءة فقط.", "Archived grades are read-only."));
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

        // Count only sections that will really be added to this grade.
        var siblingNames = await db.Set<Section>().AsNoTracking()
            .Where(row => row.SchoolId == schoolId && row.AcademicYearId == yearId && row.GradeId == gradeId)
            .Select(row => row.NormalizedName).ToListAsync(ct);
        var newCount = usesCustom
            ? (siblingNames.Any(sibling => NormalizeSectionName(sibling) == NormalizeSectionName(custom)) ? 0 : 1)
            : selectedCodes.Count(code => !siblingNames.Any(sibling => NormalizeSectionName(sibling) == code));
        if (newCount > 0 && !await entitlements.CanAddSections(schoolId, yearId, newCount, ct))
            return Conflict(Say("المدرسة أو السنة الدراسية غير متاحة لإضافة شعب.", "The school or academic year is unavailable for adding sections."));

        var created = 0;
        if (usesCustom && newCount == 1)
            created = await InsertSection(schoolId, yearId, gradeId.Value, custom, NormalizeSectionName(custom), ct);
        else if (!usesCustom)
            foreach (var code in selectedCodes)
            {
                // The WHERE NOT EXISTS keeps the insert safe even if another request added the same section meanwhile.
                var alias = ArabicSections[code[0] - 'A'];
                created += await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT dbo.Sections (SchoolId, AcademicYearId, GradeId, Name, NormalizedName)
                    SELECT {schoolId}, {yearId}, {gradeId}, {code}, {code}
                    WHERE NOT EXISTS (SELECT 1 FROM dbo.Sections
                        WHERE SchoolId = {schoolId} AND AcademicYearId = {yearId} AND GradeId = {gradeId}
                        AND (NormalizedName = {code} OR REPLACE(NormalizedName, N'ـ', N'') = {alias}))
                    """, ct);
            }
        if (created == 0) return Conflict(Say("هذه الشعب موجودة بالفعل في هذا الصف.", "These sections already exist in this grade."));
        await transaction.CommitAsync(ct);
        return RedirectToAction(nameof(Sections), new { schoolId, yearId });
    }

    private async Task<int> InsertSection(Guid schoolId, Guid yearId, Guid gradeId, string name, string normalizedName, CancellationToken ct) =>
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT dbo.Sections (SchoolId, AcademicYearId, GradeId, Name, NormalizedName)
            VALUES ({schoolId}, {yearId}, {gradeId}, {name}, {normalizedName})
            """, ct);

    [HttpPost("{yearId:guid}/sections/{sectionId:guid}/maintain")]
    public async Task<IActionResult> MaintainSection(Guid schoolId, Guid yearId, Guid sectionId,
        string? name, string? version, bool archive, bool confirmed, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await LockAndAuthorize(schoolId, ct)) return Forbid();
        var year = (await ReadYears(schoolId, ct)).SingleOrDefault(row => row.Id == yearId);
        if (year is null) return NotFound();
        if (year.Status == "Archived") return Conflict(Orbit.Web.ServerText.Say("السنة المؤرشفة للقراءة فقط.", "Archived years are read-only."));
        if (!ModelState.IsValid || version is not { Length: 16 } || !version.All(Uri.IsHexDigit))
            return BadRequest(Orbit.Web.ServerText.Say("أعد تحميل بيانات الشعبة.", "Reload the section details."));
        var section = await db.Database.SqlQuery<SectionState>($"""
            SELECT GradeId, Status, Version FROM dbo.Sections
            WHERE Id = {sectionId} AND SchoolId = {schoolId} AND AcademicYearId = {yearId}
            """).SingleOrDefaultAsync(ct);
        if (section is null) return NotFound();
        if (section.Status != "Active" || Convert.ToHexString(section.Version) != version)
            return Conflict(Orbit.Web.ServerText.Say("الشعبة مؤرشفة أو تغيّرت. أعد تحميل الصفحة.", "The section is archived or has changed. Reload the page."));

        if (archive)
        {
            if (!confirmed) return BadRequest(Orbit.Web.ServerText.Say("أكّد أرشفة الشعبة.", "Confirm archiving the section."));
            if (await HasClassDependencyTable("EnrollmentPlacements", ct) && await db.Database.SqlQuery<int>($"""
                SELECT 1 AS [Value] FROM dbo.EnrollmentPlacements
                WHERE SchoolId = {schoolId} AND AcademicYearId = {yearId} AND SectionId = {sectionId}
                  AND (EffectiveTo IS NULL OR EffectiveTo > SYSUTCDATETIME())
                """).AnyAsync(ct))
                return Conflict(Orbit.Web.ServerText.Say("لا يمكن أرشفة شعبة لها تسجيلات قائمة أو مجدولة.", "A section with current or scheduled enrollments cannot be archived."));
            if (await HasClassDependencyTable("TeachingAssignments", ct) && await db.Database.SqlQuery<int>($"""
                SELECT 1 AS [Value] FROM dbo.TeachingAssignments
                WHERE SchoolId = {schoolId} AND AcademicYearId = {yearId} AND SectionId = {sectionId} AND Status = 'Active'
                """).AnyAsync(ct))
                return Conflict(Orbit.Web.ServerText.Say("لا يمكن أرشفة شعبة لها تكليفات تدريس نشطة.", "A section with active teaching assignments cannot be archived."));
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
                return BadRequest(Orbit.Web.ServerText.Say("أدخل اسم شعبة من حرف واحد إلى ٤٠ حرفًا.", "Enter a section name of 1 to 40 characters."));
            var siblings = await db.Database.SqlQuery<string>($"""
                SELECT NormalizedName AS [Value] FROM dbo.Sections
                WHERE SchoolId = {schoolId} AND AcademicYearId = {yearId} AND GradeId = {section.GradeId} AND Id <> {sectionId}
                """).ToListAsync(ct);
            if (siblings.Any(sibling => NormalizeSectionName(sibling) == normalized))
                return Conflict(Orbit.Web.ServerText.Say("اسم الشعبة مستخدم في هذا الصف والسنة.", "This section name is already used in this grade and year."));
            try
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE dbo.Sections SET Name = {display}, NormalizedName = {normalized}, UpdatedAt = SYSUTCDATETIME()
                    WHERE Id = {sectionId} AND SchoolId = {schoolId} AND AcademicYearId = {yearId} AND Version = {section.Version}
                    """, ct);
            }
            catch (Microsoft.Data.SqlClient.SqlException error) when (error.Number is 2601 or 2627)
            {
                return Conflict(Orbit.Web.ServerText.Say("اسم الشعبة مستخدم في هذا الصف والسنة.", "This section name is already used in this grade and year."));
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

    internal static readonly string[] ArabicSections =
        ["أ","ب","ج","د","ه","و","ز","ح","ط","ي","ك","ل","م","ن","س","ع","ف","ص","ق","ر","ش","ت","ث","خ","ذ","ض"];






}
