using DocumentFormat.OpenXml.Packaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Security;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.Content;
using Orbit.Web.Ai.TeacherStudio.Planning;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Adapters;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Rendering.Pptx;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>
/// The content review of a lesson: a teacher adds, edits, reorders and removes single items, approves the content, and every document is made from what
/// was approved last. Nothing here may ask an AI model or use credits. The lesson is the invented pendulum lesson of the lesson model checks.
/// </summary>
internal static class LessonContentChecks
{
    public static async Task RunAsync(TestWorld world, ServiceProvider services, TeacherAiDraft origin)
    {
        Verify.Section("Lesson content: item editing, approval, and documents made from the approved content");
        var id = await Run(world.Services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            var draft = LessonModelChecks.New(LessonModelChecks.Pendulum, new TeacherQuestion("q1", "short", "عرّف زمن الدورة.", [], "SECRET_ANSWER"));
            (draft.Id, draft.TeacherUserId, draft.SchoolId, draft.CurriculumNodeId, draft.CurriculumEditionId, draft.SubjectCode, draft.GradeCode, draft.SourcesJson, draft.Topic, draft.Format, draft.CreatedAt, draft.UpdatedAt) =
                (Guid.NewGuid(), origin.TeacherUserId, origin.SchoolId, origin.CurriculumNodeId, origin.CurriculumEditionId, origin.SubjectCode, origin.GradeCode, origin.SourcesJson, "البندول", "pptx", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
            db.Add(draft);
            await db.SaveChangesAsync();
            return draft.Id;
        });
        Task<TeacherStudioResult> Do(Func<TeacherStudioService, Task<TeacherStudioResult>> work) => Studio(services, work);
        async Task<TeacherStudioPage> Page() => (await Studio(services, s => s.GetAsync(world.Teacher, id, default)))!;
        async Task<string> Version() => Convert.ToHexString((await Page()).Draft.Version);
        async Task<int> Usage() => await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiUsageRecord>().CountAsync());
        async Task<string> Save(string part, string kind, string text, string? item = null, Action<LessonItemInput>? more = null, AiPrincipal? who = null)
        {
            var input = new LessonItemInput { Version = await Version(), Part = part, Kind = kind, Text = text, ItemId = item };
            more?.Invoke(input);
            return (await Do(s => s.SaveContentItemAsync(who ?? world.Teacher, id, input, default))).Status;
        }
        async Task<List<LessonBlock>> Items(string part) => LessonParts.Blocks((await Page()).Lesson!, part);
        async Task Approve() => await Do(async s => await s.ApproveContentAsync(world.Teacher, id, await Version(), default));
        async Task<string> Word() => await Run(services, async s => WordText(s.GetRequiredService<TeacherStudioExport>().Word(s.GetRequiredService<TeacherStudioService>().ForDocuments(await Page()))));
        async Task<string> Slides() => await Run(services, async s => SlideText(PptxDeckRenderer.Render(StudentDeckBuilder.Build(s.GetRequiredService<TeacherStudioService>().ForDocuments(await Page()), "الفيزياء", "التاسع"))));

        var before = await Usage();
        Verify.That(!TeacherStudioService.IsApproved(await Page()) && (await Do(s => s.CurrentPreparationAsync(world.Teacher, id, false, default))).Status == "ApproveFirst",
            "a lesson that nobody approved makes no official preparation");

        // ---- Items ----
        var goals = await Items(LessonParts.Objectives);
        var edited = await Save(LessonParts.Objectives, LessonItemForm.Line, "يقيس الطالب زمن الدورة TEACHER_GOAL", goals[0].Item!.Id);
        var added = await Save(LessonParts.Concepts, LessonItemForm.Formula, "f = n / t", more: x => x.Symbols = "f التردد (Hz)");
        var homework = await Save(LessonParts.Homework, LessonItemForm.Line, "TEACHER_HOMEWORK حل السؤال الثالث");
        var example = await Save(LessonParts.Examples, LessonItemForm.Life, "TEACHER_EXAMPLE أرجوحة الحديقة");
        Verify.That((edited, added, homework, example) == ("Ok", "Ok", "Ok", "Ok"), $"an item is edited and items are added ({edited}/{added}/{homework}/{example})");
        var now = await Items(LessonParts.Objectives);
        Verify.That(now.Count == goals.Count && now[0].Text.Contains("TEACHER_GOAL") && now[1].Item!.Id == goals[1].Item!.Id, "the edit changes that item only and keeps its place");
        var moved = await Do(async s => await s.MoveContentItemAsync(world.Teacher, id, await Version(), LessonParts.Objectives, now[0].Item!.Id, false, default));
        Verify.That(moved.Status == "Ok" && (await Items(LessonParts.Objectives))[1].Text.Contains("TEACHER_GOAL"), $"an item is moved ({moved.Status})");
        var last = (await Items(LessonParts.Objectives))[^1].Item!.Id;
        var removed = await Do(async s => await s.DeleteContentItemAsync(world.Teacher, id, await Version(), LessonParts.Objectives, last, default));
        Verify.That(removed.Status == "Ok" && (await Items(LessonParts.Objectives)).Count == goals.Count - 1, $"an item is removed ({removed.Status})");
        Verify.That(await Save(LessonParts.Concepts, LessonItemForm.Formula, "f = n / t", more: x => x.Symbols = "f") != "Ok" && await Save(LessonParts.Objectives, LessonItemForm.Line, " ") != "Ok",
            "an empty item and a symbol without its quantity are refused");
        Verify.That(await Save(LessonParts.Objectives, LessonItemForm.Line, "x", who: world.OtherTeacher) == "NotFound" &&
            (await Do(s => s.SaveContentItemAsync(world.Teacher, id, new() { Version = "stale", Part = LessonParts.Objectives, Kind = LessonItemForm.Line, Text = "x" }, default))).Status == "Busy" &&
            (await Do(async s => await s.ApproveContentAsync(world.OtherTeacher, id, await Version(), default))).Status == "NotFound",
            "another teacher can neither edit nor approve, and an outdated page is refused");

        // ---- Phases ----
        var plan = TeacherAssessment.Read((await Page()).Draft.AssessmentJson).Plan!;
        var longer = await Do(async s => await s.SavePhaseAsync(world.Teacher, id, await Version(), 2, plan.Phases[1] with { Minutes = plan.Phases[1].Minutes + 3, Teacher = "TEACHER_PHASE" }, default));
        var after = TeacherAssessment.Read((await Page()).Draft.AssessmentJson).Plan!;
        Verify.That(longer.Status == "Ok" && after.Phases.Sum(x => x.Minutes) == 60 && after.Phases[1].Minutes == plan.Phases[1].Minutes + 3, $"the phases keep adding up to the lesson after one is made longer ({longer.Status})");

        // ---- Approval and documents ----
        await Approve();
        var approved = TeacherStudioService.IsApproved(await Page());
        var (word, slides) = (await Word(), await Slides());
        string[] edits = ["TEACHER_GOAL", "TEACHER_HOMEWORK", "TEACHER_EXAMPLE", "f = n / t"];
        var lost = edits.Append("TEACHER_PHASE").Where(x => !word.Contains(x)).Select(x => "Word: " + x).Concat(edits.Where(x => !slides.Contains(x)).Select(x => "PowerPoint: " + x)).ToList();
        Verify.That(approved && lost.Count == 0, $"Word and PowerPoint show the teacher's edits (missing: {string.Join(", ", lost)})");
        Verify.That(!word.Contains("SECRET_ANSWER"), "the Word lesson has no answer key");
        var first = await Do(s => s.CurrentPreparationAsync(world.Teacher, id, false, default));
        async Task<string> Preparation(Guid made) => string.Join("\n", (await Studio(services, s => s.GetAsync(world.Teacher, made, default)))!.Sections.Select(x => x.Body));
        Verify.That(first is { Status: "Ok", Id: not null } && (await Preparation(first.Id!.Value)).Contains("TEACHER_GOAL"), $"the official preparation is made from the approved content ({first.Status})");
        Verify.That(TeacherStudioService.IsApproved(await Page()), "making a document does not withdraw the approval");

        var goal = (await Items(LessonParts.Objectives)).First(x => x.Text.Contains("TEACHER_GOAL"));
        await Save(LessonParts.Objectives, LessonItemForm.Line, "يقارن الطالب NEWER_GOAL", goal.Item!.Id);
        Verify.That(!TeacherStudioService.IsApproved(await Page()) && (await Do(s => s.CurrentPreparationAsync(world.Teacher, id, false, default))).Status == "ApproveFirst",
            "any change withdraws the approval, so no document is made from content that nobody approved");
        await Approve();
        var second = await Do(s => s.CurrentPreparationAsync(world.Teacher, id, false, default));
        var text = second.Id is { } made ? await Preparation(made) : "";
        Verify.That(text.Contains("NEWER_GOAL") && !text.Contains("TEACHER_GOAL"), $"the preparation is made again after a change, and the outdated one is not reused ({second.Status})");

        // ---- Parts left out ----
        foreach (var part in new[] { LessonParts.Examples, LessonParts.Homework, LessonParts.Questions })
            await Do(async s => await s.ShowPartAsync(world.Teacher, id, await Version(), part, false, default));
        Verify.That(!TeacherStudioService.IsApproved(await Page()), "leaving a part out asks for a new approval");
        await Approve();
        (word, slides) = (await Word(), await Slides());
        Verify.That(new[] { "TEACHER_EXAMPLE", "TEACHER_HOMEWORK", "عرّف زمن الدورة." }.All(x => !word.Contains(x) && !slides.Contains(x)) && word.Contains("NEWER_GOAL"), "a part that was left out is in no document");
        Verify.That((await Items(LessonParts.Examples)).Any(x => x.Text.Contains("TEACHER_EXAMPLE")) && (await Do(async s => await s.ShowPartAsync(world.Teacher, id, await Version(), LessonParts.Objectives, false, default))).Status == "Invalid",
            "it stays in the lesson, and the objectives cannot be left out");

        // ---- Assignment ----
        var draft = (await Page()).Draft;
        var chosen = LessonWorksheetAssignmentDraft.FromAiDraft(draft, [LessonParts.Homework]);
        var question = LessonWorksheetAssignmentDraft.FromAiDraft(draft, ["q1"])?.Instructions ?? "";
        Verify.That(chosen is not null && chosen.Instructions.Contains("TEACHER_HOMEWORK") && !chosen.Instructions.Contains("عرّف زمن الدورة.") &&
            !question.Contains("SECRET_ANSWER") && LessonWorksheetAssignmentDraft.FromAiDraft(draft, ["unknown"]) is null,
            "an assignment holds only the chosen parts, without an answer");
        Verify.That(await Usage() == before, "editing, approving and making documents records no AI use");
        await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<TeacherAiDraft>().Where(x => x.Id == id || x.Topic == "البندول").ExecuteDeleteAsync());
    }

    private static string WordText(byte[] file)
    {
        using var document = WordprocessingDocument.Open(new MemoryStream(file), false);
        return document.MainDocumentPart!.Document!.Body!.InnerText;
    }

    private static string SlideText(byte[] file)
    {
        using var deck = PresentationDocument.Open(new MemoryStream(file), false);
        // Latin words on an Arabic slide stand between invisible direction marks, which are not part of what the teacher wrote.
        return System.Text.RegularExpressions.Regex.Replace(string.Join("\n", deck.PresentationPart!.SlideParts.Select(x => x.Slide!.InnerText)), "[\u200e\u200f\u2066-\u2069]", "");
    }
}
