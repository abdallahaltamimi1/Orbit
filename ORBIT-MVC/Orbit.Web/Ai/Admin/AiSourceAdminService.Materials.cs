using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Security;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Admin;

/// <summary>What a school manager fills in for a learning material. The school is not part of it: it comes from the verified manager.</summary>
public sealed record MaterialInput(string Title, string Language, Guid AcademicYearId, Guid SubjectId, Guid GradeId, IReadOnlyCollection<Guid> SectionIds,
    SourceAudience Audience);

public sealed record MaterialChoice(Guid Id, string NameAr, string NameEn);
public sealed record MaterialSectionChoice(Guid Id, Guid AcademicYearId, Guid GradeId, string Name);
/// <summary>The subjects, grades, years and classes of one school that a material can be for.</summary>
public sealed record MaterialChoices(IReadOnlyList<MaterialChoice> Years, IReadOnlyList<MaterialChoice> Subjects, IReadOnlyList<MaterialChoice> Grades,
    IReadOnlyList<MaterialSectionChoice> Sections);

/// <summary>Where a material belongs, with the names a page shows.</summary>
public sealed record MaterialPlaceView(SchoolMaterial Place, string SubjectAr, string SubjectEn, string Grade, string Year, bool YearActive,
    IReadOnlyList<Guid> SectionIds, IReadOnlyList<string> Sections);

/// <summary>
/// The learning materials of a school. A material is an ordinary school source plus one row that says for which subject, grade and year it is, so uploading,
/// reading the file, versions, approval, revoking and the private originals all stay the one workflow of this class. Only its place is new.
/// </summary>
public sealed partial class AiSourceAdminService
{
    /// <summary>The ids of the school's learning materials; none for the platform admin and while the tables do not exist yet.</summary>
    private async Task<HashSet<string>> MaterialIdsAsync(AiPrincipal actor, CancellationToken ct) =>
        actor.Role == AiRole.SchoolAdmin && Guid.TryParse(actor.SchoolId, out var schoolId) && await SchoolMaterialScope.IsReadyAsync(db, ct)
            ? [.. await db.Set<SchoolMaterial>().AsNoTracking().Where(x => x.SchoolId == schoolId).Select(x => x.SourceId).ToListAsync(ct)] : [];

    /// <summary>Whether this source is one of the school's learning materials, which have their own pages.</summary>
    public async Task<bool> IsMaterialAsync(AiPrincipal actor, string sourceId, CancellationToken ct) => (await MaterialIdsAsync(actor, ct)).Contains(sourceId);

    public Task<SchoolMaterialSettings> MaterialSettingsAsync(AiPrincipal actor, CancellationToken ct) =>
        SchoolMaterialScope.SettingsAsync(db, Guid.TryParse(actor.SchoolId, out var schoolId) ? schoolId : Guid.Empty, ct);

    /// <summary>What the manager can choose from. Archived years and inactive subjects, grades and classes are not offered.</summary>
    public async Task<MaterialChoices> MaterialChoicesAsync(AiPrincipal actor, CancellationToken ct)
    {
        if (actor.Role != AiRole.SchoolAdmin || !Guid.TryParse(actor.SchoolId, out var schoolId)) return new([], [], [], []);
        var years = await db.Set<AcademicYear>().AsNoTracking().Where(x => x.SchoolId == schoolId && x.Status != "Archived")
            .OrderBy(x => x.Status == "Active" ? 0 : 1).ThenByDescending(x => x.StartDate).ToListAsync(ct);
        var subjects = await db.Set<SchoolSubject>().AsNoTracking().Where(x => x.SchoolId == schoolId && x.Status == "Active").OrderBy(x => x.Name).ToListAsync(ct);
        var grades = await db.Set<Grade>().AsNoTracking().Where(x => x.SchoolId == schoolId && x.Status == "Active")
            .OrderBy(x => x.NumericLevel).ThenBy(x => x.Name).ToListAsync(ct);
        var yearIds = years.Select(x => x.Id).ToList();
        var sections = await db.Set<Section>().AsNoTracking().Where(x => x.SchoolId == schoolId && x.Status == "Active" && yearIds.Contains(x.AcademicYearId))
            .OrderBy(x => x.Name).ToListAsync(ct);
        return new([.. years.Select(x => new MaterialChoice(x.Id, x.Name, x.Name))], [.. subjects.Select(x => new MaterialChoice(x.Id, x.NameAr ?? x.Name, x.NameEn ?? x.Name))],
            [.. grades.Select(x => new MaterialChoice(x.Id, x.Name, x.Name))], [.. sections.Select(x => new MaterialSectionChoice(x.Id, x.AcademicYearId, x.GradeId, x.Name))]);
    }

    /// <summary>The places of the school's materials, by source id.</summary>
    public async Task<IReadOnlyDictionary<string, MaterialPlaceView>> MaterialPlacesAsync(AiPrincipal actor, CancellationToken ct)
    {
        var ids = (await MaterialIdsAsync(actor, ct)).ToList();
        if (ids.Count == 0) return new Dictionary<string, MaterialPlaceView>();
        var rows = await (from material in db.Set<SchoolMaterial>().AsNoTracking().Where(x => ids.Contains(x.SourceId))
                          join subject in db.Set<SchoolSubject>() on material.SchoolSubjectId equals subject.Id
                          join grade in db.Set<Grade>() on material.GradeId equals grade.Id
                          join year in db.Set<AcademicYear>() on material.AcademicYearId equals year.Id
                          select new { material, subject.Name, subject.NameAr, subject.NameEn, Grade = grade.Name, Year = year.Name, year.Status }).ToListAsync(ct);
        var sections = (await (from link in db.Set<SchoolMaterialSection>().AsNoTracking().Where(x => ids.Contains(x.SourceId))
                               join section in db.Set<Section>() on link.SectionId equals section.Id
                               orderby section.Name
                               select new { link.SourceId, section.Id, section.Name }).ToListAsync(ct)).ToLookup(x => x.SourceId);
        return rows.ToDictionary(x => x.material.SourceId, x => new MaterialPlaceView(x.material, x.NameAr ?? x.Name, x.NameEn ?? x.Name, x.Grade, x.Year, x.Status == "Active",
            [.. sections[x.material.SourceId].Select(s => s.Id)], [.. sections[x.material.SourceId].Select(s => s.Name)]));
    }

    /// <summary>Creates the material and queues its file. Like every upload it waits, invisible, until the manager approves the version.</summary>
    public async Task<AiAdminResult> CreateMaterialAsync(AiPrincipal actor, MaterialInput input, UploadedFile file, CancellationToken ct)
    {
        var (problem, place) = await CheckMaterialAsync(actor, input, null, ct);
        problem ??= CheckFile(file) ?? await CheckCapacityAsync(actor, ct);
        if (problem is not null) return AiAdminResult.Fail(problem);
        var now = DateTimeOffset.UtcNow;
        var source = new AiKnowledgeSource
        {
            Id = Guid.NewGuid().ToString("N"), Title = input.Title.Trim(), Subject = place!.SubjectCode, GradeLevel = place.GradeCode, Language = input.Language,
            Scope = SchoolScope, OwnerSchoolId = place.SchoolId, SchoolKind = nameof(SchoolSourceKind.EducationalMaterial), Audience = input.Audience,
            Authorization = "Unverified", CreatedAt = now, UpdatedAt = now
        };
        db.Add(source);
        db.Add(new SchoolMaterial
        {
            SourceId = source.Id, SchoolId = place.SchoolId, SchoolSubjectId = input.SubjectId, GradeId = input.GradeId, AcademicYearId = input.AcademicYearId,
            CreatedAt = now, UpdatedAt = now
        });
        AddSections(source.Id, place.SchoolId, input);
        AiAdminAudit.Record(db, ActorId(actor), "MaterialCreated", "Source", source.Id, $"{source.Title}, audience: {source.Audience}");
        return await QueueUploadAsync(actor, source.Id, file, ct);
    }

    /// <summary>Changes the title, the language and the place of a material. The next request of every person already follows the new place.</summary>
    public async Task<AiAdminResult> UpdateMaterialAsync(AiPrincipal actor, string sourceId, MaterialInput input, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlServerKnowledgeStore.BumpRevisionAsync(db, ct);
        var source = await FindManagedAsync(actor, sourceId, ct);
        if (source is null || !(await MaterialIdsAsync(actor, ct)).Contains(sourceId)) return AiAdminResult.Fail("Error.NotFound");
        var material = await db.Set<SchoolMaterial>().SingleAsync(x => x.SourceId == sourceId, ct);
        var (problem, place) = await CheckMaterialAsync(actor, input, material, ct);
        if (problem is not null) return AiAdminResult.Fail(problem);
        (source.Title, source.Language, source.Subject, source.GradeLevel, source.Audience) = (input.Title.Trim(), input.Language, place!.SubjectCode, place.GradeCode, input.Audience);
        (material.SchoolSubjectId, material.GradeId, material.AcademicYearId) = (input.SubjectId, input.GradeId, input.AcademicYearId);
        source.UpdatedAt = material.UpdatedAt = DateTimeOffset.UtcNow;
        await db.Set<SchoolMaterialSection>().Where(x => x.SourceId == sourceId).ExecuteDeleteAsync(ct);
        AddSections(sourceId, place.SchoolId, input);
        AiAdminAudit.Record(db, ActorId(actor), "MaterialEdited", "Source", sourceId, $"{source.Title}, audience: {source.Audience}");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return AiAdminResult.Success();
    }

    private void AddSections(string sourceId, Guid schoolId, MaterialInput input)
    {
        foreach (var sectionId in input.SectionIds.Distinct())
            db.Add(new SchoolMaterialSection { SourceId = sourceId, SectionId = sectionId, SchoolId = schoolId, AcademicYearId = input.AcademicYearId, GradeId = input.GradeId });
    }

    private sealed record CheckedPlace(Guid SchoolId, string SubjectCode, string GradeCode);

    /// <summary>
    /// Checks every id against the manager's own school. The browser only offers matching choices, but a request can contain anything.
    /// What a stored material already has stays allowed, so its title can still be edited after its year was archived.
    /// </summary>
    private async Task<(string? Problem, CheckedPlace? Place)> CheckMaterialAsync(AiPrincipal actor, MaterialInput input, SchoolMaterial? stored, CancellationToken ct)
    {
        if (actor.Role != AiRole.SchoolAdmin || !Guid.TryParse(actor.SchoolId, out var schoolId)) return ("Error.School.NoSchool", null);
        if (!await SchoolMaterialScope.IsReadyAsync(db, ct)) return ("Error.Material.NotReady", null);
        if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Trim().Length > 300) return ("Error.Source.Title", null);
        if (!AllowedLanguages.Contains(input.Language)) return ("Error.Source.Language", null);
        if (!SourceAudienceDefaults.IsValid(input.Audience)) return ("Error.Source.Audience", null);
        var year = await db.Set<AcademicYear>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == input.AcademicYearId && x.SchoolId == schoolId, ct);
        var grade = await db.Set<Grade>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == input.GradeId && x.SchoolId == schoolId, ct);
        var subject = await db.Set<SchoolSubject>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == input.SubjectId && x.SchoolId == schoolId, ct);
        if (year is null || year.Status == "Archived" && stored?.AcademicYearId != year.Id) return ("Error.Material.Year", null);
        if (subject is null || subject.Status != "Active" && stored?.SchoolSubjectId != subject.Id) return ("Error.Material.Subject", null);
        if (grade is null || grade.Status != "Active" && stored?.GradeId != grade.Id) return ("Error.Material.Grade", null);
        var wanted = input.SectionIds.Distinct().ToList();
        var found = await db.Set<Section>().CountAsync(x => wanted.Contains(x.Id) && x.SchoolId == schoolId && x.AcademicYearId == year.Id && x.GradeId == grade.Id, ct);
        if (found != wanted.Count) return ("Error.Material.Sections", null);
        // The same codes as ORBIT's curriculum, so a material and the curriculum of its subject and grade can be found together.
        var code = subject.CatalogSubjectId is { } catalogId ? await db.Set<SubjectCatalogEntry>().Where(x => x.Id == catalogId).Select(x => x.Code).SingleOrDefaultAsync(ct) : null;
        return (null, new(schoolId, (code ?? subject.NameEn ?? subject.Name).Truncate(100), (grade.NumericLevel?.ToString() ?? grade.Name).Truncate(50)));
    }

    // ---- settings -------------------------------------------------------------------------------------------------

    /// <summary>
    /// Saves which sources the AI uses for the school and whether an external provider may process its materials. Both are read again for every AI request, so a
    /// change counts at once. The change and its audit row are one save.
    /// </summary>
    /// <param name="version">What the page showed (empty when nothing was saved yet), so one manager never overwrites another's decision unseen.</param>
    public async Task<AiAdminResult> SaveMaterialSettingsAsync(AiPrincipal actor, string? sourceMode, bool hostedAllowed, string? version, CancellationToken ct)
    {
        if (actor.Role != AiRole.SchoolAdmin || !Guid.TryParse(actor.SchoolId, out var schoolId)) return AiAdminResult.Fail("Error.School.NoSchool");
        if (sourceMode is not (SchoolMaterialSettings.SchoolOnly or SchoolMaterialSettings.SchoolThenOrbit)) return AiAdminResult.Fail("Error.Material.Mode");
        if (!await SchoolMaterialScope.IsReadyAsync(db, ct)) return AiAdminResult.Fail("Error.Material.NotReady");
        var settings = await db.Set<SchoolMaterialSettings>().SingleOrDefaultAsync(x => x.SchoolId == schoolId, ct);
        if ((settings is null ? "" : Convert.ToHexString(settings.Version)) != (version ?? "")) return AiAdminResult.Fail("Error.Material.Changed");
        var before = settings ?? new SchoolMaterialSettings();
        var detail = $"{before.SourceMode} -> {sourceMode}, external processing: {before.HostedAllowed} -> {hostedAllowed}";
        if (settings is null) db.Add(settings = new SchoolMaterialSettings { SchoolId = schoolId });
        (settings.SourceMode, settings.HostedAllowed, settings.UpdatedByUserId, settings.UpdatedAt) = (sourceMode, hostedAllowed, ActorId(actor), DateTimeOffset.UtcNow);
        AiAdminAudit.Record(db, ActorId(actor), "MaterialSettings", "School", schoolId.ToString(), detail);
        // Two managers saving at once: one row version or one primary key wins, the other is asked to look again.
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { return AiAdminResult.Fail("Error.Material.Changed"); }
        return AiAdminResult.Success();
    }
}
