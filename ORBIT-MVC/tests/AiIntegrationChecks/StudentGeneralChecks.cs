using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.StudentLearning.General;
using Orbit.Web.Ai.StudentLearning.Tutor;
using Orbit.Web.Data;
using static TeacherStudioChecks;

/// <summary>
/// Student lessons and the tutor with a hosted model: from an approved textbook when it may be sent, otherwise from the title. A simulated provider keeps every request,
/// so the checks read exactly what would have left ORBIT. "--student-live" asks the real hosted model instead, for an invented student and ORBIT's own demonstration text.
/// </summary>
internal static class StudentGeneralChecks
{
    private const string RestrictedWords = "different masses with the same applied force", Topic = "force mass acceleration";
    private static readonly string[] Tasks = ["Explain", "AnswerQuestion", "PracticeQuestions", "Hint", "Summarize", "Tutor"];

    private const string Lesson = """
        Here is the lesson:
        HOOK: Why is a full trolley harder to push than an empty one?
        OBJECTIVE: Explain how the net force changes the acceleration.
        CONCEPT: Net force | The acceleration of an object grows with the net force when the mass stays the same [S1].
        CONCEPT: Planted | PLANTED the net force has no effect on the acceleration.
        EXAMPLE_GIVEN: A cart of mass 3 kg is pulled by a net force of 12 N.
        EXAMPLE_FIND: What is its acceleration?
        EXAMPLE_STEP: a = F / m = 12 N / 3 kg = 4 m/s²
        EXAMPLE_ANSWER: The acceleration is 4 m/s².
        SUMMARY: A larger net force gives a larger acceleration when the mass stays the same.
        """;

    /// <summary>A lesson as the real model wrote it, whose example has symbols only.</summary>
    private static string Symbols(string result) => Regex.Replace(Lesson, @"CONCEPT: Planted[^\n]*\n|EXAMPLE_[^\n]*\n", "").Replace("SUMMARY:", $"EXAMPLE_GIVEN: m = 5 kg, a = 2 m/s²\nEXAMPLE_FIND: F\nEXAMPLE_STEP: F = m × a = 5 kg × 2 m/s² = {result}\nEXAMPLE_ANSWER: F = {result}\nSUMMARY:");

    /// <summary>Keeps every request. Without an inner provider it answers from a script.</summary>
    private sealed class Model(IChatModelProvider? inner = null, AiErrorKind? fails = null, bool reviewFails = false, bool alwaysWrong = false) : IChatModelProvider
    {
        public readonly List<(string? Purpose, string Text, string Reply, double Seconds)> Sent = [];
        public int Reviews, Writes;
        /// <summary>The requests that write or review a text. Before them the title is checked against the curriculum (see CurriculumGateChecks).</summary>
        public IEnumerable<(string? Purpose, string Text, string Reply, double Seconds)> Lessons => Sent.Where(x => !x.Text.StartsWith("You read what a school student typed"));
        public string Name => inner?.Name ?? "hosted-sim";
        public bool IsLocal => inner?.IsLocal ?? false;
        public bool IsLocalFor(string? purpose) => inner?.IsLocalFor(purpose) ?? false;
        public ProviderCapabilities CapabilitiesFor(string? purpose) => inner?.CapabilitiesFor(purpose) ?? ProviderCapabilities.TextOnly(false);
        public async Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken ct = default)
        {
            var all = string.Join("\n", request.Messages.Select(x => x.Content));
            var reply = inner is null ? Scripted() : await inner.ChatAsync(request, ct);
            Sent.Add((request.Purpose, all, reply.Text, reply.Elapsed.TotalSeconds));
            return reply;
            ChatResponse Scripted()
            {
                if (fails is { } kind) { Sent.Add((request.Purpose, all, "", 0)); throw new AiProviderException(kind, Name, "simulated"); }
                return new(Answer(request.Messages[0].Content, request.Messages[^1].Content), "hosted-model", Name, TimeSpan.FromMilliseconds(5), 10, 10, false);
            }
        }
        private string Answer(string system, string asked)
        {
            if (system.StartsWith("You read what a school student typed")) return ScriptedChatProvider.TopicReading(asked);
            if (system.Contains("independent science reviewer"))
            {
                Reviews++;
                if (reviewFails) return "I like this lesson.";
                var planted = Regex.Match(asked, @"PART (\d+): [^\n]*PLANTED");
                return planted.Success ? $"PART {planted.Groups[1].Value}: the net force does change the acceleration" : "NONE";
            }
            if (system.Contains("You solve one question")) return asked.Contains("Which choice") ? "2" : "newton";
            if (system.Contains("compare a school student's answer")) return asked.Contains("<student_answer>It gets smaller") || asked.Contains("no effect")
                ? "RESULT: Incorrect\nREASON: The larger force makes the object speed up faster.\nGAP: A larger net force gives a smaller acceleration.\nREASONING: NONE" : "RESULT: Correct\nREASON: Well done.\nGAP: NONE\nREASONING: NONE";
            if (system.Contains("exact wrong idea")) return "SAME: YES";
            Writes++;
            if (asked.Contains("banana recipe")) return PromptBuilder.NoAnswerToken;
            if (asked.Contains("Write the whole text again") && asked.Contains("F = m × a = 5 kg")) return Symbols("12 N");
            if (asked.Contains("Write the whole text again")) return alwaysWrong ? "The PLANTED idea stays." : Lesson;
            if (alwaysWrong) return "The PLANTED idea.";
            if (system.Contains("<source id")) return "NO_ANSWER_IN_SOURCES";
            if (asked.Contains("CONCEPT:") && asked.Contains("in symbols")) return Symbols(asked.Contains("wrong") ? "12 N" : "10 N");
            if (asked.Contains("CONCEPT:")) return Lesson;
            if (asked.Contains("MC|")) return "MC|What happens to the acceleration when the net force grows and the mass stays the same?|It gets smaller|It grows|It stays the same|2|Think of pushing a trolley harder|Some students think that force does not matter\nSHORT|What is the name of the SI unit of force?|newton|It is named after a scientist|Some students answer kilogram";
            if (asked.Contains("ANSWER: two or three")) return "ANSWER: The unit of force is the newton, and one newton gives a mass of 1 kg an acceleration of 1 m/s².";
            if (asked.Contains("EXPLANATION:"))
            {
                // The second idea of a guided lesson, see GuidedAsync.
                if (asked.Contains("Idea to teach: Mass and acceleration")) return "EXPLANATION: A heavier truck needs more pushing before it speeds up. More mass makes the acceleration smaller for one and the same net force.\nEXAMPLE: A full lorry leaves a red light slowly, an empty lorry leaves it quickly.\n" +
                    "QUESTION: Which cart speeds up less under one and the same net force, the full cart or the empty cart?\nANSWER: The full cart speeds up less because its mass is larger.\nHINT: Which cart holds more?" + Extra("The empty cart speeds up less because it is light. | Both carts speed up equally in every case.", "More mass resists a change of speed.");
                // Each new explanation uses another situation, as the tutor asks.
                var again = asked.Contains("already read an explanation");
                return (again ? "EXPLANATION: Push a door gently and it opens slowly. Push it hard and it swings fast. The mass did not change, only the push did.\nEXAMPLE: A child kicks a ball softly and it rolls away slowly, then kicks the same ball hard and it flies off."
                    : "EXPLANATION: The acceleration of an object grows with the net force when the mass stays the same.\nEXAMPLE: Two friends push the same shopping trolley together and it speeds up faster than with one friend.") +
                    (asked.Contains("QUESTION:") ? again ? "\nQUESTION: A sledge is pulled with a stronger rope force on ice. How does its acceleration change?\nANSWER: Its acceleration becomes larger because the net force is larger.\nHINT: Does the sledge itself change?"
                        : "\nQUESTION: What happens to the acceleration of a bicycle when the net force on it grows?\nANSWER: The acceleration of the bicycle grows with the net force.\nHINT: Think of pedalling harder." +
                            Extra("It gets smaller when the force grows. | It never changes, whatever the force is.", "The net force causes the acceleration.") : "");
                string Extra(string wrong, string why) => (asked.Contains("WRONG:") ? "\nWRONG: " + wrong : "") + (asked.Contains("WHY:") ? "\nWHY: " + why : "") + (asked.Contains("PLAN:") ? "\nPLAN: Force and acceleration | Mass and acceleration" : "");
            }
            if (asked.Contains("QUESTION:")) return "QUESTION: A boat gets a stronger engine and keeps its mass. How does its acceleration change?\nANSWER: Its acceleration becomes larger because the net force is larger.\nHINT: What did the engine change?";
            return "The acceleration grows with the net force when the mass stays the same.";
        }
        public async IAsyncEnumerable<string> StreamAsync(ChatRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default) { await Task.CompletedTask; yield break; }
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class Charges : IAiUsageConfirmation
    {
        public readonly List<EducationalTask> All = [];
        public Task ConfirmSuccessfulUseAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default) { All.Add(task); return Task.CompletedTask; }
    }
    private sealed class ClosedQuota : IAiQuotaPolicy
    {
        public Task<bool> TryConsumeAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default) => Task.FromResult(false);
    }

    private static ServiceProvider Build(Model model, Charges charges, bool allowed = true, IAiQuotaPolicy? quota = null)
    {
        var settings = new Dictionary<string, string?> { ["Orbit:Ai:Providers:HostedAllowed"] = "true" };
        for (var i = 0; allowed && i < Tasks.Length; i++) settings[$"Orbit:Ai:Providers:HostedAccess:Student:{i}"] = Tasks[i];
        return TestWorld.BuildServices(true, settings, s => { Replace<IAiQuotaPolicy>(s, quota ?? new VerificationQuotaPolicy()); Replace<IAiUsageConfirmation>(s, charges); Replace<IChatModelProvider>(s, model); });
    }
    private static Task<T> Learn<T>(IServiceProvider services, Func<StudentAiLearningService, Task<T>> work) => Run(services, s => work(s.GetRequiredService<StudentAiLearningService>()));

    private static async Task<string> UploadAsync(TestWorld world, IServiceProvider services, Guid subject, string language, string text, string basis)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var made = await Run(services, s => s.GetRequiredService<AiSourceAdminService>().CreateAsync(world.Admin, new SourceInput("Demo physics", "Curriculum", subject, language, null, null), new UploadedFile("source.txt", bytes.Length, new MemoryStream(bytes)), default));
        foreach (var job in await Run(services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiIngestionJob>().AsNoTracking().Where(x => x.SourceId == made.Value).ToListAsync()))
            await Run(services, async s => { await s.GetRequiredService<AiIngestionRunner>().RunAsync(job.Id, default); return true; });
        await Run(services, s => s.GetRequiredService<AiSourceAdminService>().ApproveVersionAsync(world.Admin, made.Value!, 1, "ORBIT's own text", default, basis));
        return made.Value!;
    }

    private static string DemoText()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "ORBIT.sln"))) folder = folder.Parent;
        return File.ReadAllText(Path.Combine(folder!.FullName, "docs", "demo-sources", "physics-grade9-forces-ar.txt"));
    }

    public static async Task RunAsync(TestWorld world)
    {
        Verify.Section("Student lessons and tutor with a hosted model: textbook-based or from the title (simulated provider)");
        await world.ResetAiTablesAsync();
        var (node, _, restricted) = await SeedAsync(world);      // its textbook is approved without a basis: it never leaves ORBIT
        var who = world.Independent;
        static bool Leaks(Model model) => model.Sent.Any(x => x.Text.Contains(RestrictedWords, StringComparison.OrdinalIgnoreCase) || x.Text.Contains("Approved physics") || x.Text.Contains("<source id"));

        // ---- A complete learning path of a student without a school ---------------------------------------------------------------
        var (model, charges) = (new Model(), new Charges());
        await using var services = Build(model, charges);
        var started = await Learn(services, s => s.StartLessonAsync(who, node, Topic, "Smart", "en", "standard", default));
        Verify.That(started is { Status: "LessonReady", SessionId: not null }, $"a student without a school gets a lesson although the textbook may not be sent ({started.Status})");
        if (started.SessionId is not { } id) return;
        async Task<LearningPage> Page(Guid of) => (await Learn(services, s => s.GetAsync(who, of, default)))!;
        var page = await Page(id);
        Verify.That(page.State.General && page.State.Sources.Count == 0 && page.State.Lesson is { IsStructured: true, Citations.Count: 0 } && page.ContentAvailable, "it is a complete lesson, marked as general, with no source");
        var text = PersonalLessonBuilder.PlainText(page.State.Lesson!);
        Verify.That(!text.Contains("[S") && !text.Contains("Here is") && text.Contains("4 m/s²"), "it shows no invented source marker and keeps its checked example");
        Verify.That(!text.Contains("PLANTED") && model.Reviews == 2, $"a planted wrong statement is found by the review and never shown ({model.Reviews} reviews)");
        Verify.That(!Leaks(model) && model.Sent.All(x => x.Purpose == "Explain") && model.Sent[0].Text.Contains(Topic), $"only the title left ORBIT ({model.Sent.Count} requests)");
        Verify.That(!Regex.IsMatch(PersonalLessonBuilder.Request(Topic, "Examples", "standard", true) + StudentAiLearningService.PracticeRequest(Topic, "en", true) + TutorText.WithoutSources(
            TutorText.Teach(new TutorConcept { Name = "x" }, Topic, new(0, false, null, [], [], true, true)) + TutorText.PlainExplanation(new TutorConcept { Name = "x" }, Topic, null) + TutorText.Reply(new TutorConcept { Name = "x" }, Topic, "why")), @"\[S|\bsource|marker", RegexOptions.IgnoreCase) &&
            !Regex.IsMatch(StudentAiLearningService.PracticeRequest(Topic, "ar", true), @"\[S|المصدر|المرفقة"), "no request without a textbook speaks of sources");
        Verify.That(charges.All is [EducationalTask.Explain], $"it is charged once ({charges.All.Count})");

        var scene = page.State.Lesson!.Scenes.First(x => x.Id == "concept-1").Id;
        Verify.That((await Learn(services, s => s.SceneSimplerAsync(who, id, scene, default))).Status == "Ok" && (await Learn(services, s => s.SceneAskAsync(who, id, scene, "Why does mass matter?", default))).Status == "Ok" &&
            (await Learn(services, s => s.FollowUpAsync(who, id, "And on ice?", default))).Status == "Ok" && (await Learn(services, s => s.ExampleAsync(who, id, default))).Status == "Ok", "simpler words, a question on a scene, a follow-up and an example work");
        var practice = await Learn(services, s => s.PracticeAsync(who, id, default));
        page = await Page(id);
        Verify.That(practice.Status == "Ok" && page.State.Questions.Count == 2, $"practice questions are kept after a second solution confirmed their keys ({practice.Status})");
        Verify.That(model.Sent.Where(x => x.Text.Contains("You solve one question")).All(x => !x.Text.Contains("newton") && !x.Text.Contains("misconception")), "the second solution is asked for without the key");
        if (page.State.Questions.Count == 2)
        {
            await Learn(services, s => s.AnswerAsync(who, id, 1, "1", default));
            Verify.That((await Page(id)).Session.Stage == "Understand" && (await Learn(services, s => s.SimplerAsync(who, id, default))).Status == "Ok" && (await Page(id)).State.AlternativeExplanation is not null, "a wrong answer leads to a simpler explanation");
            await Learn(services, s => s.AnswerAsync(who, id, 1, "2", default));
            var sent = model.Sent.Count;
            var done = await Learn(services, s => s.AnswerAsync(who, id, 2, "N", default));
            page = await Page(id);
            Verify.That(done.Status == "Ok" && page is { Session: { Stage: "Master", CompletedAt: not null }, State.Attempts.Count: 3 } && model.Sent.Count == sent, $"the last answer completes the lesson with its own summary, without a request, and its attempts stay ({done.Status})");
            var shownPage = Orbit.Web.Models.StudentAiSessionPage.From(page, null);
            Verify.That(shownPage is { PracticeFinished: true, Solved: 2, Percent: 100 } && shownPage.Questions[0].WrongChoice(1) && !shownPage.Questions[0].WrongChoice(2), "the result counts the saved answers and keeps the wrong choice visible");
            var again = await Learn(services, s => s.PracticeAsync(who, id, default));
            page = await Page(id);
            Verify.That(again.Status == "Ok" && page.State is { Attempts.Count: 0, Questions.Count: 2, PracticeHistory: [{ Correct: 2 }] } && page.Session.CompletedAt is not null, $"a new practice keeps the earlier result ({again.Status})");
        }
        Verify.That((await Learn(services, s => s.HistoryAsync(who, default))) is [{ } saved] && saved.Id == id && StudentAiLearningService.Progress(saved) is { General: true }, "the history has the lesson and says that it is general");
        Verify.That((await Learn(services, s => s.GetAsync(world.Student, id, default))) is null, "another student cannot open it");
        Verify.That(!Leaks(model), $"no passage was sent in any step ({model.Sent.Count} requests)");

        foreach (var (title, kept) in new[] { ("force in symbols", true), ("force in symbols wrong", false) })
        {
            var made = await Learn(services, s => s.StartLessonAsync(who, node, title, "Smart", "en", "standard", default));
            var shown = made.SessionId is { } lessonId && (await Page(lessonId)).State.Lesson is { } one ? PersonalLessonBuilder.PlainText(one) : "";
            Verify.That(made.Status == "LessonReady" && shown.Contains("5 kg × 2 m/s²") == kept && !shown.Contains("= 12 N"), kept ? $"a right example in symbols is kept ({made.Status})" : "the same example with a wrong result is left out");
        }

        // ---- The adaptive tutor -----------------------------------------------------------------------------------------------------
        (model, charges) = (new Model(), new Charges());
        await using var tutoring = Build(model, charges);
        var consent = await Learn(tutoring, s => s.StartTutorAsync(who, new(node, Topic + " tutor", null, "en"), default));
        Verify.That(consent.Status == "ConsentNeeded" && model.Sent.Count == 0, "the tutor still asks the student first");
        var tutor = await Learn(tutoring, s => s.StartTutorAsync(who, new(node, Topic + " tutor", null, "en", true), default));
        Verify.That(tutor.Status == "Ok" && tutor.View!.Steps.Select(x => x.Kind).SequenceEqual(["Explain", "Example", "Question"]), $"explanation, example and question ({tutor.Status}: {string.Join(",", tutor.View?.Steps.Select(x => x.Kind) ?? [])})");
        if (tutor is { View: { } view, SessionId: { } room })
        {
            Verify.That(view.MasteryNote.Contains("not based on a textbook") && view.Steps.All(x => x.Citations.Count == 0 && !x.Text.Contains("[S") && x.Model is null), "the tutor says that it is general and shows no source and no model name");
            async Task<TutorView> Turn(string action, string? said = null)
            {
                var (status, next) = await Learn(tutoring, s => s.TutorTurnAsync(who, room, new(Guid.NewGuid(), view.Version, action, said, view.Steps.LastOrDefault(x => x.Question?.Open == true)?.Question!.Id), default));
                Verify.That(status == "Ok", $"tutor turn {action} ({status})");
                return next ?? view;
            }
            view = await Turn("Answer", "It gets smaller");
            Verify.That(view.Steps[^1] is { Kind: "Feedback", Feedback: { Result: "Incorrect", CorrectAnswer.Length: > 0 } }, "a wrong answer gets feedback with the right answer");
            var before = view.Steps.Count;
            view = await Turn("Continue");
            Verify.That(view.Steps.Skip(before).Select(x => x.Kind).ToList() is ["Reteach", .., "Question"] && view.Steps[before].Text != view.Steps[0].Text, $"then another, simpler explanation and a new question ({string.Join(",", view.Steps.Skip(before).Select(x => x.Kind))})");
            Verify.That(model.Sent.Any(x => x.Text.Contains("Use simpler language than before")), "the request asks for simpler language");
            view = await Turn("Answer", "It becomes larger");
            Verify.That(view.Steps[^1].Feedback is { Result: "Correct" }, "a right answer is recognized");
            view = await Turn("Ask", "What is the unit of force?");
            Verify.That(view.Steps[^1].Kind == "TutorAnswer", $"the student's own question is answered ({view.Steps[^1].Kind})");
            Verify.That(await Learn(tutoring, s => s.TutorSessionsAsync(who, default)) is [{ Answers: 2, Correct: 1 }] && !Leaks(model) && model.Lessons.All(x => x.Purpose == "Tutor"), "the progress is stored, and nothing but the session's own text was sent");
            Verify.That(charges.All.Count == 2, $"charged: the first explanation and the student's question ({charges.All.Count})");
        }

        await GuidedAsync(who, node);
        Verify.Section("Student lessons with a hosted model: limits, privacy, failures and an approved textbook");
        // ---- Limits, privacy and failures -------------------------------------------------------------------------------------------
        async Task<(string Status, Model Model, int Charged)> Try(Model with, string topic, bool allowed = true, IAiQuotaPolicy? quota = null)
        {
            var counted = new Charges();
            await using var own = Build(with, counted, allowed, quota);
            var result = await Learn(own, s => s.StartLessonAsync(who, node, topic, "Smart", "en", "standard", default));
            return (result.Status, with, counted.All.Count);
        }
        var closed = await Try(new Model(), "limits one", quota: new ClosedQuota());
        Verify.That(closed is { Status: "QuotaClosed", Charged: 0 } && closed.Model.Sent.Count == 0, $"a used-up allowance sends nothing ({closed.Status})");
        var refused = await Try(new Model(), "limits two", allowed: false);
        Verify.That(refused.Status is AnswerProblem.ExternalNotAllowed && refused.Model.Sent.Count == 0, $"without access there is a clear reason and no local model instead ({refused.Status})");
        var personal = await Try(new Model(), "force for sara.test@example.com");
        Verify.That(personal is { Status: AnswerProblem.PersonalDetails, Charged: 0 } && personal.Model.Sent.Count == 0, $"personal details are never sent ({personal.Status})");
        var unclear = await Try(new Model(), "banana recipe");
        Verify.That(unclear is { Status: Orbit.Web.Ai.StudentLearning.Validation.CurriculumGate.Unrelated, Charged: 0 }, $"a title that is no school topic is refused ({unclear.Status})");
        Verify.That((await Try(new Model(), "????")).Status == "Invalid", "a title without letters is refused before anything is saved");
        foreach (var (kind, status) in new[] { (AiErrorKind.Timeout, "Timeout"), (AiErrorKind.RateLimited, AnswerProblem.ProviderBusy), (AiErrorKind.Unauthorized, AnswerProblem.ProviderKey), (AiErrorKind.Unavailable, "ProviderUnavailable") })
        {
            var failed = await Try(new Model(fails: kind), "failure " + kind);
            Verify.That(failed.Status == status && failed.Charged == 0 && failed.Model.Sent.Count == 1, $"{kind}: a clear reason, one request, no other model and no charge ({failed.Status}, {failed.Model.Sent.Count})");
        }
        var unread = await Try(new Model(reviewFails: true), "force unread review");
        Verify.That(unread is { Status: StudentGeneralWriter.NotVerified, Charged: 0 }, $"a text that nobody could review is not shown ({unread.Status})");
        var wrong = await Try(new Model(alwaysWrong: true), "force always wrong");
        Verify.That(wrong is { Status: StudentGeneralWriter.NotVerified, Charged: 0 }, $"a text that stays wrong after its correction is not shown ({wrong.Status})");

        // ---- With a textbook that may be sent ---------------------------------------------------------------------------------------
        var subject = await Run(world.Services, async s => (await s.GetRequiredService<OrbitIdentityContext>().Set<AiKnowledgeSource>().AsNoTracking().SingleAsync(x => x.Id == restricted)).CurriculumNodeId!.Value);
        await UploadAsync(world, world.Services, subject, "ar", DemoText(), "Owned");
        var grounded = new Model();
        await using var approved = Build(grounded, new Charges());
        await Learn(approved, s => s.StartLessonAsync(who, node, "القانون الثاني لنيوتن", "Smart", "ar", "standard", default));
        Verify.That(grounded.Lessons.First().Text.Contains("<source id") && grounded.Lessons.First().Text.Contains("عند ثبات الكتلة") && !grounded.Sent.Any(x => x.Text.Contains(RestrictedWords)), "an approved textbook is used first, and the restricted one of the same subject is still not sent");
        Verify.That(PracticeKeyVerifier.Agrees(new(1, "SHORT", "", [], "النيوتن", "", ""), "نيوتن.") && !PracticeKeyVerifier.Agrees(new(1, "SHORT", "", [], "N", "", ""), "J") && !PracticeKeyVerifier.Agrees(new(1, "MC", "", ["a", "b", "c"], "2", "", ""), "3"), "a second solution confirms only the same answer");
        LearningQuestion Unit(string prompt, string key) => new(1, "SHORT", prompt, [], key, "", "");
        Verify.That(PracticeKeyVerifier.Agrees(Unit("ما رمز وحدة قياس القوة في النظام الدولي؟", "N"), "نيوتن") && !PracticeKeyVerifier.Agrees(Unit("ما رمز وحدة قياس القوة في النظام الدولي؟", "N"), "جول") &&
            !PracticeKeyVerifier.Agrees(Unit("Who found the second law?", "N"), "نيوتن"), "for a question about a unit its name and its symbol are one answer, and another unit is not");
        var unit = Unit("وحدة قياس القوة المحصلة في النظام الدولي", "N");
        Verify.That(PracticeKeyVerifier.IsSameUnit(unit, "نيوتن") && !PracticeKeyVerifier.IsSameUnit(unit, "كيلوغرام") && PracticeKeyVerifier.WithoutFalseMistake(unit with { Misconception = "يظن بعض الطلبة أن الوحدة هي نيوتن فقط" }).Misconception == "" &&
            PracticeKeyVerifier.WithoutFalseMistake(unit with { Misconception = "يظن بعض الطلبة أن الرمز هو J" }).Misconception.Length > 0, "a typed unit name is graded like its symbol, and the right unit is never shown as a common mistake");
    }

    /// <summary>"Learn with me" as the student page uses it: one idea at a time, choices first, prior knowledge, and the summary at the end. Then the small rules around it.</summary>
    private static async Task GuidedAsync(AiPrincipal who, Guid node)
    {
        Verify.Section("Learn with me: prior knowledge, one idea at a time, choices, practice feedback");
        var model = new Model();
        await using var services = Build(model, new Charges());
        var refused = await Learn(services, s => s.CreateAsync(who, node, Topic + " guided", "Smart", "en", default, "Expert"));
        Verify.That(refused.Status == "Invalid", $"an unknown prior knowledge is refused ({refused.Status})");
        var made = await Learn(services, s => s.CreateAsync(who, node, Topic + " guided", "Smart", "en", default, PriorKnowledge.First, tutorAgreed: true));
        if (made.SessionId is not { } id) { Verify.That(false, $"the session is made ({made.Status})"); return; }
        var (status, opened) = await Learn(services, s => s.OpenTutorAsync(who, id, null, false, default));
        Verify.That(status == "Ok" && opened is { Upcoming: ["Mass and acceleration"], Concepts: [{ Name: "Force and acceleration" }] }, $"the lesson opens with its first idea and names the next ({status})");
        if (opened is not { } view) return;
        Verify.That(model.Lessons.First().Text.Contains("for the first time") && model.Lessons.First().Text.Contains("full scientific depth"), "the request holds the prior knowledge and keeps the depth of the grade");
        var first = view.Steps[^1].Question!;
        Verify.That(first is { Open: true, Options.Count: 3 } && !JsonSerializer.Serialize(view).Contains("The net force causes"), "the first question has three choices, and the page does not receive the reason with it");
        async Task Turn(string action, string? said = null)
        {
            var (result, next) = await Learn(services, s => s.TutorTurnAsync(who, id, new(Guid.NewGuid(), view.Version, action, said, view.Steps.LastOrDefault(x => x.Question?.Open == true)?.Question!.Id), default));
            Verify.That(result == "Ok", $"turn {action} ({result})");
            view = next ?? view;
        }
        await Turn("Answer", first.Options!.Single(x => x.StartsWith("It gets smaller")));
        Verify.That(view is { Next: "Reteach" } && view.Steps[^1].Feedback is { Result: "Incorrect" }, $"a wrong choice is followed by a new explanation ({view.Next})");
        await Turn("Continue");
        Verify.That(view.Steps[^1].Question is { Open: true, Options: null or { Count: 0 } }, "the new question is answered in the student's own words");
        await Turn("Answer", "It becomes larger because the force is larger");
        for (var i = 0; i < 4 && view.Next is not (null or "Idea"); i++)
        {
            await Turn("Continue");
            if (view.Next is null) await Turn("Answer", "It becomes larger because the force is larger");
        }
        Verify.That(view.Next == "Idea", $"after right answers the next idea follows ({view.Next})");
        await Turn("Continue");
        Verify.That(view.Concepts.Count == 2 && view.Steps[^1].Question is { Options.Count: 3 }, "the second idea has its own explanation and choices");
        Verify.That(model.Sent.Any(x => x.Text.Contains("already learned: \"Force and acceleration\"")), "the request for it says what the student already learned");
        var requests = model.Sent.Count;
        await Turn("Answer", view.Steps[^1].Question!.Options!.Single(x => x.StartsWith("The full cart")));
        Verify.That(view.Steps[^1].Feedback is { Result: "Correct" } right && right.Explanation.Contains("resists a change") && model.Sent.Count == requests, "a right choice is graded without a request, with its reason");
        for (var i = 0; i < 4 && !view.Steps.Any(x => x.Kind == "Summary"); i++) { await Turn("Continue"); if (view.Next is null && view.Steps[^1].Question is { Open: true }) await Turn("Answer", "The full cart, because its mass is larger"); }
        Verify.That(view.Steps[^1] is { Kind: "Summary" } end && end.Text.Contains("Force and acceleration") && end.Text.Contains("Mass and acceleration"), "it ends with a short summary of both ideas");
        Verify.That((await Learn(services, s => s.TutorAsync(who, id, default))).View?.Steps.Count == view.Steps.Count, "the whole session is there when the student returns");
        var practice = await Learn(services, s => s.PracticeAsync(who, id, default));
        Verify.That(practice.Status == "Ok", $"the final practice opens from interactive learning ({practice.Status})");

        StudentCurriculumChoice Choice(string grade, string subject, string name, bool ready = true) =>
            new(Guid.NewGuid(), Guid.NewGuid(), grade, subject, "", "", "", "", "", "", ready, name, name, IsSubject: name.Length == 0);
        var (whole, third, other, closed) = (Choice("9", "Physics", ""), Choice("9", "Physics", "Newton's third law"), Choice("10", "Physics", "Waves"), Choice("9", "Maths", "", false));
        StudentCurriculumChoice[] all = [whole, third, other, closed];
        Verify.That(StudentCurriculumChoices.Resolve(all, "9", "Physics", "Newton's third law") == third && StudentCurriculumChoices.Resolve(all, "9", "Physics", "Density of liquids") == whole, "the place in the curriculum is found from the title, otherwise it is the subject");
        Verify.That(StudentCurriculumChoices.Resolve(all, "9", "Maths", "Fractions") is null && StudentCurriculumChoices.Resolve(all, "11", "Physics", "Waves") is null, "a grade and subject without a lesson cannot be used");

        string[] fitting = ["وحدة القوة هي kg·m/s².", "تقاس القوة بوحدة kg·m/s².", "Force is measured in kg·m/s².", "The unit of force is kg * m/s^2.", "وحدة القوة هي N."], bad = ["وحدة القوة هي kg.", "The unit of force is kg.", "Force is measured in kg.", "تقاس الكتلة بوحدة N."];
        Verify.That(fitting.All(x => EducationalContentCheck.UnitProblem(x) is null) && bad.All(x => EducationalContentCheck.UnitProblem(x) is not null), "the newton in base units is a right unit of force, a kilogram alone is not: " +
            string.Join(" / ", fitting.Where(x => EducationalContentCheck.UnitProblem(x) is not null).Concat(bad.Where(x => EducationalContentCheck.UnitProblem(x) is null))));

        var read = new LearningState { Explanation = "The acceleration grows when the net force grows. Mass is measured in kilograms." };
        LearningQuestion Asked(string prompt, string answer) => new(1, "SHORT", prompt, [], answer, "", "");
        Verify.That(PracticeReview.Why(read, Asked("What happens to the acceleration when the net force becomes larger?", "grows")) == "The acceleration grows when the net force grows." &&
            PracticeReview.Why(read, Asked("Who wrote the Principia?", "Newton")) is null, "a reason is a sentence of the lesson, or nothing");
        string Shown(string text) { using var writer = new StringWriter(); Orbit.Web.Models.LessonText.Render(text, []).WriteTo(writer, System.Text.Encodings.Web.HtmlEncoder.Default); return writer.ToString(); }
        Verify.That(Shown("القانون F = m × a والتسارع 4 m/s^2").Contains("dir=\"ltr\"") && Shown("4 m/s^2").Contains("<sup>2</sup>") && !Shown("<script>").Contains("<script>"), "formulas and units keep their direction in Arabic text, and lesson text stays encoded");
    }

    /// <summary>The real hosted model (about 30 requests, or about 10 with --guided for "Learn with me" alone). args: --student-live FILE. The key comes from the environment and is never written.</summary>
    public static async Task<int> LiveAsync(TestWorld world, string file)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ORBIT_NVIDIA_API_KEY"))) { Console.WriteLine("No key is set. Nothing was sent."); return 2; }
        await world.ResetAiTablesAsync();
        var (node, _, restricted) = await SeedAsync(world);
        var configuration = new ConfigurationBuilder().AddJsonFile(Path.Combine(HostedLessonEvaluation.Repository(), "Orbit.Web", "appsettings.Development.json")).Build();
        // ORBIT's own settings for the providers and Ollama, so this is the routing of port 5153.
        var settings = configuration.GetSection("Orbit:Ai").AsEnumerable().Where(x => x.Value is not null && (x.Key.Contains(":Providers:") || x.Key.Contains(":Ollama:"))).ToDictionary(x => x.Key, x => x.Value);
        settings["ORBIT_NVIDIA_API_KEY"] = Environment.GetEnvironmentVariable("ORBIT_NVIDIA_API_KEY");
        var (charges, model) = (new Charges(), (Model?)null);
        await using var services = TestWorld.BuildServices(true, settings, s =>
        {
            Replace<IAiQuotaPolicy>(s, new VerificationQuotaPolicy()); Replace<IAiUsageConfirmation>(s, charges);
            var original = s.Last(x => x.ServiceType == typeof(IChatModelProvider) && !x.IsKeyedService);
            s.Remove(original);
            s.AddSingleton<IChatModelProvider>(p => model = new Model((IChatModelProvider)original.ImplementationFactory!(p)));
        });
        var who = world.Independent;
        var report = new StringBuilder();
        void Say(string line) { Console.WriteLine(line.Split('\n')[0]); report.AppendLine(line); }
        try
        {
            if (Environment.GetCommandLineArgs().Contains("--guided"))
            {
                var opened = await Learn(services, s => s.StartTutorAsync(who, new(node, "القانون الثاني لنيوتن", null, "ar", true, PriorKnowledge.First), default));
                Say($"GUIDED {opened.Status}");
                if (opened is not { SessionId: { } session, View: { } now }) return 0;
                foreach (var action in new[] { "Wrong", "Continue", "Right", "Continue", "Continue" })
                {
                    var open = now.Steps.LastOrDefault(x => x.Question?.Open == true)?.Question;
                    if (action != "Continue" && open is null) { Say("no open question"); continue; }
                    var key = (await Learn(services, s => s.GetAsync(who, session, default)))!.State.Tutor!.Questions.LastOrDefault(x => x.Id == open?.Id)?.Expected;
                    var said = action switch { "Right" => key, "Wrong" => open!.Options?.FirstOrDefault(x => x != key) ?? "لا يتغير شيء", _ => null };
                    var (status, next) = await Learn(services, s => s.TutorTurnAsync(who, session, new(Guid.NewGuid(), now.Version, said is null ? "Continue" : "Answer", said, open?.Id), default));
                    Say($"TURN {action} {status} next={next?.Next}");
                    now = next ?? now;
                }
                Say("PLAN " + string.Join(" | ", now.Concepts.Select(x => x.Name).Concat((now.Upcoming ?? []).Select(x => "(" + x + ")"))));
                Say(string.Join("\n", now.Steps.Select(x => $"{x.Number} {x.Kind} {x.Feedback?.Result}: {x.Text} {x.Question?.Prompt} [{string.Join(" / ", x.Question?.Options ?? [])}] {x.Feedback?.Explanation}")));
                return 0;
            }
            var lesson = await Learn(services, s => s.StartLessonAsync(who, node, "القانون الثاني لنيوتن", "Smart", "ar", "standard", default));
            Say($"GENERAL LESSON {lesson.Status}");
            if (lesson.SessionId is { } id && await Learn(services, s => s.GetAsync(who, id, default)) is { State.Lesson: { } written } page)
            {
                Say($"general={page.State.General} kind={written.Kind} citations={written.Citations.Count}\n{PersonalLessonBuilder.PlainText(written)}");
                var practice = await Learn(services, s => s.PracticeAsync(who, id, default));
                Say($"PRACTICE {practice.Status}\n" + JsonSerializer.Serialize((await Learn(services, s => s.GetAsync(who, id, default)))!.State.Questions, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            }
            var tutor = await Learn(services, s => s.StartTutorAsync(who, new(node, "القانون الثاني لنيوتن", "لا أفهم لماذا تتسارع العربة الثقيلة أقل", "ar", true), default));
            Say($"TUTOR {tutor.Status}");
            if (tutor is { SessionId: { } room, View: { } view })
            {
                foreach (var (action, said) in new[] { ("Answer", "الجسم الأثقل يتسارع أكثر"), ("Continue", null), ("Ask", "ما وحدة القوة؟") })
                {
                    var (status, next) = await Learn(services, s => s.TutorTurnAsync(who, room, new(Guid.NewGuid(), view.Version, action, said, view.Steps.LastOrDefault(x => x.Question?.Open == true)?.Question!.Id), default));
                    Say($"TURN {action} {status}");
                    view = next ?? view;
                }
                Say(string.Join("\n", view.Steps.Select(x => $"{x.Number} {x.Kind} {x.Feedback?.Result}: {x.Text}")));
            }
            Say($"BEFORE THE APPROVED TEXT: requests={model!.Sent.Count} with a passage={model.Sent.Count(x => x.Text.Contains("<source id"))}");
            var subject = await Run(services, async s => (await s.GetRequiredService<OrbitIdentityContext>().Set<AiKnowledgeSource>().AsNoTracking().SingleAsync(x => x.Id == restricted)).CurriculumNodeId!.Value);
            await UploadAsync(world, services, subject, "ar", DemoText(), "Owned");
            var based = await Learn(services, s => s.StartLessonAsync(who, node, "القانون الثاني لنيوتن", "QuickReview", "ar", "standard", default));
            Say($"TEXTBOOK LESSON {based.Status}");
            if (based.SessionId is { } second && await Learn(services, s => s.GetAsync(who, second, default)) is { State.Lesson: { } from } cited)
                Say($"general={cited.State.General} kind={from.Kind} citations={from.Citations.Count}\n{PersonalLessonBuilder.PlainText(from)}");
        }
        finally
        {
            Say($"restricted words sent={model!.Sent.Count(x => x.Text.Contains(RestrictedWords))} charged={charges.All.Count}");
            foreach (var x in model.Sent) report.AppendLine($"---- {x.Purpose} {x.Seconds:0.0}s\n{x.Reply}");
            var used = await Run(services, s => s.GetRequiredService<OrbitIdentityContext>().Set<AiUsageRecord>().AsNoTracking().Select(x => new { x.Task, x.Status, x.Model, x.ElapsedMilliseconds }).ToListAsync());
            foreach (var x in used) Say($"usage {x.Task} {x.Status} {x.Model} {x.ElapsedMilliseconds} ms");
            File.WriteAllText(file, report.ToString());
        }
        return 0;
    }
}
