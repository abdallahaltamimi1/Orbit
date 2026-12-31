using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Security;
using Orbit.Web.Ai.TeacherStudio.Content;
using Orbit.Web.Ai.TeacherStudio.Model;
using Orbit.Web.Ai.TeacherStudio.Planning;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>What the page needs to know about the official preparation of a lesson. Edited: the teacher changed it by hand. Outdated: the lesson changed after it was made.</summary>
public sealed record PreparationState(Guid? Id, bool Edited, bool Outdated);

/// <summary>
/// The content review of a created lesson: the teacher edits one item at a time, chooses which parts the documents show, and approves the content.
/// Every document is drawn from the saved, approved content. Nothing here calls a model or uses credits.
/// </summary>
public sealed partial class TeacherStudioService
{
    // ---- Items ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>Adds an item to a part of the lesson, or replaces the one the teacher edited.</summary>
    public Task<TeacherStudioResult> SaveContentItemAsync(AiPrincipal who, Guid id, LessonItemInput input, CancellationToken ct) =>
        ChangePartAsync(who, id, input.Version, input.Part, (lesson, part, blocks) =>
        {
            var arabic = lesson.Profile.Language == "ar";
            var at = string.IsNullOrEmpty(input.ItemId) ? -1 : blocks.FindIndex(x => x.Item?.Id == input.ItemId);
            if (at < 0 && !string.IsNullOrEmpty(input.ItemId)) return "NotFound";
            // A lesson has one practical activity.
            if (at < 0 && part == LessonParts.Investigation && blocks.Count > 0) return "Limit";
            var (item, problem) = LessonItemForm.Read(input, at < 0 ? null : blocks[at].Item, part, arabic, lesson.Plan is not null);
            if (item is null) return problem;
            var block = new LessonBlock(item, LessonTextAdapter.Write(item, arabic));
            // The practical activity is one item that fills its whole part.
            if (part == LessonParts.Investigation) blocks.Clear();
            if (at < 0 || part == LessonParts.Investigation) blocks.Add(block); else blocks[at] = block;
            return "Ok";
        }, ct);

    public Task<TeacherStudioResult> DeleteContentItemAsync(AiPrincipal who, Guid id, string? version, string? part, string itemId, CancellationToken ct) =>
        ChangePartAsync(who, id, version, part, (_, _, blocks) => blocks.RemoveAll(x => x.Item?.Id == itemId) > 0 ? "Ok" : "NotFound", ct);

    public Task<TeacherStudioResult> MoveContentItemAsync(AiPrincipal who, Guid id, string? version, string? part, string itemId, bool up, CancellationToken ct) =>
        ChangePartAsync(who, id, version, part, (_, _, blocks) => blocks.FindIndex(x => x.Item?.Id == itemId) is >= 0 and var at ? Move(blocks, at, up) : "NotFound", ct);

    /// <summary>Changes the items of one part, writes them back into the lesson's text and saves it as the teacher's own edit.</summary>
    private async Task<TeacherStudioResult> ChangePartAsync(AiPrincipal who, Guid id, string? version, string? part, Func<EducationalLesson, string, List<LessonBlock>, string> change, CancellationToken ct)
    {
        var (page, problem) = await EditableLessonAsync(who, id, version ?? "", ct);
        if (page?.Lesson is not { } lesson) return problem;
        // The phases and the questions of a planned lesson have their own forms.
        if (part is null || !LessonParts.All.Contains(part) || part == LessonParts.ClassActivities ||
            lesson.Outline.Any(x => x.Key == part && x.From != LessonSectionOutline.FromItems)) return new("Invalid");
        var blocks = LessonParts.Blocks(lesson, part);
        var status = change(lesson, part, blocks);
        if (status != "Ok") return new(status);
        var body = LessonParts.Body(lesson, part, blocks.Select(x => x.Text));
        if (body.Length == 0 && TeacherLessonOptions.RequiredCreateKeys.Contains(part == LessonParts.Homework ? LessonParts.Summary : part)) return new("LastItem");
        return await StoreContentAsync(page, LessonParts.WithBody(page.Sections, part, body, page.Draft.Language == "ar"), ct);
    }

    private static string Move<T>(List<T> list, int at, bool up)
    {
        var to = up ? at - 1 : at + 1;
        if (to >= 0 && to < list.Count) (list[at], list[to]) = (list[to], list[at]);
        return "Ok";
    }

    /// <summary>Saves the sections a teacher changed. From then on the lesson is read as it was saved.</summary>
    private async Task<TeacherStudioResult> StoreContentAsync(TeacherStudioPage page, IReadOnlyList<TeacherStudioSection> sections, CancellationToken ct, LessonTeachingPlan? changed = null)
    {
        if (!TeacherStudioParser.Valid(sections, "Create")) return new("SectionTooLong");
        if ((changed ?? PlanOf(page.Draft)) is { } plan) { if (!StorePlan(page.Draft, plan, sections)) return new("Limit"); }
        else
        {
            var json = JsonSerializer.Serialize(sections, Json);
            if (json.Length > 64000) return new("Limit");
            (page.Draft.SectionsJson, page.Draft.UpdatedAt) = (json, DateTimeOffset.UtcNow);
        }
        MarkEdited(page.Draft);
        RecordLesson(page.Draft, page.Lesson, LessonChange.Teacher);
        return await SaveDraftAsync(page.Draft, "Ok", ct);
    }

    private static void MarkEdited(TeacherAiDraft draft)
    {
        if (draft.Workflow != "Create" || TeacherAssessment.Read(draft.AssessmentJson) is not { Edited: false } assessment) return;
        assessment.Edited = true;
        draft.AssessmentJson = assessment.Write();
    }

    private async Task<TeacherStudioResult> SaveDraftAsync(TeacherAiDraft draft, string status, CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return new("Busy"); }
        return new(status, draft.Id);
    }

    /// <summary>Moves a question or a worksheet activity one place.</summary>
    public async Task<TeacherStudioResult> MoveAssessmentItemAsync(AiPrincipal who, Guid id, string version, string itemId, bool up, CancellationToken ct)
    {
        var (page, problem) = await EditableAsync(who, id, version, ct);
        if (page is null) return problem;
        var assessment = TeacherAssessment.Read(page.Draft.AssessmentJson);
        if (assessment.Questions.FindIndex(x => x.Id == itemId) is >= 0 and var question) Move(assessment.Questions, question, up);
        else if (assessment.Activities.FindIndex(x => x.Id == itemId) is >= 0 and var activity) Move(assessment.Activities, activity, up);
        else return new("NotFound");
        var saved = await SaveAssessmentAsync(page, assessment, ct);
        return saved;
    }

    // ---- Phases --------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Saves one phase (number 1 and up) or adds one at the end of a stage (number 0). The phases always fill the lesson exactly: when this one takes more or
    /// less time, the longest other phase gives or gets the difference.
    /// </summary>
    public Task<TeacherStudioResult> SavePhaseAsync(AiPrincipal who, Guid id, string? version, int number, LessonPhase phase, CancellationToken ct) =>
        ChangePhasesAsync(who, id, version, (phases, total) =>
        {
            if (number < 0 || number > phases.Count) return "NotFound";
            if (phase.Minutes < 1 || phase.Minutes > total - (phases.Count - (number > 0 ? 1 : 0))) return "PhaseTime";
            var at = number - 1;
            if (number > 0) phases[at] = phases[at] with { Name = phase.Name, Minutes = phase.Minutes, Teacher = phase.Teacher, Students = phase.Students };
            else if (phases.Count >= 10) return "PhaseLimit";
            else if (phases.FindLastIndex(x => x.Stage == phase.Stage) is >= 0 and var last) phases.Insert(at = last + 1, phase with { Strategy = phases[last].Strategy });
            else return "PlanInvalid";
            Balance(phases, total, at);
            return "Ok";
        }, ct);

    /// <summary>Removes a phase. The last phase of a stage stays, because the official form has all four stages.</summary>
    public Task<TeacherStudioResult> DeletePhaseAsync(AiPrincipal who, Guid id, string? version, int number, CancellationToken ct) =>
        ChangePhasesAsync(who, id, version, (phases, total) =>
        {
            if (number < 1 || number > phases.Count) return "NotFound";
            if (phases.Count(x => x.Stage == phases[number - 1].Stage) == 1) return "PhaseNeeded";
            phases.RemoveAt(number - 1);
            Balance(phases, total, -1);
            return "Ok";
        }, ct);

    /// <summary>Moves a phase inside its stage.</summary>
    public Task<TeacherStudioResult> MovePhaseAsync(AiPrincipal who, Guid id, string? version, int number, bool up, CancellationToken ct) =>
        ChangePhasesAsync(who, id, version, (phases, _) =>
        {
            var (at, to) = (number - 1, up ? number - 2 : number);
            if (at < 0 || at >= phases.Count) return "NotFound";
            return to >= 0 && to < phases.Count && phases[to].Stage == phases[at].Stage ? Move(phases, at, up) : "Ok";
        }, ct);

    /// <summary>The question that closes the lesson.</summary>
    public async Task<TeacherStudioResult> SaveClosingCheckAsync(AiPrincipal who, Guid id, string? version, string? check, CancellationToken ct)
    {
        var (page, problem) = await EditableLessonAsync(who, id, version ?? "", ct);
        if (page is null) return problem;
        return PlanOf(page.Draft) is { } plan ? await SavePlanAsync(who, id, new(version, plan.Phases, check ?? ""), ct) : new("PlanNeeded");
    }

    private async Task<TeacherStudioResult> ChangePhasesAsync(AiPrincipal who, Guid id, string? version, Func<List<LessonPhase>, int, string> change, CancellationToken ct)
    {
        var (page, problem) = await EditableLessonAsync(who, id, version ?? "", ct);
        if (page is null) return problem;
        if (PlanOf(page.Draft) is not { } plan) return new("PlanNeeded");
        var phases = plan.Phases.ToList();
        var status = change(phases, page.Draft.DurationMinutes);
        return status == "Ok" ? await SavePlanAsync(who, id, new(version, phases, null), ct) : new(status);
    }

    private static void Balance(List<LessonPhase> phases, int total, int kept)
    {
        for (var rest = total - phases.Sum(x => x.Minutes); rest != 0; rest = total - phases.Sum(x => x.Minutes))
        {
            var at = Enumerable.Range(0, phases.Count).Where(i => i != kept).MaxBy(i => phases[i].Minutes);
            var minutes = Math.Max(1, phases[at].Minutes + rest);
            if (minutes == phases[at].Minutes) return;   // nothing left to give; the plan's own check then refuses the edit
            phases[at] = phases[at] with { Minutes = minutes };
        }
    }

    // ---- What the documents show, and the approval -------------------------------------------------------------------------------------------

    /// <summary>Leaves a part out of the documents, or shows it again. The part itself stays in the lesson.</summary>
    public async Task<TeacherStudioResult> ShowPartAsync(AiPrincipal who, Guid id, string? version, string? part, bool shown, CancellationToken ct)
    {
        var (page, problem) = await EditableLessonAsync(who, id, version ?? "", ct);
        if (page is null) return problem;
        if (!LessonParts.Optional.Contains(part)) return new("Invalid");
        var assessment = TeacherAssessment.Read(page.Draft.AssessmentJson);
        var hidden = LessonParts.Optional.Where(x => x == part ? !shown : assessment.Hidden?.Contains(x) == true).ToList();
        assessment.Hidden = hidden.Count == 0 ? null : hidden;
        page.Draft.AssessmentJson = assessment.Write();
        return await SaveDraftAsync(page.Draft, "Ok", ct);
    }

    /// <summary>The teacher approves the content as it is now. Points that still wait for review stay marked, and sharing keeps refusing them.</summary>
    public async Task<TeacherStudioResult> ApproveContentAsync(AiPrincipal who, Guid id, string? version, CancellationToken ct)
    {
        var (page, problem) = await EditableLessonAsync(who, id, version ?? "", ct);
        return page is null ? problem : await StoreApprovalAsync(page, ct);
    }

    private Task<TeacherStudioResult> StoreApprovalAsync(TeacherStudioPage page, CancellationToken ct)
    {
        var assessment = TeacherAssessment.Read(page.Draft.AssessmentJson);
        assessment.Approval = new(ContentHash(page), DateTimeOffset.UtcNow);
        page.Draft.AssessmentJson = assessment.Write();
        return SaveDraftAsync(page.Draft, "ContentApproved", ct);
    }

    /// <summary>Whether the teacher approved exactly the content the lesson has now.</summary>
    public static bool IsApproved(TeacherStudioPage page) => TeacherAssessment.Read(page.Draft.AssessmentJson).Approval is { } approval && approval.Hash == ContentHash(page);

    /// <summary>The same for a saved lesson that was not opened as a page.</summary>
    public static bool IsApproved(TeacherAiDraft draft) => IsApproved(new TeacherStudioPage(draft, ReadSections(draft), [], true, null));

    /// <summary>The fingerprint of everything a document can show: the text, the phases, the usable questions, the activities, and which parts are left out.</summary>
    public static string ContentHash(TeacherStudioPage page)
    {
        var assessment = TeacherAssessment.Read(page.Draft.AssessmentJson);
        var plan = PlanOf(page.Draft);
        return Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Sections = page.Sections.Select(x => new[] { x.Key, x.Heading, x.Body.Replace("\r", "").Trim() }),
            Plan = plan is null ? null : new { plan.Phases, plan.Check, Names = plan.StrategyNames(arabic: false) },
            Questions = assessment.Usable.Select(x => new { x.Id, x.Type, x.Prompt, x.Options, x.Answer, x.Explanation }), assessment.Activities, assessment.Hidden
        }, Json)));
    }

    /// <summary>The lesson as its documents show it: without the parts the teacher left out. The saved lesson is not touched.</summary>
    public TeacherStudioPage ForDocuments(TeacherStudioPage page)
    {
        var assessment = TeacherAssessment.Read(page.Draft.AssessmentJson);
        if (page.Draft.Workflow != "Create" || assessment.Hidden is not { Count: > 0 } hidden) return page;
        var lesson = LessonRevision.Of(page);
        var sections = page.Sections.Where(x => !hidden.Contains(x.Key)).ToList();
        if (hidden.Contains(LessonParts.Homework) && !hidden.Contains(LessonParts.Summary))
            sections = LessonParts.WithBody(sections, LessonParts.Summary, string.Join('\n', LessonParts.Blocks(lesson, LessonParts.Summary).Select(x => x.Text)), page.Draft.Language == "ar").ToList();
        // The homework stands in the summary's section, so it is kept when only the summary itself is left out.
        else if (hidden.Contains(LessonParts.Summary) && !hidden.Contains(LessonParts.Homework) && LessonParts.Blocks(lesson, LessonParts.Homework) is { Count: > 0 } homework)
            sections.Add(new(LessonParts.Summary, LessonParts.Heading(LessonParts.Homework, page.Draft.Language == "ar"), string.Join('\n', homework.Select(x => x.Text))));
        if (hidden.Contains(LessonParts.Questions)) assessment.Questions = [];
        if (hidden.Contains(LessonParts.ClassActivities)) assessment.Activities = [];
        // A copy, so the lesson the database context follows cannot be changed by making a document.
        var draft = (TeacherAiDraft)db.Entry(page.Draft).CurrentValues.ToObject();
        draft.AssessmentJson = assessment.Write();
        var shown = page with { Draft = draft, Sections = sections, Lesson = null, LeftOut = hidden };
        return shown with { Lesson = LessonRevision.Of(shown) };
    }

    // ---- The official preparation --------------------------------------------------------------------------------------------------------------

    public async Task<PreparationState> PreparationStateAsync(AiPrincipal who, TeacherStudioPage page, CancellationToken ct)
    {
        if (PlanOf(page.Draft) is not { PreparationId: { } linked } plan || await GetAsync(who, linked, ct) is not { } made) return new(null, false, false);
        return new(linked, PreparationFromLesson.Fingerprint(made.Sections) != plan.PreparationHash, plan.PreparationLessonHash != LessonHash(page, plan));
    }

    /// <summary>
    /// The official preparation of approved content, made again first when the lesson changed since. Only a preparation the teacher edited by hand is not
    /// replaced without being asked (<paramref name="replace"/>).
    /// </summary>
    public async Task<TeacherStudioResult> CurrentPreparationAsync(AiPrincipal who, Guid id, bool replace, CancellationToken ct)
    {
        var (page, problem) = await EditableLessonAsync(who, id, null, ct);
        if (page is null) return problem;
        return IsApproved(page) ? await BuildPreparationAsync(who, id, replace, ct) : new("ApproveFirst");
    }
}
