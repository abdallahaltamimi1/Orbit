using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>Creates private drafts through the shared, source-authorized RAG engine.</summary>
public sealed class TeacherStudioService(OrbitIdentityContext db, AiCurriculumService curriculum,
    IKnowledgeStore sources, RagService engine, IAiQuotaPolicy quota, IAiUsageLog usage,
    SubscriptionEntitlements entitlements, ILogger<TeacherStudioService> log)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<List<TeacherAiDraft>> ListAsync(AiPrincipal who, CancellationToken ct)
    {
        if (!Guid.TryParse(who.UserId, out var owner)) return Task.FromResult(new List<TeacherAiDraft>());
        Guid? schoolId = Guid.TryParse(who.SchoolId, out var school) ? school : null;
        return db.Set<TeacherAiDraft>().AsNoTracking().Where(x => x.TeacherUserId == owner && x.SchoolId == schoolId)
            .OrderByDescending(x => x.UpdatedAt).Take(100).ToListAsync(ct);
    }

    public async Task<TeacherStudioPage?> GetAsync(AiPrincipal who, Guid id, CancellationToken ct)
    {
        if (who.Role != AiRole.Teacher || !Guid.TryParse(who.UserId, out var owner)) return null;
        var draft = await db.Set<TeacherAiDraft>().SingleOrDefaultAsync(x => x.Id == id && x.TeacherUserId == owner, ct);
        if (draft is null || draft.SchoolId?.ToString() != who.SchoolId) return null;
        var identity = await curriculum.ResolveIdentityAsync(draft.CurriculumNodeId, ct);
        if (identity is null || identity.Value.EditionId != draft.CurriculumEditionId ||
            identity.Value.GradeCode != draft.GradeCode || identity.Value.SubjectCode != draft.SubjectCode) return null;
        var sections = JsonSerializer.Deserialize<List<TeacherStudioSection>>(draft.SectionsJson, Json) ?? [];
        var stamps = JsonSerializer.Deserialize<List<TeacherStudioSource>>(draft.SourcesJson, Json) ?? [];
        if (!TeacherStudioParser.Valid(sections, draft.Workflow)) return null;
        var readable = await SourcesReadableAsync(who, draft, stamps, ct);
        return new TeacherStudioPage(draft, sections, stamps, readable, null);
    }

    public async Task<TeacherStudioResult> GenerateAsync(AiPrincipal who, TeacherStudioInput input, CancellationToken ct)
    {
        if (who.Role != AiRole.Teacher || !Guid.TryParse(who.UserId, out var owner) ||
            input.Language is not ("ar" or "en") || input.Workflow is not ("Create" or "Prepare") ||
            input.Format is not ("docx" or "pptx" or "pdf") || input.DurationMinutes is < 10 or > 240 ||
            input.Topic.Trim().Length is < 2 or > 200 ||
            input.Strategy is not ("direct" or "cooperative" or "inquiry" or "problems" or "flipped" or "recommend"))
            return new("Invalid");
        var node = await db.Set<AiCurriculumNode>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == input.NodeId, ct);
        if (node is null || node.Kind != "Lesson") return new("InvalidCurriculum");
        var identity = await curriculum.ResolveIdentityAsync(input.NodeId, ct);
        if (identity is null) return new("InvalidCurriculum");
        if (await db.Set<TeacherAiDraft>().CountAsync(x => x.TeacherUserId == owner, ct) >= 100) return new("Limit");
        var instruction = $"{input.Workflow.ToUpperInvariant()} lesson: {input.Topic.Trim()}. " +
            $"Duration {input.DurationMinutes} minutes. Teaching strategy: {input.Strategy}. " +
            "Use the selected curriculum lesson and only the cited, authorized sources. " +
            "If the strategy is recommend, recommend a suitable teaching strategy and explain it in the strategy/activity section. " +
            "Do not invent facts or citations. Include reasonable time allocation and differentiation.";
        var (status, answer) = await AskAsync(who, identity.Value, input.Language, input.Topic.Trim(), instruction, ct);
        if (answer is null) return new(status);
        var sections = TeacherStudioParser.Parse(answer.Text, input.Workflow);
        if (!TeacherStudioParser.Valid(sections, input.Workflow)) return new("InvalidModelOutput");
        var stamps = answer.Citations.Where(x => x.Cited).Select(x =>
            new TeacherStudioSource(x.SourceId, x.Version, x.SourceTitle, x.PageStart, x.PageEnd)).Distinct().Take(20).ToList();
        if (stamps.Count == 0) return new("NoSources");
        var draft = new TeacherAiDraft
        {
            Id = Guid.NewGuid(), TeacherUserId = owner,
            SchoolId = Guid.TryParse(who.SchoolId, out var school) ? school : null,
            CurriculumNodeId = input.NodeId, CurriculumEditionId = identity.Value.EditionId,
            GradeCode = identity.Value.GradeCode, SubjectCode = identity.Value.SubjectCode,
            Topic = input.Topic.Trim(), Workflow = input.Workflow, Language = input.Language,
            Strategy = input.Strategy, Format = input.Format, DurationMinutes = input.DurationMinutes,
            SectionsJson = JsonSerializer.Serialize(sections, Json), SourcesJson = JsonSerializer.Serialize(stamps, Json),
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
        };
        if (!await SourcesReadableAsync(who, draft, stamps, ct)) return new("SourcesChanged");
        db.Add(draft);
        await db.SaveChangesAsync(ct);
        return new("Ok", draft.Id);
    }

    public async Task<TeacherStudioResult> SaveAsync(AiPrincipal who, Guid id,
        IReadOnlyList<TeacherStudioSection> sections, string version, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return new("NotFound");
        if (!page.SourcesReadable) return new("SourcesChanged");
        if (Convert.ToHexString(page.Draft.Version) != version || !TeacherStudioParser.Valid(sections, page.Draft.Workflow))
            return new("InvalidOrBusy");
        var json = JsonSerializer.Serialize(sections, Json);
        if (json.Length > 64000) return new("Limit");
        page.Draft.SectionsJson = json;
        page.Draft.UpdatedAt = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return new("Busy"); }
        return new("Ok", id);
    }

    public async Task<TeacherStudioResult> DuplicateAsync(AiPrincipal who, Guid id, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return new("NotFound");
        if (!page.SourcesReadable) return new("SourcesChanged");
        if (await db.Set<TeacherAiDraft>().CountAsync(x => x.TeacherUserId == page.Draft.TeacherUserId, ct) >= 100)
            return new("Limit");
        var source = page.Draft;
        var copy = new TeacherAiDraft
        {
            Id = Guid.NewGuid(), TeacherUserId = source.TeacherUserId, SchoolId = source.SchoolId,
            CurriculumNodeId = source.CurriculumNodeId, CurriculumEditionId = source.CurriculumEditionId,
            GradeCode = source.GradeCode, SubjectCode = source.SubjectCode, Topic = source.Topic,
            Workflow = source.Workflow, Language = source.Language, Strategy = source.Strategy, Format = source.Format,
            DurationMinutes = source.DurationMinutes, SectionsJson = source.SectionsJson, SourcesJson = source.SourcesJson,
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Add(copy);
        await db.SaveChangesAsync(ct);
        return new("Ok", copy.Id);
    }

    public async Task<TeacherStudioResult> ContinueAsPreparationAsync(AiPrincipal who, Guid id, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null || page.Draft.Workflow != "Create") return new("NotFound");
        if (!page.SourcesReadable) return new("SourcesChanged");
        return await GenerateAsync(who, new TeacherStudioInput
        {
            NodeId = page.Draft.CurriculumNodeId, Topic = page.Draft.Topic,
            DurationMinutes = page.Draft.DurationMinutes, Language = page.Draft.Language,
            Workflow = "Prepare", Strategy = page.Draft.Strategy, Format = "docx"
        }, ct);
    }

    public async Task<TeacherStudioResult> SaveToPlannerAsync(AiPrincipal who, Guid id, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null || page.Draft.Workflow != "Prepare") return new("NotFound");
        if (!page.SourcesReadable) return new("SourcesChanged");
        if (page.Draft.LessonPlanId is { } existing) return new("Ok", existing);
        var owner = page.Draft.TeacherUserId;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await SourcesReadableAsync(who, page.Draft, page.Sources, ct)) return new("SourcesChanged");
        await entitlements.GetOrCreateForUpdate("Teacher", owner, ct);
        var subscription = await entitlements.PersonalTeacher(owner, DateTimeOffset.UtcNow, ct);
        if (subscription is null || !subscription.Allows(SubscriptionFeature.Planning)) return new("SubscriptionClosed");
        string Part(string key) => page.Sections.Single(x => x.Key == key).Body;
        var activities = Part("TeacherActivity") + "\n" + Part("StudentActivity") + "\n" + Part("Timing");
        if (activities.Length > 8000) return new("Limit");
        var plan = new LessonPlan
        {
            Id = Guid.NewGuid(), TeacherId = owner, Title = page.Draft.Topic[..Math.Min(160, page.Draft.Topic.Length)],
            Subject = page.Draft.SubjectCode, Topic = page.Draft.Topic[..Math.Min(160, page.Draft.Topic.Length)],
            GradeLevel = page.Draft.GradeCode, DurationMinutes = page.Draft.DurationMinutes,
            Objectives = Part("Outcomes"), PriorLearning = Part("PriorKnowledge"),
            Strategies = Part("Strategies"), Materials = Part("Materials"),
            Activities = activities,
            Assessment = Part("Assessment"), StudentNeeds = Part("Differentiation"),
            // Teacher reflection is intentionally left for the teacher to complete after teaching.
            Status = "Draft", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Add(plan);
        page.Draft.LessonPlanId = plan.Id;
        page.Draft.UpdatedAt = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { return new("Busy"); }
        return new("Ok", plan.Id);
    }

    public async Task<TeacherStudioResult> RegenerateAsync(AiPrincipal who, Guid id, string key, string version, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return new("NotFound");
        if (!page.SourcesReadable) return new("SourcesChanged");
        if (Convert.ToHexString(page.Draft.Version) != version) return new("Busy");
        var section = page.Sections.SingleOrDefault(x => x.Key == key);
        if (section is null) return new("Invalid");
        var input = $"SECTION_ONLY for {page.Draft.Topic}: rewrite the {section.Heading} section only. " +
            $"Teaching strategy: {page.Draft.Strategy}. Duration: {page.Draft.DurationMinutes} minutes. " +
            "Keep it grounded in the selected curriculum sources.";
        var identity = (page.Draft.GradeCode, page.Draft.SubjectCode, page.Draft.CurriculumEditionId);
        var (status, answer) = await AskAsync(who, identity, page.Draft.Language, page.Draft.Topic, input, ct);
        if (answer is null) return new(status);
        var body = answer.Text.Trim();
        if (body.Length is < 10 or > 4000) return new("InvalidModelOutput");
        var sections = page.Sections.Select(x => x.Key == key ? x with { Body = body } : x).ToList();
        var stamps = page.Sources.Concat(answer.Citations.Where(x => x.Cited).Select(x =>
            new TeacherStudioSource(x.SourceId, x.Version, x.SourceTitle, x.PageStart, x.PageEnd))).Distinct().Take(20).ToList();
        if (!await SourcesReadableAsync(who, page.Draft, stamps, ct)) return new("SourcesChanged");
        page.Draft.SectionsJson = JsonSerializer.Serialize(sections, Json);
        page.Draft.SourcesJson = JsonSerializer.Serialize(stamps, Json);
        page.Draft.UpdatedAt = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return new("Busy"); }
        return new("Ok", id);
    }

    private async Task<(string Status, AiAnswer? Answer)> AskAsync(AiPrincipal who,
        (string GradeCode, string SubjectCode, Guid EditionId) identity, string language,
        string topic, string instruction, CancellationToken ct)
    {
        if (!await quota.TryConsumeAsync(who, EducationalTask.TeacherLessonPlan, ct)) return ("QuotaClosed", null);
        var answer = await engine.AskAsync(new AiRequest(who, EducationalTask.TeacherLessonPlan, instruction,
            Subject: identity.SubjectCode, GradeLevel: identity.GradeCode, ResponseLanguage: language,
            CurriculumEditionId: identity.EditionId.ToString(), RetrievalQuery: topic), ct);
        try
        {
            await usage.RecordAsync(new AiUsageEntry(who.UserId, who.SchoolId, who.Role,
                EducationalTask.TeacherLessonPlan, answer.Status, answer.Model, answer.Elapsed,
                answer.Citations.Count, DateTimeOffset.UtcNow), ct);
        }
        catch (Exception ex) { log.LogWarning(ex, "Teacher AI usage could not be recorded."); }
        if (answer.Status != AnswerStatus.Grounded) return (answer.Status.ToString(), null);
        if (!answer.Citations.Any(x => x.Cited)) return ("NoSources", null);
        return ("Ok", answer);
    }

    private async Task<bool> SourcesReadableAsync(AiPrincipal who, TeacherAiDraft draft,
        IReadOnlyList<TeacherStudioSource> stamps, CancellationToken ct)
    {
        if (stamps.Count == 0) return false;
        var ids = stamps.Select(x => x.SourceId).Distinct().ToList();
        var visible = await sources.GetReadableChunksAsync(new RetrievalFilter(who,
            draft.SubjectCode, draft.GradeCode, ids, draft.CurriculumEditionId.ToString()), false, ct);
        return stamps.All(stamp => visible.Any(x => x.Source.Id == stamp.SourceId && x.Chunk.Version == stamp.Version));
    }
}
