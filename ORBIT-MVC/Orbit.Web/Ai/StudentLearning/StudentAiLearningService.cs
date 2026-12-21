using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Ai.Entitlement;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.StudentLearning;

public sealed record LearningResult(string Status, Guid? SessionId = null);
public sealed record LearningPage(AiLearningSession Session, LearningState State, bool ContentAvailable, string? LabHref);

/// <summary>
/// A persistent lesson around the shared RAG engine. The browser supplies only a topic, a curriculum node and answers;
/// this service resolves identity and source permissions again on every read and write.
/// </summary>
public sealed partial class StudentAiLearningService(OrbitIdentityContext db, AiCurriculumService curriculum,
    IKnowledgeStore sources, RagService engine, IAiQuotaPolicy quota, IAiUsageConfirmation confirmation,
    IAiUsageLog usage, ILogger<StudentAiLearningService> log)
{
    private static readonly HashSet<string> Modes = ["Smart", "FromScratch", "QuickReview", "Examples"];
    // Server-side storage only (never written into a page): Arabic is stored as itself, not as \uXXXX escapes, so a lesson and its quiz fit
    // the 64,000-character state limit (escaping made Arabic six times larger). Reading is unchanged.
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public Task<List<AiLearningSession>> HistoryAsync(AiPrincipal who, CancellationToken ct)
    {
        if (!Guid.TryParse(who.UserId, out var studentId)) return Task.FromResult(new List<AiLearningSession>());
        Guid? schoolId = Guid.TryParse(who.SchoolId, out var school) ? school : null;
        return db.Set<AiLearningSession>().AsNoTracking()
            .Where(x => x.StudentUserId == studentId && x.SchoolId == schoolId)
            .OrderByDescending(x => x.LastActivityAt).Take(30).ToListAsync(ct);
    }

    public Task<string?> SchoolGradeAsync(AiPrincipal who, CancellationToken ct) => VerifiedSchoolGradeAsync(who, ct);

    /// <summary>
    /// Marks which choices have approved sources the student may read. The question is asked once per edition, grade and
    /// subject, and the store applies the normal access rules (authorized sources only), so this never shows a lesson that
    /// retrieval would then refuse.
    /// </summary>
    public async Task<List<StudentCurriculumChoice>> WithSourceAvailabilityAsync(AiPrincipal who,
        IReadOnlyList<StudentCurriculumChoice> choices, CancellationToken ct)
    {
        var ready = new Dictionary<(Guid, string, string), bool>();
        var result = new List<StudentCurriculumChoice>();
        foreach (var choice in choices)
        {
            var key = (choice.EditionId, choice.GradeCode, choice.SubjectCode);
            if (!ready.TryGetValue(key, out var hasSources))
            {
                hasSources = await HasApprovedSourcesAsync(who, choice.EditionId, choice.GradeCode, choice.SubjectCode, ct);
                ready[key] = hasSources;
            }
            result.Add(choice with { HasApprovedSources = hasSources });
        }
        return result;
    }

    private async Task<bool> HasApprovedSourcesAsync(AiPrincipal who, Guid editionId, string gradeCode, string subjectCode, CancellationToken ct) =>
        (await sources.GetReadableSourcesAsync(new RetrievalFilter(who, subjectCode, gradeCode, null, editionId.ToString()), ct)).Count > 0;

    public async Task<LearningResult> CreateAsync(AiPrincipal who, Guid nodeId, string? topic, string? mode,
        string language, CancellationToken ct)
    {
        if (who.Role != AiRole.Student || !Guid.TryParse(who.UserId, out var studentId)) return new("Denied");
        if (!Modes.Contains(mode ?? "") || language is not ("ar" or "en")) return new("Invalid");
        var node = await db.Set<AiCurriculumNode>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == nodeId, ct);
        if (node is null || node.Kind is not ("Subject" or "Unit" or "Lesson")) return new("Invalid");
        var identity = await curriculum.ResolveIdentityAsync(nodeId, ct);
        if (identity is null) return new("Invalid");
        var chosenTopic = (topic ?? "").Trim();
        if (chosenTopic.Length == 0) chosenTopic = language == "ar" ? node.NameAr : node.NameEn;
        if (chosenTopic.Length is < 2 or > 200) return new("Invalid");
        var grade = await VerifiedSchoolGradeAsync(who, ct);
        if (grade is not null && grade != identity.Value.GradeCode) return new("GradeMismatch");
        // Check before saving anything: a session that can never be explained is worse than a clear message.
        if (!await HasApprovedSourcesAsync(who, identity.Value.EditionId, identity.Value.GradeCode, identity.Value.SubjectCode, ct))
            return new("SourcesUnavailable");
        var now = DateTimeOffset.UtcNow;
        Guid? studentSchool = Guid.TryParse(who.SchoolId, out var schoolOfStudent) ? schoolOfStudent : null;
        // A double click, a retry after an error or the browser's back button must not pile up identical empty sessions:
        // an unfinished session for the same lesson, topic and mode from the last 15 minutes is reused.
        var existing = await db.Set<AiLearningSession>().AsNoTracking()
            .Where(x => x.StudentUserId == studentId && x.SchoolId == studentSchool && x.CurriculumNodeId == nodeId &&
                        x.Topic == chosenTopic && x.Mode == mode && x.Stage == "Discover" &&
                        x.LastActivityAt > now.AddMinutes(-15))
            .OrderByDescending(x => x.CreatedAt).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        if (existing is not null) return new("Ok", existing);
        if (await db.Set<AiLearningSession>().CountAsync(x => x.StudentUserId == studentId, ct) >= 100)
            return new("Limit");
        var session = new AiLearningSession
        {
            Id = Guid.NewGuid(), StudentUserId = studentId, SchoolId = Guid.TryParse(who.SchoolId, out var school) ? school : null,
            CurriculumEditionId = identity.Value.EditionId, CurriculumNodeId = nodeId,
            GradeCode = identity.Value.GradeCode, SubjectCode = identity.Value.SubjectCode,
            Topic = chosenTopic, Mode = mode!, Language = language, Stage = "Discover",
            StateJson = "{}", CreatedAt = now, LastActivityAt = now
        };
        db.Add(session);
        await db.SaveChangesAsync(ct);
        return new("Ok", session.Id);
    }

    /// <summary>
    /// The student's one click: create the session (after the checks in CreateAsync) and generate the first explanation.
    /// When the explanation fails, the session is kept at Discover and its id is still returned together with the reason,
    /// so the session page can show the error and offer a retry instead of losing the student's choice.
    /// </summary>
    public async Task<LearningResult> StartAsync(AiPrincipal who, Guid nodeId, string? topic, string? mode,
        string language, CancellationToken ct)
    {
        var created = await CreateAsync(who, nodeId, topic, mode, language, ct);
        if (created.Status != "Ok" || created.SessionId is not { } id) return created;
        var explained = await ExplainAsync(who, id, ct);
        return new(explained.Status, id);
    }

    public async Task<LearningPage?> GetAsync(AiPrincipal who, Guid id, CancellationToken ct)
    {
        if (who.Role != AiRole.Student || !Guid.TryParse(who.UserId, out var studentId)) return null;
        var session = await db.Set<AiLearningSession>().SingleOrDefaultAsync(x => x.Id == id && x.StudentUserId == studentId, ct);
        if (session is null || session.SchoolId?.ToString() != who.SchoolId) return null;
        var identity = await curriculum.ResolveIdentityAsync(session.CurriculumNodeId, ct);
        if (identity is null || identity.Value.EditionId != session.CurriculumEditionId ||
            identity.Value.GradeCode != session.GradeCode || identity.Value.SubjectCode != session.SubjectCode) return null;
        var grade = await VerifiedSchoolGradeAsync(who, ct);
        if (grade is not null && grade != session.GradeCode) return null;
        var state = JsonSerializer.Deserialize<LearningState>(session.StateJson, JsonOptions) ?? new LearningState();
        var available = await SourcesReadableAsync(who, session, state, ct);
        return new LearningPage(session, state, available, LabFor(session.Topic));
    }

    public async Task<LearningResult> ExplainAsync(AiPrincipal who, Guid id, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return new("NotFound");
        if (!page.ContentAvailable) return new("SourcesChanged");
        if (page.Session.Stage != "Discover") return new("Invalid");
        // The shape of the lesson. The topic is sent separately for retrieval (RetrievalQuery), so these instructions never
        // change which source passages are found, and the engine's grounding rules still apply to every sentence.
        var opening = page.Session.Mode switch
        {
            "FromScratch" => "Explain the basic ideas from the very beginning, assuming no prior knowledge.",
            "QuickReview" => "Give a brief review for a student who has already met the topic.",
            "Examples" => "Teach mainly through worked examples and everyday applications from the sources.",
            _ => "Help the student understand the topic."
        };
        var prompt = opening +
            " Use these short parts, each starting on a new line with its number: " +
            "1. The main idea in simple words. " +
            "2. The key definitions or formulas, with their units. " +
            "3. A worked example, step by step (Step 1, Step 2, ...), using only numbers and facts from the sources. " +
            "4. One common mistake to avoid. " +
            "Write plain text without markdown symbols and do not repeat the topic as a title. Topic: " + page.Session.Topic;
        var (status, answer) = await AskAsync(who, page.Session, EducationalTask.Explain, prompt, ct);
        if (answer is null) return new(status);
        var explanation = RemoveTopicEcho(answer.Text, page.Session.Topic);
        page.State.Explanation = explanation[..Math.Min(explanation.Length, 6000)];
        page.State.ExplanationCitations = LearningPracticeParser.Citations(answer);
        AddSources(page.State, answer);
        page.Session.Stage = "Learn";
        return await SaveAsync(page, ct);
    }

    /// <summary>
    /// On demand, from the Learn stage: one solved example from the approved sources, written step by step. The search words
    /// "example / given / required / solution" steer retrieval to the book's worked examples (in the language of the lesson),
    /// while the usual rules still apply: only approved sources, citations, and the grounding check on every sentence.
    /// </summary>
    public async Task<LearningResult> ExampleAsync(AiPrincipal who, Guid id, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return new("NotFound");
        if (!page.ContentAvailable) return new("SourcesChanged");
        if (page.Session.Stage != "Learn" || page.State.Explanation is null || page.State.WorkedExample is not null) return new("Invalid");
        var arabic = page.Session.Language == "ar";
        var labels = arabic ? "المعطيات، المطلوب، الحل (الخطوة 1، الخطوة 2، ...)، الجواب" : "Given, Required, Solution (Step 1, Step 2, ...), Answer";
        var prompt = "Show ONE solved example about this topic, taken from the sources, step by step. Use these labelled parts, each on its own line: " +
            labels + ". Use only the numbers, formulas and units that appear in the sources, and do not invent a new problem. " +
            "Write plain text without markdown symbols. Topic: " + page.Session.Topic;
        var searchWords = arabic ? " مثال المعطيات المطلوب الحل" : " example given required solution";
        var (status, answer) = await AskAsync(who, page.Session, EducationalTask.AnswerQuestion, prompt, ct,
            retrievalQuery: page.Session.Topic + searchWords);
        if (answer is null) return new(status == "NoRelevantSources" ? "NoExample" : status);
        page.State.WorkedExample = answer.Text[..Math.Min(answer.Text.Length, 3000)];
        page.State.WorkedExampleCitations = LearningPracticeParser.Citations(answer);
        AddSources(page.State, answer);
        return await SaveAsync(page, ct);
    }

    public async Task<LearningResult> FollowUpAsync(AiPrincipal who, Guid id, string? question, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return new("NotFound");
        if (!page.ContentAvailable) return new("SourcesChanged");
        var text = (question ?? "").Trim();
        if (page.Session.Stage != "Learn" || text.Length is < 2 or > 500 || page.State.Turns.Count >= 8) return new("Invalid");
        var (status, answer) = await AskAsync(who, page.Session, EducationalTask.AnswerQuestion,
            page.Session.Topic + ". Follow-up: " + text, ct,
            page.State.Turns.TakeLast(3).SelectMany(turn => new[]
            {
                new ChatMessage(ChatRole.User, turn.Question), new ChatMessage(ChatRole.Assistant, turn.Answer)
            }).ToList());
        if (answer is null) return new(status);
        page.State.Turns.Add(new LearningTurn(text, answer.Text[..Math.Min(answer.Text.Length, 3000)],
            LearningPracticeParser.Citations(answer)));
        AddSources(page.State, answer);
        return await SaveAsync(page, ct);
    }

    public async Task<LearningResult> PracticeAsync(AiPrincipal who, Guid id, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return new("NotFound");
        if (!page.ContentAvailable) return new("SourcesChanged");
        if (page.Session.Stage != "Learn" || page.State.Explanation is null) return new("Invalid");
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var request = PracticeRequest(page.Session.Topic, page.Session.Language);
            if (attempt == 2)
                request += page.Session.Language == "ar"
                    ? "\nتحقق من أن سطر MC يحتوي على سؤال وثلاثة خيارات ثم رقم الخيار الصحيح (1 أو 2 أو 3) قبل التلميح. غيّر الأسئلة إذا لم تكن الإجابة مؤكدة من المصدر."
                    : "\nEnsure the MC line has a question, three choices, then the correct choice number (1, 2 or 3) before the hint. Use different questions if the source cannot verify the key.";
            // Not charged per attempt: an answer whose questions cannot be read or whose keys are not confirmed is never billed.
            var (status, answer) = await AskAsync(who, page.Session, EducationalTask.PracticeQuestions, request, ct, confirm: false);
            if (answer is null) return new(status);
            var questions = LearningPracticeParser.Parse(answer.Text, 2);
            if (questions.Count != 2)
            {
                log.LogInformation("Student practice format rejected on attempt {Attempt}", attempt);
                continue;
            }
            if (questions.Any(q => PracticeKeyVerifier.VerifyCalculation(q) is false))
            {
                log.LogInformation("Student practice calculation key rejected on attempt {Attempt}", attempt);
                continue;
            }
            var independent = questions.Where(q => PracticeKeyVerifier.VerifyCalculation(q) is null).ToList();
            var keysVerified = true;
            foreach (var question in independent)
            {
                var (verificationStatus, solved) = await AskAsync(who, page.Session, EducationalTask.AnswerQuestion,
                    PracticeKeyVerifier.VerificationRequest(question, page.Session.Language), ct,
                    retrievalQuery: question.Prompt, confirm: false);   // an internal check of the key, never billed on its own
                if (solved is null || !PracticeKeyVerifier.VerifySingle(question, solved))
                {
                    log.LogInformation("Student practice key verification rejected on attempt {Attempt}: {Status}",
                        attempt, verificationStatus);
                    keysVerified = false;
                    break;
                }
            }
            if (!keysVerified) continue;
            page.State.Questions = questions.ToList();
            AddSources(page.State, answer);
            page.Session.Stage = "Practice";
            var saved = await SaveAsync(page, ct);
            // Charged once, only for the accepted and saved question set (readiness audit B2).
            if (saved.Status == "Ok") await confirmation.ConfirmSuccessfulUseAsync(who, EducationalTask.PracticeQuestions, ct);
            return saved;
        }
        return new("InvalidModelOutput");
    }

    public async Task<LearningResult> AnswerAsync(AiPrincipal who, Guid id, int number, string? answer, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return new("NotFound");
        if (!page.ContentAvailable) return new("SourcesChanged");
        if (page.Session.Stage is not ("Practice" or "Understand")) return new("Invalid");
        var question = page.State.Questions.SingleOrDefault(x => x.Number == number);
        var text = (answer ?? "").Trim();
        if (question is null || text.Length is < 1 or > 300 ||
            page.State.Attempts.Count(x => x.Number == number) >= 3 ||
            page.State.Attempts.Any(x => x.Number == number && x.Correct)) return new("Invalid");
        var correct = question.Kind == "MC"
            ? text == question.CorrectAnswer
            : ShortAnswerMatches(text, question.CorrectAnswer);
        page.State.Attempts.Add(new LearningAttempt(number, text, correct, DateTimeOffset.UtcNow));
        page.Session.AttemptCount = page.State.Attempts.Count;
        page.Session.CorrectCount = page.State.Attempts.Where(x => x.Correct).Select(x => x.Number).Distinct().Count();
        page.Session.Stage = correct ? "Practice" : "Understand";
        return await SaveAsync(page, ct);
    }

    public async Task<LearningResult> SimplerAsync(AiPrincipal who, Guid id, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return new("NotFound");
        if (!page.ContentAvailable) return new("SourcesChanged");
        if (page.Session.Stage != "Understand" || page.State.Attempts.All(x => x.Correct)) return new("Invalid");
        var (status, answer) = await AskAsync(who, page.Session, EducationalTask.Hint,
            "Give a simpler explanation or alternative example about " + page.Session.Topic +
            ". Do not solve the practice question or give its final answer.", ct, confirm: false);
        if (answer is null) return new(status);
        var current = page.State.Questions.FirstOrDefault(q => page.State.Attempts.Any(a => a.Number == q.Number && !a.Correct) &&
            page.State.Attempts.All(a => a.Number != q.Number || !a.Correct));
        var forbidden = current?.Kind == "MC" && int.TryParse(current.CorrectAnswer, out var index)
            ? current.Options.ElementAtOrDefault(index - 1) : current?.CorrectAnswer;
        if (!string.IsNullOrWhiteSpace(forbidden) && answer.Text.Contains(forbidden, StringComparison.OrdinalIgnoreCase))
            return new("AnswerRevealed");
        page.State.AlternativeExplanation = answer.Text[..Math.Min(answer.Text.Length, 1500)];
        AddSources(page.State, answer);
        var result = await SaveAsync(page, ct);
        // Charged only for a hint that did not reveal the answer and was saved.
        if (result.Status == "Ok") await confirmation.ConfirmSuccessfulUseAsync(who, EducationalTask.Hint, ct);
        return result;
    }

    public async Task<LearningResult> ExperimentAsync(AiPrincipal who, Guid id, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return new("NotFound");
        if (!page.ContentAvailable) return new("SourcesChanged");
        if (page.Session.Stage is not ("Practice" or "Understand") || page.Session.AttemptCount == 0) return new("Invalid");
        page.Session.Stage = "Experiment";
        return await SaveAsync(page, ct);
    }

    public async Task<LearningResult> CompleteAsync(AiPrincipal who, Guid id, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return new("NotFound");
        if (!page.ContentAvailable) return new("SourcesChanged");
        if (page.Session.Stage != "Experiment") return new("Invalid");
        var (status, answer) = await AskAsync(who, page.Session, EducationalTask.Summarize,
            "Summarize the key ideas for " + page.Session.Topic, ct);
        if (answer is null) return new(status);
        page.State.Summary = answer.Text[..Math.Min(answer.Text.Length, 4000)];
        page.State.SummaryCitations = LearningPracticeParser.Citations(answer);
        AddSources(page.State, answer);
        page.Session.Stage = "Master";
        page.Session.CompletedAt = DateTimeOffset.UtcNow;
        return await SaveAsync(page, ct);
    }

    /// <param name="confirm">False when the caller must still check the answer's structure: it then confirms (charges) only after that
    /// check passes, so a refused answer is never charged.</param>
    private async Task<(string Status, AiAnswer? Answer)> AskAsync(AiPrincipal who, AiLearningSession session,
        EducationalTask task, string input, CancellationToken ct, IReadOnlyList<ChatMessage>? history = null,
        string? retrievalQuery = null, int? maxTokens = null, bool confirm = true, Orbit.Ai.Retrieval.PageHint? pages = null, int? maxPassages = null)
    {
        if (!await quota.TryConsumeAsync(who, task, ct)) return ("QuotaClosed", null);
        var answer = await engine.AskAsync(new AiRequest(who, task, input,
            Subject: session.SubjectCode, GradeLevel: session.GradeCode, ResponseLanguage: session.Language,
            Count: 2, CurriculumEditionId: session.CurriculumEditionId.ToString(), History: history,
            RetrievalQuery: retrievalQuery ?? session.Topic, MaxOutputTokens: maxTokens, Pages: pages, MaxPassages: maxPassages), ct);
        try
        {
            await usage.RecordAsync(new AiUsageEntry(who.UserId, who.SchoolId, who.Role, task, answer.Status,
                answer.Model, answer.Elapsed, answer.Citations.Count, DateTimeOffset.UtcNow), ct);
        }
        catch (Exception ex) { log.LogWarning(ex, "Student AI usage could not be recorded."); }
        if (answer.Status != AnswerStatus.Grounded) return (answer.Status.ToString(), null);
        if (!answer.Citations.Any(c => c.Cited)) return ("NoSources", null);
        // Charged only now - after a real, independently-verified, cited result - never on the earlier pre-flight check.
        if (confirm) await confirmation.ConfirmSuccessfulUseAsync(who, task, ct);
        return ("Ok", answer);
    }

    private async Task<LearningResult> SaveAsync(LearningPage page, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(page.State, JsonOptions);
        if (json.Length > 64000) return new("Limit");
        page.Session.StateJson = json;
        page.Session.LastActivityAt = DateTimeOffset.UtcNow;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return new("Busy"); }
        return new("Ok", page.Session.Id);
    }

    private static void AddSources(LearningState state, AiAnswer answer)
    {
        foreach (var citation in answer.Citations.Where(x => x.Cited))
        {
            if (!state.Sources.Any(x => x.SourceId == citation.SourceId && x.Version == citation.Version))
                state.Sources.Add(new LearningSourceStamp(citation.SourceId, citation.Version));
        }
    }

    private async Task<bool> SourcesReadableAsync(AiPrincipal who, AiLearningSession session, LearningState state, CancellationToken ct)
    {
        if (state.Sources.Count == 0) return true;
        var ids = state.Sources.Select(x => x.SourceId).Distinct().ToList();
        var visible = await sources.GetReadableChunksAsync(new RetrievalFilter(who, session.SubjectCode,
            session.GradeCode, ids, session.CurriculumEditionId.ToString()), false, ct);
        return state.Sources.All(stamp => visible.Any(x => x.Source.Id == stamp.SourceId && x.Chunk.Version == stamp.Version));
    }

    private async Task<string?> VerifiedSchoolGradeAsync(AiPrincipal who, CancellationToken ct)
    {
        if (!Guid.TryParse(who.SchoolId, out var schoolId) || !Guid.TryParse(who.UserId, out var userId)) return null;
        var now = DateTime.UtcNow;
        var grades = await db.Database.SqlQuery<int>($"""
            SELECT DISTINCT CAST(grade.NumericLevel AS int) AS [Value]
            FROM dbo.Students student
            JOIN dbo.StudentEnrollments enrollment ON enrollment.StudentId = student.Id AND enrollment.SchoolId = {schoolId}
            JOIN dbo.SchoolStudents member ON member.Id = enrollment.SchoolStudentId AND member.StudentId = student.Id AND member.SchoolId = {schoolId}
                AND member.Status = 'Enrolled'
            JOIN dbo.AcademicYears year ON year.Id = enrollment.AcademicYearId AND year.SchoolId = {schoolId} AND year.Status = 'Active'
            JOIN dbo.EnrollmentPlacements placement ON placement.EnrollmentId = enrollment.Id AND placement.SchoolId = {schoolId}
                AND placement.AcademicYearId = enrollment.AcademicYearId
            JOIN dbo.Sections section ON section.Id = placement.SectionId AND section.SchoolId = {schoolId}
                AND section.AcademicYearId = enrollment.AcademicYearId AND section.Status = 'Active'
            JOIN dbo.Grades grade ON grade.Id = section.GradeId AND grade.SchoolId = {schoolId} AND grade.Status = 'Active'
            WHERE student.UserId = {userId} AND enrollment.Status = 'Enrolled' AND enrollment.EndedAt IS NULL
                AND enrollment.EnrolledAt <= {now} AND placement.EffectiveFrom <= {now}
                AND (placement.EffectiveTo IS NULL OR placement.EffectiveTo > {now}) AND grade.NumericLevel IS NOT NULL
            """).Take(2).ToListAsync(ct);
        return grades.Count switch { 0 => null, 1 => grades[0].ToString(), _ => "Ambiguous" };
    }

    /// <summary>
    /// The request for two practice questions. The engine's shared instruction describes the line format with placeholder words,
    /// and the small local model copied those words, answered in English and merged fields. A short, already filled-in example
    /// in the lesson's own language fixes that (measured with the real model). The example is about a different topic and only
    /// shows the layout; the questions still come from the retrieved sources and are validated by LearningPracticeParser.
    /// </summary>
    public static string PracticeRequest(string topic, string language) => language == "ar"
        ? "أنشئ سؤالين تدريبيين عن هذا الموضوع: " + topic + "\n\n" +
          "استخدم أسئلة مفاهيمية أو تعريفات يكون نص جوابها موجودًا في المصدر. لا تنشئ مسائل حسابية في هذه المجموعة.\n" +
          "اكتب سطرين فقط ولا شيء غيرهما، وبالعربية. السطر الأول سؤال اختيار من متعدد يبدأ بـ MC، والسطر الثاني سؤال إجابة قصيرة يبدأ بـ SHORT. افصل بين الحقول بالرمز | .\n" +
          "هذا مثال للشكل فقط، لموضوع مختلف، فلا تنسخ محتواه. اكتب أسئلتك أنت من النصوص المرفقة:\n" +
          "MC|ما وحدة قياس الكتلة في النظام الدولي؟|الكيلوغرام|المتر|الثانية|1|فكر في الوحدة التي تُقاس بها كمية المادة في الجسم|يخلط بعض الطلبة بين الكتلة والطول [S1]\n" +
          "SHORT|ما رمز وحدة قياس القوة؟|N|ابحث عن الحرف الذي يُكتب بعد قيمة القوة|يظن بعض الطلبة أن الرمز هو J [S1]\n" +
          "في سطر MC: الحقول بالترتيب هي السؤال ثم ثلاثة خيارات مختلفة ثم رقم الخيار الصحيح (1 أو 2 أو 3) ثم تلميح لا يذكر الجواب ثم فهم خاطئ شائع. " +
          "في سطر SHORT: السؤال ثم الجواب المتوقع (كلمات قليلة) ثم تلميح لا يذكر الجواب ثم فهم خاطئ شائع. في نهاية كل سطر ضع رمز المصدر مثل [S1]."
        : "Create two formative practice questions about this topic: " + topic + "\n\n" +
          "Use conceptual or definition questions whose answer text appears in the source. Do not create calculation problems in this set.\n" +
          "Write exactly two lines and nothing else. Line 1 is a multiple-choice question starting with MC; line 2 is a short-answer question starting with SHORT. Separate the fields with the | symbol.\n" +
          "This example shows the layout only, for a different topic, so do not copy its content. Write your own questions from the sources:\n" +
          "MC|What is the SI unit of mass?|kilogram|metre|second|1|Think of the unit used for the amount of matter in an object|Some students confuse mass with length [S1]\n" +
          "SHORT|What is the symbol of the unit of force?|N|Look for the letter written after a force value|Some students think the symbol is J [S1]\n" +
          "In the MC line the fields are, in order: the question, three different choices, the number of the correct choice (1, 2 or 3), a hint that does not give the answer, and a common misconception. " +
          "In the SHORT line: the question, the expected answer (a few words), a hint that does not give the answer, and a common misconception. End each line with a source marker such as [S1].";

    /// <summary>
    /// Automatic grading is intentionally conservative. Only equivalent spelling/spacing or
    /// identical numeric values are accepted; a longer sentence can negate a short key.
    /// </summary>
    public static bool ShortAnswerMatches(string given, string expected)
    {
        static string Clean(string value) => string.Join(' ', Orbit.Ai.Text.ArabicText.Normalize(value)
            .Replace('٫', '.').Trim().TrimEnd('.', '!', '؟', '?')
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var a = Clean(given);
        var e = Clean(expected);
        if (a.Length == 0 || e.Length == 0) return false;
        if (decimal.TryParse(a, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var av) &&
            decimal.TryParse(e, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var ev)) return av == ev;
        return a == e;
    }

    /// <summary>The model sometimes starts by repeating the student's own phrase as a title; that line adds nothing.</summary>
    public static string RemoveTopicEcho(string text, string topic)
    {
        var lines = text.TrimStart().Split('\n', 2);
        return lines.Length == 2 && Normalize(lines[0].Trim(' ', '.', ':', '#', '*')) == Normalize(topic.Trim(' ', '.', ':', '#', '*'))
            ? lines[1].TrimStart() : text;
    }

    private static string Normalize(string text) => string.Join(' ', text.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));

    // Existing MVC routes, never model-generated links. No suggestion is shown when the topic does not match.
    private static string? LabFor(string topic) =>
        topic.Contains("force", StringComparison.OrdinalIgnoreCase) || topic.Contains("قوى") || topic.Contains("نيوتن")
            ? "/lab/forces.html"
            : topic.Contains("motion", StringComparison.OrdinalIgnoreCase) || topic.Contains("حركة")
                ? "/car-lab/car-lab.html" : null;
}
