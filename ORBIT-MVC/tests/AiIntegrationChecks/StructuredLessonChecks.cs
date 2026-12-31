using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Ai.TeacherStudio;
using Orbit.Web.Ai.TeacherStudio.Model;
using Orbit.Web.Ai.TeacherStudio.Planning;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>
/// Phase 2: a planned lesson that a provider returns as typed parts, through the real service and the isolated database: what is saved, what is asked of
/// the provider, what is charged, and what happens when the answer is broken or wrong. Scripted answers, no network.
/// </summary>
internal static class StructuredLessonChecks
{

    private const string Lesson = """
        {"sourcesCoverTopic":true,
         "objectives":[{"key":"O1","text":"State how force, mass and acceleration are related."},{"key":"O2","text":"Explain that force is measured in newtons."}],
         "priorKnowledge":[{"text":"Force is measured in newtons.","objectives":["O2"],"source":{"source":1,"quote":"Force is measured in newtons."}}],
         "explanations":[{"text":"Force equals mass times acceleration.","objectives":["O1"],"source":{"source":1,"quote":"force equals mass times acceleration"}}],
         "definitions":[],
         "rules":[{"text":"Newton's second law: force equals mass times acceleration.","objectives":["O1"],"source":{"source":1,"quote":"Newton's second law: force equals mass times acceleration."}}],
         "formulas":[],"examples":[],"misconceptions":[],"applications":[],"diagrams":[],
         "activities":[{"question":"How does the mass affect the acceleration for the same force?","prediction":"What do you expect about the acceleration when the mass changes?","materials":["trolley","masses"],
           "steps":["Pull the trolley with the same force.","Change the mass on the trolley three times.","Record the acceleration each time."],"measures":true,
           "independent":["mass"],"dependent":["acceleration"],"controlled":["applied force"],"resultsColumns":[{"name":"mass","unit":"kg"}],
           "analysis":["What do you see in your table about mass and acceleration?"],"conclusion":"","outcome":"Students compare two quantities.","source":{"source":0,"quote":""}}],
         "phases":[],"support":[],
         "summary":[{"text":"Force is measured in newtons.","objectives":["O2"],"source":{"source":1,"quote":"Force is measured in newtons."}}],
         "questions":[{"kind":"MC","objective":"O2","prompt":"Which unit measures force?","options":["newtons","kilograms","seconds"],"answer":"newtons","hint":"","source":{"source":1,"quote":"Force is measured in newtons."}},
           {"kind":"SHORT","objective":"O1","prompt":"What does force equal?","options":[],"answer":"mass times acceleration","hint":"","source":{"source":1,"quote":"force equals mass times acceleration"}}]}
        """;

    private sealed class Charges : IAiUsageConfirmation
    {
        public int Count;
        public Task ConfirmSuccessfulUseAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default) { Interlocked.Increment(ref Count); return Task.CompletedTask; }
    }

    /// <summary>Returns the lesson as JSON, a corrected part when it is asked for one, and leaves everything else to the scripted text model.</summary>
    private sealed class JsonProvider(IChatModelProvider inner, string lesson, string correction = "{}", bool nested = true, Func<string, string>? fallback = null) : IChatModelProvider
    {
        public int Lessons, Corrections, QuestionRequests, Texts;
        public string Name => "json-sim";
        public bool IsLocal => true;
        public ProviderCapabilities Capabilities => new(true, StructuredOutputSupport.JsonSchema, NestedJson: nested);
        public async Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken ct = default)
        {
            var asked = request.Messages[^1].Content;
            ChatResponse Said(string text) => new(text, "json-model", Name, TimeSpan.FromMilliseconds(5), 10, 10, false);
            if (request.Messages[0].Content.StartsWith("You compare the numbered lines", StringComparison.Ordinal)) return Said("NONE");
            if (asked.Contains("failed ORBIT's checks")) { Corrections++; return Said(correction); }
            if (asked.Contains("Solve this problem only with a relation", StringComparison.Ordinal)) return Said("F = m × a = 2 kg × 3 m/s² = 6 N [S1]");
            if (request.Schema is not null) { Lessons++; return Said(lesson); }
            if (request.Messages[0].Content.Contains("For a two-question student session", StringComparison.Ordinal)) QuestionRequests++;
            if (request.Messages[0].Content.Contains("TASK: Draft source-grounded teacher material", StringComparison.Ordinal))
            {
                Texts++;
                var text = await inner.ChatAsync(request with { Schema = null }, ct);
                return fallback is null ? text : text with { Text = fallback(text.Text) };
            }
            return await inner.ChatAsync(request with { Schema = null }, ct);
        }
        public IAsyncEnumerable<string> StreamAsync(ChatRequest request, CancellationToken ct = default) => inner.StreamAsync(request, ct);
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken ct = default) => inner.CheckHealthAsync(ct);
    }

    public static async Task RunAsync(TestWorld world, IChatModelProvider scripted)
    {
        Verify.Section("Structured lessons: typed parts from a provider to the saved lesson (simulated provider)");
        await world.ResetAiTablesAsync();
        var (node, _, _) = await SeedAsync(world);
        await Run(world.Services, s => s.GetRequiredService<AiFeatureService>().SetAsync(world.PlatformAdmin, AiFeature.TeacherLessonStudio, true, default));
        var input = new TeacherStudioInput { NodeId = node, Topic = "force mass acceleration", Language = "en", Workflow = "Create", Strategy = "inq", Format = "pptx", Planned = true };

        async Task<(TeacherStudioResult Result, TeacherStudioPage? Page, JsonProvider Model, int Charged)> Generate(string lesson, string correction = "{}", bool nested = true, Func<string, string>? fallback = null)
        {
            var (model, charges) = (new JsonProvider(scripted, lesson, correction, nested, fallback), new Charges());
            using var services = TestWorld.BuildServices(true, customize: s =>
            {
                Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy());
                Replace<IAiUsageConfirmation>(s, charges);
                Replace<IChatModelProvider>(s, model);
            });
            var result = await Studio(services, s => s.GenerateAsync(world.Teacher, input, default));
            var page = result.Id is { } id ? await Studio(services, s => s.GetAsync(world.Teacher, id, default)) : null;
            return (result, page, model, charges.Count);
        }
        async Task<int> Drafts() => await Run(world.Services, s => s.GetRequiredService<OrbitIdentityContext>().Set<TeacherAiDraft>().CountAsync());

        // ---- A sound answer -------------------------------------------------------------------------------------------------------
        var (result, page, model, charged) = await Generate(Lesson);
        Verify.That(result.Status == "Ok" && page?.Lesson is not null, $"typed parts are saved as a lesson (status {result.Status})");
        if (page?.Lesson is not { } lesson) return;
        Verify.That(model is { Lessons: 1, Corrections: 0, Texts: 0 }, $"one request writes it, and no text lesson is asked for ({model.Lessons}, {model.Corrections}, {model.Texts})");
        var law = lesson.Explanations.Single();
        Verify.That(law.Check is { Status: ItemStatus.Verified, Evidence.Sentence.Length: > 0 } && law.Text.EndsWith("[S1]") && page.Sources.Any(x => x.Marker == "S1"), $"a statement is stored with its source and the supporting sentence ({law.Check.Status}, {law.Check.Evidence?.Sentence})");
        Verify.That(law.Serves is [var served] && served == lesson.Objectives[0].Id && lesson.Problems().Count == 0, "it is linked to its objective by a stable id");
        Verify.That(LessonTextAdapter.Write(lesson).Select(x => x.Body).SequenceEqual(page.Sections.Select(x => x.Body.Replace("\r", "").Trim())), "the text that the exporters read is written from the same parts");
        Verify.That(lesson.Experiments.Single().Results!.Columns.Select(x => x.Name).SequenceEqual(["mass", "acceleration"]), "the missing results column of the measured quantity was added empty");
        var set = TeacherAssessment.Read(page.Draft.AssessmentJson);
        Verify.That(model.QuestionRequests == 0 && set.Questions.Count == 2 && set.Questions.All(x => x.Check == QuestionCheck.Confirmed) && lesson.Assessment.All(x => x.ObjectiveId is not null),
            $"its proposed questions are confirmed by the independent answer without asking for new ones ({model.QuestionRequests} requests, {set.Questions.Count} questions)");
        Verify.That(charged > 0, $"a saved lesson is charged ({charged})");
        var usual = charged;
        var view = await Studio(world.Services, s => s.GetPlanAsync(world.Teacher, page.Draft.Id, default));
        Verify.That(view is not null && view.Items.Any(x => x.Evidence is not null && x.Serves is { Count: > 0 }), "the page gets the supporting sentence and the objective of an item");

        // ---- A wrong rule ----------------------------------------------------------------------------------------------------------
        var wrong = JsonNode.Parse(Lesson)!;
        wrong["rules"]![0]!["text"] = "Force equals mass divided by 9 newtons.";
        var right = JsonNode.Parse(Lesson)!["rules"]![0]!.DeepClone();
        right["id"] = "rule-1";
        var correction = new JsonObject { ["rules"] = new JsonArray(right) }.ToJsonString();
        var repaired = await Generate(wrong.ToJsonString(), correction);
        Verify.That(repaired.Result.Status == "Ok" && repaired.Model is { Lessons: 1, Corrections: 1 } && repaired.Page!.Lesson!.Claims.Any(x => x.Kind == ScientificClaim.Law && x.Check.Status == ItemStatus.Verified) &&
            repaired.Page.Lesson.Explanations[0].Check == law.Check, $"only the wrong part is asked for again, and the verified ones stay ({repaired.Result.Status}, {repaired.Model.Corrections} corrections)");
        var stubborn = await Generate(wrong.ToJsonString());
        Verify.That(stubborn.Result.Status == "Ok" && stubborn.Page!.Sections.All(x => !x.Body.Contains("divided by")) && TeacherAssessment.Read(stubborn.Page.Draft.AssessmentJson).Verification!.Findings.Count > 0,
            "a part that stays wrong is not in the lesson, and the teacher is told");

        // ---- Questions that ask for less than the objective --------------------------------------------------------------------------
        var calculate = JsonNode.Parse(Lesson)!;
        calculate["objectives"]![0]!["text"] = "Calculate the force from the mass and the acceleration.";
        var low = await Generate(calculate.ToJsonString());
        var (lowSet, lowAims) = (TeacherAssessment.Read(low.Page!.Draft.AssessmentJson), PreparationFromLesson.Objectives(low.Page.Sections));
        var recall = lowSet.Questions.FirstOrDefault(x => x.Prompt == "What does force equal?");
        Verify.That(recall is { Check: QuestionCheck.Confirmed, Objective: 1, Shows: "Remember" }, $"a confirmed recall question is kept as support, with what it shows ({recall?.Check}, {recall?.Shows})");
        Verify.That(PreparationFromLesson.WithoutQuestion(lowAims, lowSet).Contains(1) && low.Model.QuestionRequests is > 0 and <= 3, $"it does not cover the calculation, so a question for that objective is asked for, at most three times ({low.Model.QuestionRequests})");
        var lowView = await Studio(world.Services, s => s.GetPlanAsync(world.Teacher, low.Page.Draft.Id, default));
        Verify.That(lowView is { AssessmentProblem: "AssessmentIncomplete" } && lowView.Alignment[0] is { Skill: "Calculate", Assessed: false, Questions.Count: > 0 } && lowView.Alignment[1].Assessed, "the page names the skill and says that the objective is not assessed");
        calculate["questions"]!.AsArray().Add(JsonNode.Parse("""{"kind":"SHORT","objective":"O1","prompt":"A trolley of mass 2 kg accelerates at 3 m/s². What is the net force on it?","options":[],"answer":"6 N","hint":"","source":{"source":1,"quote":"force equals mass times acceleration"}}"""));
        var solved = await Generate(calculate.ToJsonString());
        var solvedSet = TeacherAssessment.Read(solved.Page!.Draft.AssessmentJson);
        var problem = solvedSet.Questions.FirstOrDefault(x => x.Prompt.StartsWith("A trolley of mass 2 kg"));
        Verify.That(problem is null or { Check: QuestionCheck.Review, CheckReason: TeacherKeyCheck.RelationNotInSource } && PreparationFromLesson.WithoutQuestion(PreparationFromLesson.Objectives(solved.Page.Sections), solvedSet).Contains(1) && solved.Model.QuestionRequests is > 0 and <= 3,
            "a calculation whose relation the source does not print in symbols is not proven, so it covers nothing");

        // ---- Broken and unsupported answers ----------------------------------------------------------------------------------------
        var broken = await Generate(Lesson[..400]);
        Verify.That(broken.Model is { Lessons: 1, Texts: > 0 } && (broken.Page is null ? broken.Charged == 0 : broken.Page.Lesson is not null && broken.Charged <= usual + 1),
            $"a broken answer is not repaired: the lesson is asked for in text, once (status {broken.Result.Status}, {broken.Model.Texts} text requests, {broken.Charged} charged)");
        // The text lesson of the fallback passes the same checks as any text lesson: a wrong law is never in the saved lesson, and wrong throughout means nothing is saved.
        const string wrongLaw = "Force equals mass divided by 9 newtons";
        var oneWrong = await Generate(Lesson[..400], fallback: x => x.Insert(x.IndexOf("[S1]", StringComparison.Ordinal) + 4, $". {wrongLaw} [S1]"));
        Verify.That(oneWrong.Model.Texts > 0 && (oneWrong.Page is null ? oneWrong.Charged == 0 : oneWrong.Page.Sections.All(x => !x.Body.Contains("divided by"))),
            $"a wrong law in the fallback text is not in the lesson (status {oneWrong.Result.Status}, {oneWrong.Charged} charged)");
        var before = await Drafts();
        var allWrong = await Generate(Lesson[..400], fallback: x => System.Text.RegularExpressions.Regex.Replace(x, @"[^\n.:]+\[S1\]", $" {wrongLaw} [S1]"));
        Verify.That(allWrong.Model.Texts > 0 && allWrong.Result.Status != "Ok" && allWrong.Charged == 0 && await Drafts() == before,
            $"a fallback text that is wrong throughout is neither saved nor charged (status {allWrong.Result.Status}, {allWrong.Model.Texts} text requests)");
        var invented = JsonNode.Parse(Lesson)!;
        foreach (var list in new[] { "priorKnowledge", "explanations", "rules", "summary" }) invented[list]![0]!["text"] = "Clouds hold 70 percent of the water in 12 oceans.";
        var refused = await Generate(invented.ToJsonString());
        Verify.That(refused.Result.Status != "Ok" && refused.Charged == 0 && await Drafts() == before && refused.Model.Lessons <= 2, $"a lesson its sources do not support is neither saved nor charged (status {refused.Result.Status}, {refused.Model.Lessons} requests)");

        // ---- Other providers -------------------------------------------------------------------------------------------------------
        var text = await Generate(Lesson, nested: false);
        Verify.That(text.Model is { Lessons: 0, Texts: > 0 }, $"a provider without nested JSON is asked for text as before (status {text.Result.Status})");
        await world.ResetAiTablesAsync();
    }
}
