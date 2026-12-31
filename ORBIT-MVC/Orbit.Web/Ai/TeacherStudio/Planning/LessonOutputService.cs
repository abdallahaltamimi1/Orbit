using Orbit.Ai.Security;
using Orbit.Web.Data;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Adapters;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Rendering.Pptx;

namespace Orbit.Web.Ai.TeacherStudio.Planning;

/// <summary>
/// One optional document of a lesson. Status: NotRequested, Waiting (asked for, not made yet), Ready or Failed (Reason says why).
/// Warning: the document can be used but a part of the lesson waits for the teacher (LessonNeedsReview), its assessment is not complete
/// (AssessmentMissing, AssessmentIncomplete), or the preparation probably has more text than the one page of the official form holds
/// (PreparationOverOnePage). The last one is an estimate: Word may break the page elsewhere, above all on a device without the form's font.
/// Outdated: the lesson changed after the preparation was made. Edited: the teacher changed the preparation, so an update needs a confirmation.
/// </summary>
public sealed record LessonOutput(string Kind, string Status, string? Reason, bool Outdated, bool Edited, bool CanBuild, string? OpenUrl, string? DownloadUrl, string? Warning = null);

/// <summary>
/// The two optional documents of a lesson, both made from the saved lesson without a model: the official preparation and the PowerPoint file.
/// A failure is remembered with its reason and can be tried again; the lesson is never generated again for it.
/// </summary>
public sealed class LessonOutputService(TeacherStudioService studio, LocalizedPreparationTemplates templates, ILogger<LessonOutputService> log)
{
    public const string Preparation = "preparation", Slides = "pptx";
    public static readonly string[] Kinds = [Preparation, Slides];

    public async Task<IReadOnlyList<LessonOutput>?> GetAsync(AiPrincipal who, Guid id, CancellationToken ct)
    {
        if (await studio.GetAsync(who, id, ct) is not { Draft.Workflow: "Create" } page) return null;
        var plan = TeacherStudioService.PlanOf(page.Draft);
        var open = page.Draft.ArchivedAt is null && page.SourcesReadable;
        var made = plan?.PreparationId is { } linked ? await studio.GetAsync(who, linked, ct) : null;
        var outdated = made is not null && plan!.PreparationLessonHash != TeacherStudioService.LessonHash(page, plan);
        var edited = made is not null && PreparationFromLesson.Fingerprint(made.Sections) != plan!.PreparationHash;
        var warning = LessonOutcome.Of(page) == LessonOutcome.NeedsTeacherReview ? "LessonNeedsReview" : TeacherStudioService.AssessmentProblem(page);
        var preparationWarning = made is not null && templates.Fill(LessonPreparationTemplate.Values(made, "", "", made.Draft.UnitTitle), made.Draft.Language) is { } form
            && !PreparationPageFit.FitsOnePage(form) ? "PreparationOverOnePage" : warning;
        string Status(string kind, bool ready) => plan?.OutputErrors.ContainsKey(kind) == true ? "Failed" : ready ? "Ready" : plan?.Outputs.Contains(kind) == true ? "Waiting" : "NotRequested";
        return
        [
            new(Preparation, Status(Preparation, made is not null), plan is null ? "PlanNeeded" : plan.OutputErrors.GetValueOrDefault(Preparation), outdated, edited,
                open && plan is not null, made is null ? null : $"/teacher/ai-studio/{made.Draft.Id}", made is null ? null : $"/teacher/ai-studio/{made.Draft.Id}/export/template", made is null ? null : preparationWarning),
            // The slides are drawn from the saved lesson at every download, so they are never outdated.
            new(Slides, Status(Slides, plan?.Outputs.Contains(Slides) == true), plan?.OutputErrors.GetValueOrDefault(Slides), false, false,
                open, null, page.SourcesReadable ? $"/teacher/ai-studio/{id}/export/pptx" : null, warning)
        ];
    }

    /// <summary>Makes the documents the teacher ticked, after the lesson was saved. It never throws for a failed document.</summary>
    public async Task BuildRequestedAsync(AiPrincipal who, Guid id, CancellationToken ct)
    {
        if (await studio.GetAsync(who, id, ct) is not { } page || TeacherStudioService.PlanOf(page.Draft) is not { } plan) return;
        foreach (var kind in Kinds.Where(plan.Outputs.Contains).ToList()) await BuildAsync(who, id, kind, replace: false, ct);
    }

    /// <summary>Makes one document, or tries it again.</summary>
    public async Task<TeacherStudioResult> BuildAsync(AiPrincipal who, Guid id, string kind, bool replace, CancellationToken ct)
    {
        TeacherStudioResult result;
        try { result = kind == Preparation ? await PreparationAsync(who, id, replace, ct) : await SlidesAsync(who, id, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException && !DatabaseErrors.IsCancellation(ex, ct))
        {
            log.LogError(ex, "A lesson document could not be made. Kind={Kind}", kind);
            result = new(kind == Preparation ? "PreparationFailed" : "PresentationFailed");
        }
        // These are answers to the request, not failures of the document.
        if (result.Status is "NotFound" or "Archived" or "Busy" or "PlanNeeded" or "PreparationEdited") return result;
        // A finished preparation already recorded itself together with its link.
        if (result.Status != "Ok" || kind == Slides) await studio.RecordOutputAsync(who, id, kind, result.Status == "Ok" ? null : result.Status, ct);
        return result;
    }

    private async Task<TeacherStudioResult> PreparationAsync(AiPrincipal who, Guid id, bool replace, CancellationToken ct)
    {
        if (await studio.GetAsync(who, id, ct) is not { } page) return new("NotFound");
        return templates.Status(page.Draft.Language).IsReady ? await studio.BuildPreparationAsync(who, id, replace, ct) : new("TemplateMissing");
    }

    private async Task<TeacherStudioResult> SlidesAsync(AiPrincipal who, Guid id, CancellationToken ct)
    {
        if (await studio.GetAsync(who, id, ct) is not { Draft.Workflow: "Create" } page) return new("NotFound");
        if (page.Draft.ArchivedAt is not null) return new("Archived");
        if (!page.SourcesReadable) return new("SourcesChanged");
        // Drawn once here so a problem is known now; the download draws it again with the readable subject and grade names.
        return PptxDeckRenderer.Render(StudentDeckBuilder.Build(page, page.Draft.SubjectCode, page.Draft.GradeCode)).Length > 0 ? new("Ok", id) : new("PresentationFailed");
    }
}
