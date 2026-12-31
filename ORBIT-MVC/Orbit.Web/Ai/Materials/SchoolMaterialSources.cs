using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.Materials;

/// <summary>What the AI may use for one person, subject and grade.</summary>
/// <param name="SourceIds">The school's materials this person may read. Empty: the school has none, and everything works as without this feature.</param>
/// <param name="OrbitAllowed">ORBIT's curriculum may be used where the materials do not have the answer.</param>
/// <param name="KeepLocal">The school has not allowed external processing, so nothing that contains its material may leave ORBIT.</param>
public sealed record MaterialPlan(IReadOnlyList<string> SourceIds, bool OrbitAllowed, bool KeepLocal)
{
    public static readonly MaterialPlan None = new([], true, false);
    public bool Any => SourceIds.Count > 0;
    /// <summary>The school decided that only its own materials count, and it has some here.</summary>
    public bool SchoolOnly => Any && !OrbitAllowed;

    /// <summary>The same request, answered from the school's materials alone.</summary>
    public AiRequest FromSchool(AiRequest request) => request with
    {
        SourceIds = SourceIds, ChosenSources = true, KeepLocal = KeepLocal,
        // The pages of another book mean nothing here.
        Pages = request.Pages is { SourceId: { } book } pages && !SourceIds.Contains(book) ? pages with { SourceId = null, From = 0, To = 0 } : request.Pages
    };
}

/// <summary>What one text of a lesson is written from.</summary>
/// <param name="School">Write it from the school's materials. False: from ORBIT's sources, as without this feature.</param>
/// <param name="Problem">Why nothing may be written for this lesson any more, or null.</param>
public sealed record LessonSources(MaterialPlan Plan, bool School, string? Problem);

/// <summary>Finds the school materials one person may use, and says how they may be used. Nothing is remembered between requests: a withdrawn approval, a changed class and a changed setting count at once.</summary>
public sealed class SchoolMaterialSources(OrbitIdentityContext db, IKnowledgeStore knowledge)
{
    /// <summary>The status when the school allows only its own materials and they do not have the answer.</summary>
    public const string NotInMaterials = "SchoolMaterialsOnly";
    /// <summary>The status when a lesson was written from other sources than the ones the school allows now.</summary>
    public const string OtherSources = "SchoolSourcesChanged";

    /// <summary>The approved materials of the person's own school for their classes. The store asks AccessPolicy about every single one.</summary>
    public async Task<IReadOnlyList<KnowledgeSource>> ReadableAsync(AiPrincipal who, CancellationToken ct)
    {
        if (!Guid.TryParse(who.SchoolId, out var schoolId) || !await SchoolMaterialScope.IsReadyAsync(db, ct)) return [];
        var ids = await db.Set<SchoolMaterial>().AsNoTracking().Where(x => x.SchoolId == schoolId).Select(x => x.SourceId).ToListAsync(ct);
        return ids.Count == 0 ? [] : await knowledge.GetReadableSourcesAsync(new RetrievalFilter(who, SourceIds: ids), ct);
    }

    public static bool IsFor(KnowledgeSource source, string subjectCode, string gradeCode) =>
        CurriculumSubjectCodes.Same(source.Subject, subjectCode) && source.GradeLevel.Equals(gradeCode, StringComparison.OrdinalIgnoreCase);

    public async Task<MaterialPlan> PlanAsync(AiPrincipal who, string subjectCode, string gradeCode, CancellationToken ct) =>
        await PlanAsync(who, [.. (await ReadableAsync(who, ct)).Where(source => IsFor(source, subjectCode, gradeCode))], ct);

    /// <summary>The plan for materials that <see cref="ReadableAsync"/> just returned.</summary>
    public async Task<MaterialPlan> PlanAsync(AiPrincipal who, IReadOnlyList<KnowledgeSource> materials, CancellationToken ct)
    {
        if (materials.Count == 0 || !Guid.TryParse(who.SchoolId, out var schoolId)) return MaterialPlan.None;
        var settings = await SchoolMaterialScope.SettingsAsync(db, schoolId, ct);
        return new([.. materials.Select(source => source.Id)], settings.SourceMode != SchoolMaterialSettings.SchoolOnly, !settings.HostedAllowed);
    }

    /// <summary>
    /// The sources for the next text of a lesson. A new lesson takes the school's materials when there are any. A lesson that has text keeps the kind of source it
    /// started from, so two sources are never mixed in one lesson.
    /// </summary>
    /// <param name="used">The sources the lesson already cites; null for a lesson without any text.</param>
    public async Task<LessonSources> ForLessonAsync(AiPrincipal who, string subjectCode, string gradeCode, IEnumerable<string>? used, CancellationToken ct)
    {
        var plan = await PlanAsync(who, subjectCode, gradeCode, ct);
        if (used is null) return new(plan, plan.Any, null);
        var school = (await AmongAsync(used, ct)).Count > 0;
        return new(plan, school, (school ? !plan.Any : plan.SchoolOnly) ? OtherSources : null);
    }

    /// <summary>Which of these sources are learning material of a school. A saved lesson lists its sources, so this tells what it was written from.</summary>
    public async Task<IReadOnlySet<string>> AmongAsync(IEnumerable<string> sourceIds, CancellationToken ct) =>
        (await SchoolMaterialScope.PlacesAsync(db, sourceIds.Distinct().ToList(), ct)).Keys.ToHashSet();

    /// <summary>
    /// Whether the text of every one of these versions may still be read. Materials are asked for by their ids alone, because they belong to no curriculum edition.
    /// </summary>
    public async Task<bool> StillReadableAsync(AiPrincipal who, string subjectCode, string gradeCode, Guid editionId, IReadOnlyList<(string SourceId, int Version)> used, CancellationToken ct)
    {
        var ids = used.Select(x => x.SourceId).Distinct().ToList();
        var materials = await AmongAsync(ids, ct);
        var books = ids.Where(id => !materials.Contains(id)).ToList();
        List<(Chunk Chunk, KnowledgeSource Source)> visible = [];
        if (books.Count > 0) visible.AddRange(await knowledge.GetReadableChunksAsync(new RetrievalFilter(who, subjectCode, gradeCode, books, editionId.ToString()), false, ct));
        if (materials.Count > 0) visible.AddRange(await knowledge.GetReadableChunksAsync(new RetrievalFilter(who, SourceIds: materials.ToList()), false, ct));
        return used.All(stamp => visible.Any(x => x.Source.Id == stamp.SourceId && x.Chunk.Version == stamp.Version));
    }

    /// <summary>
    /// The sources simply do not have it. A text that was written and failed its checks, or that may not be sent, is another matter: it must not make another
    /// source answer in its place.
    /// </summary>
    public static bool NotCovered(AiAnswer answer) => answer is { Status: AnswerStatus.NoRelevantSources, Problem: null } &&
        !answer.Warnings.Any(warning => warning.Contains("discarded", StringComparison.OrdinalIgnoreCase));

    /// <summary>Names the origin behind every source title, in the language of the text, so a reader always sees whose material it is.</summary>
    public static AiAnswer Labelled(AiAnswer answer, bool school, bool arabic)
    {
        var origin = Origin(school, arabic);
        return answer with { Citations = [.. answer.Citations.Select(citation => citation with { SourceTitle = $"{citation.SourceTitle} ({origin})" })] };
    }

    public static string Origin(bool school, bool arabic) => (school, arabic) switch
    {
        (true, true) => "مادة المدرسة", (true, false) => "School material", (false, true) => "منهاج ORBIT", (false, false) => "ORBIT curriculum"
    };
}

/// <summary>
/// Answers the engine's question "may this material leave ORBIT?" from the database, for every request again. It opens its own scope because the engine lives as
/// long as the application, while a database context lives for one request.
/// </summary>
public sealed class SchoolMaterialConsent(IServiceScopeFactory scopes) : ISchoolMaterialConsent
{
    public async Task<bool> MayLeaveAsync(string schoolId, IReadOnlyCollection<string> sourceIds, CancellationToken ct)
    {
        if (sourceIds.Count == 0 || !Guid.TryParse(schoolId, out var id)) return false;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrbitIdentityContext>();
        if (!await SchoolMaterialScope.IsReadyAsync(db, ct)) return false;
        var wanted = sourceIds.Distinct().ToList();
        return await db.Set<SchoolMaterialSettings>().AnyAsync(x => x.SchoolId == id && x.HostedAllowed, ct) &&
            await db.Set<SchoolMaterial>().CountAsync(x => x.SchoolId == id && wanted.Contains(x.SourceId), ct) == wanted.Count;
    }
}
