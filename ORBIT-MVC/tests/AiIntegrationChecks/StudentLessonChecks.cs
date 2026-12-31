using System.Text.Json;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Rendering.Pptx;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>
/// Stage 4, the student learning workspace, on top of the Records world (school A student placed in grade 9): the structured personal
/// lesson in English and Arabic (scenes, stable ids, metadata, citations), the labelled fallback, resume position, help on one scene,
/// ownership on every operation, deletion, the quiz step still working, the assistant's read-only "my lessons" tool, and the shared
/// lesson model staying renderer-independent. All generation here is the SCRIPTED model (fixed text): it checks ORBIT's handling, not
/// a real model's lesson quality.
/// </summary>
internal static class StudentLessonChecks
{
    public static async Task RunAsync(TestWorld world)
    {
        Verify.Section("Student learning workspace: personal lessons, scenes, help, resume, ownership and deletion (scripted model)");
        await world.ResetAiTablesAsync();
        var (_, subject, _, _, _) = await StudentAiLearningChecks.SeedAsync(world);
        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>().SetAsync(world.PlatformAdmin, AiFeature.StudentLearning, true, default));
        using var enabled = TestWorld.BuildServices(true, new() { ["Orbit:Ai:Records:Enabled"] = "true" }, services =>
        {
            Replace<IAiQuotaPolicy>(services, new VerificationQuotaPolicy());
            Replace<IChatModelProvider>(services, new ScriptedChatProvider());
        });
        Task<T> L<T>(Func<StudentAiLearningService, Task<T>> work) => Run(enabled, s => work(s.GetRequiredService<StudentAiLearningService>()));
        var student = world.Student;          // school A, placed in grade 9
        var other = world.OtherSchoolStudent; // school B

        // ---- Structured lesson, English ---------------------------------------------------------------------------------------
        var started = await L(s => s.StartLessonAsync(student, subject, "force mass acceleration", "Smart", "en", "standard", default));
        if (started.SessionId is not { } id) { Verify.That(false, $"a personal lesson is created (status {started.Status})"); return; }
        var page = (await L(s => s.GetAsync(student, id, default)))!;
        var lesson = page.State.Lesson;
        var ids = lesson?.Scenes.Select(x => x.Id).ToList() ?? [];
        Verify.That(started.Status == "LessonReady" && lesson is { IsStructured: true, Language: "en" } && page.Session.Stage == "Learn",
            $"the student gets a complete structured lesson (status {started.Status}, kind {lesson?.Kind})");
        Verify.That(ids.SequenceEqual(["title", "objectives", "concept-1", "concept-2", "diagram-steps", "diagram-table", "example", "activity", "summary"]),
            "the scenes are objectives, concepts, diagrams (flowchart and table), worked example, activity and summary, with stable ids: " + string.Join(",", ids));
        Verify.That(lesson!.Scenes.All(x => x.Meta is { EstimatedSeconds: >= 15, QuizItemIds: not null, Narration: null }) &&
            lesson.Scenes.Where(x => x.Layout != SlideLayout.ConceptTable).All(x => x.Meta!.SourceMarkers.Contains("S1")) &&
            lesson.Scenes.Single(x => x.Id == "example").Meta!.Purpose == "example" && lesson.Scenes.Single(x => x.Id == "diagram-steps").Layout == SlideLayout.Flowchart,
            "every scene has metadata for narration, animation and quizzes later (purpose, sources, reading time, empty narration and quiz links)");
        Verify.That(lesson.Citations.Count > 0 && lesson.Scenes.Single(x => x.Id == "concept-1").Citations!.Any(c => c.Label == "S1") &&
            page.State.Explanation!.Contains("Newton's second law") && page.State.Sources.Count > 0,
            "scenes carry their source citations, and the lesson text becomes the session's explanation");
        var reloadedJson = JsonSerializer.Serialize(page.State.Lesson, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var roundTrip = JsonSerializer.Deserialize<PersonalLesson>(reloadedJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Verify.That(roundTrip.Scenes.Select(x => x.Id).SequenceEqual(ids) && roundTrip.Scenes.Single(x => x.Id == "example").WorkedExample!.Steps.Count == 2,
            "the stored lesson reads back identically (shared model, JSON, no renderer involved)");
        using (var deck = PresentationDocument.Open(new MemoryStream(PptxDeckRenderer.Render(lesson.Deck)), false))
            Verify.That(!new OpenXmlValidator().Validate(deck).Any() && deck.PresentationPart!.SlideParts.Count() >= lesson.Scenes.Count,
                "the same lesson model still renders to a valid PowerPoint file, so slides, video and quizzes can share it");

        // ---- Resume, help on a scene, ownership ---------------------------------------------------------------------------------
        Verify.That((await L(s => s.SavePositionAsync(student, id, 3, default))).Status == "Ok" &&
            (await L(s => s.GetAsync(student, id, default)))!.State.SceneIndex == 3 &&
            (await L(s => s.SavePositionAsync(student, id, 99, default))).Status == "Invalid",
            "the open scene is saved for resuming, and an impossible position is refused");
        var simpler = await L(s => s.SceneSimplerAsync(student, id, "concept-1", default));
        var asked = await L(s => s.SceneAskAsync(student, id, "concept-2", "Why is force measured in newtons?", default));
        page = (await L(s => s.GetAsync(student, id, default)))!;
        Verify.That(simpler.Status == "Ok" && page.State.SceneHelp.TryGetValue("concept-1", out var help) && help.Citations.Count > 0,
            $"a simpler explanation of one scene is saved with its citations (status {simpler.Status})");
        Verify.That(asked.Status == "Ok" && page.State.Turns.Any(t => t.SceneId == "concept-2" && t.Citations.Count > 0) && page.State.SceneIndex == 3,
            $"a question about a scene is answered from the sources and saved in the learning history on that scene (status {asked.Status})");
        Verify.That((await L(s => s.SceneAskAsync(student, id, "no-such-scene", "What?", default))).Status == "Invalid" &&
            (await L(s => s.SceneSimplerAsync(student, id, "no-such-scene", default))).Status == "Invalid",
            "help is only for scenes of this lesson");
        Verify.That(await L(s => s.GetAsync(other, id, default)) is null &&
            (await L(s => s.SavePositionAsync(other, id, 1, default))).Status == "NotFound" &&
            (await L(s => s.SceneSimplerAsync(other, id, "concept-1", default))).Status == "NotFound" &&
            (await L(s => s.SceneAskAsync(other, id, "concept-1", "Hello there", default))).Status == "NotFound" &&
            (await L(s => s.GenerateLessonAsync(other, id, "standard", default))).Status == "NotFound" &&
            (await L(s => s.DeleteAsync(other, id, default))).Status == "NotFound" &&
            await L(s => s.GetAsync(new AiPrincipal(world.TeacherA.ToString(), AiRole.Teacher, world.SchoolA.ToString()), id, default)) is null,
            "another student and a teacher can neither read, change, get help on nor delete the lesson");
        Verify.That((await L(s => s.GenerateLessonAsync(student, id, "standard", default))).Status == "Invalid",
            "a complete lesson is not regenerated over itself");

        // ---- The quiz step (existing verified practice) still follows the lesson -------------------------------------------------
        var practice = await L(s => s.PracticeAsync(student, id, default));
        page = (await L(s => s.GetAsync(student, id, default)))!;
        Verify.That(practice.Status == "Ok" && page.Session.Stage == "Practice" && page.State.Questions.Count == 2 && page.State.Lesson is not null,
            $"the existing verified practice questions follow the lesson as the quiz step (status {practice.Status})");

        // ---- Arabic lesson, independent of the interface ----------------------------------------------------------------------
        var arabic = await L(s => s.StartLessonAsync(student, subject, "force mass acceleration", "FromScratch", "ar", "short", default));
        var arabicLesson = arabic.SessionId is { } arId ? (await L(s => s.GetAsync(student, arId, default)))?.State.Lesson : null;
        Verify.That(arabic.Status == "LessonReady" && arabicLesson is { IsStructured: true, Language: "ar", Length: "short" } &&
            arabicLesson.Scenes.Single(x => x.Id == "objectives").ObjectivesGrid!.Heading == "أهداف التعلم" &&
            arabicLesson.Scenes.Any(x => x.Id == "diagram-table") && arabicLesson.Deck.Meta.Language == "ar",
            $"an Arabic lesson is built with Arabic scene headings (status {arabic.Status})");

        // ---- Fallback, clearly labelled ----------------------------------------------------------------------------------------
        var failed = await L(s => s.StartLessonAsync(student, subject, "force mass acceleration LESSONFAIL", "Smart", "en", "standard", default));
        var fallbackPage = failed.SessionId is { } fId ? await L(s => s.GetAsync(student, fId, default)) : null;
        Verify.That(failed.Status == "LessonFallback" && fallbackPage?.State.Lesson is { IsStructured: false, Kind: "Fallback" } fb &&
            fb.Scenes.Count == 1 && fb.Scenes[0].Id == "explanation" && fb.Scenes[0].Meta!.Purpose == "explanation" && fallbackPage.Session.Stage == "Learn",
            $"when the structured lesson is not produced, the verified explanation is shown as a labelled one-scene fallback (status {failed.Status})");
        if (failed.SessionId is { } fallbackId)
        {
            var retry = await L(s => s.GenerateLessonAsync(student, fallbackId, "standard", default));
            Verify.That(retry.Status == "LessonIncomplete" && (await L(s => s.GetAsync(student, fallbackId, default)))!.State.Lesson!.Kind == "Fallback",
                $"a retry that still cannot build the full lesson keeps the fallback (status {retry.Status})");
        }
        Verify.That((await L(s => s.StartLessonAsync(student, subject, "force", "Smart", "en", "huge", default))).Status == "Invalid" &&
            (await L(s => s.StartLessonAsync(student, subject, "force", "Smart", "fr", "short", default))).Status == "Invalid",
            "unknown lengths and languages are refused");

        // ---- The assistant's read-only "my lessons" -------------------------------------------------------------------------------
        var tool = await RecordsChecks.ToolAsync(enabled, world.StudentA, "Student", "student.lessons");
        var titles = RecordsChecks.Column(tool, "title").ToList();
        Verify.That(tool.Result is not null && titles.Contains("force mass acceleration") && RecordsChecks.Column(tool, "kind").Contains("Complete lesson") &&
            RecordsChecks.Column(tool, "kind").Contains("Fallback explanation") && tool.Result.Links.Any(l => l.Href == $"/student/ai-learning/{id}") &&
            !string.Join("|", tool.Result.Rows.SelectMany(r => r.Values)).Contains("Newton's second law"),
            "the assistant lists the student's own lessons with resume links, never their content");
        var otherTool = await RecordsChecks.ToolAsync(enabled, world.StudentB, "Student", "student.lessons");
        Verify.That(otherTool.Result is null || !RecordsChecks.Column(otherTool, "title").Contains("force mass acceleration"),
            "another student's assistant never lists them");

        // ---- Independent students (no school): their own lessons too, and only theirs (live gap found 2026-12-20) ----------------
        Task Sql(string sql, params object[] args) => Run(world.Services, async s => { await s.GetRequiredService<OrbitIdentityContext>().Database.ExecuteSqlRawAsync(sql, args); return 0; });
        var own = await L(s => s.StartLessonAsync(world.Independent, subject, "independent force lesson", "Smart", "en", "short", default));
        var independentTool = await RecordsChecks.ToolAsync(enabled, world.IndependentStudent, "Student", "student.lessons");
        var independentTitles = RecordsChecks.Column(independentTool, "title").ToList();
        Verify.That(own.SessionId is { } ownId && independentTool.Result is not null && independentTitles.Contains("independent force lesson") &&
            independentTool.Result.Links.Any(l => l.Href == $"/student/ai-learning/{ownId}"),
            $"an independent student's assistant lists their own personal lessons with resume links (lesson {own.Status}, rows {independentTitles.Count})");
        Verify.That(!independentTitles.Contains("force mass acceleration") &&
            !RecordsChecks.Column(await RecordsChecks.ToolAsync(enabled, world.StudentA, "Student", "student.lessons"), "title").Contains("independent force lesson"),
            "an independent student never sees a school student's lessons, and the school student never sees theirs");
        await Sql("UPDATE dbo.AspNetUsers SET AccountStatus='Suspended' WHERE Id={0}", world.IndependentStudent);
        try
        {
            var suspended = await RecordsChecks.ToolAsync(enabled, world.IndependentStudent, "Student", "student.lessons");
            Verify.That(suspended.Result is null, "a suspended independent student's assistant lists nothing");
        }
        finally { await Sql("UPDATE dbo.AspNetUsers SET AccountStatus='Active' WHERE Id={0}", world.IndependentStudent); }
        var asTeacher = await RecordsChecks.ToolAsync(enabled, world.IndependentTeacher, "Teacher", "student.lessons");
        Verify.That(asTeacher.Result is null, "the personal-lessons tool is not offered to a teacher");

        // ---- Deletion -----------------------------------------------------------------------------------------------------------
        var deleted = await L(s => s.DeleteAsync(student, id, default));
        Verify.That(deleted.Status == "Deleted" && await L(s => s.GetAsync(student, id, default)) is null &&
            !await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiLearningSession>().AnyAsync(x => x.Id == id)),
            "the student deletes their own lesson permanently");
        await world.ResetAiTablesAsync();
    }
}
