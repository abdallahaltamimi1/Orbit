using Microsoft.EntityFrameworkCore;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Models;

namespace Orbit.Web.Data;

/// <summary>One of the teacher's own lessons whose questions or activities can go into an assignment. Kind is "draft" (made with AI) or "plan".</summary>
public sealed record TeacherLesson(string Kind, Guid Id, string Title, string? Unit, int Questions, int Activities, bool SameClass);

/// <summary>The content of such a lesson. It goes to its own teacher only, so the questions still have their answers.</summary>
public sealed record TeacherLessonContent(string Title, string Topic, string? Unit, string Language, IReadOnlyList<TeacherQuestion> Questions, IReadOnlyList<TeacherLessonText> Activities);
public sealed record TeacherLessonText(string Title, string Text);

/// <summary>
/// Reads questions and activities out of the teacher's lessons for an assignment. The rules of the lesson pages stay: only the own lessons, only content the
/// teacher approved, and only questions whose key was confirmed.
/// </summary>
public static class AssignmentLessons
{
    public const string NotFound = "NotFound", ApproveFirst = "ApproveFirst", Empty = "AssignmentEmpty";
    private const int MaxListed = 40;

    public static async Task<IReadOnlyList<TeacherLesson>> ListAsync(OrbitIdentityContext db, Guid teacher, EducationalChannel channel, CancellationToken ct)
    {
        var (subjectId, grade) = await CurriculumPlaces.OfChannelAsync(db, channel, ct);
        var subject = await db.Set<SubjectCatalogEntry>().Where(row => row.Id == subjectId).Select(row => row.Code).SingleOrDefaultAsync(ct);
        var result = new List<TeacherLesson>();
        var linked = new HashSet<Guid>();
        if (await TeacherStudioAccess.SchemaReadyAsync(db, ct))
            foreach (var draft in await db.Set<TeacherAiDraft>().AsNoTracking().Where(row => row.TeacherUserId == teacher && row.ArchivedAt == null && row.AssessmentJson != null)
                         .OrderByDescending(row => row.UpdatedAt).Take(MaxListed).ToListAsync(ct))
            {
                if (draft.LessonPlanId is { } plan) linked.Add(plan);
                if (!MayBeSent(draft) || TeacherAssessment.Read(draft.AssessmentJson).ForStudents() is not { IsEmpty: false } content) continue;
                result.Add(new TeacherLesson("draft", draft.Id, draft.Topic, draft.UnitTitle, content.Questions.Count, content.Activities.Count,
                    draft.GradeCode == grade?.ToString() && Ai.Admin.CurriculumSubjectCodes.Same(draft.SubjectCode, subject)));
            }
        result.AddRange((await db.Set<LessonPlan>().AsNoTracking().Where(row => row.TeacherId == teacher && row.DeletedAt == null && row.Worksheet != null && row.Worksheet != "")
            .OrderByDescending(row => row.UpdatedAt).Take(MaxListed).Select(row => new { row.Id, row.Title, row.UnitTitle }).ToListAsync(ct))
            .Where(row => !linked.Contains(row.Id)).Select(row => new TeacherLesson("plan", row.Id, row.Title, row.UnitTitle, 0, 1, false)));
        return [.. result.OrderByDescending(row => row.SameClass)];
    }

    public static async Task<TeacherLessonContent?> ReadAsync(OrbitIdentityContext db, Guid teacher, string kind, Guid id, CancellationToken ct)
    {
        if (kind == "plan")
            return await db.Set<LessonPlan>().AsNoTracking().SingleOrDefaultAsync(row => row.Id == id && row.TeacherId == teacher && row.DeletedAt == null, ct) is { } plan &&
                LessonWorksheetAssignmentDraft.FromPlan(plan) is { } sheet
                ? new TeacherLessonContent(plan.Title, plan.Topic, plan.UnitTitle, OrbitCulture.Code, [], [new TeacherLessonText(sheet.Title, sheet.Instructions)]) : null;
        if (kind != "draft" || await OwnDraftAsync(db, teacher, id, ct) is not { } draft || !MayBeSent(draft)) return null;
        var content = TeacherAssessment.Read(draft.AssessmentJson).ForStudents();
        return new TeacherLessonContent(draft.Topic, draft.Topic, draft.UnitTitle, draft.Language, content.Questions,
            [.. content.Activities.Select(activity => new TeacherLessonText(activity.Title, activity.Steps))]);
    }

    /// <summary>
    /// The assignment a lesson page asked for: "parts" names the questions, activities and homework the teacher picked there. With "typed", questions stay
    /// questions that students answer one by one; otherwise everything becomes text, as before the classroom.
    /// </summary>
    public static async Task<(AssignmentSeed? Seed, string? Problem)> SeedAsync(OrbitIdentityContext db, Guid teacher, Guid? planId, Guid? draftId, string? parts, bool typed, CancellationToken ct)
    {
        if (planId is { } wantedPlan)
        {
            var plan = await db.Set<LessonPlan>().AsNoTracking().SingleOrDefaultAsync(row => row.Id == wantedPlan && row.TeacherId == teacher && row.DeletedAt == null, ct);
            return plan is null || LessonWorksheetAssignmentDraft.FromPlan(plan) is not { } sheet ? (null, NotFound) : (new AssignmentSeed(sheet.Title, sheet.Instructions, []), null);
        }
        if (draftId is not { } wanted || await OwnDraftAsync(db, teacher, wanted, ct) is not { } draft) return (null, NotFound);
        if (!MayBeSent(draft)) return (null, ApproveFirst);
        var chosen = string.IsNullOrWhiteSpace(parts) ? null : parts.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var whole = LessonWorksheetAssignmentDraft.FromAiDraft(draft, chosen);
        if (!typed) return whole is null ? (null, Empty) : (new AssignmentSeed(whole.Title, whole.Instructions, []), null);

        var content = TeacherAssessment.Read(draft.AssessmentJson).ForStudents();
        var questions = content.Questions.Where(question => chosen is null || chosen.Contains(question.Id)).ToList();
        var others = chosen is null ? [.. content.Activities.Select(activity => activity.Id)] : chosen.Where(part => content.Questions.All(question => question.Id != part)).ToArray();
        var text = others.Length == 0 ? null : draft.Workflow == "Create" ? LessonWorksheetAssignmentDraft.FromAiDraft(draft, others)?.Instructions
            : string.Join("\n\n", content.Activities.Where(activity => others.Contains(activity.Id)).Select(activity => activity.Title + "\n" + activity.Steps));
        if (questions.Count == 0 && string.IsNullOrWhiteSpace(text)) return whole is null ? (null, Empty) : (new AssignmentSeed(whole.Title, whole.Instructions, []), null);
        var title = whole?.Title ?? draft.Topic;
        return (new AssignmentSeed(title, text ?? "", questions), null);
    }

    /// <summary>Students receive only content the teacher approved.</summary>
    private static bool MayBeSent(TeacherAiDraft draft) => draft.Workflow != "Create" || TeacherStudioService.IsApproved(draft);

    private static async Task<TeacherAiDraft?> OwnDraftAsync(OrbitIdentityContext db, Guid teacher, Guid id, CancellationToken ct) =>
        !await TeacherStudioAccess.SchemaReadyAsync(db, ct) ? null : await db.Set<TeacherAiDraft>().AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == id && row.TeacherUserId == teacher && row.ArchivedAt == null, ct);
}
