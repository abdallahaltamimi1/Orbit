using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Materials;

/// <summary>One material as a student or teacher sees it. Without approval notes, reviewers or who else may read it.</summary>
public sealed record LibraryItem(string Id, string Title, string Language, Guid SubjectId, string SubjectAr, string SubjectEn, Guid GradeId, string Grade, string Year,
    IReadOnlyList<string> Sections, DateTimeOffset UpdatedAt, bool HasFile);

/// <summary>
/// The learning materials a student or teacher may open. Every list and every download asks the same question as the AI does
/// (<see cref="SchoolMaterialSources.ReadableAsync"/>), so a page can never show more than the AI may use, or the other way round.
/// </summary>
public sealed class MaterialLibrary(OrbitIdentityContext db, SchoolMaterialSources materials, AiUploadStorage storage)
{
    /// <summary>Whether there is anything to open; for the navigation.</summary>
    public async Task<bool> AnyAsync(AiPrincipal who, CancellationToken ct) => (await materials.ReadableAsync(who, ct)).Count > 0;

    public async Task<IReadOnlyList<LibraryItem>> ListAsync(AiPrincipal who, CancellationToken ct)
    {
        var ids = (await materials.ReadableAsync(who, ct)).Select(x => x.Id).ToList();
        if (ids.Count == 0) return [];
        var rows = await (from source in db.Set<AiKnowledgeSource>().AsNoTracking().Where(x => ids.Contains(x.Id))
                          join material in db.Set<SchoolMaterial>() on source.Id equals material.SourceId
                          join version in db.Set<AiSourceVersion>().Where(x => x.IsActive) on source.Id equals version.SourceId
                          join subject in db.Set<SchoolSubject>() on material.SchoolSubjectId equals subject.Id
                          join grade in db.Set<Grade>() on material.GradeId equals grade.Id
                          join year in db.Set<AcademicYear>() on material.AcademicYearId equals year.Id
                          orderby grade.NumericLevel, subject.Name, source.Title
                          select new
                          {
                              source.Id, source.Title, source.Language, SubjectId = subject.Id, subject.Name, subject.NameAr, subject.NameEn, GradeId = grade.Id, Grade = grade.Name,
                              Year = year.Name, version.IngestedAt,
                              HasFile = db.Set<AiOriginalDocument>().Any(x => x.SourceId == source.Id && x.VersionNumber == version.Number)
                          }).ToListAsync(ct);
        var sections = (await (from link in db.Set<SchoolMaterialSection>().AsNoTracking().Where(x => ids.Contains(x.SourceId))
                               join section in db.Set<Section>() on link.SectionId equals section.Id
                               orderby section.Name
                               select new { link.SourceId, section.Name }).ToListAsync(ct)).ToLookup(x => x.SourceId, x => x.Name);
        return rows.Select(x => new LibraryItem(x.Id, x.Title, x.Language, x.SubjectId, x.NameAr ?? x.Name, x.NameEn ?? x.Name, x.GradeId, x.Grade, x.Year,
            [.. sections[x.Id]], x.IngestedAt, x.HasFile)).ToList();
    }

    /// <summary>The approved file of a material this person may read now, or null. A pending, rejected or replaced version is never opened here.</summary>
    public async Task<OriginalDownload?> OpenAsync(AiPrincipal who, string sourceId, CancellationToken ct)
    {
        if ((await materials.ReadableAsync(who, ct)).FirstOrDefault(x => x.Id == sourceId) is not { } source) return null;
        var file = await (from original in db.Set<AiOriginalDocument>().AsNoTracking().Where(x => x.SourceId == sourceId)
                          join version in db.Set<AiSourceVersion>().Where(x => x.IsActive) on new { original.SourceId, Number = original.VersionNumber } equals new { version.SourceId, version.Number }
                          select new { original.Id, original.FileExtension }).SingleOrDefaultAsync(ct);
        if (file is null) return null;
        try
        {
            return new OriginalDownload(storage.OpenOriginal(file.Id), file.FileExtension == ".pdf" ? "application/pdf" : "text/plain", FileName(source.Title) + file.FileExtension);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private static string FileName(string title)
    {
        var name = string.Concat(title.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : ' ')).Trim();
        return name.Length == 0 ? "material" : name[..Math.Min(name.Length, 80)];
    }
}
