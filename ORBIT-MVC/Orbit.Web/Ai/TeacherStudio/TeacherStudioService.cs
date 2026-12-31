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
using Orbit.Web.Ai.Materials;
using Orbit.Web.Ai.TeacherStudio.General;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>Creates private drafts through the shared, source-authorized RAG engine.</summary>
public sealed partial class TeacherStudioService(OrbitIdentityContext db, AiCurriculumService curriculum,
    SchoolMaterialSources materials, SourceComparison comparison, RagService engine, IAiQuotaPolicy quota, IAiUsageConfirmation confirmation,
    IAiUsageLog usage, SubscriptionEntitlements entitlements, SchoolChannelAccess assignments, TeacherLessonCatalog catalog, GeneralLessonWriter general, ILogger<TeacherStudioService> log)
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
        var stamps = JsonSerializer.Deserialize<List<TeacherStudioSource>>(draft.SourcesJson, Json) ?? [];
        var sections = ReadSections(draft);
        if (!TeacherStudioParser.Valid(sections, draft.Workflow)) return null;
        var readable = await SourcesReadableAsync(who, draft, stamps, ct);
        var page = new TeacherStudioPage(draft, sections, stamps, readable, null) { Differences = readable ? await DifferencesAsync(who, draft, ct) : [] };
        return draft.Workflow == "Create" ? page with { Lesson = Model.LessonRevision.Of(page) } : page;
    }

    /// <param name="draftId">Optional id for the new draft, chosen in advance by a background AI job (see AiJob.ResultId). When a draft
    /// with this id already exists for this teacher, the earlier run already saved (and charged) it: it is returned as is, nothing is
    /// generated or charged again. Requests from the page pass nothing and get a new id, exactly as before.</param>
    public async Task<TeacherStudioResult> GenerateAsync(AiPrincipal who, TeacherStudioInput input, CancellationToken ct, Guid? draftId = null)
    {
        if (draftId is { } existingId && Guid.TryParse(who.UserId, out var caller) &&
            await db.Set<TeacherAiDraft>().AsNoTracking().AnyAsync(x => x.Id == existingId && x.TeacherUserId == caller, ct))
        {
            // The lesson was saved and charged by an interrupted run of this job. Only its questions may still be missing.
            if (await GetAsync(who, existingId, ct) is { SourcesReadable: true } interrupted && TeacherAssessment.Read(interrupted.Draft.AssessmentJson).QuestionsPending)
                await AddLessonQuestionsAsync(who, existingId, ct);
            return new("Ok", existingId);
        }
        if (who.Role != AiRole.Teacher || !Guid.TryParse(who.UserId, out var owner) ||
            input.Language is not ("ar" or "en") || input.Workflow is not ("Create" or "Prepare") ||
            input.Format is not ("docx" or "pptx" or "pdf") || input.DurationMinutes is < 10 or > 240 ||
            input.Topic.Trim().Length is < 2 or > 200 ||
            !TeacherLessonOptions.IsValidStrategy(input.Strategy) || !TeacherLessonOptions.ComponentsAreValid(input.Components) ||
            input.Outputs.Count > 2 || input.Outputs.Any(kind => !Planning.LessonOutputService.Kinds.Contains(kind)))
            return new("Invalid");
        var (assignmentOk, sectionId) = await ResolveAssignmentAsync(who, owner, input.AssignmentId, ct);
        if (!assignmentOk) return new("AssignmentMismatch");
        // An official lesson is a curriculum Lesson node. A custom lesson (typed by the teacher) points at the Subject node instead:
        // that still fixes the edition, grade and subject, and nothing is ever written to the curriculum tree from teacher input.
        var custom = input.LessonSource == "Custom";
        var node = await db.Set<AiCurriculumNode>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == input.NodeId, ct);
        if (node is null || node.Kind != (custom ? "Subject" : "Lesson")) return new("InvalidCurriculum");
        var identity = await curriculum.ResolveIdentityAsync(input.NodeId, ct);
        if (identity is null) return new("InvalidCurriculum");
        // The class must be the teacher's own AND study this grade and subject. Every way to make a lesson (page and background job) ends here.
        if (input.AssignmentId is { } assignmentId && !await catalog.AssignmentFitsAsync(who, assignmentId, input.NodeId, ct)) return new("AssignmentMismatch");
        var unitTitle = custom ? CleanUnitTitle(input.UnitTitle) : null;
        if (await ActiveCountAsync(owner, ct) >= MaxActiveDrafts) return new("Limit");
        input.UnitTitle = unitTitle;   // cleaned once here, so the instruction and the stored draft always agree
        // The approved sources are searched with the lesson title (an official lesson name, or the title the teacher typed).
        // The lesson's printed pages (when its textbook was extracted) make retrieval prefer the lesson's own text over the contents page.
        var hint = await PageHintAsync(node, ct);
        // Which curriculum lesson was really asked for: the same title exists in more than one grade and edition.
        log.LogInformation("Teacher lesson request node={Node} code={Code} subject={Subject} grade={Grade} edition={Edition} language={Language} strategy={Strategy} minutes={Minutes} class={Class}",
            node.Id, custom ? "custom" : node.Code, identity.Value.SubjectCode, identity.Value.GradeCode, identity.Value.EditionId, input.Language, input.Strategy, input.DurationMinutes, input.AssignmentId);
        Planning.LessonTeachingPlan? plan = null;
        if (input is { Planned: true, Workflow: "Create" })
        {
            (var planned, plan) = await CreatePlanAsync(who, input, identity.Value, hint, ct);
            if (plan is null) return new(planned);
        }
        // What a general lesson would be written from. The preparation page has no plan of its own, so the lesson behind it gets one here.
        var generalPlan = plan ?? (input.Workflow == "Prepare" && general.Available ? (await CreatePlanAsync(who, input, identity.Value, hint, ct, recommend: false)).Plan : null);
        var withoutTextbook = generalPlan is null ? null : DesignOf(input, generalPlan);
        var instruction = plan is null ? TeacherLessonOptions.BuildInstruction(input) : Planning.LessonPlanText.LessonRequest(input, plan);
        var maxTokens = input.Workflow == "Prepare" ? PrepareTokens : plan is null ? CreateTokens : PlannedCreateTokens;
        // A small model sometimes answers in a shape that cannot be read. One more attempt with a stricter reminder is allowed (it counts
        // against the quota like any request). Every attempt must still pass the same validation; invalid content is never accepted.
        string status = "Ok";
        AiAnswer? answer = null;
        IReadOnlyList<TeacherStudioSection> sections = [];
        var design = plan is null ? null : DesignOf(input, plan);
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var prepare = input.Workflow == "Prepare";
            // The retry says what was wrong: statements the sources do not support, or a shape that could not be read.
            var asked = attempt == 1 ? instruction : instruction + (prepare ? PrepareRetryReminder(input.Language) : status == GroundingLow ? SourceRetryReminder : RetryReminder);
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
                prepare ? PrepareMinGrounding : null, ct, wrongLanguage, quality, ownsStructure: prepare, completeness: complete, design: design, withoutTextbook: withoutTextbook);
            // A general lesson that could not be read is asked for once more in the same form: there is no text form without sources.
            if (status == UnreadableGeneral && attempt < MaxAttempts) continue;
            if (status == UnreadableGeneral) return new("InvalidModelOutput");
            // The lesson came back as typed parts: there is no text to read.
            if (answer?.Lesson is not null) break;
            // The provider did not keep to the structure. The last attempt asks for the lesson in text, as before; nothing was saved or charged.
            if (status == UnreadableParts)
            {
                if (attempt == MaxAttempts) return new("InvalidModelOutput");
                design = null;
                continue;
            }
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
        if (answer is null) return new("InvalidModelOutput");
        if (answer.Lesson is null && !TeacherStudioParser.Valid(sections, input.Workflow)) return new("InvalidModelOutput");
        // The model always writes every section; the ones the teacher did not tick are left out of the saved lesson.
        // A planned lesson keeps every section: the preparation and the slides are both made from it, and a lesson without concepts, examples or
        // assessment is not complete.
        if (plan is null && input.Workflow == "Create") sections = TeacherLessonOptions.KeepChosenSections(sections, input.Components);
        // Stable citation identifiers (step 2): the engine's per-request numbers become the draft's own S1, S2, ... in first-cited order, a
        // marker the engine did not verify is removed, and each stored source carries its marker (see LessonCitations).
        var (merged, markerMap) = LessonCitations.Merge([], answer.Citations, answer.Text);
        // The verified evidence of a preparation is stored with the source it cites: provenance only, never exported.
        var stamps = LessonCitations.AttachEvidence(merged, markerMap, answer.Evidence);
        LessonVerification? verification = null;
        var isGeneral = answer.RetrievalMode == GeneralLessonWriter.Mode;
        if (stamps.Count == 0 && !isGeneral) return new("NoSources");
        // Never cut the list silently: a lesson citing more passages than a draft can list is refused rather than saved with dangling markers.
        if (stamps.Count > LessonCitations.MaxSources) return new("Limit");
        sections = sections.Select(x => x with { Body = LessonCitations.Renumber(x.Body, markerMap) }).ToList();
        Model.MappedLesson? mapped = null;
        if (plan is not null && answer.Lesson is { } typed)
        {
            mapped = Model.GeneratedLessonMapper.Map(typed, markerMap, plan, input.Language == "ar");
            sections = mapped.Sections;
            if (!TeacherStudioParser.Valid(sections, "Create")) return new("InvalidModelOutput");
            verification = LessonVerification.Add(null, answer.Findings, sections, complete: true);
        }
        else if (isGeneral && generalPlan is not null && answer.Lesson is { } behind)
        {
            // The official preparation is filled from the general lesson, exactly like the one made from a saved lesson. No second request is needed.
            var lesson = Model.GeneratedLessonMapper.Map(behind, markerMap, generalPlan, input.Language == "ar").Sections;
            if (!TeacherStudioParser.Valid(lesson, "Create")) return new("InvalidModelOutput");
            sections = Planning.PreparationFromLesson.Build(Model.LessonDocument.Of(new TeacherAiDraft
            {
                Topic = input.Topic.Trim(), Workflow = "Create", Language = input.Language, DurationMinutes = input.DurationMinutes, GradeCode = identity.Value.GradeCode, SubjectCode = identity.Value.SubjectCode,
                SectionsJson = JsonSerializer.Serialize(lesson, Json), SourcesJson = "[]", AssessmentJson = new TeacherAssessment { Plan = generalPlan, General = true }.Write()
            }, Model.LessonAudience.Teacher));
            if (!TeacherStudioParser.Valid(sections, "Prepare")) return new("PreparationTooLong");
            // Parts of the lesson have no id here, so a point is found by its text.
            verification = LessonVerification.Add(null, answer.Findings.Select(x => x with { ItemId = null }).ToList(), sections, complete: true);
        }
        else if (plan is not null)
        {
            sections = Planning.LessonTeachingText.Clean(WriteActivities(sections, plan, sections.First(x => x.Key == Planning.LessonPlanText.Activities).Body, input.Language), input.Language == "ar");
            if (!TeacherStudioParser.Valid(sections, "Create")) return new("InvalidModelOutput");
            // Before parts are written again: the point about a replaced line then closes by itself.
            verification = LessonVerification.Add(null, answer.Findings, sections, complete: true);
            (sections, stamps, verification) = await CompleteTeachingAsync(who, identity.Value, input, plan, sections, stamps, verification, hint, ct);
        }
        else if (input.Workflow == "Create") verification = LessonVerification.Add(null, answer.Findings, sections, complete: true);
        var draft = new TeacherAiDraft
        {
            Id = draftId ?? Guid.NewGuid(), TeacherUserId = owner,
            SchoolId = Guid.TryParse(who.SchoolId, out var school) ? school : null,
            CurriculumNodeId = input.NodeId, CurriculumEditionId = identity.Value.EditionId,
            GradeCode = identity.Value.GradeCode, SubjectCode = identity.Value.SubjectCode,
            Topic = input.Topic.Trim(), Workflow = input.Workflow, Language = input.Language,
            LessonSource = custom ? "Custom" : "Official", UnitTitle = unitTitle,
            Strategy = plan?.StrategyColumn ?? input.Strategy, Format = input.Format, DurationMinutes = input.DurationMinutes,
            SectionId = sectionId, AssessmentJson = new TeacherAssessment { Plan = plan, Verification = verification, QuestionsPending = plan is not null, General = isGeneral, Models = answer.Model is { } model ? [model] : null }.Write(),
            SectionsJson = JsonSerializer.Serialize(sections, Json), SourcesJson = JsonSerializer.Serialize(stamps, Json),
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
        };
        if (!await SourcesReadableAsync(who, draft, stamps, ct)) return new("SourcesChanged");
        await CompareAsync(who, draft, sections, stamps, ct);
        RecordLesson(draft, null, Model.LessonChange.Checked, mapped?.Lesson);
        // The point of no return: a cancellation before this line leaves nothing behind, and one after it changes nothing. The save and the charge are
        // two short database steps without a model, so they are finished together (CancellationToken.None).
        ct.ThrowIfCancellationRequested();
        db.Add(draft);
        await db.SaveChangesAsync(CancellationToken.None);
        // Charged once, only now: the answer was verified, parsed, accepted AND saved. Charging inside AskAsync (before parsing) billed
        // an answer the parser could not read, and billed it again on the retry (readiness audit B2).
        await confirmation.ConfirmSuccessfulUseAsync(who, EducationalTask.TeacherLessonPlan, CancellationToken.None);
        if (plan is not null) await AddLessonQuestionsAsync(who, draft.Id, ct, mapped is null ? null
            : isGeneral ? new(mapped.Questions, [], GeneralLesson.ShortLabel(input.Language == "ar"), answer.Lesson!.Lesson.Formulas)
            : new(mapped.Questions, answer.Passages, stamps[0].Title));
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
        if (PlanOf(page.Draft) is { } plan)
        {
            var (followed, edited, kept) = FollowEdit(page, plan, sections);
            if (followed != "Ok") return new(followed);
            if (!StorePlan(page.Draft, edited, kept)) return new("Limit");
        }
        else
        {
            var json = JsonSerializer.Serialize(sections, Json);
            if (json.Length > 64000) return new("Limit");
            page.Draft.SectionsJson = json;
            page.Draft.UpdatedAt = DateTimeOffset.UtcNow;
        }
        // What the teacher changed is no longer covered by the check of the earlier text.
        MarkEdited(page.Draft);
        RecordLesson(page.Draft, page.Lesson, Model.LessonChange.Teacher);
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
        if (PlanOf(source) is null && TeacherAssessment.Read(source.AssessmentJson) is var stored && (stored.Verification is not null || stored.Lesson is not null || stored.General || stored.Edited || stored.Hidden is not null || stored.Differences is not null))
            copy.AssessmentJson = new TeacherAssessment { Verification = stored.Verification, Lesson = stored.Lesson, Models = stored.Models, General = stored.General, Edited = stored.Edited, Hidden = stored.Hidden, Differences = stored.Differences }.Write();
        if (PlanOf(source) is { } plan)
        {
            // The copy keeps the teaching plan but has no preparation of its own yet, and its content is not approved yet.
            var own = Planning.LessonPlanText.Copy(plan, plan.Phases, plan.Check);
            (own.PreparationId, own.PreparationLessonHash, own.PreparationHash, own.Outputs, own.OutputErrors) = (null, null, null, [], []);
            var saved = TeacherAssessment.Read(source.AssessmentJson);
            copy.AssessmentJson = new TeacherAssessment { Plan = own, Questions = saved.Questions, Activities = saved.Activities, Verification = saved.Verification, Models = saved.Models, Lesson = saved.Lesson, General = saved.General, Edited = saved.Edited, Hidden = saved.Hidden, Differences = saved.Differences }.Write();
        }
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
        // A lesson with a teaching plan is never prepared a second time by the model: the preparation is filled from the lesson.
        if (PlanOf(page.Draft) is not null) return await BuildPreparationAsync(who, id, replace: false, ct);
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
        // The planner's worksheet becomes a class assignment, so only what may be sent to students is copied.
        var assessment = TeacherAssessment.Read(page.Draft.AssessmentJson).ForStudents();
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
        if (GeneralLesson.Is(page.Draft)) activities = GeneralLesson.Label(arabicPlan) + "\n\n" + activities;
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
        // A part written from a textbook would mix two kinds of lesson under one label.
        if (GeneralLesson.Is(page.Draft)) return new("GeneralRegenerate");
        var prepare = page.Draft.Workflow == "Prepare";
        var plan = PlanOf(page.Draft);
        // These two are written together with the activities, so that is what gets regenerated.
        if (plan is not null && TeacherStudioParser.PlannedCreateKeys.Contains(key)) return new("RegenerateActivities");
        // The assessment of a planned lesson is only ever its confirmed questions, never free text without verified answers.
        if (plan is not null && key == "Assessment") return await GenerateAssessmentAsync(who, id, version, ct);
        var planned = plan is not null && key == Planning.LessonPlanText.Activities;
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
        if (planned) input = Planning.LessonPlanText.ActivitiesRequest(page.Draft.Topic, page.Draft.DurationMinutes, page.Draft.Language, plan!,
            page.Sections.First(x => x.Key == "Objectives").Body);
        // The teaching text of a planned lesson keeps its labelled lines, because the slides are made from them.
        var teaching = plan is not null && key is "Concepts" or "Examples";
        if (teaching) input += " " + Planning.LessonTeachingText.SectionRequest(key);
        var identity = (page.Draft.GradeCode, page.Draft.SubjectCode, page.Draft.CurriculumEditionId);
        var sectionNode = await db.Set<AiCurriculumNode>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == page.Draft.CurriculumNodeId, ct);
        // Phase 2C localization: a regenerated preparation field must be in the draft's SAVED language; otherwise it is refused uncharged.
        // Only the field is judged, not its evidence list (facts are copied in their source's own language).
        Func<string, bool>? wrongLanguage = prepare
            ? text => PreparationContentLanguage.CheckField(key, LessonCitations.WithoutEvidence(text).Trim(), page.Draft.Language).Verdict == FieldLanguageVerdict.Mismatch : null;
        // Step 4: a regenerated section that reached the output limit, or (Create Lesson) visibly stops mid-sentence, is incomplete.
        Func<AiAnswer, string?> complete = regenerated => LessonCompletion.ReachedLengthLimit(regenerated) ? "the answer reached the output limit"
            : !prepare && LessonCompletion.UnfinishedEnding(regenerated.Text) ? "the section ends unfinished" : null;
        var (status, answer) = await AskAsync(who, identity, page.Draft.Language, page.Draft.Topic, input, await PageHintAsync(sectionNode, ct), planned ? PlannedActivitiesTokens : teaching ? PlannedSectionTokens : SectionTokens,
            prepare ? PrepareMinGrounding : null, ct, wrongLanguage, ownsStructure: prepare, completeness: complete, used: UsedSources(page.Sources));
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
        if (teaching) body = Planning.LessonTeachingText.Clean([section with { Body = body }], page.Draft.Language == "ar")[0].Body;
        // Without a clear question and its solution the new text is no better than the old one, so it is refused and not charged.
        if (teaching && key == "Examples" && Planning.LessonTeachingText.Content([section with { Body = body }]).Examples.Count == 0) return new("InvalidModelOutput");
        var maxLength = prepare ? TeacherStudioParser.MaxPrepareFieldLength : TeacherStudioParser.MaxNumberedSectionLength;
        if (body.Length < 10 || body.Length > (planned ? TeacherStudioParser.MaxActivitiesLength : maxLength)) return new("InvalidModelOutput");
        // Activities without the phase labels would leave the plan unchanged, so they are not accepted here.
        if (planned && !Planning.LessonPlanText.Read(body).HasPhases) return new("InvalidModelOutput");
        var sections = planned ? WriteActivities(page.Sections, plan!, body, page.Draft.Language)
            : page.Sections.Select(x => x.Key == key ? x with { Body = body } : x).ToList();
        if (!await SourcesReadableAsync(who, page.Draft, stamps, ct)) return new("SourcesChanged");
        if (planned && !StorePlan(page.Draft, plan!, sections)) return new("InvalidModelOutput");
        if (!prepare && !StoreFindings(page.Draft, answer.Findings, sections)) return new("Limit");
        // A lesson saved before its model was recorded stays without one, because its other sections were written by an unknown model.
        var written = TeacherAssessment.Read(page.Draft.AssessmentJson);
        if (answer.Model is { } writer && written.Models is { } models && !models.Contains(writer))
        {
            models.Add(writer);
            page.Draft.AssessmentJson = written.Write();
        }
        page.Draft.SectionsJson = JsonSerializer.Serialize(sections, Json);
        page.Draft.SourcesJson = JsonSerializer.Serialize(stamps, Json);
        page.Draft.UpdatedAt = DateTimeOffset.UtcNow;
        RecordLesson(page.Draft, page.Lesson, Model.LessonChange.Checked);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return new("Busy"); }
        // Charged only after the regenerated field was accepted and saved (see GenerateAsync).
        await confirmation.ConfirmSuccessfulUseAsync(who, EducationalTask.TeacherLessonPlan, CancellationToken.None);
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
    private async Task<(bool Ok, Guid? SectionId)> ResolveAssignmentAsync(AiPrincipal who, Guid teacherUserId, Guid? assignmentId, CancellationToken ct)
    {
        if (assignmentId is not { } id) return (true, null);
        var rows = await assignments.Assignments(teacherUserId, ct);
        // The lesson is saved for the teacher's current school, so a class of another school does not belong to it.
        var match = rows.SingleOrDefault(row => row.Id == id && (!Guid.TryParse(who.SchoolId, out var school) || row.SchoolId == school));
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
    /// <summary>The provider returned a lesson that is not the JSON it was asked for. Internal, like the names around it.</summary>
    private const string UnreadableParts = "UnreadableParts";
    /// <summary>The same for a lesson without a textbook (internal status).</summary>
    private const string UnreadableGeneral = "UnreadableGeneral";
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
    private const string SourceRetryReminder = " IMPORTANT: your previous answer was refused: it had statements or formulas the sources do not print. Write a formula or number " +
        "only if a source prints it completely; otherwise use the source's own words.";

    /// <summary>The retry reminder of the keyed preparation contract, in the preparation's language (the whole Arabic request is Arabic).</summary>
    private static string PrepareRetryReminder(string language) => language == "ar"
        ? " مهم: تعذّر استخدام إجابتك السابقة. أعد الإجابة بالحقول العشرة المسماة فقط، كل تسمية مرة واحدة في بداية سطرها، وكل النص بالعربية الفصحى، " +
          "مع نتاجين أو ثلاثة، و«دعم:» و«توسع:» في ExplanationTeacher، وحقائق Evidence منقولة حرفيًا من مصادرها."
        : " IMPORTANT: your previous answer could not be used. Answer again with exactly the 10 labelled fields, each label once at the start of its own line, " +
          "all field text in English, 2-3 outcomes, 'Support:' and 'Extension:' in ExplanationTeacher, and Evidence facts copied from their sources.";

    /// <summary>What the engine needs to know to have a planned lesson written as typed parts. ORBIT decides all of it before a model is asked.</summary>
    private static Orbit.Ai.Lessons.LessonDesign DesignOf(TeacherStudioInput input, Planning.LessonTeachingPlan plan)
    {
        return new(input.Topic.Trim(), input.DurationMinutes, plan.StrategyNames(arabic: false), plan.Phases.Select(x => new Orbit.Ai.Lessons.DesignPhase(x.Name, x.Minutes)).ToList(),
            plan.InvestigatesFirst, plan.Predicts, plan.LeadStrategy == "direct", input.LessonSource == "Custom", string.IsNullOrWhiteSpace(input.UnitTitle) ? null : input.UnitTitle,
            plan.AvailableResources, input.Components.Contains("visuals"), input.Components.Contains("homework"), TeacherLessonOptions.Wish(input))
            { Rules = new Planning.LessonTeachingRules(plan) };
    }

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
        // The title in both languages: a lesson may be written in another language than its textbook.
        var lesson = node is { Kind: "Lesson" } ? new PageHint { TitleAr = node.NameAr, TitleEn = node.NameEn } : new PageHint();
        if (node is not { Kind: "Lesson", ExtractionId: { } extractionId, SourcePageStart: { } from }) return lesson;
        var sourceId = await db.Set<AiCurriculumExtraction>().AsNoTracking().Where(x => x.Id == extractionId).Select(x => x.SourceId).SingleOrDefaultAsync(ct);
        return sourceId is null ? lesson : lesson with { SourceId = sourceId, From = from, To = node.SourcePageEnd ?? from };
    }

    private static string StrategyWording(string stored) =>
        TeacherLessonOptions.StrategyNames(stored) is { Count: > 0 } names ? string.Join(", ", names) : "the most suitable strategy";

    private async Task<(string Status, AiAnswer? Answer)> AskAsync(AiPrincipal who,
        (string GradeCode, string SubjectCode, Guid EditionId) identity, string language,
        string topic, string instruction, PageHint hint, int maxTokens, double? minGrounding, CancellationToken ct,
        Func<string, bool>? wrongLanguage = null, Func<string, string?>? quality = null, bool ownsStructure = false,
        Func<AiAnswer, string?>? completeness = null, Orbit.Ai.Lessons.LessonDesign? design = null, Orbit.Ai.Lessons.LessonDesign? withoutTextbook = null,
        IReadOnlyList<string>? used = null)
    {
        // The school's own material comes first; a lesson that has text keeps the kind of source it started from ("used").
        var (plan, fromSchool, problemWithSources) = await materials.ForLessonAsync(who, identity.SubjectCode, identity.GradeCode, used, ct);
        if (problemWithSources is not null) return (problemWithSources, null);
        if (!await quota.TryConsumeAsync(who, EducationalTask.TeacherLessonPlan, ct)) return ("QuotaClosed", null);
        // Only textbooks whose approval covers it are searched for a hosted model, so a restricted book never takes the place of an approved one.
        var sendable = await general.SendableSourcesAsync(EducationalTask.TeacherLessonPlan, ct);
        var mayBeGeneral = withoutTextbook is not null && general.Available;
        var request = new AiRequest(who, EducationalTask.TeacherLessonPlan, instruction,
            Subject: identity.SubjectCode, GradeLevel: identity.GradeCode, ResponseLanguage: language, SourceIds: sendable,
            CurriculumEditionId: identity.EditionId.ToString(), RetrievalQuery: topic, Pages: hint, MaxOutputTokens: maxTokens, MinGroundingScore: minGrounding,
            // A preparation's request names its exact keyed structure (step 2); Create Lesson keeps the engine's existing prompt.
            RequestOwnsStructure: ownsStructure,
            // Step 5: a whole preparation may be returned as schema-enforced JSON by a capable provider when structured output is switched on;
            // the engine converts it to the same keyed text before every check. A regenerated single field stays text (SECTION_ONLY).
            StructuredFields: ownsStructure && !instruction.StartsWith("SECTION_ONLY", StringComparison.Ordinal) ? TeacherStudioParser.PrepareAiKeys : null,
            // Phase 2: a planned lesson as typed parts, from a provider that can write them. Every other provider answers the instruction in text.
            Design: design);
        var answer = fromSchool ? SchoolMaterialSources.Labelled(await engine.AskAsync(plan.FromSchool(request), ct), school: true, language == "ar") : null;
        if (answer is not null && SchoolMaterialSources.NotCovered(answer))
        {
            if (plan.SchoolOnly) return (SchoolMaterialSources.NotInMaterials, null);
            // The materials do not cover this new lesson, and the school allows ORBIT's sources. A lesson that already uses the materials stays with them.
            if (used is null) (answer, fromSchool) = (null, false);
        }
        if (!fromSchool && !(mayBeGeneral && sendable is { Count: 0 })) answer = await engine.AskAsync(request, ct);
        if (!fromSchool && answer is not null && plan.Any) answer = SchoolMaterialSources.Labelled(answer, school: false, language == "ar");
        // Nothing may be sent, or nothing fits: the lesson is written from its title and objectives, and is marked as such. A lesson that was written from
        // passages and failed its checks is refused as before.
        if (!fromSchool && mayBeGeneral && (answer is null || GeneralLessonWriter.NeedsGeneral(answer)))
            answer = await general.WriteAsync(who, withoutTextbook!, identity.GradeCode, identity.SubjectCode, language == "ar", ct);
        try
        {
            await usage.RecordAsync(new AiUsageEntry(who.UserId, who.SchoolId, who.Role,
                EducationalTask.TeacherLessonPlan, answer!.Status, answer.Model, answer.Elapsed,
                answer.Citations.Count, DateTimeOffset.UtcNow), ct);
        }
        catch (Exception ex) { log.LogWarning(ex, "Teacher AI usage could not be recorded."); }
        // The engine discards an answer whose sentences are mostly not found in the cited sources (a guard against invented content). That is
        // different from "no sources found": a second attempt can write it closer to the sources, so it gets its own status for the retry.
        if (answer!.Status == AnswerStatus.NoRelevantSources && answer.Warnings.Any(warning => warning.Contains("discarded", StringComparison.OrdinalIgnoreCase)))
            return (GroundingLow, null);
        var isGeneral = answer.RetrievalMode == GeneralLessonWriter.Mode;
        if (answer.Status == AnswerStatus.Error && answer.Warnings.Contains(RagService.UnreadableLesson)) return (isGeneral ? UnreadableGeneral : UnreadableParts, null);
        if (answer.Status != AnswerStatus.Grounded) return (Refusal(answer!, fromSchool ? null : sendable), null);
        if (isGeneral) return ("Ok", answer);   // checked by its writer; there is no citation to look for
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
        // A lesson of typed parts was read whole or refused by the engine: its text has no last sentence that could be cut.
        if (answer.Lesson is null && completeness?.Invoke(answer) is { } incomplete)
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

    /// <summary>The reason a page explains. Finding nothing because no textbook may be sent is another reason than finding nothing in the textbooks.</summary>
    private static string Refusal(AiAnswer answer, IReadOnlyList<string>? sendable) =>
        sendable is { Count: 0 } && answer is { Status: AnswerStatus.NoRelevantSources, Problem: null } ? AnswerProblem.TextbookNotApproved : answer.Code;

    private async Task<bool> SourcesReadableAsync(AiPrincipal who, TeacherAiDraft draft,
        IReadOnlyList<TeacherStudioSource> stamps, CancellationToken ct)
    {
        // A general lesson has no source that could be withdrawn. Every other lesson must have one.
        if (stamps.Count == 0) return GeneralLesson.Is(draft);
        return await materials.StillReadableAsync(who, draft.SubjectCode, draft.GradeCode, draft.CurriculumEditionId, stamps.Select(x => (x.SourceId, x.Version)).ToList(), ct);
    }

    private static IReadOnlyList<string> UsedSources(IEnumerable<TeacherStudioSource> stamps) => [.. stamps.Select(x => x.SourceId).Distinct()];

    /// <summary>
    /// Notes where a lesson from the school's material and ORBIT's curriculum disagree. The teacher sees both sentences with their sources; the lesson itself is not
    /// changed, and a comparison that fails never costs the teacher the lesson.
    /// </summary>
    private async Task CompareAsync(AiPrincipal who, TeacherAiDraft draft, IReadOnlyList<TeacherStudioSection> sections, IReadOnlyList<TeacherStudioSource> stamps, CancellationToken ct)
    {
        var (plan, fromSchool, problem) = await materials.ForLessonAsync(who, draft.SubjectCode, draft.GradeCode, UsedSources(stamps), ct);
        if (!fromSchool || problem is not null || !plan.OrbitAllowed) return;
        try
        {
            var found = await comparison.FindAsync(string.Join('\n', sections.Select(x => x.Body)), [.. stamps.Select((x, i) => new NamedSource(x.Marker ?? $"S{i + 1}", $"{x.Title}, {x.PageStart}"))],
                draft.Topic, new RetrievalFilter(who, draft.SubjectCode, draft.GradeCode, CurriculumEditionId: draft.CurriculumEditionId.ToString()), ct);
            if (found.Count == 0) return;
            var assessment = TeacherAssessment.Read(draft.AssessmentJson);
            assessment.Differences = [.. found];
            draft.AssessmentJson = assessment.Write();
        }
        catch (Exception error) when (error is not OperationCanceledException) { log.LogWarning(error, "The school material could not be compared with the curriculum."); }
    }

    /// <summary>The noted differences, as long as the quoted curriculum may still be read.</summary>
    private async Task<IReadOnlyList<SourceDifference>> DifferencesAsync(AiPrincipal who, TeacherAiDraft draft, CancellationToken ct) =>
        TeacherAssessment.Read(draft.AssessmentJson).Differences is { Count: > 0 } noted && await materials.StillReadableAsync(who, draft.SubjectCode, draft.GradeCode,
            draft.CurriculumEditionId, noted.Select(x => (x.OrbitSourceId, x.OrbitVersion)).ToList(), ct) ? noted : [];
}
