using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Ai.Admin;

namespace Orbit.Web.Data;

/// <summary>A unit of the curriculum with its lessons, as names a teacher can choose from.</summary>
public sealed record CurriculumUnit(string Name, IReadOnlyList<string> Lessons);

/// <summary>Reads the units and lessons of a grade and subject from the curriculum tree, so that a form can offer them instead of asking for typing.</summary>
public static class CurriculumPlaces
{
    public static async Task<IReadOnlyList<CurriculumUnit>> ReadAsync(OrbitIdentityContext db, string subjectCode, int grade, bool arabic, CancellationToken ct)
    {
        var nodes = await db.Set<AiCurriculumNode>().AsNoTracking().Where(node => node.IsActive).OrderBy(node => node.SortOrder).ToListAsync(ct);
        var children = nodes.ToLookup(node => node.ParentId);
        var byId = nodes.ToDictionary(node => node.Id);
        string Name(AiCurriculumNode node) => arabic ? node.NameAr : string.IsNullOrWhiteSpace(node.NameEn) ? node.NameAr : node.NameEn;
        var subjects = nodes.Where(node => node.Kind == "Subject" && CurriculumSubjectCodes.Same(node.Code, subjectCode) &&
            node.ParentId is { } parent && byId.TryGetValue(parent, out var of) && of.Code == grade.ToString(CultureInfo.InvariantCulture));
        return [.. subjects.SelectMany(subject => children[subject.Id]).Where(node => node.Kind == "Unit")
            .Select(unit => new CurriculumUnit(Name(unit), [.. children[unit.Id].Where(node => node.Kind == "Lesson").Select(Name).Distinct()]))
            .DistinctBy(unit => unit.Name)];
    }

    /// <summary>The grade and catalog subject of a channel, to fill in a form that is opened from it. Null for what the channel does not say.</summary>
    public static async Task<(Guid? SubjectId, int? Grade)> OfChannelAsync(OrbitIdentityContext db, EducationalChannel channel, CancellationToken ct)
    {
        if (channel.Kind != "School") return (channel.StandaloneSubjectId, null);
        var subject = await db.Set<SchoolSubject>().Where(row => row.Id == channel.SubjectId).Select(row => row.CatalogSubjectId).SingleOrDefaultAsync(ct);
        var grades = await (from target in db.Set<ChannelSection>()
                            join section in db.Set<Section>() on target.SectionId equals section.Id
                            join grade in db.Set<Grade>() on section.GradeId equals grade.Id
                            where target.ChannelId == channel.Id
                            select grade.NumericLevel).Distinct().ToListAsync(ct);
        return (subject, grades.Count == 1 ? (int?)grades[0] : null);
    }
}
