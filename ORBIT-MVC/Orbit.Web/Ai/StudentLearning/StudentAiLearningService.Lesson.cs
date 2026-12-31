using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.StudentLearning;

/// <summary>
/// Stage 4, the student learning workspace: the personal lesson (structured scenes, or the labelled fallback explanation), the
/// resume position, help on one scene (a simpler explanation, a question to the tutor) and deleting one's own lesson. Every operation
/// goes through <see cref="GetAsync"/> (owner, school, curriculum identity and grade) and checks that the session's sources are still
/// readable; generation uses the same engine path, quota, usage log and grounding checks as the rest of the student learning service.
/// </summary>
public sealed partial class StudentAiLearningService
{
    /// <summary>Where a saved lesson stands, for the "My lessons" list (read from the session's own state; nothing else is queried).</summary>
    public static LessonProgress? Progress(AiLearningSession session)
    {
        try
        {
            var state = System.Text.Json.JsonSerializer.Deserialize<LearningState>(session.StateJson, JsonOptions);
            if (state?.Lesson is not { } lesson) return null;
            return new LessonProgress(lesson.Kind, lesson.Language, Math.Clamp(state.SceneIndex, 0, Math.Max(0, lesson.Scenes.Count - 1)) + 1, lesson.Scenes.Count, state.General);
        }
        catch (System.Text.Json.JsonException) { return null; }
    }

    /// <summary>Where interactive learning of a session stands, or null when it was never started there.</summary>
    public static TutorOverview? Tutoring(AiLearningSession session)
    {
        try { return Tutoring(System.Text.Json.JsonSerializer.Deserialize<LearningState>(session.StateJson, JsonOptions) ?? new()); }
        catch (System.Text.Json.JsonException) { return null; }
    }

    // A session that was made for interactive learning opens there, also when its first step has not been written yet.
    public static TutorOverview? Tutoring(LearningState state) => state.Tutor is { } tutor
        ? new(tutor.Concepts.Count, tutor.Concepts.Count + (tutor.Upcoming?.Count ?? 0), tutor.Completed)
        : state is { TutorAgreed: true, Lesson: null, Explanation: null } ? new(0, 0, false) : null;

    private const int LessonTokens = 1800, HostedLessonTokens = 3200, HelpTokens = 500, MaxSceneQuestions = 12, MaxSceneHelp = 24;

    /// <summary>The workspace's one click: create the session and generate the personal lesson (structured, or the fallback).</summary>
    public async Task<LearningResult> StartLessonAsync(AiPrincipal who, Guid nodeId, string? topic, string? mode, string language,
        string? length, CancellationToken ct, string? prior = null)
    {
        length ??= PersonalLessonBuilder.LengthFor(mode ?? "");
        if (!PersonalLessonBuilder.Lengths.Contains(length)) return new("Invalid");
        var created = await CreateAsync(who, nodeId, topic, mode, language, ct, prior);
        if (created.Status != "Ok" || created.SessionId is not { } id) return created;
        var lesson = await GenerateLessonAsync(who, id, length, ct);
        return new(lesson.Status, id);
    }

    /// <summary>
    /// Writes the structured lesson. Allowed for a new session (Discover) and to replace a fallback explanation with a full lesson.
    /// When the structured answer is refused by the engine or is not a complete lesson, a new session falls back to the existing
    /// verified explanation (one scene, labelled as such); a session that already has the fallback simply keeps it.
    /// The structured attempt is charged only when it becomes the lesson.
    /// </summary>
    public async Task<LearningResult> GenerateLessonAsync(AiPrincipal who, Guid id, string? length, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return new("NotFound");
        if (!page.ContentAvailable) return new("SourcesChanged");
        length ??= PersonalLessonBuilder.LengthFor(page.Session.Mode);
        if (!PersonalLessonBuilder.Lengths.Contains(length)) return new("Invalid");
        var retry = page.Session.Stage == "Learn" && page.State.Lesson is { IsStructured: false };
        if (page.Session.Stage != "Discover" && !retry) return new("Invalid");
        var (status, answer) = await AskAsync(who, page, EducationalTask.Explain,
            withoutTextbook => PersonalLessonBuilder.Request(page.Session.Topic, page.Session.Mode, length, withoutTextbook, page.State.Prior), ct, maxTokens: general.Hosted(EducationalTask.Explain) ? HostedLessonTokens : LessonTokens, confirm: false);
        var lesson = answer is null ? null : PersonalLessonBuilder.Build(answer.Text, page.Session.Topic, page.Session.SubjectCode,
            page.Session.GradeCode, page.Session.Language, length, LearningPracticeParser.Citations(answer), DateTimeOffset.UtcNow);
        if (lesson is not null && answer is not null)
        {
            page.State.Lesson = lesson;
            page.State.SceneIndex = 0;
            page.State.SceneHelp.Clear();
            page.State.Explanation = PersonalLessonBuilder.PlainText(lesson);
            page.State.ExplanationCitations = lesson.Citations;
            AddSources(page.State, answer);
            page.Session.Stage = "Learn";
            // Charged once, after the structured lesson was accepted and saved.
            var saved = await SaveAndChargeAsync(who, page, EducationalTask.Explain, ct);
            if (saved.Status != "Ok") return saved;
            return new("LessonReady", id);
        }
        log.LogInformation("Structured personal lesson not produced ({Status}); {Next}", answer is null ? status : "IncompleteLesson",
            retry ? "keeping the fallback" : "using the fallback explanation");
        if (retry) return new(answer is null ? status : "LessonIncomplete", id);
        // Asking once more does not help when the request may not be sent or the provider did not answer; the student gets that reason.
        if (answer is null && general.Hosted(EducationalTask.Explain) && status is not ("NoRelevantSources" or "NoSources" or General.StudentGeneralWriter.NotVerified)) return new(status, id);
        // The fallback: the existing single explanation (its own request, checks and charge), shown as one labelled scene.
        var explained = await ExplainAsync(who, id, ct);
        if (explained.Status != "Ok") return explained;
        // The explanation is saved and charged. Its last step needs no model and is always finished: otherwise the session would have an explanation
        // without a lesson, and a job that runs again could not continue it.
        var after = await GetAsync(who, id, CancellationToken.None);
        if (after?.State.Explanation is not { } explanation) return new("NotFound");
        after.State.Lesson = PersonalLessonBuilder.Fallback(explanation, after.Session.Topic, after.Session.SubjectCode, after.Session.GradeCode,
            after.Session.Language, after.State.ExplanationCitations, DateTimeOffset.UtcNow);
        after.State.SceneIndex = 0;
        var stored = await SaveAsync(after, CancellationToken.None);
        return stored.Status == "Ok" ? new("LessonFallback", id) : stored;
    }

    /// <summary>Remembers the open scene, so "continue" brings the student back to it.</summary>
    public async Task<LearningResult> SavePositionAsync(AiPrincipal who, Guid id, int index, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return new("NotFound");
        if (page.State.Lesson is not { } lesson || index < 0 || index >= lesson.Scenes.Count) return new("Invalid");
        if (page.State.SceneIndex == index) return new("Ok", id);
        page.State.SceneIndex = index;
        return await SaveAsync(page, ct);
    }

    /// <summary>A simpler explanation of one scene, from the same approved sources (Explain task, same grounding checks).</summary>
    public Task<LearningResult> SceneSimplerAsync(AiPrincipal who, Guid id, string sceneId, CancellationToken ct) => SceneHelpAsync(who, id, sceneId, example: false, ct);

    /// <summary>One more example for a scene, with the same checks and the same charge as a simpler explanation.</summary>
    public Task<LearningResult> SceneExampleAsync(AiPrincipal who, Guid id, string sceneId, CancellationToken ct) => SceneHelpAsync(who, id, sceneId, example: true, ct);

    /// <summary>Where the extra example of a scene is kept, next to its simpler explanation.</summary>
    public static string ExampleKey(string sceneId) => sceneId + ":example";

    private async Task<LearningResult> SceneHelpAsync(AiPrincipal who, Guid id, string sceneId, bool example, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return new("NotFound");
        if (!page.ContentAvailable) return new("SourcesChanged");
        if (page.State.Lesson?.Scenes.FirstOrDefault(s => s.Id == sceneId) is not { } scene || page.State.SceneHelp.Count >= MaxSceneHelp)
            return new("Invalid");
        var heading = PersonalLessonBuilder.Heading(scene);
        var part = PersonalLessonBuilder.WithoutMarkers(PersonalLessonBuilder.PlainText(scene));
        var (status, answer) = await AskAsync(who, page, EducationalTask.Explain,
            withoutTextbook => (example ? "Give ONE new concrete example of this part of the lesson in two to four short sentences: a real situation, or a small solved calculation with its units when this part has a formula. " +
                "Do not repeat an example that is already in the part, and do not ask a question. "
                : "Explain this part of the lesson again in simpler words, in two to four short sentences, for a student who found it hard. Keep the scientific terms and the formula. ") +
            (withoutTextbook ? "" : "Use only the sources. ") + "Do not use markdown. Part: " + heading + ": " + Trim(part, 700), ct,
            // Searched by the lesson topic (the passages the lesson was written from); the scene itself is named in the request.
            retrievalQuery: page.Session.Topic, maxTokens: HelpTokens, confirm: false);
        if (answer is null) return new(status);
        // An answer that would reveal an open practice answer is refused, and therefore not charged.
        if (RevealsOpenPracticeAnswer(page.State, answer.Text)) return new("AnswerRevealed");
        page.State.SceneHelp[example ? ExampleKey(sceneId) : sceneId] = new SceneHelp(Trim(answer.Text, 1500), LearningPracticeParser.Citations(answer), DateTimeOffset.UtcNow);
        page.State.SceneIndex = IndexOf(page.State.Lesson!, sceneId);
        AddSources(page.State, answer);
        var saved = await SaveAsync(page, ct);
        if (saved.Status == "Ok") await confirmation.ConfirmSuccessfulUseAsync(who, EducationalTask.Explain, ct);
        return saved;
    }

    /// <summary>A question about one scene, answered by the tutor from the approved sources and saved in the learning history.</summary>
    public async Task<LearningResult> SceneAskAsync(AiPrincipal who, Guid id, string sceneId, string? question, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return new("NotFound");
        if (!page.ContentAvailable) return new("SourcesChanged");
        var text = (question ?? "").Trim();
        if (page.State.Lesson?.Scenes.FirstOrDefault(s => s.Id == sceneId) is not { } scene || page.Session.Stage == "Discover" ||
            text.Length is < 2 or > 500 || page.State.Turns.Count(t => t.SceneId is not null) >= MaxSceneQuestions) return new("Invalid");
        var heading = PersonalLessonBuilder.Heading(scene);
        if (await QuestionProblemAsync(who, page, text, ct) is { } outside) return new(outside);
        var (status, answer) = await AskAsync(who, page, EducationalTask.AnswerQuestion,
            _ => page.Session.Topic + " - " + heading + ". Question: " + text, ct,
            page.State.Turns.Where(t => t.SceneId == sceneId).TakeLast(2).SelectMany(turn => new[]
            {
                new Orbit.Ai.Abstractions.ChatMessage(Orbit.Ai.Abstractions.ChatRole.User, turn.Question),
                new Orbit.Ai.Abstractions.ChatMessage(Orbit.Ai.Abstractions.ChatRole.Assistant, turn.Answer)
            }).ToList(),
            // The scene's own text (written from the sources, in the lesson's language) anchors the search on the right passages even when the
            // student uses different words; the question adds what is new.
            retrievalQuery: page.Session.Topic + " " + Trim(PersonalLessonBuilder.WithoutMarkers(PersonalLessonBuilder.PlainText(scene)), 300) + " " + text,
            confirm: false, orbitQuestion: text);
        if (answer is null) return new(status);
        // An answer that would reveal an open practice answer is refused, and therefore not charged.
        if (RevealsOpenPracticeAnswer(page.State, answer.Text)) return new("AnswerRevealed");
        page.State.Turns.Add(new LearningTurn(text, Trim(answer.Text, 3000), LearningPracticeParser.Citations(answer), sceneId));
        page.State.SceneIndex = IndexOf(page.State.Lesson!, sceneId);
        AddSources(page.State, answer);
        var saved = await SaveAsync(page, ct);
        if (saved.Status == "Ok") await confirmation.ConfirmSuccessfulUseAsync(who, EducationalTask.AnswerQuestion, ct);
        return saved;
    }

    /// <summary>
    /// Permanently deletes the student's own lesson (the page confirms first). Read directly with the owner and school check, so a
    /// lesson whose curriculum or sources changed can still be removed by its owner.
    /// </summary>
    public async Task<LearningResult> DeleteAsync(AiPrincipal who, Guid id, CancellationToken ct)
    {
        if (who.Role != AiRole.Student || !Guid.TryParse(who.UserId, out var studentId)) return new("NotFound");
        var session = await db.Set<AiLearningSession>().SingleOrDefaultAsync(x => x.Id == id && x.StudentUserId == studentId, ct);
        if (session is null || session.SchoolId?.ToString() != who.SchoolId) return new("NotFound");
        db.Remove(session);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return new("Busy"); }
        return new("Deleted");
    }

    /// <summary>The same rule as the existing "simpler" step: help must not give away the answer of a practice question still open.</summary>
    private static bool RevealsOpenPracticeAnswer(LearningState state, string text)
    {
        foreach (var question in state.Questions.Where(q => !state.Attempts.Any(a => a.Number == q.Number && a.Correct)))
        {
            var key = question.Kind == "MC" && int.TryParse(question.CorrectAnswer, out var index)
                ? question.Options.ElementAtOrDefault(index - 1) : question.CorrectAnswer;
            if (!string.IsNullOrWhiteSpace(key) && key.Length >= 3 && text.Contains(key, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static int IndexOf(PersonalLesson lesson, string sceneId) =>
        Math.Max(0, lesson.Scenes.ToList().FindIndex(s => s.Id == sceneId));

    private static string Trim(string text, int max) => text.Length <= max ? text : text[..max];
}
