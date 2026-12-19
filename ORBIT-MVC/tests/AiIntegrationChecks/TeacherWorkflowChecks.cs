using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Controllers;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>
/// Stage 3, the core teacher workflow on top of the Records world (school A: the teacher's own "Physics 9" channel serving classes 9 A and
/// 9 B, students placed in them; school B: another student): draft archive / restore / delete and the active-draft limit, structured
/// questions with source-confirmed keys and teacher editing, the answer key kept from students, the planner and assignment hand-offs,
/// and sharing a reviewed lesson (with its slides) to the class channel only its students can read.
/// </summary>
internal static class TeacherWorkflowChecks
{
    public static async Task RunAsync(TestWorld world)
    {
        Verify.Section("Teacher AI workflow: draft management, questions and activities, sharing with a class");
        await world.ResetAiTablesAsync();
        var (lesson, _, _) = await SeedAsync(world);
        var scripted = new ScriptedChatProvider();
        using var enabled = Build(scripted);
        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>().SetAsync(world.PlatformAdmin, AiFeature.TeacherLessonStudio, true, default));
        Verify.That(await Run(world.Services, s => TeacherStudioAccess.SchemaReadyAsync(s.GetRequiredService<OrbitIdentityContext>(), default)),
            "the draft migration is detected, so the studio opens");

        var input = new TeacherStudioInput { NodeId = lesson, Topic = "force mass acceleration", Language = "en", Workflow = "Create", Strategy = "recommend", Format = "pptx" };
        var created = await Studio(enabled, s => s.GenerateAsync(world.Teacher, input, default));
        if (created.Id is not { } id) { Verify.That(false, $"a lesson to work with is generated (status {created.Status})"); return; }
        string Version(TeacherStudioPage p) => Convert.ToHexString(p.Draft.Version);
        Task<TeacherStudioPage?> Page() => Studio(enabled, s => s.GetAsync(world.Teacher, id, default));
        var page = (await Page())!;

        // ---- Questions and activities -------------------------------------------------------------------------------------------
        using (var wrongOne = Build(new WrongKeyProvider(scripted, mcOnly: true)))
        {
            var partial = await Studio(wrongOne, s => s.GenerateAssessmentAsync(world.Teacher, id, Version(page), default));
            page = (await Page())!;
            var set = TeacherAssessment.Read(page.Draft.AssessmentJson);
            Verify.That(partial.Status == "AssessmentPartial" && set.Questions.Count == 1 && set.Questions[0].Type == "short",
                $"a question whose key the independent solve contradicts is left out, the confirmed one is kept (status {partial.Status}, {set.Questions.Count} kept)");
        }
        await Studio(enabled, s => s.DeleteAssessmentItemAsync(world.Teacher, id, Version(page), TeacherAssessment.Read(page.Draft.AssessmentJson).Questions[0].Id, default));
        page = (await Page())!;
        using (var wrongAll = Build(new WrongKeyProvider(scripted, mcOnly: false)))
        {
            var none = await Studio(wrongAll, s => s.GenerateAssessmentAsync(world.Teacher, id, Version(page), default));
            var after = (await Page())!;
            Verify.That(none.Status == "AssessmentUnconfirmed" && TeacherAssessment.Read(after.Draft.AssessmentJson).Questions.Count == 0,
                $"when no key can be confirmed nothing is added (status {none.Status})");
            page = after;
        }
        var generated = await Studio(enabled, s => s.GenerateAssessmentAsync(world.Teacher, id, Version(page), default));
        page = (await Page())!;
        var assessment = TeacherAssessment.Read(page.Draft.AssessmentJson);
        var mcq = assessment.Questions.FirstOrDefault(q => q.Type == "mcq");
        Verify.That(generated.Status == "AssessmentOk" && assessment.Questions.Count == 2 && mcq is { Answer: "1", Options.Count: 3 } &&
            mcq.Options[0] == "newtons" && assessment.Questions.Any(q => q.Type == "short" && q.Answer == "mass times acceleration"),
            $"generated multiple-choice and short-answer questions carry source-confirmed keys (status {generated.Status})");
        Verify.That(assessment.Activities.Count > 0 && assessment.Activities.All(a => !a.Steps.Contains("[S")),
            "learning activities come from the lesson's own activity text, without citation markers");
        Verify.That((await Studio(enabled, s => s.GenerateAssessmentAsync(world.Teacher, id, "stale", default))).Status == "Busy",
            "generation checks the version the teacher was looking at");

        var tf = TeacherAiStudioController.BuildQuestion("", "tf", "A force is measured in newtons.", [null, null, null, null], null, "true", null, "SECRET_EXPLANATION_TF");
        var shortOwn = TeacherAiStudioController.BuildQuestion("", "short", "Name the unit of force.", [null, null, null, null], null, null, "SECRET_KEY_NEWTON", null);
        var gapMcq = TeacherAiStudioController.BuildQuestion("", "mcq", "Pick one", ["a", "", "c", null], 2, null, null, null);
        var shiftedMcq = TeacherAiStudioController.BuildQuestion("", "mcq", "Which is a unit of force?", ["metre", "", "newton", ""], 3, null, null, null);
        Verify.That(gapMcq is null && shiftedMcq is { Answer: "2", Options.Count: 2 },
            "an empty correct option is refused, and the correct number follows the options when empty ones are dropped");
        Verify.That((await Studio(enabled, s => s.SaveQuestionAsync(world.Teacher, id, Version(page), tf!, default))).Status == "AssessmentSaved", "a true/false question is added");
        page = (await Page())!;
        Verify.That((await Studio(enabled, s => s.SaveQuestionAsync(world.Teacher, id, Version(page), shortOwn!, default))).Status == "AssessmentSaved", "a short-answer question is added");
        page = (await Page())!;
        var duplicateOptions = new TeacherQuestion("", "mcq", "Bad", ["same", "Same"], "1");
        Verify.That((await Studio(enabled, s => s.SaveQuestionAsync(world.Teacher, id, Version(page), duplicateOptions, default))).Status == "QuestionInvalid" &&
            (await Studio(enabled, s => s.SaveQuestionAsync(world.Teacher, id, Version(page), new TeacherQuestion("", "tf", "x", [], "maybe"), default))).Status == "QuestionInvalid",
            "malformed questions are refused");
        Verify.That((await Studio(enabled, s => s.SaveQuestionAsync(world.OtherTeacher, id, Version(page), tf!, default))).Status == "NotFound",
            "another teacher cannot change the questions");
        assessment = TeacherAssessment.Read(page.Draft.AssessmentJson);
        var edited = assessment.Questions.First(q => q.Type == "mcq") with { Prompt = "Which unit measures force? (edited)" };
        Verify.That((await Studio(enabled, s => s.SaveQuestionAsync(world.Teacher, id, Version(page), edited, default))).Status == "AssessmentSaved", "a generated question is edited in place");
        page = (await Page())!;
        assessment = TeacherAssessment.Read(page.Draft.AssessmentJson);
        Verify.That(assessment.Questions.Count == 4 && assessment.Questions.Any(q => q.Prompt.EndsWith("(edited)") && q.Source is { Length: > 0 }),
            "the edit keeps the question's place and its source");
        var worksheet = assessment.StudentWorksheet(false);
        var answerKey = assessment.AnswerKey(false);
        Verify.That(worksheet.Contains("Name the unit of force.") && worksheet.Contains("(True or false)") &&
            !worksheet.Contains("SECRET_KEY_NEWTON") && !worksheet.Contains("SECRET_EXPLANATION_TF") && !worksheet.Contains("Hint:"),
            "the student worksheet has the questions and never an answer or explanation");
        Verify.That(answerKey.Contains("SECRET_KEY_NEWTON") && answerKey.Contains("SECRET_EXPLANATION_TF") && answerKey.Contains("A) newtons"),
            "the teacher's answer key has every answer and explanation");
        var activity = new TeacherActivity("", "Trolley race", 12, "Push two trolleys\nCompare their accelerations");
        Verify.That((await Studio(enabled, s => s.SaveActivityAsync(world.Teacher, id, Version(page), activity, default))).Status == "AssessmentSaved" &&
            (await Studio(enabled, s => s.SaveActivityAsync(world.Teacher, id, "stale", activity, default))).Status == "Busy",
            "a teacher activity is added, with the version check");
        page = (await Page())!;

        // ---- Assignment and planner hand-offs (the existing worksheet flows) --------------------------------------------------
        var assignment = LessonWorksheetAssignmentDraft.FromAiDraft(page.Draft);
        Verify.That(assignment is not null && assignment.Instructions.Contains("Trolley race") && !assignment.Instructions.Contains("SECRET_KEY_NEWTON"),
            "the assignment prefill carries the worksheet without the answer key");
        var preparation = await Studio(enabled, s => s.ContinueAsPreparationAsync(world.Teacher, id, default));
        if (preparation.Id is { } prepId)
        {
            var prep = (await Studio(enabled, s => s.GetAsync(world.Teacher, prepId, default)))!;
            await Studio(enabled, s => s.SaveQuestionAsync(world.Teacher, prepId, Convert.ToHexString(prep.Draft.Version), shortOwn!, default));
            var planned = await Studio(enabled, s => s.SaveToPlannerAsync(world.Teacher, prepId, default));
            var plan = planned.Id is { } planId ? await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<LessonPlan>().AsNoTracking().SingleAsync(x => x.Id == planId)) : null;
            Verify.That(plan is not null && plan.Worksheet!.Contains("Name the unit of force.") && !plan.Worksheet.Contains("SECRET_KEY_NEWTON") &&
                plan.AnswerKey!.Contains("SECRET_KEY_NEWTON") && LessonWorksheetAssignmentDraft.FromPlan(plan) is not null,
                "a preparation's questions reach the planner as a worksheet and a separate answer key");
        }
        else Verify.That(false, $"a preparation is made for the planner check (status {preparation.Status})");

        // ---- Sharing with a class ----------------------------------------------------------------------------------------------
        var channel = await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<EducationalChannel>().AsNoTracking()
            .SingleAsync(x => x.OwnerUserId == world.TeacherA && x.NameEn == "Physics 9"));
        var targets = await Run(enabled, s => s.GetRequiredService<TeacherLessonSharing>().TargetsAsync(world.Teacher, default));
        var othersTargets = await Run(enabled, s => s.GetRequiredService<TeacherLessonSharing>().TargetsAsync(world.OtherTeacher, default));
        Verify.That(targets.Any(t => t.ChannelId == channel.Id && t.Sections.Contains("A") && t.Sections.Contains("B")) && othersTargets.All(t => t.ChannelId != channel.Id),
            "only the teacher's own class channel is offered, with the classes it serves");
        var shareable = page.Sections.Where(x => x.Key != "Assessment").Select(x => x.Key).ToList();
        Task<TeacherStudioResult> Share(AiPrincipal who, Guid draft, LessonShareRequest request) =>
            Run(enabled, s => s.GetRequiredService<TeacherLessonSharing>().ShareAsync(who, draft, request, "Physics", "Grade 9", default));
        async Task<int> Posts() => await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<ChannelPost>().CountAsync(x => x.ChannelId == channel.Id && x.Kind == "Lesson"));
        var before = await Posts();
        var unapproved = await Share(world.Teacher, id, new(channel.Id, Version(page), shareable, true, true, false));
        var stale = await Share(world.Teacher, id, new(channel.Id, "stale", shareable, true, true, true));
        var foreign = await Share(world.OtherTeacher, id, new(channel.Id, Version(page), shareable, true, true, true));
        var noChannel = await Share(world.Teacher, id, new(Guid.NewGuid(), Version(page), shareable, true, true, true));
        var nothing = await Share(world.Teacher, id, new(channel.Id, Version(page), [], true, true, true));
        Verify.That(unapproved.Status == "ApprovalRequired" && stale.Status == "Busy" && foreign.Status == "NotFound" && noChannel.Status == "NotFound" &&
            nothing.Status == "ShareNothing" && await Posts() == before,
            $"nothing is shared without the teacher's approval, on a stale version, by another teacher, to another channel or with no part chosen ({unapproved.Status}/{stale.Status}/{foreign.Status}/{noChannel.Status}/{nothing.Status})");
        var shared = await Share(world.Teacher, id, new(channel.Id, Version(page), shareable, true, true, true));
        Verify.That(shared.Status == "SharedOk" && shared.Id == channel.Id && await Posts() == before + 1, $"the reviewed lesson is shared to the class (status {shared.Status})");
        var post = await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<ChannelPost>().AsNoTracking()
            .Where(x => x.ChannelId == channel.Id && x.Kind == "Lesson").OrderByDescending(x => x.CreatedAt).FirstAsync());
        var file = await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<ChannelPostFile>().AsNoTracking().SingleOrDefaultAsync(x => x.PostId == post.Id));
        Verify.That(post.Title == page.Draft.Topic && post.AuthorId == world.TeacherA && post.Body.Contains("Objectives") && post.Body.Contains("Name the unit of force.") &&
            post.Body.Contains("[S1] Approved physics") && !post.Body.Contains("SECRET_KEY_NEWTON") && !post.Body.Contains("SECRET_EXPLANATION_TF") && !post.Body.Contains("Hint:"),
            "the shared lesson has the chosen parts, the practice questions and the source list, and no answer key");
        if (file is not null)
        {
            using var deck = PresentationDocument.Open(new MemoryStream(file.Content), false);
            Verify.That(file.DisplayName.EndsWith(".pptx") && file.Size == file.Content.Length && file.Size <= TeacherLessonSharing.MaxFileBytes &&
                !new OpenXmlValidator().Validate(deck).Any() && deck.PresentationPart!.SlideParts.Any(),
                "the attached slides are a valid PowerPoint file within the channel file limit");
        }
        else Verify.That(false, "the slides are attached to the shared lesson");
        var studentA = await Run(world.Services, s => s.GetRequiredService<SchoolChannelAccess>().StudentChannels(world.StudentA, DateTime.UtcNow).ContainsAsync(channel.Id));
        var otherSchool = await Run(world.Services, s => s.GetRequiredService<SchoolChannelAccess>().StudentChannels(world.StudentB, DateTime.UtcNow).ContainsAsync(channel.Id));
        Verify.That(studentA && !otherSchool, "a student of the class can open the channel, a student of another school cannot");

        // ---- Archive, restore, the active limit, delete --------------------------------------------------------------------------
        page = (await Page())!;
        var archived = await Studio(enabled, s => s.ArchiveAsync(world.Teacher, id, Version(page), default));
        page = (await Page())!;
        var active = await Studio(enabled, s => s.ListAsync(world.Teacher, default));
        var archivedList = await Studio(enabled, s => s.ListArchivedAsync(world.Teacher, default));
        Verify.That(archived.Status == "ArchivedOk" && page.Draft.ArchivedAt is not null && active.All(x => x.Id != id) && archivedList.Any(x => x.Id == id),
            "an archived draft leaves the active list and appears in the archived list");
        Verify.That((await Studio(enabled, s => s.SaveAsync(world.Teacher, id, page.Sections, Version(page), default))).Status == "Archived" &&
            (await Studio(enabled, s => s.RegenerateAsync(world.Teacher, id, "Concepts", Version(page), default))).Status == "Archived" &&
            (await Studio(enabled, s => s.GenerateAssessmentAsync(world.Teacher, id, Version(page), default))).Status == "Archived" &&
            (await Studio(enabled, s => s.SaveQuestionAsync(world.Teacher, id, Version(page), tf!, default))).Status == "Archived" &&
            (await Share(world.Teacher, id, new(channel.Id, Version(page), shareable, false, false, true))).Status == "Archived",
            "an archived draft is read-only: no edit, regeneration, questions or sharing");
        Verify.That(LessonWorksheetAssignmentDraft.FromAiDraft(page.Draft) is not null, "an archived draft still has its worksheet data (the assignment page refuses archived drafts separately)");
        Verify.That((await Studio(enabled, s => s.ArchiveAsync(world.OtherTeacher, id, Version(page), default))).Status == "NotFound" &&
            (await Studio(enabled, s => s.DeleteAsync(world.OtherTeacher, id, Version(page), default))).Status == "NotFound",
            "another teacher can neither archive nor delete the draft");

        // Fill the active limit: archived drafts do not count, and restoring needs room.
        await Run(world.Services, async s =>
        {
            var db = s.GetRequiredService<OrbitIdentityContext>();
            var activeNow = await db.Set<TeacherAiDraft>().CountAsync(x => x.TeacherUserId == world.TeacherA && x.ArchivedAt == null);
            var source = await db.Set<TeacherAiDraft>().AsNoTracking().SingleAsync(x => x.Id == id);
            for (var i = activeNow; i < TeacherStudioService.MaxActiveDrafts; i++)
                db.Add(new TeacherAiDraft
                {
                    Id = Guid.NewGuid(), TeacherUserId = source.TeacherUserId, SchoolId = source.SchoolId, CurriculumNodeId = source.CurriculumNodeId,
                    CurriculumEditionId = source.CurriculumEditionId, GradeCode = source.GradeCode, SubjectCode = source.SubjectCode, Topic = "filler " + i,
                    Workflow = "Create", Language = "en", Strategy = source.Strategy, Format = "pptx", DurationMinutes = 45,
                    SectionsJson = source.SectionsJson, SourcesJson = source.SourcesJson, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
                });
            await db.SaveChangesAsync();
            return true;
        });
        var fillerId = (await Studio(enabled, s => s.ListAsync(world.Teacher, default))).First(x => x.Topic.StartsWith("filler")).Id;
        Verify.That((await Studio(enabled, s => s.GenerateAsync(world.Teacher, input, default))).Status == "Limit" &&
            (await Studio(enabled, s => s.RestoreAsync(world.Teacher, id, Version(page), default))).Status == "Limit",
            "at the active limit (archived drafts not counted) a new draft or a restore is refused");
        var filler = (await Studio(enabled, s => s.GetAsync(world.Teacher, fillerId, default)))!;
        Verify.That((await Studio(enabled, s => s.ArchiveAsync(world.Teacher, fillerId, Version(filler), default))).Status == "ArchivedOk" &&
            (await Studio(enabled, s => s.RestoreAsync(world.Teacher, id, Version(page), default))).Status == "RestoredOk",
            "archiving another draft frees a place and the draft is restored");
        page = (await Page())!;
        Verify.That(page.Draft.ArchivedAt is null && (await Studio(enabled, s => s.ListAsync(world.Teacher, default))).Any(x => x.Id == id), "the restored draft is active again");

        var planCount = await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<LessonPlan>().CountAsync(x => x.TeacherId == world.TeacherA && x.DeletedAt == null));
        Verify.That((await Studio(enabled, s => s.DeleteAsync(world.Teacher, id, "stale", default))).Status == "Busy", "a stale delete is refused");
        var deleted = await Studio(enabled, s => s.DeleteAsync(world.Teacher, id, Version(page), default));
        Verify.That(deleted.Status == "DeletedOk" && await Page() is null &&
            await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<TeacherAiDraft>().AnyAsync(x => x.Id == id)) == false,
            "the owner deletes the draft permanently");
        Verify.That(await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<ChannelPost>().AnyAsync(x => x.Id == post.Id && x.DeletedAt == null)) &&
            await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<ChannelPostFile>().AnyAsync(x => x.PostId == post.Id)) &&
            await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<LessonPlan>().CountAsync(x => x.TeacherId == world.TeacherA && x.DeletedAt == null)) == planCount,
            "deleting the draft keeps the shared lesson, its slides and the lesson plan");
        await world.ResetAiTablesAsync();
    }

    private static ServiceProvider Build(IChatModelProvider model) => TestWorld.BuildServices(true, customize: services =>
    {
        Replace<IAiQuotaPolicy>(services, new VerificationQuotaPolicy());
        Replace<IChatModelProvider>(services, model);
    });

    /// <summary>The scripted model with a wrong answer key in its question lines: the multiple-choice key only, or both keys.</summary>
    private sealed class WrongKeyProvider(IChatModelProvider inner, bool mcOnly) : IChatModelProvider
    {
        public string Name => inner.Name;
        public bool IsLocal => inner.IsLocal;
        public async Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            var reply = await inner.ChatAsync(request, cancellationToken);
            if (!reply.Text.StartsWith("MC|Which unit", StringComparison.Ordinal)) return reply;
            var text = reply.Text.Replace("|1|Look", "|2|Look");
            if (!mcOnly) text = text.Replace("|mass times acceleration|", "|mass divided by volume|");
            return reply with { Text = text };
        }
        public IAsyncEnumerable<string> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default) => inner.StreamAsync(request, cancellationToken);
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken cancellationToken = default) => inner.CheckHealthAsync(cancellationToken);
    }
}
