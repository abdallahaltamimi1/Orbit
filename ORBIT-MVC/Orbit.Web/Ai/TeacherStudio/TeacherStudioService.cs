using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Retrieval;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>Creates private drafts through the shared, source-authorized RAG engine.</summary>
public sealed partial class TeacherStudioService(OrbitIdentityContext db, AiCurriculumService curriculum,
    IKnowledgeStore sources, RagService engine, IAiQuotaPolicy quota, IAiUsageConfirmation confirmation,
    IAiUsageLog usage, SubscriptionEntitlements entitlements, SchoolChannelAccess assignments, ILogger<TeacherStudioService> log)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<List<TeacherAiDraft>> ListAsync(AiPrincipal who, CancellationToken ct)
    {
        if (!Guid.TryParse(who.UserId, out var owner)) return Task.FromResult(new List<TeacherAiDraft>());
        Guid? schoolId = Guid.TryParse(who.SchoolId, out var school) ? school : null;
        return db.Set<TeacherAiDraft>().AsNoTracking().Where(x => x.TeacherUserId == owner && x.SchoolId == schoolId && x.ArchivedAt == null)
            .OrderByDescending(x => x.UpdatedAt).Take(MaxActiveDrafts).ToListAsync(ct);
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
        // Saved Arabic lessons whose headings the model wrote in English are shown, exported and narrated with the Arabic names.
        return new TeacherStudioPage(draft, TeacherStudioParser.LocalizeHeadings(sections, draft.Workflow, draft.Language), stamps, readable, null);
    }

    /// <param name="draftId">Optional id for the new draft, chosen in advance by a background AI job (see AiJob.ResultId). When a draft
    /// with this id already exists for this teacher, the earlier run already saved (and charged) it: it is returned as is, nothing is
    /// generated or charged again. Requests from the page pass nothing and get a new id, exactly as before.</param>
    public async Task<TeacherStudioResult> GenerateAsync(AiPrincipal who, TeacherStudioInput input, CancellationToken ct, Guid? draftId = null)
    {
        if (draftId is { } existingId && Guid.TryParse(who.UserId, out var caller) &&
            await db.Set<TeacherAiDraft>().AsNoTracking().AnyAsync(x => x.Id == existingId && x.TeacherUserId == caller, ct))
            return new("Ok", existingId);
        if (who.Role != AiRole.Teacher || !Guid.TryParse(who.UserId, out var owner) ||
            input.Language is not ("ar" or "en") || input.Workflow is not ("Create" or "Prepare") ||
            input.Format is not ("docx" or "pptx" or "pdf") || input.DurationMinutes is < 10 or > 240 ||
            input.Topic.Trim().Length is < 2 or > 200 ||
            !TeacherLessonOptions.IsValidStrategy(input.Strategy) || !TeacherLessonOptions.ComponentsAreValid(input.Components))
            return new("Invalid");
        var (assignmentOk, sectionId) = await ResolveAssignmentAsync(owner, input.AssignmentId, ct);
        if (!assignmentOk) return new("Invalid");
        // An official lesson is a curriculum Lesson node. A custom lesson (typed by the teacher) points at the Subject node instead:
        // that still fixes the edition, grade and subject, and nothing is ever written to the curriculum tree from teacher input.
        var custom = input.LessonSource == "Custom";
        var node = await db.Set<AiCurriculumNode>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == input.NodeId, ct);
        if (node is null || node.Kind != (custom ? "Subject" : "Lesson")) return new("InvalidCurriculum");
        var identity = await curriculum.ResolveIdentityAsync(input.NodeId, ct);
        if (identity is null) return new("InvalidCurriculum");
        var unitTitle = custom ? CleanUnitTitle(input.UnitTitle) : null;
        if (await ActiveCountAsync(owner, ct) >= MaxActiveDrafts) return new("Limit");
        input.UnitTitle = unitTitle;   // cleaned once here, so the instruction and the stored draft always agree
        var instruction = TeacherLessonOptions.BuildInstruction(input);
        // The approved sources are searched with the lesson title (an official lesson name, or the title the teacher typed).
        // The lesson's printed pages (when its textbook was extracted) make retrieval prefer the lesson's own text over the contents page.
        var hint = await PageHintAsync(node, ct);
        var maxTokens = input.Workflow == "Prepare" ? PrepareTokens : CreateTokens;
        // A small model sometimes answers in a shape that cannot be read. One more attempt with a stricter reminder is allowed (it counts
        // against the quota like any request). Every attempt must still pass the same validation; invalid content is never accepted.
        string status = "Ok";
        AiAnswer? answer = null;
        IReadOnlyList<TeacherStudioSection> sections = [];
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var prepare = input.Workflow == "Prepare";
            var asked = attempt == 1 ? instruction : instruction + (prepare ? PrepareRetryReminder(input.Language) : RetryReminder);
            // Phase 2C localization: a preparation answer written in the wrong language is refused inside AskAsync, before it is charged.
            Func<string, bool>? wrongLanguage = prepare
                ? text => PreparationContentLanguage.PrepareAnswerIsWrongLanguage(text, input.Language) : null;
            // Step 2: a readable preparation must also meet the deterministic educational rules (PreparationQuality). Like the language rule,
            // this is checked inside AskAsync BEFORE the credit confirmation, so a refused answer is never charged.
            Func<string, string?>? quality = prepare ? text => PrepareQualityProblem(text, input.Language) : null;
            // Step 4: an answer that is not complete (it reached the output limit, or - Create Lesson - its last section stops mid-sentence)
            // is refused inside AskAsync before the credit confirmation, and retried once like a failed educational check.
            Func<AiAnswer, string?> complete = prepare ? LessonCompletion.PrepareProblem : LessonCompletion.CreateProblem;
            (status, answer) = await AskAsync(who, identity.Value, input.Language, input.Topic.Trim(), asked, hint, maxTokens,
                prepare ? PrepareMinGrounding : null, ct, wrongLanguage, quality, ownsStructure: prepare, completeness: complete);
            // A wrong-language answer is NOT retried: the retry reminder is about unreadable structure, and the teacher gets the clear
            // WrongLanguage message (not charged, not saved) instead. Low grounding and a failed educational check are retried once.
            if (answer is null && status is GroundingLow or QualityRejected or Incomplete && attempt < MaxAttempts) continue;
            // Sources WERE found; the generated lesson failed verification. That is a refusal, not "no relevant sources" (which tells the
            // teacher to ask for sources to be approved, and turned a custom title into CustomNoSources).
            if (status == GroundingLow) status = "Rejected";
            if (status is QualityRejected or Incomplete) status = "InvalidModelOutput";
            // Never claim curriculum alignment without support: a custom title the approved textbooks do not cover produces no lesson.
            if (custom && answer is null && status is "NoRelevantSources" or "NoSources") status = "CustomNoSources";
            if (answer is null) return new(status);   // quota, sources and provider problems are not retried
            // A preparation cut off at the output limit may still parse (its last field simply ends early), so it is never accepted.
            sections = prepare && Truncated(answer) ? [] : TeacherStudioParser.Parse(answer.Text, input.Workflow, input.Language);
            // The model never writes the four stage durations (see TeacherStudioParser.PrepareDurationKeys): once its 12 sections parse,
            // the official 5/20/15/5 split (scaled to the lesson's total minutes) is appended as the teacher-editable starting point.
            if (input.Workflow == "Prepare" && sections.Count == TeacherStudioParser.PrepareAiKeys.Length)
                sections = AppendDefaultDurations(sections, input.DurationMinutes);
            if (TeacherStudioParser.Valid(sections, input.Workflow)) break;
            log.LogWarning("Teacher lesson attempt {Attempt} could not be read (answer {Length} characters).", attempt, answer.Text.Length);
        }
        if (!TeacherStudioParser.Valid(sections, input.Workflow)) return new("InvalidModelOutput");
        if (answer is null) return new("InvalidModelOutput");
        // The model always writes every section; the ones the teacher did not tick are left out of the saved lesson.
        if (input.Workflow == "Create") sections = TeacherLessonOptions.KeepChosenSections(sections, input.Components);
        // Stable citation identifiers (step 2): the engine's per-request numbers become the draft's own S1, S2, ... in first-cited order, a
        // marker the engine did not verify is removed, and each stored source carries its marker (see LessonCitations).
        var (merged, markerMap) = LessonCitations.Merge([], answer.Citations, answer.Text);
        // The verified evidence of a preparation is stored with the source it cites: provenance only, never exported.
        var stamps = LessonCitations.AttachEvidence(merged, markerMap, answer.Evidence);
        if (stamps.Count == 0) return new("NoSources");
        // Never cut the list silently: a lesson citing more passages than a draft can list is refused rather than saved with dangling markers.
        if (stamps.Count > LessonCitations.MaxSources) return new("Limit");
        sections = sections.Select(x => x with { Body = LessonCitations.Renumber(x.Body, markerMap) }).ToList();
        var draft = new TeacherAiDraft
        {
            Id = draftId ?? Guid.NewGuid(), TeacherUserId = owner,
            SchoolId = Guid.TryParse(who.SchoolId, out var school) ? school : null,
            CurriculumNodeId = input.NodeId, CurriculumEditionId = identity.Value.EditionId,
            GradeCode = identity.Value.GradeCode, SubjectCode = identity.Value.SubjectCode,
            Topic = input.Topic.Trim(), Workflow = input.Workflow, Language = input.Language,
            LessonSource = custom ? "Custom" : "Official", UnitTitle = unitTitle,
            Strategy = input.Strategy, Format = input.Format, DurationMinutes = input.DurationMinutes,
            SectionId = sectionId,
            SectionsJson = JsonSerializer.Serialize(sections, Json), SourcesJson = JsonSerializer.Serialize(stamps, Json),
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
        };
        if (!await SourcesReadableAsync(who, draft, stamps, ct)) return new("SourcesChanged");
        db.Add(draft);
        await db.SaveChangesAsync(ct);
        // Charged once, only now: the answer was verified, parsed, accepted AND saved. Charging inside AskAsync (before parsing) billed
        // an answer the parser could not read, and billed it again on the retry (readiness audit B2).
        await confirmation.ConfirmSuccessfulUseAsync(who, EducationalTask.TeacherLessonPlan, ct);
        return new("Ok", draft.Id);
    }

    public async Task<TeacherStudioResult> SaveAsync(AiPrincipal who, Guid id,
        IReadOnlyList<TeacherStudioSection> sections, string version, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return new("NotFound");
        if (page.Draft.ArchivedAt is not null) return new("Archived");
        if (!page.SourcesReadable) return new("SourcesChanged");
        if (Convert.ToHexString(page.Draft.Version) != version || !TeacherStudioParser.Valid(sections, page.Draft.Workflow))
            return new("InvalidOrBusy");
        // Only the current (post-redesign) shape has stage-duration sections at all; a draft still in the old ten-key shape has none to check.
        if (page.Draft.Workflow == "Prepare" && sections.Any(x => TeacherStudioParser.PrepareDurationKeys.Contains(x.Key)) &&
            !StageDurationsValid(sections, page.Draft.DurationMinutes))
            return new("StageDurationMismatch");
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
        if (await ActiveCountAsync(page.Draft.TeacherUserId, ct) >= MaxActiveDrafts)
            return new("Limit");
        var source = page.Draft;
        var copy = new TeacherAiDraft
        {
            Id = Guid.NewGuid(), TeacherUserId = source.TeacherUserId, SchoolId = source.SchoolId,
            CurriculumNodeId = source.CurriculumNodeId, CurriculumEditionId = source.CurriculumEditionId,
            GradeCode = source.GradeCode, SubjectCode = source.SubjectCode, Topic = source.Topic,
            LessonSource = source.LessonSource, UnitTitle = source.UnitTitle,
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
        if (page.Draft.ArchivedAt is not null) return new("Archived");
        if (!page.SourcesReadable) return new("SourcesChanged");
        return await GenerateAsync(who, new TeacherStudioInput
        {
            NodeId = page.Draft.CurriculumNodeId, Topic = page.Draft.Topic,
            LessonSource = page.Draft.LessonSource, UnitTitle = page.Draft.UnitTitle,
            DurationMinutes = page.Draft.DurationMinutes, Language = page.Draft.Language,
            Workflow = "Prepare", Strategy = page.Draft.Strategy, Format = "docx"
        }, ct);
    }

    public async Task<TeacherStudioResult> SaveToPlannerAsync(AiPrincipal who, Guid id, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null || page.Draft.Workflow != "Prepare") return new("NotFound");
        if (page.Draft.ArchivedAt is not null) return new("Archived");
        if (!page.SourcesReadable) return new("SourcesChanged");
        // The teacher-reviewed questions travel with the preparation: students' worksheet (no answers) and the teacher-only answer key,
        // which the existing worksheet-to-assignment flow of the lesson planner then uses.
        var assessment = TeacherAssessment.Read(page.Draft.AssessmentJson);
        var arabicPlan = page.Draft.Language == "ar";
        string? worksheet = assessment.IsEmpty ? null : assessment.StudentWorksheet(arabicPlan);
        string? answerKey = assessment.Questions.Count == 0 ? null : assessment.AnswerKey(arabicPlan);
        if (page.Draft.LessonPlanId is { } existing)
        {
            // Already in the planner: only an empty worksheet is filled, so nothing the teacher wrote there is overwritten.
            var linked = await db.Set<LessonPlan>().SingleOrDefaultAsync(x => x.Id == existing && x.TeacherId == page.Draft.TeacherUserId && x.DeletedAt == null, ct);
            if (linked is not null && worksheet is not null && string.IsNullOrWhiteSpace(linked.Worksheet))
            {
                linked.Worksheet = worksheet;
                linked.AnswerKey = string.IsNullOrWhiteSpace(linked.AnswerKey) ? answerKey : linked.AnswerKey;
                linked.UpdatedAt = DateTimeOffset.UtcNow;
                try { await db.SaveChangesAsync(ct); }
                catch (DbUpdateConcurrencyException) { return new("Busy"); }
            }
            return new("Ok", existing);
        }
        var owner = page.Draft.TeacherUserId;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await SourcesReadableAsync(who, page.Draft, page.Sources, ct)) return new("SourcesChanged");
        await entitlements.GetOrCreateForUpdate("Teacher", owner, ct);
        var subscription = await entitlements.PersonalTeacher(owner, DateTimeOffset.UtcNow, ct);
        if (subscription is null || !subscription.Allows(SubscriptionFeature.Planning)) return new("SubscriptionClosed");
        string Part(string key) => page.Sections.Single(x => x.Key == key).Body;
        // A draft saved before the four-stage redesign still has the old ten flat sections; a current one has the four stages instead
        // (strategy/materials/assessment are folded into the stage text, per the owner-approved official template - see TeacherLessonOptions).
        var legacyShape = page.Sections.Any(x => x.Key == "TeacherActivity");
        string activities, strategies, materials, assessmentText, studentNeeds;
        if (legacyShape)
        {
            activities = Part("TeacherActivity") + "\n" + Part("StudentActivity") + "\n" + Part("Timing");
            strategies = Part("Strategies"); materials = Part("Materials"); assessmentText = Part("Assessment");
            studentNeeds = Part("Differentiation");
        }
        else
        {
            string Stage(string label, string teacherKey, string learnerKey, string durationKey) =>
                $"{label} ({Part(durationKey)} min)\n{Part(teacherKey)}\n{Part(learnerKey)}";
            activities = string.Join("\n\n",
                Stage("Engagement", "EngagementTeacher", "EngagementLearner", "EngagementDuration"),
                Stage("Explanation", "ExplanationTeacher", "ExplanationLearner", "ExplanationDuration"),
                Stage("Elaboration", "ElaborationTeacher", "ElaborationLearner", "ElaborationDuration"),
                Stage("Closing", "ClosingTeacher", "ClosingLearner", "ClosingDuration"));
            // No longer separate sections (folded into the stage text above, including differentiation - the Explanation teacher
            // action already covers it): left for the teacher to add here if they still want a dedicated note.
            strategies = ""; materials = ""; assessmentText = ""; studentNeeds = "";
        }
        if (activities.Length > 8000) return new("Limit");
        var plan = new LessonPlan
        {
            Id = Guid.NewGuid(), TeacherId = owner, Title = page.Draft.Topic[..Math.Min(160, page.Draft.Topic.Length)],
            Subject = page.Draft.SubjectCode, Topic = page.Draft.Topic[..Math.Min(160, page.Draft.Topic.Length)],
            GradeLevel = page.Draft.GradeCode, DurationMinutes = page.Draft.DurationMinutes,
            Objectives = Part("Outcomes"), PriorLearning = Part("PriorKnowledge"),
            Strategies = strategies, Materials = materials,
            Activities = activities,
            Assessment = assessmentText, StudentNeeds = studentNeeds, Worksheet = worksheet, AnswerKey = answerKey,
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
        if (page.Draft.ArchivedAt is not null) return new("Archived");
        if (!page.SourcesReadable) return new("SourcesChanged");
        if (Convert.ToHexString(page.Draft.Version) != version) return new("Busy");
        // A stage duration is a teacher-set number and the self-reflection is the teacher's own record after teaching: neither is AI content,
        // so there is nothing for the model to "regenerate" (and a model-written reflection would be fictional).
        if (TeacherStudioParser.PrepareDurationKeys.Contains(key) || (page.Draft.Workflow == "Prepare" && TeacherStudioParser.PrepareTeacherKeys.Contains(key)))
            return new("Invalid");
        var section = page.Sections.SingleOrDefault(x => x.Key == key);
        if (section is null) return new("Invalid");
        var prepare = page.Draft.Workflow == "Prepare";
        // Create Lesson: the section request is unchanged. Prepare Lesson (step 2): the field keeps the keyed contract - no markers in the
        // field, the facts it relies on in a separate evidence list - and an Arabic preparation is asked for entirely in Arabic.
        var input = !prepare
            ? $"SECTION_ONLY for {page.Draft.Topic}: rewrite the {section.Heading} section only. " +
              $"Teaching strategy: {StrategyWording(page.Draft.Strategy)}. Duration: {page.Draft.DurationMinutes} minutes. " +
              "Keep it grounded in the selected curriculum sources."
            : page.Draft.Language == "ar"
                ? $"SECTION_ONLY لدرس {page.Draft.Topic}: أعد كتابة الحقل {section.Heading} فقط. استراتيجية التدريس: {StrategyWording(page.Draft.Strategy)}. " +
                  $"مدة الحصة {page.Draft.DurationMinutes} دقيقة. اعتمد على مصادر المنهاج المحددة فقط. اكتبه بالعربية الفصحى فقط، نقطتان قصيرتان على الأكثر، " +
                  "دون تسمية ودون علامات [S#]، والرموز العلمية والوحدات كما وردت في المصادر. ثم اكتب سطر «Evidence:» وسطرًا أو سطرين «- [S#] حقيقة» منقولة حرفيًا من ذلك المصدر."
                : $"SECTION_ONLY for {page.Draft.Topic}: rewrite the {section.Heading} field only. " +
                  $"Teaching strategy: {StrategyWording(page.Draft.Strategy)}. Duration: {page.Draft.DurationMinutes} minutes. " +
                  "Keep it grounded in the selected curriculum sources. Write it in English, at most 2 short '- ' points, without a label and without [S#] markers; " +
                  "keep scientific symbols and units as the sources write them. Then write a line 'Evidence:' and 1 or 2 lines '- [S#] fact' copied from that source.";
        var identity = (page.Draft.GradeCode, page.Draft.SubjectCode, page.Draft.CurriculumEditionId);
        var sectionNode = await db.Set<AiCurriculumNode>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == page.Draft.CurriculumNodeId, ct);
        // Phase 2C localization: a regenerated preparation field must be in the draft's SAVED language; otherwise it is refused uncharged.
        // Only the field is judged, not its evidence list (facts are copied in their source's own language).
        Func<string, bool>? wrongLanguage = prepare
            ? text => PreparationContentLanguage.CheckField(key, LessonCitations.WithoutEvidence(text).Trim(), page.Draft.Language).Verdict == FieldLanguageVerdict.Mismatch : null;
        // Step 4: a regenerated section that reached the output limit, or (Create Lesson) visibly stops mid-sentence, is incomplete.
        Func<AiAnswer, string?> complete = regenerated => LessonCompletion.ReachedLengthLimit(regenerated) ? "the answer reached the output limit"
            : !prepare && LessonCompletion.UnfinishedEnding(regenerated.Text) ? "the section ends unfinished" : null;
        var (status, answer) = await AskAsync(who, identity, page.Draft.Language, page.Draft.Topic, input, await PageHintAsync(sectionNode, ct), SectionTokens,
            prepare ? PrepareMinGrounding : null, ct, wrongLanguage, ownsStructure: prepare, completeness: complete);
        if (status == GroundingLow) status = "Rejected";   // a regenerated field that failed verification (sources were found)
        if (status == Incomplete) status = "InvalidModelOutput";
        if (answer is null) return new(status);
        if (prepare && Truncated(answer)) return new("InvalidModelOutput");
        // The regenerated text cites the engine's own numbers for THIS request; they are translated into the draft's existing list (same
        // passage -> same number, new passage -> next number), so every marker in the draft keeps pointing at the right source.
        var (merged, markerMap) = LessonCitations.Merge(page.Sources, answer.Citations, answer.Text);
        if (merged.Count > LessonCitations.MaxSources) return new("Limit");
        var stamps = LessonCitations.AttachEvidence(merged, markerMap, answer.Evidence);
        // A preparation field ends where its evidence list begins; the evidence is stored with the sources, not in the field.
        var body = LessonCitations.Renumber(prepare ? LessonCitations.WithoutEvidence(answer.Text) : answer.Text, markerMap).Trim();
        // A model sometimes repeats the field's label ("Outcomes: ..."); the label is not part of the field's text.
        if (prepare && body.StartsWith(key + ":", StringComparison.OrdinalIgnoreCase)) body = body[(key.Length + 1)..].Trim();
        var maxLength = prepare ? TeacherStudioParser.MaxPrepareFieldLength : TeacherStudioParser.MaxNumberedSectionLength;
        if (body.Length < 10 || body.Length > maxLength) return new("InvalidModelOutput");
        var sections = page.Sections.Select(x => x.Key == key ? x with { Body = body } : x).ToList();
        if (!await SourcesReadableAsync(who, page.Draft, stamps, ct)) return new("SourcesChanged");
        page.Draft.SectionsJson = JsonSerializer.Serialize(sections, Json);
        page.Draft.SourcesJson = JsonSerializer.Serialize(stamps, Json);
        page.Draft.UpdatedAt = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return new("Busy"); }
        // Charged only after the regenerated field was accepted and saved (see GenerateAsync).
        await confirmation.ConfirmSuccessfulUseAsync(who, EducationalTask.TeacherLessonPlan, ct);
        return new("Ok", id);
    }

    /// <summary>Appends teacher-editable durations and an empty, teacher-owned reflection after the ten model sections.</summary>
    private static IReadOnlyList<TeacherStudioSection> AppendDefaultDurations(IReadOnlyList<TeacherStudioSection> sections, int totalMinutes)
    {
        var minutes = TeacherLessonOptions.DefaultStageMinutes(totalMinutes);
        var durations = TeacherStudioParser.PrepareDurationKeys
            .Select((key, i) => new TeacherStudioSection(key, key, minutes[i].ToString())).ToList();
        return sections.Concat(durations).Append(new TeacherStudioSection("Reflection", "Reflection", "")).ToList();
    }

    /// <summary>
    /// The four stage durations must still add up to the lesson's total minutes after the teacher edits them (the official template's
    /// own rule: the stages are one lesson, not independent numbers). Anything unreadable as a whole number also fails.
    /// </summary>
    private static bool StageDurationsValid(IReadOnlyList<TeacherStudioSection> sections, int totalMinutes)
    {
        var values = TeacherStudioParser.PrepareDurationKeys
            .Select(key => sections.SingleOrDefault(x => x.Key == key)?.Body)
            .Select(body => int.TryParse(body, out var minutes) && minutes > 0 ? minutes : (int?)null).ToList();
        return values.All(x => x is not null) && values.Sum() == totalMinutes;
    }

    /// <summary>
    /// Validates that the given assignment id is really one of this teacher's own active teaching assignments
    /// (<see cref="SchoolChannelAccess.Assignments"/> already joins through an active account, roster, school, academic year, subject
    /// and section - inactive or someone else's rows never come back). Null input is not an error: the draft simply gets no section.
    /// A non-matching id is refused outright (Ok=false), so a teacher can never record a section that is not genuinely theirs.
    /// </summary>
    private async Task<(bool Ok, Guid? SectionId)> ResolveAssignmentAsync(Guid teacherUserId, Guid? assignmentId, CancellationToken ct)
    {
        if (assignmentId is not { } id) return (true, null);
        var rows = await assignments.Assignments(teacherUserId, ct);
        var match = rows.SingleOrDefault(row => row.Id == id);
        return match is null ? (false, null) : (true, match.SectionId);
    }

    /// <summary>
    /// The real context (school, year, subject, section, school-teacher) behind a draft's chosen assignment, re-resolved fresh each
    /// time (never trusted from anything stored on the draft beyond the section id) so it always matches the teacher's CURRENT active
    /// assignments. Used only to look up the real timetable slot and recorded attendance for the official export - never to decide
    /// what the teacher may see or do.
    /// </summary>
    public async Task<SchoolChannelAccess.ChannelAssignment?> ResolveSectionContextAsync(Guid teacherUserId, Guid sectionId, CancellationToken ct)
    {
        var rows = await assignments.Assignments(teacherUserId, ct);
        return rows.FirstOrDefault(row => row.SectionId == sectionId);
    }

    /// <summary>
    /// The teacher marks a Prepare draft as actually delivered: a real timestamp, set once, never guessed or backdated. Only after
    /// this can the official export show a real delivery date, and only from here can a real recorded attendance figure ever be
    /// looked up (see LessonPreparationTemplate.Values) - both stay blank before it. Reflection itself was always editable; this
    /// does not change that, it only unlocks the other two fields.
    /// </summary>
    public async Task<TeacherStudioResult> MarkDeliveredAsync(AiPrincipal who, Guid id, CancellationToken ct)
    {
        if (who.Role != AiRole.Teacher || !Guid.TryParse(who.UserId, out var owner)) return new("NotFound");
        var draft = await db.Set<TeacherAiDraft>().SingleOrDefaultAsync(x => x.Id == id && x.TeacherUserId == owner, ct);
        if (draft is null || draft.SchoolId?.ToString() != who.SchoolId || draft.Workflow != "Prepare") return new("NotFound");
        if (draft.ArchivedAt is not null) return new("Archived");
        if (draft.DeliveredAt is null)
        {
            draft.DeliveredAt = DateTimeOffset.UtcNow;
            draft.UpdatedAt = DateTimeOffset.UtcNow;
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return new("Busy"); }
        }
        return new("Ok", id);
    }

    /// <summary>
    /// The real, currently-published timetable slot for this teaching assignment (day 0-4, period 1-7), or null when none is
    /// published yet. <see cref="TimetableCell.AssignmentId"/> already ties a cell to one exact TeachingAssignment row, so this is a
    /// direct read of an actual schedule, never a guess.
    /// </summary>
    public async Task<(byte Day, byte Period)?> ResolvePeriodAsync(Guid assignmentId, CancellationToken ct)
    {
        var currentRevisions = db.Set<TimetableRevision>().Where(r => r.Published && r.Current).Select(r => r.Id);
        var cell = await db.Set<TimetableCell>().AsNoTracking()
            .Where(c => c.AssignmentId == assignmentId && currentRevisions.Contains(c.RevisionId))
            .FirstOrDefaultAsync(ct);
        return cell is null ? null : (cell.DayNumber, cell.PeriodNumber);
    }

    /// <summary>
    /// The real attendance recorded for this section and subject on the calendar day the lesson was delivered, or null when nothing
    /// was recorded that day. Never invented, never estimated from a different day: a lesson the teacher has not yet marked
    /// delivered, or one delivered on a day nobody recorded attendance for, simply has none to show.
    /// </summary>
    public async Task<(int Present, int Absent, int Late)?> ResolveAttendanceAsync(Guid sectionId, Guid? subjectId, DateTimeOffset deliveredAt, CancellationToken ct)
    {
        var dayStart = new DateTimeOffset(deliveredAt.Year, deliveredAt.Month, deliveredAt.Day, 0, 0, 0, deliveredAt.Offset);
        var dayEnd = dayStart.AddDays(1);
        var rows = await db.Set<MonitoringRecord>().AsNoTracking()
            .Where(m => m.Kind == "Attendance" && m.SectionId == sectionId && m.SubjectId == subjectId &&
                        m.CreatedAt >= dayStart && m.CreatedAt < dayEnd)
            .GroupBy(m => m.Classification)
            .Select(g => new { Classification = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        if (rows.Count == 0) return null;
        int Of(string classification) => rows.FirstOrDefault(row => row.Classification == classification)?.Count ?? 0;
        return (Of("Present"), Of("Absent"), Of("Late"));
    }

    /// <summary>
    /// The name printed in the official template's teacher line (step 2): the AUTHENTICATED teacher's own registered full name (their
    /// TeacherRecord), falling back to the account's display name. Read only, and only for the signed-in teacher's own draft: when the
    /// draft is not theirs, or no name is known, the result is null and the line stays blank - a name is never guessed or taken from
    /// another account.
    /// </summary>
    public async Task<string?> ResolveTeacherNameAsync(AiPrincipal who, TeacherAiDraft draft, CancellationToken ct)
    {
        if (who.Role != AiRole.Teacher || !Guid.TryParse(who.UserId, out var teacher) || draft.TeacherUserId != teacher) return null;
        var name = await db.Set<TeacherRecord>().AsNoTracking().Where(x => x.UserId == teacher)
            .Select(x => x.FullName).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(name))
            name = await db.Users.AsNoTracking().Where(x => x.Id == teacher).Select(x => x.DisplayName).FirstOrDefaultAsync(ct);
        return TeacherNameLine.Clean(name);
    }

    /// <summary>A unit title typed by the teacher: one line, control characters removed, null when empty.</summary>
    private static string? CleanUnitTitle(string? title)
    {
        var clean = TeacherLessonOptions.CleanTitle(title, TeacherLessonOptions.MaxUnitTitleLength);
        return clean.Length == 0 ? null : clean;
    }

    // Output limits (tokens). A whole lesson needs far more than the chat default of 700; a single section needs less.
    private const string GroundingLow = "GroundingLow";
    /// <summary>Status for an answer refused because it is not in the preparation's language (never charged, never saved).</summary>
    private const string WrongLanguage = "WrongLanguage";
    /// <summary>Internal status for a readable preparation that failed PreparationQuality (retried once, never charged, never saved).</summary>
    private const string QualityRejected = "QualityRejected";
    private const string Incomplete = "Incomplete";
    private const double CustomTitleCoverage = 0.5;
    // The engine's default is 0.35. A preparation is mostly teaching logistics (timing, activities, reflection), which a book does not contain
    // word for word; measured with the real model, correct preparations scored about 0.23-0.31. Text that shares almost no wording with its sources is still discarded.
    private const double PrepareMinGrounding = 0.2;
    private const int CreateTokens = 2000, PrepareTokens = 2600, SectionTokens = 900, MaxAttempts = 2;
    private const string RetryReminder = " IMPORTANT: your previous answer could not be read. Answer again with exactly the numbered section headings requested, " +
        "as plain text, and keep every section shorter.";

    /// <summary>The retry reminder of the keyed preparation contract, in the preparation's language (the whole Arabic request is Arabic).</summary>
    private static string PrepareRetryReminder(string language) => language == "ar"
        ? " مهم: تعذّر استخدام إجابتك السابقة. أعد الإجابة بالحقول العشرة المسماة فقط، كل تسمية مرة واحدة في بداية سطرها، وكل النص بالعربية الفصحى، " +
          "مع نتاجين أو ثلاثة، و«دعم:» و«توسع:» في ExplanationTeacher، وحقائق Evidence منقولة حرفيًا من مصادرها."
        : " IMPORTANT: your previous answer could not be used. Answer again with exactly the 10 labelled fields, each label once at the start of its own line, " +
          "all field text in English, 2-3 outcomes, 'Support:' and 'Extension:' in ExplanationTeacher, and Evidence facts copied from their sources.";

    /// <summary>The engine flags an answer that hit the output limit; such a preparation may end mid-field and is never saved.</summary>
    private static bool Truncated(AiAnswer answer) =>
        answer.Warnings.Any(warning => warning.Contains("length limit", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The educational problem of a READABLE preparation answer, or null. An answer that cannot be read yet is left to the parser (it is
    /// reported as unreadable exactly as before); only a complete set of ten fields is judged here.
    /// </summary>
    private static string? PrepareQualityProblem(string text, string language)
    {
        var sections = TeacherStudioParser.Parse(text, "Prepare", language);
        return sections.Count == TeacherStudioParser.PrepareAiKeys.Length ? PreparationQuality.Problem(sections, language) : null;
    }

    /// <summary>
    /// Which pages of which textbook to prefer for a lesson. An official lesson carries the printed pages its extraction read from the
    /// textbook's contents (printed page numbers equal PDF page numbers in the stored chunks). Without pages, or for a custom lesson, the
    /// hint only asks to rank contents pages down, so the search then relies on meaning and wording alone.
    /// </summary>
    private async Task<PageHint> PageHintAsync(AiCurriculumNode? node, CancellationToken ct)
    {
        // A typed (custom) title is not defined by the curriculum, so the books must really contain most of its words.
        if (node is { Kind: "Subject" }) return new PageHint(MinCoverage: CustomTitleCoverage);
        if (node is not { Kind: "Lesson", ExtractionId: { } extractionId, SourcePageStart: { } from }) return new PageHint();
        var sourceId = await db.Set<AiCurriculumExtraction>().AsNoTracking().Where(x => x.Id == extractionId).Select(x => x.SourceId).SingleOrDefaultAsync(ct);
        return sourceId is null ? new PageHint() : new PageHint(sourceId, from, node.SourcePageEnd ?? from);
    }

    private static string StrategyWording(string stored) =>
        TeacherLessonOptions.StrategyNames(stored) is { Count: > 0 } names ? string.Join(", ", names) : "the most suitable strategy";

    private async Task<(string Status, AiAnswer? Answer)> AskAsync(AiPrincipal who,
        (string GradeCode, string SubjectCode, Guid EditionId) identity, string language,
        string topic, string instruction, PageHint hint, int maxTokens, double? minGrounding, CancellationToken ct,
        Func<string, bool>? wrongLanguage = null, Func<string, string?>? quality = null, bool ownsStructure = false,
        Func<AiAnswer, string?>? completeness = null)
    {
        if (!await quota.TryConsumeAsync(who, EducationalTask.TeacherLessonPlan, ct)) return ("QuotaClosed", null);
        var answer = await engine.AskAsync(new AiRequest(who, EducationalTask.TeacherLessonPlan, instruction,
            Subject: identity.SubjectCode, GradeLevel: identity.GradeCode, ResponseLanguage: language,
            CurriculumEditionId: identity.EditionId.ToString(), RetrievalQuery: topic, Pages: hint, MaxOutputTokens: maxTokens, MinGroundingScore: minGrounding,
            // A preparation's request names its exact keyed structure (step 2); Create Lesson keeps the engine's existing prompt.
            RequestOwnsStructure: ownsStructure,
            // Step 5: a whole preparation may be returned as schema-enforced JSON by a capable provider when structured output is switched on;
            // the engine converts it to the same keyed text before every check. A regenerated single field stays text (SECTION_ONLY).
            StructuredFields: ownsStructure && !instruction.StartsWith("SECTION_ONLY", StringComparison.Ordinal) ? TeacherStudioParser.PrepareAiKeys : null), ct);
        try
        {
            await usage.RecordAsync(new AiUsageEntry(who.UserId, who.SchoolId, who.Role,
                EducationalTask.TeacherLessonPlan, answer.Status, answer.Model, answer.Elapsed,
                answer.Citations.Count, DateTimeOffset.UtcNow), ct);
        }
        catch (Exception ex) { log.LogWarning(ex, "Teacher AI usage could not be recorded."); }
        // The engine discards an answer whose sentences are mostly not found in the cited sources (a guard against invented content). That is
        // different from "no sources found": a second attempt can write it closer to the sources, so it gets its own status for the retry.
        if (answer.Status == AnswerStatus.NoRelevantSources && answer.Warnings.Any(warning => warning.Contains("discarded", StringComparison.OrdinalIgnoreCase)))
            return (GroundingLow, null);
        if (answer.Status != AnswerStatus.Grounded) return (answer.Status.ToString(), null);
        if (!answer.Citations.Any(x => x.Cited)) return ("NoSources", null);
        // Localization (Phase 2C): text in the wrong language for this preparation is refused here, BEFORE the credit confirmation below,
        // so the teacher is never charged for it and nothing is saved. Equations, SI units and occasional Latin terms are allowed (see
        // PreparationContentLanguage). Nothing is translated: the answer is simply not accepted.
        if (wrongLanguage is not null && wrongLanguage(answer.Text))
        {
            log.LogWarning("Teacher lesson answer refused: not written in the requested language {Language}.", language);
            return (WrongLanguage, null);
        }
        // Step 4: completeness (output limit, unfinished last section), before the educational checks and the credit confirmation.
        if (completeness?.Invoke(answer) is { } incomplete)
        {
            log.LogWarning("Teacher lesson answer refused as incomplete: {Problem}.", incomplete);
            return (Incomplete, null);
        }
        // Step 2: the deterministic educational checks of a preparation, also before the credit confirmation (a refused answer is never charged).
        if (quality?.Invoke(answer.Text) is { } problem)
        {
            log.LogWarning("Teacher preparation refused by the educational checks: {Problem}.", problem);
            return (QualityRejected, null);
        }
        // Not charged here: the caller charges once, after the answer is parsed, accepted and saved (a verified answer can still be
        // unreadable, cite too many sources, or lose its sources before saving).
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
