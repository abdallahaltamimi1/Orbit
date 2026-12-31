using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Rag;
using Orbit.Ai.Retrieval;
using Orbit.Ai.Security;
using Orbit.Web.Ai.TeacherStudio.General;
using Orbit.Web.Ai.TeacherStudio.Planning;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.TeacherStudio;

public sealed record PlanStrategyView(string Code, string Name);
public sealed record PlanPhaseView(int Number, string Stage, string Strategy, string StrategyName, string Name, int Minutes, string Teacher, string Students, bool General);
/// <summary>
/// The plan of a lesson for the page. HasPlan is false for a lesson made before plans existed; choosing a strategy then adds one.
/// AssessmentProblem is null, AssessmentMissing or AssessmentIncomplete. MissingContent names teaching material the lesson does not have:
/// see <see cref="LessonTeachingText.Missing"/> for the codes. It is a private note to the teacher; no document shows it to students.
/// Outcome is one of the names in <see cref="LessonOutcome"/>. ToReview lists what waits for the teacher: lines of the lesson and questions.
/// Items is every part of the lesson with its own id and check.
/// </summary>
public sealed record LessonPlanView(Guid LessonId, string Version, bool HasPlan, bool CanEdit, string Language, int DurationMinutes, int TotalMinutes,
    IReadOnlyList<PlanStrategyView> Strategies, string? CustomStrategy, string ChosenBy, string? Reason, string? AvailableResources,
    IReadOnlyList<PlanPhaseView> Phases, string Check, IReadOnlyList<ObjectiveAlignment> Alignment,
    int QuestionCount, string? AssessmentProblem, IReadOnlyList<string> MissingContent, string? Outcome, IReadOnlyList<ReviewItem> ToReview, IReadOnlyList<LessonItemView> Items);

/// <summary>
/// One thing the teacher corrects or accepts. Kind is "line" or "question"; Reason is a code (see <see cref="TeacherStudioService.ReviewItems"/>); Detail is
/// what the check said, if anything. BlocksSharing is false for a line that was left out of the lesson.
/// </summary>
public sealed record ReviewItem(string Id, string Kind, string Reason, string Text, string? Detail, bool BlocksSharing);

/// <summary>What the plan editor sends: the whole list of phases, in order.</summary>
public sealed record LessonPlanEdit(string? Version, List<LessonPhase>? Phases, string? Check);
/// <summary>Another strategy for a saved lesson. No model is called.</summary>
public sealed record LessonStrategyChange(string? Version, List<string>? Strategies, string? CustomStrategy, string? AvailableResources);

/// <summary>The teaching plan of a lesson: made when the lesson is generated, edited by the teacher, and turned into the official preparation.</summary>
public sealed partial class TeacherStudioService
{
    private const int PlannedCreateTokens = 4000, PlannedActivitiesTokens = 2600, PlannedSectionTokens = 1800, RecommendationTokens = 400;

    internal static LessonTeachingPlan? PlanOf(TeacherAiDraft draft)
    {
        if (draft.Workflow != "Create" || TeacherAssessment.Read(draft.AssessmentJson).Plan is not { } plan) return null;
        // The recorded wrong term is corrected in lessons saved before the fix too (see LessonContentCheck.CorrectTerms).
        if (draft.Language == "ar")
            plan.Phases = plan.Phases.Select(x => x with { Teacher = LessonContentCheck.CorrectTerms(x.Teacher, draft.Topic), Students = LessonContentCheck.CorrectTerms(x.Students, draft.Topic) }).ToList();
        return plan;
    }

    /// <summary>The plan for a new lesson: the teacher's strategies, or a recommendation. Its phases still have the strategies' general wording.</summary>
    private async Task<(string Status, LessonTeachingPlan? Plan)> CreatePlanAsync(AiPrincipal who, TeacherStudioInput input,
        (string GradeCode, string SubjectCode, Guid EditionId) identity, PageHint hint, CancellationToken ct, bool recommend = true)
    {
        var arabic = input.Language == "ar";
        var custom = TeacherLessonOptions.CleanText(input.CustomStrategy, TeacherLessonOptions.MaxCustomStrategyLength);
        var resources = TeacherLessonOptions.CleanText(input.AvailableResources, LessonTeachingPlan.MaxResources);
        var plan = new LessonTeachingPlan
        {
            Strategies = TeacherLessonOptions.StrategyCodes(input.Strategy).ToList(), CustomStrategy = custom.Length == 0 ? null : custom,
            AvailableResources = resources.Length == 0 ? null : resources, Outputs = input.Outputs.Distinct().ToList(),
            Check = arabic ? "سؤال قصير بعد كل مرحلة، ثم سؤال ختامي عن كل هدف." : "A short question after each phase, then a final question about each objective."
        };
        if (plan.Strategies.Count == 0 && plan.CustomStrategy is null)
        {
            var facts = new StrategyFacts(input.Topic.Trim(), identity.GradeCode, identity.SubjectCode, input.DurationMinutes, input.Language, plan.AvailableResources);
            // A recommendation that cannot be read or verified never stops the lesson, and it is not charged: the fixed rules choose instead.
            // Without a textbook that may be sent, the recommendation could not be grounded either, so nothing is asked.
            // Neither is asked when the school's material must stay in ORBIT: its own model is slow, and the lesson itself is what the teacher waits for.
            recommend = recommend && await materials.PlanAsync(who, identity.SubjectCode, identity.GradeCode, ct) is not { Any: true, KeepLocal: true } &&
                await general.SendableSourcesAsync(EducationalTask.TeacherLessonPlan, ct) is not { Count: 0 };
            var (_, answer) = !recommend ? ("", null) : await AskAsync(who, identity, input.Language, facts.Topic, StrategyRecommendation.Request(facts), hint, RecommendationTokens,
                PrepareMinGrounding, ct, ownsStructure: true);
            var choice = (answer is null ? null : StrategyRecommendation.Read(answer.Text)) ?? StrategyRecommendation.ByRules(facts);
            var codes = choice.Codes;
            if (TeachingStrategies.Phases(codes, null, input.DurationMinutes, arabic) is null) codes = codes.Take(1).ToList();
            (plan.Strategies, plan.ChosenBy, plan.Reason) = (codes.ToList(), choice.ChosenBy, choice.Reason);
        }
        if (TeachingStrategies.Phases(plan.Strategies, plan.CustomStrategy, input.DurationMinutes, arabic) is not { } phases) return ("StrategyTime", null);
        plan.Phases = phases;
        return ("Ok", plan);
    }

    /// <summary>Reads the model's activities into the plan and writes the plan back into the lesson, so both always say the same.</summary>
    private static IReadOnlyList<TeacherStudioSection> WriteActivities(IReadOnlyList<TeacherStudioSection> sections, LessonTeachingPlan plan, string body, string language)
    {
        var (phases, investigation) = LessonTeachingText.TakeInvestigation(body, language == "ar");
        var written = LessonPlanText.Read(phases);
        LessonPlanText.Fill(plan, phases, written, sections.Where(x => x.Key is "Introduction" or "Concepts").SelectMany(x => x.Body.Split('\n')).Select(LessonTeachingText.ValueOf).ToList());
        return LessonPlanText.WithPlan(sections, plan, language == "ar", written.Resources is null ? null : WithoutMarkers(written.Resources), written.Support, written.Extension,
            LessonTeachingText.Align(investigation, plan.Predicts, language == "ar"));
    }

    /// <summary>
    /// A new lesson without explanations, a usable worked example or a practical activity, or whose activity cannot answer its own question or (in an inquiry
    /// lesson) has no variables or results table, asks for that part once more, alone: at most three requests. The new text passes the same source
    /// checks. It belongs to the same lesson, so nothing more is charged; when it fails too, the lesson is kept and the teacher sees what is missing.
    /// </summary>
    private async Task<(IReadOnlyList<TeacherStudioSection> Sections, IReadOnlyList<TeacherStudioSource> Sources, LessonVerification Verification)> CompleteTeachingAsync(AiPrincipal who,
        (string GradeCode, string SubjectCode, Guid EditionId) identity, TeacherStudioInput input, LessonTeachingPlan plan,
        IReadOnlyList<TeacherStudioSection> sections, IReadOnlyList<TeacherStudioSource> sources, LessonVerification verification, PageHint hint, CancellationToken ct)
    {
        var arabic = input.Language == "ar";
        var topic = input.Topic.Trim();
        // Several problems of one activity are one request.
        static string? PartOf(string missing) => missing switch
        {
            "Explanation" => "Concepts", "WorkedExample" => "Examples", "Investigation" or "Procedure" or "ActivityConsistency" or "Variables" or "ResultsTable" => LessonTeachingText.Investigation, _ => null
        };
        List<string> Problems(IReadOnlyList<TeacherStudioSection> of, string key) => LessonTeachingText.Missing(of, plan.InvestigatesFirst).Where(x => PartOf(x) == key).ToList();
        // "No activity" is one problem that stands for all the others.
        static int Weight(List<string> problems) => problems.Sum(x => x is "Investigation" or "Procedure" ? 10 : 1);
        foreach (var part in LessonTeachingText.Missing(sections, plan.InvestigatesFirst).Select(PartOf).OfType<string>().Distinct().ToList())
        {
            var text = part != LessonTeachingText.Investigation;
            var request = $"SECTION_ONLY for {topic}: rewrite the {(text ? part : "Practical activity")} section only. Keep it grounded in the selected curriculum sources; " +
                "at least one line states a fact from a source with its marker. " + (text ? LessonTeachingText.SectionRequest(part) : LessonTeachingText.ActivityOnlyRequest(plan));
            var (status, answer) = await AskAsync(who, identity, input.Language, topic, request, hint, PlannedSectionTokens, null, ct, used: UsedSources(sources));
            var better = sections;
            if (answer is not null)
            {
                var (merged, map) = LessonCitations.Merge(sources, answer.Citations, answer.Text);
                var body = LessonCitations.Renumber(answer.Text, map).Trim();
                if (text) better = LessonTeachingText.Clean(sections.Select(x => x.Key == part ? x with { Body = body } : x).ToList(), arabic);
                else if (LessonTeachingText.TakeInvestigation(body, arabic).Investigation is { } activity)
                    better = LessonTeachingText.Clean(LessonPlanText.WithPlan(sections, plan, arabic, null, null, null, LessonTeachingText.Align(activity, plan.Predicts, arabic)), arabic);
                if (merged.Count <= LessonCitations.MaxSources && TeacherStudioParser.Valid(better, "Create") && Weight(Problems(better, part)) < Weight(Problems(sections, part)))
                    (sections, sources, verification) = (better, merged, LessonVerification.Add(verification, answer.Findings, better, complete: true));
            }
            log.LogInformation("Lesson part {Part} asked again: {Status}, usable {Usable}, still missing: {Missing}", part, status, ReferenceEquals(sections, better) && answer is not null,
                string.Join(", ", Problems(sections, part)));
        }
        return (sections, sources, verification);
    }

    /// <summary>Puts the plan and its sections into the draft. False when they do not fit; nothing is changed then.</summary>
    private static bool StorePlan(TeacherAiDraft draft, LessonTeachingPlan plan, IReadOnlyList<TeacherStudioSection> sections)
    {
        var assessment = TeacherAssessment.Read(draft.AssessmentJson);
        // The model is written again after this (RecordLesson), so it does not count here.
        (assessment.Plan, assessment.Lesson) = (plan, null);
        var (sectionsJson, assessmentJson) = (JsonSerializer.Serialize(sections, Json), assessment.Write());
        if (!TeacherStudioParser.Valid(sections, "Create") || sectionsJson.Length > 64000 || assessmentJson.Length > 60000) return false;
        (draft.SectionsJson, draft.AssessmentJson, draft.Strategy, draft.UpdatedAt) = (sectionsJson, assessmentJson, plan.StrategyColumn, DateTimeOffset.UtcNow);
        return true;
    }

    /// <summary>
    /// The sections a teacher saved in the ordinary editor. When the activities were edited there, the plan follows them, so the preparation and
    /// the slides show the edit too. An edit whose times do not add up, or whose lines cannot be read, is refused with a clear status.
    /// </summary>
    private static (string Status, LessonTeachingPlan Plan, IReadOnlyList<TeacherStudioSection> Sections) FollowEdit(TeacherStudioPage page,
        LessonTeachingPlan plan, IReadOnlyList<TeacherStudioSection> sections)
    {
        var arabic = page.Draft.Language == "ar";
        var at = sections.ToList().FindIndex(x => x.Key == LessonPlanText.Activities);
        if (at < 0) return ("PlanUnreadable", plan, sections);
        var body = sections[at].Body.Replace("\r", "").Trim();
        if (body == LessonPlanText.Write(plan, arabic)) return ("Ok", plan, sections);
        if (LessonPlanText.ReadEdited(body, plan) is not { } edited) return ("PlanUnreadable", plan, sections);
        var problem = edited.Problem(page.Draft.DurationMinutes);
        if (problem != "Ok") return (problem, plan, sections);
        var list = sections.ToList();
        list[at] = list[at] with { Body = LessonPlanText.Write(edited, arabic) };
        return ("Ok", edited, list);
    }

    public async Task<LessonPlanView?> GetPlanAsync(AiPrincipal who, Guid id, CancellationToken ct) =>
        await GetAsync(who, id, ct) is { Draft.Workflow: "Create" } page ? PlanView(page) : null;

    private static LessonPlanView PlanView(TeacherStudioPage page)
    {
        var draft = page.Draft;
        var arabic = draft.Language == "ar";
        var stored = PlanOf(draft);
        var assessment = TeacherAssessment.Read(draft.AssessmentJson);
        var plan = stored ?? new LessonTeachingPlan { Strategies = TeacherLessonOptions.StrategyCodes(draft.Strategy).ToList() };
        string NameOf(string code) => TeachingStrategies.Find(code)?.Name.In(arabic) ?? plan.CustomStrategy ?? code;
        return new LessonPlanView(draft.Id, Convert.ToHexString(draft.Version), stored is not null, draft.ArchivedAt is null && page.SourcesReadable, draft.Language,
            draft.DurationMinutes, plan.Phases.Sum(x => x.Minutes), plan.Strategies.Select(code => new PlanStrategyView(code, NameOf(code))).ToList(), plan.CustomStrategy,
            plan.ChosenBy, plan.Reason, plan.AvailableResources,
            plan.Phases.Select((x, i) => new PlanPhaseView(i + 1, x.Stage, x.Strategy, NameOf(x.Strategy), x.Name, x.Minutes, x.Teacher, x.Students, x.General)).ToList(),
            plan.Check, stored is null ? [] : PreparationFromLesson.Alignment(page.Sections, plan, draft.Topic, assessment),
            assessment.Usable.Count, AssessmentProblem(page), stored is null ? [] : LessonTeachingText.Missing(page.Sections, plan.InvestigatesFirst),
            LessonOutcome.Of(page), ReviewItems(page), ItemViews(Model.LessonRevision.Of(page)));
    }

    /// <summary>
    /// What waits for the teacher. Reasons of a line: Statement, ReviewIncomplete, ForeignWord, LeftOut, More. Reasons of a question: the codes of
    /// <see cref="TeacherKeyCheck"/>, or OlderQuestion for a generated question without a recorded check.
    /// </summary>
    public static IReadOnlyList<ReviewItem> ReviewItems(TeacherStudioPage page)
    {
        var assessment = TeacherAssessment.Read(page.Draft.AssessmentJson);
        var left = (assessment.Verification?.Findings ?? []).Where(x => !x.Blocks && !x.Accepted);
        return [.. LessonOutcome.OpenFindings(page).Concat(left).Select(x => new ReviewItem(x.Id, "line", x.Rule, x.Text, x.Reason, x.Blocks)),
            .. assessment.Questions.Where(x => !TeacherAssessment.MayReachStudents(x)).Select(x => new ReviewItem(x.Id, "question", x.CheckReason ?? "OlderQuestion", x.Prompt, null, true))];
    }

    /// <summary>
    /// The teacher read one item and takes it as it is: a question, an open point, or an item of the lesson (its id in <see cref="LessonPlanView.Items"/>). It then counts as
    /// approved by the teacher, never as verified. To correct an item instead, the teacher edits the question or the section.
    /// </summary>
    public async Task<TeacherStudioResult> AcceptReviewItemAsync(AiPrincipal who, Guid id, string version, string itemId, CancellationToken ct)
    {
        var (page, problem) = await EditableAsync(who, id, version, ct);
        if (page is null) return problem;
        var approved = IsApproved(page);
        var assessment = TeacherAssessment.Read(page.Draft.AssessmentJson);
        if (assessment.Questions.FindIndex(x => x.Id == itemId) is >= 0 and var question)
            assessment.Questions[question] = assessment.Questions[question] with { Check = QuestionCheck.Teacher, CheckReason = null };
        else if (assessment.Verification?.Findings is { } findings && findings.FindIndex(x => x.Id == itemId) is >= 0 and var line)
            findings[line] = findings[line] with { Accepted = true };
        else if (page.Lesson is { } lesson && Model.LessonRevision.Approve(lesson, itemId, assessment.Verification) is { } reviewed) page = page with { Lesson = reviewed };
        else return new("NotFound");
        var saved = await SaveAssessmentAsync(page, assessment, ct);
        // Accepting a point of approved content is part of the same approval, so it does not have to be given again.
        if (saved.Status == "Ok" && approved) await StoreApprovalAsync(page with { Sections = ReadSections(page.Draft), Lesson = null }, ct);
        return saved.Status == "Ok" ? new("ReviewAccepted", id) : saved;
    }

    /// <summary>Records the open points of a section that was written again. False when they do not fit; nothing is changed then.</summary>
    private static bool StoreFindings(TeacherAiDraft draft, IReadOnlyList<ContentFinding> found, IReadOnlyList<TeacherStudioSection> sections)
    {
        var assessment = TeacherAssessment.Read(draft.AssessmentJson);
        if (assessment.Verification is null && found.Count == 0) return true;
        (assessment.Verification, assessment.Lesson) = (LessonVerification.Add(assessment.Verification, found, sections, complete: false), null);
        if (assessment.Write() is not { Length: <= 60000 } json) return false;
        draft.AssessmentJson = json;
        return true;
    }

    /// <summary>Saves the phases the teacher edited: names, minutes, both roles, order, and added or removed phases.</summary>
    public async Task<TeacherStudioResult> SavePlanAsync(AiPrincipal who, Guid id, LessonPlanEdit edit, CancellationToken ct)
    {
        var (page, problem) = await EditableLessonAsync(who, id, edit.Version, ct);
        if (page is null) return problem;
        if (PlanOf(page.Draft) is not { } plan) return new("PlanNeeded");
        if (edit.Phases is not { Count: > 0 } sent || sent.Any(x => x is null)) return new("PlanInvalid");
        // One line per field, because the lesson's text keeps one line per role. Length is checked, never cut.
        static string Clean(string? text) => TeacherLessonOptions.CleanTitle(text, int.MaxValue);
        var phases = sent.Select(x => x with { Name = Clean(x.Name), Teacher = Clean(x.Teacher), Students = Clean(x.Students), General = false })
            .Select(x => plan.Phases.Any(old => old.General && old with { General = false, Minutes = x.Minutes } == x) ? x with { General = true } : x).ToList();
        if (phases.Any(x => x.Strategy != TeachingStrategies.Custom && TeachingStrategies.Find(x.Strategy ?? "") is null)) return new("PlanInvalid");
        var edited = LessonPlanText.Copy(plan, phases, edit.Check is null ? plan.Check : Clean(edit.Check));
        if (edited.Problem(page.Draft.DurationMinutes) is var status && status != "Ok") return new(status);
        // Only the phases changed: the other parts stay as they are, also when the teacher removed one of them.
        var arabic = page.Draft.Language == "ar";
        return await StoreContentAsync(page, Content.LessonParts.WithBody(page.Sections, LessonPlanText.Activities, LessonPlanText.Write(edited, arabic), arabic), ct, edited);
    }

    /// <summary>
    /// Replaces the strategy of a saved lesson. The phases start with the new strategy's general wording, which the teacher edits or has rewritten
    /// for the lesson (regenerate the Activities section). For a lesson without a plan its own activities are kept inside the new phases.
    /// </summary>
    public async Task<TeacherStudioResult> ChangeStrategyAsync(AiPrincipal who, Guid id, LessonStrategyChange change, CancellationToken ct)
    {
        var (page, problem) = await EditableLessonAsync(who, id, change.Version, ct);
        if (page is null) return problem;
        var custom = TeacherLessonOptions.CleanText(change.CustomStrategy, TeacherLessonOptions.MaxCustomStrategyLength);
        var codes = (change.Strategies ?? []).Distinct().ToList();
        if (codes.Count + custom.Length == 0 || codes.Count > TeachingStrategies.MaxStrategies || codes.Any(code => TeachingStrategies.Find(code) is null)) return new("Invalid");
        var arabic = page.Draft.Language == "ar";
        if (TeachingStrategies.Phases(codes, custom, page.Draft.DurationMinutes, arabic) is not { } phases) return new("StrategyTime");
        var old = PlanOf(page.Draft);
        var plan = LessonPlanText.Copy(old ?? new LessonTeachingPlan(), phases, old?.Check ?? "");
        (plan.Strategies, plan.CustomStrategy, plan.ChosenBy, plan.Reason) = (codes, custom.Length == 0 ? null : custom, LessonTeachingPlan.ByTeacher, null);
        if (change.AvailableResources is not null) plan.AvailableResources = TeacherLessonOptions.CleanText(change.AvailableResources, LessonTeachingPlan.MaxResources) is { Length: > 0 } text ? text : null;
        if (old is null && page.Sections.FirstOrDefault(x => x.Key == LessonPlanText.Activities) is { } activities) LessonPlanText.FillPlainLines(plan, activities.Body);
        // A lesson the teacher edited keeps every other part exactly as it is; only its phases are replaced.
        if (old is not null && TeacherAssessment.Read(page.Draft.AssessmentJson).Edited)
            return await StoreContentAsync(page, Content.LessonParts.WithBody(page.Sections, LessonPlanText.Activities, LessonPlanText.Write(plan, arabic), arabic), ct, plan);
        return await StorePlanAsync(page, plan, Model.LessonChange.Other, ct);
    }

    private async Task<TeacherStudioResult> StorePlanAsync(TeacherStudioPage page, LessonTeachingPlan plan, Model.LessonChange change, CancellationToken ct)
    {
        if (!StorePlan(page.Draft, plan, LessonPlanText.WithPlan(page.Sections, plan, page.Draft.Language == "ar", null, null, null))) return new("Limit");
        RecordLesson(page.Draft, page.Lesson, change);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return new("Busy"); }
        return new("Ok", page.Draft.Id);
    }

    private async Task<(TeacherStudioPage? Page, TeacherStudioResult Problem)> EditableLessonAsync(AiPrincipal who, Guid id, string? version, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null || page.Draft.Workflow != "Create") return (null, new("NotFound"));
        if (page.Draft.ArchivedAt is not null) return (null, new("Archived"));
        if (!page.SourcesReadable) return (null, new("SourcesChanged"));
        return version is not null && Convert.ToHexString(page.Draft.Version) != version ? (null, new("Busy")) : (page, new("Ok"));
    }

    // ---- The official preparation, filled from the lesson -------------------------------------------------------------------------------

    /// <summary>
    /// Makes (or updates) the official preparation of a lesson from its own verified text. No model is called and nothing is charged.
    /// A preparation the teacher edited is only overwritten when <paramref name="replace"/> is true; the teacher's reflection and the
    /// delivery date are always kept.
    /// </summary>
    public async Task<TeacherStudioResult> BuildPreparationAsync(AiPrincipal who, Guid id, bool replace, CancellationToken ct)
    {
        var (page, problem) = await EditableLessonAsync(who, id, null, ct);
        if (page is null) return problem;
        var lesson = page.Draft;
        if (PlanOf(lesson) is not { } plan) return new("PlanNeeded");
        var lessonHash = LessonHash(page, plan);
        var existing = plan.PreparationId is { } linked ? await GetAsync(who, linked, ct) : null;
        if (existing is not null)
        {
            if (existing.Draft.ArchivedAt is not null) return new("PreparationArchived");
            if (!replace && plan.PreparationLessonHash == lessonHash) return new("Ok", existing.Draft.Id);
            if (!replace && PreparationFromLesson.Fingerprint(existing.Sections) != plan.PreparationHash) return new("PreparationEdited");
        }
        else if (await ActiveCountAsync(lesson.TeacherUserId, ct) >= MaxActiveDrafts) return new("Limit");

        var reflection = existing?.Sections.FirstOrDefault(x => x.Key == "Reflection")?.Body ?? "";
        var sections = PreparationFromLesson.Build(Model.LessonDocument.Of(page)).Select(x => x.Key == "Reflection" ? x with { Body = reflection } : x).ToList();
        var json = JsonSerializer.Serialize(sections, Json);
        if (!TeacherStudioParser.Valid(sections, "Prepare") || json.Length > 64000) return new("PreparationTooLong");
        var now = DateTimeOffset.UtcNow;
        var preparation = existing?.Draft ?? new TeacherAiDraft
        {
            Id = Guid.NewGuid(), TeacherUserId = lesson.TeacherUserId, SchoolId = lesson.SchoolId,
            CurriculumNodeId = lesson.CurriculumNodeId, CurriculumEditionId = lesson.CurriculumEditionId, GradeCode = lesson.GradeCode, SubjectCode = lesson.SubjectCode,
            Topic = lesson.Topic, LessonSource = lesson.LessonSource, UnitTitle = lesson.UnitTitle, Workflow = "Prepare", Language = lesson.Language, Format = "docx",
            DurationMinutes = lesson.DurationMinutes, SectionId = lesson.SectionId, CreatedAt = now
        };
        (preparation.Strategy, preparation.SectionsJson, preparation.SourcesJson, preparation.UpdatedAt) = (plan.StrategyColumn, json, lesson.SourcesJson, now);
        // The preparation of a general lesson says the same as the lesson.
        if (GeneralLesson.Is(lesson) && !GeneralLesson.Is(preparation))
        {
            var marked = TeacherAssessment.Read(preparation.AssessmentJson);
            marked.General = true;
            preparation.AssessmentJson = marked.Write();
        }
        if (existing is null) db.Add(preparation);
        (plan.PreparationId, plan.PreparationLessonHash, plan.PreparationHash) = (preparation.Id, lessonHash, PreparationFromLesson.Fingerprint(sections));
        SetOutput(lesson, plan, LessonOutputService.Preparation, null);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return new("Busy"); }
        return new("Ok", preparation.Id);
    }

    internal static string LessonHash(TeacherStudioPage page, LessonTeachingPlan plan) =>
        PreparationFromLesson.Fingerprint([.. page.Sections, new TeacherStudioSection("Strategy", "", string.Join('|', plan.StrategyNames(arabic: false)))]);

    private static void SetOutput(TeacherAiDraft lesson, LessonTeachingPlan plan, string kind, string? error)
    {
        if (!plan.Outputs.Contains(kind)) plan.Outputs.Add(kind);
        plan.OutputErrors.Remove(kind);
        if (error is not null) plan.OutputErrors[kind] = error;
        var assessment = TeacherAssessment.Read(lesson.AssessmentJson);
        assessment.Plan = plan;
        lesson.AssessmentJson = assessment.Write();
    }

    /// <summary>Remembers whether an optional document could be made. The lesson itself is not touched.</summary>
    public async Task RecordOutputAsync(AiPrincipal who, Guid id, string kind, string? error, CancellationToken ct)
    {
        // A failed save leaves its changes in the context; they must not be sent again with this one.
        foreach (var entry in db.ChangeTracker.Entries<TeacherAiDraft>().ToList()) entry.State = EntityState.Detached;
        if (await GetAsync(who, id, ct) is not { } page || PlanOf(page.Draft) is not { } plan) return;
        SetOutput(page.Draft, plan, kind, error);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { log.LogWarning("The result of a lesson document could not be recorded because the lesson changed."); }
    }
}
