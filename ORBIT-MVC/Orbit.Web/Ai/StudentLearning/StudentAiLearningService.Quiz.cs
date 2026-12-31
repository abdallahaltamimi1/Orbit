using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Materials;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.StudentLearning;

/// <summary>What the student sees before submitting: prompts and options only. Keys, explanations and evidence stay on the server.</summary>
public sealed record QuizView(string QuizId, int Number, string Language, int Requested, int Available, DateTimeOffset CreatedAt,
    IReadOnlyList<QuizViewQuestion> Questions, int Attempts, int? BestScore);
public sealed record QuizViewQuestion(string Id, string Kind, string Prompt, IReadOnlyList<string> Options);

/// <summary>The result of one submission, with the feedback that may now be shown.</summary>
public sealed record QuizResult(Guid AttemptId, string QuizId, int QuizNumber, int AttemptNumber, int Score, int Total,
    DateTimeOffset SubmittedAt, IReadOnlyList<QuizResultQuestion> Questions, bool CanRetake);
public sealed record QuizResultQuestion(string Id, string Kind, string Prompt, IReadOnlyList<string> Options, string? Given, bool Correct,
    string CorrectAnswer, string? Explanation, string? Corrected, string? Relation, LearningQuizEvidence Evidence);
public sealed record QuizAttemptSummary(Guid AttemptId, string QuizId, int QuizNumber, int AttemptNumber, int Score, int Total, DateTimeOffset SubmittedAt);

/// <summary>The per-question snapshot stored with an attempt (ai.LearningQuizAttempts.QuestionsJson).</summary>
public sealed record QuizAttemptQuestion(string Id, string Kind, string Prompt, string? Given, string CorrectAnswer, bool Correct);

/// <summary>
/// AI interactive quizzes of a personal lesson (2026-12-21). One model call writes candidate questions (multiple choice, true/false,
/// numerical); every key is then verified by the engine against the original source (RagService.CheckQuizAsync) and only confirmed
/// questions are kept: 5 by default, saved with at least 3, and the student is told how many there are. Grading happens here, on the server;
/// explanations and evidence are released only with the result. Attempts are stored in ai.LearningQuizAttempts. Nothing is charged unless a
/// quiz was saved.
/// </summary>
public sealed partial class StudentAiLearningService
{
    public const int QuizSize = 5, QuizMinimum = 3, QuizMaxAttempts = 20, QuizAnswerLength = 60;
    // S3: the quiz is written from the best three passages (prompt processing dominates generation time on CPU); the checks still see all.
    private const int QuizGenerationRounds = 2, QuizTokens = 1600, QuizPassages = 3;

    /// <summary>Generates a new quiz (replacing the current one) with the pre-chosen id (the AI job's result id: exactly once).</summary>
    public async Task<LearningResult> GenerateQuizAsync(AiPrincipal who, Guid id, Guid quizId, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page is null) return new("NotFound");
        if (!page.ContentAvailable) return new("SourcesChanged");
        if (page.State.Lesson is null && page.State.Explanation is null) return new("NoLesson");
        // The keys of a quiz are verified against the pages of a textbook, which this lesson does not have.
        if (page.State.General) return new("QuizUnconfirmed", id);
        if (page.State.Quiz?.Id == quizId.ToString("N")) return new("QuizReady", id);   // already made by an earlier run of this job
        var language = page.Session.Language;
        // S3: steer retrieval to the pages the lesson itself cited (its own evidence), not to other lessons of the book.
        var pages = LessonPages(page.State);
        var confirmed = new List<LearningQuizQuestion>();
        for (var round = 1; round <= QuizGenerationRounds && confirmed.Count < QuizSize; round++)
        {
            // Not charged here (confirm: false): only a saved quiz is charged, once, below.
            var (status, answer) = await AskAsync(who, page, EducationalTask.PracticeQuestions,
                _ => QuizRequest(page.Session.Topic, language), ct, maxTokens: QuizTokens, confirm: false, pages: pages, maxPassages: QuizPassages);
            if (answer is null) { if (round == 1) return new(status); break; }
            var candidates = QuizParser.Parse(answer.Text, language)
                .Where(c => !confirmed.Any(q => QuizParser.SameQuestion(q.Prompt, c.Prompt))).ToList();
            if (candidates.Count == 0) { log.LogInformation("Quiz round {Round}: no readable question", round); continue; }
            // S4: the solver stops once the quiz has enough verified questions; a second round is generated only when it has not.
            // The answers are checked against the same sources the questions were written from.
            var (plan, fromSchool, problem) = await SourcesOfAsync(who, page, ct);
            if (problem is not null) return new(problem, id);
            var check = CheckRequest(who, page.Session, pages);
            var checks = await engine.CheckQuizAsync(fromSchool ? plan.FromSchool(check) : check, candidates, ct, enough: QuizSize - confirmed.Count);
            var origin = plan.Any ? $" ({SchoolMaterialSources.Origin(fromSchool, language == "ar")})" : "";
            foreach (var (candidate, result) in candidates.Zip(checks))
            {
                if (!result.Confirmed || result.Evidence is not { } e || confirmed.Count >= QuizSize) continue;
                var relation = candidate.Kind == QuizKind.Numerical ? result.Reason.Replace("calculation ", "") : null;
                confirmed.Add(new LearningQuizQuestion(QuizParser.NewId(), QuizParser.KindCode(candidate.Kind), candidate.Prompt,
                    candidate.Options.ToList(), candidate.Key, result.ExplanationVerified ? candidate.Explanation : null, candidate.Corrected, relation,
                    new LearningQuizEvidence(e.SourceTitle + origin, e.Version, e.PageStart, e.PageEnd, e.Quote, e.Passage)));
            }
            log.LogInformation("Quiz round {Round}: {Candidates} candidates, {Confirmed} confirmed so far", round, candidates.Count, confirmed.Count);
        }
        if (confirmed.Count < QuizMinimum) return new("QuizUnconfirmed", id);
        var fresh = await GetAsync(who, id, ct);   // the lesson may have changed while the model was working
        if (fresh is null) return new("NotFound");
        fresh.State.QuizCount++;
        fresh.State.Quiz = new LearningQuiz(quizId.ToString("N"), fresh.State.QuizCount, language, DateTimeOffset.UtcNow, QuizSize, confirmed);
        fresh.State.QuizAttemptStartedAt = null;
        var saved = await SaveAndChargeAsync(who, fresh, EducationalTask.PracticeQuestions, ct);
        if (saved.Status != "Ok") return saved;
        return new("QuizReady", id);
    }

    /// <summary>The current quiz without keys; null when there is none (or the lesson is not the caller's).</summary>
    public async Task<QuizView?> GetQuizAsync(AiPrincipal who, Guid id, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page?.State.Quiz is not { } quiz) return null;
        var attempts = await db.Set<LearningQuizAttempt>().AsNoTracking().Where(x => x.SessionId == id && x.QuizId == quiz.Id)
            .Select(x => x.Score).ToListAsync(ct);
        return new QuizView(quiz.Id, quiz.Number, quiz.Language, quiz.Requested, quiz.Questions.Count, quiz.CreatedAt,
            quiz.Questions.Select(q => new QuizViewQuestion(q.Id, q.Kind, q.Prompt, q.Options)).ToList(),
            attempts.Count, attempts.Count == 0 ? null : attempts.Max());
    }

    /// <summary>Starts (or restarts) an attempt: records when the student began, for the attempt's timestamps.</summary>
    public async Task<LearningResult> StartQuizAttemptAsync(AiPrincipal who, Guid id, string quizId, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page?.State.Quiz is not { } quiz || quiz.Id != quizId) return new("NotFound");
        if (!page.ContentAvailable) return new("SourcesChanged");
        page.State.QuizAttemptStartedAt = DateTimeOffset.UtcNow;
        return await SaveAsync(page, ct);
    }

    /// <summary>Grades a submission on the server, stores the attempt and returns the feedback.</summary>
    public async Task<(string Status, QuizResult? Result)> SubmitQuizAsync(AiPrincipal who, Guid id, string quizId,
        IReadOnlyDictionary<string, string?> answers, CancellationToken ct)
    {
        var page = await GetAsync(who, id, ct);
        if (page?.State.Quiz is not { } quiz || quiz.Id != quizId) return ("NotFound", null);
        if (!page.ContentAvailable) return ("SourcesChanged", null);
        if (answers.Count > quiz.Questions.Count || answers.Keys.Any(k => quiz.Questions.All(q => q.Id != k)) ||
            answers.Values.Any(v => v is { Length: > QuizAnswerLength })) return ("Invalid", null);
        var previous = await db.Set<LearningQuizAttempt>().CountAsync(x => x.SessionId == id && x.QuizId == quiz.Id, ct);
        if (previous >= QuizMaxAttempts) return ("Limit", null);

        var graded = quiz.Questions.Select(q =>
        {
            var given = answers.TryGetValue(q.Id, out var value) ? value?.Trim() : null;
            return (Question: q, Given: string.IsNullOrEmpty(given) ? null : given, Correct: !string.IsNullOrEmpty(given) && IsCorrect(q, given!));
        }).ToList();
        var now = DateTimeOffset.UtcNow;
        var started = page.State.QuizAttemptStartedAt is { } s && s <= now ? s : now;
        var attempt = new LearningQuizAttempt
        {
            Id = Guid.NewGuid(), SessionId = id, StudentUserId = page.Session.StudentUserId, SchoolId = page.Session.SchoolId,
            CurriculumEditionId = page.Session.CurriculumEditionId, CurriculumNodeId = page.Session.CurriculumNodeId,
            SubjectCode = page.Session.SubjectCode, GradeCode = page.Session.GradeCode, Topic = page.Session.Topic, Language = quiz.Language,
            QuizId = quiz.Id, QuizNumber = quiz.Number, AttemptNumber = previous + 1,
            Score = graded.Count(g => g.Correct), Total = graded.Count,
            QuestionsJson = JsonSerializer.Serialize(graded.Select(g => new QuizAttemptQuestion(g.Question.Id, g.Question.Kind,
                Trim(g.Question.Prompt, 500), g.Given, CorrectAnswer(g.Question), g.Correct)), JsonOptions),
            StartedAt = started, SubmittedAt = now
        };
        db.Add(attempt);
        page.State.QuizAttemptStartedAt = null;
        page.Session.StateJson = JsonSerializer.Serialize(page.State, JsonOptions);
        page.Session.LastActivityAt = now;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return ("Busy", null); }
        catch (DbUpdateException) { return ("Busy", null); }   // the same attempt number submitted twice at once (unique index)

        return ("Ok", new QuizResult(attempt.Id, quiz.Id, quiz.Number, attempt.AttemptNumber, attempt.Score, attempt.Total, now,
            graded.Select(g => new QuizResultQuestion(g.Question.Id, g.Question.Kind, g.Question.Prompt, g.Question.Options, g.Given, g.Correct,
                CorrectAnswer(g.Question), g.Question.Explanation, g.Question.Corrected, g.Question.Relation, g.Question.Evidence)).ToList(),
            attempt.AttemptNumber < QuizMaxAttempts));
    }

    /// <summary>The student's attempts at this lesson's quizzes, newest first.</summary>
    public async Task<IReadOnlyList<QuizAttemptSummary>?> QuizHistoryAsync(AiPrincipal who, Guid id, CancellationToken ct)
    {
        if (await GetAsync(who, id, ct) is null) return null;
        return await db.Set<LearningQuizAttempt>().AsNoTracking().Where(x => x.SessionId == id)
            .OrderByDescending(x => x.SubmittedAt).Take(100)
            .Select(x => new QuizAttemptSummary(x.Id, x.QuizId, x.QuizNumber, x.AttemptNumber, x.Score, x.Total, x.SubmittedAt)).ToListAsync(ct);
    }

    private static bool IsCorrect(LearningQuizQuestion q, string given) => q.Kind switch
    {
        "mcq" => given == q.Key,
        "tf" => (given.ToLowerInvariant() is "true" or "صح" ? "true" : given.ToLowerInvariant() is "false" or "خطأ" or "خطا" ? "false" : "") == q.Key,
        "num" => Numeric.NumericAnswer.Same(given, q.Key),
        _ => false
    };

    private static string CorrectAnswer(LearningQuizQuestion q) =>
        q.Kind == "mcq" && int.TryParse(q.Key, out var n) && n >= 1 && n <= q.Options.Count ? q.Options[n - 1] : q.Key;

    /// <summary>The same retrieval scope as the lesson's own requests (subject, grade, edition, topic), for the key checks.</summary>
    private static AiRequest CheckRequest(AiPrincipal who, AiLearningSession session, Orbit.Ai.Retrieval.PageHint? pages = null) =>
        new(who, EducationalTask.AnswerQuestion, session.Topic, Subject: session.SubjectCode, GradeLevel: session.GradeCode,
            ResponseLanguage: session.Language, Count: 2, CurriculumEditionId: session.CurriculumEditionId.ToString(), RetrievalQuery: session.Topic,
            Pages: pages);

    /// <summary>The page range the lesson's own citations cover in its (single) source, as a retrieval preference; null when unknown.</summary>
    private static Orbit.Ai.Retrieval.PageHint? LessonPages(LearningState state)
    {
        var cited = state.Lesson?.Citations ?? state.ExplanationCitations;
        if (cited.Count == 0 || state.Sources.Select(s => s.SourceId).Distinct().Count() != 1) return null;
        return new Orbit.Ai.Retrieval.PageHint(state.Sources[0].SourceId, cited.Min(c => c.PageStart), cited.Max(c => c.PageEnd));
    }

    /// <summary>
    /// The quiz request. The quote is copied from the passages in THEIR language (the original book), whatever the quiz language: it is
    /// the anchor every key is checked against. The example shows the layout only.
    /// </summary>
    public static string QuizRequest(string topic, string language) => language == "ar"
        ? "أنشئ اختبارًا قصيرًا عن هذا الموضوع من المقاطع المرفقة فقط: " + topic + "\n\n" +
          "اكتب ستة أسطر فقط بالعربية: ثلاثة MC، واثنين TF أحدهما على الأقل خاطئ، وسطر NUM واحد فقط إذا كانت المقاطع تكتب العلاقة نفسها (مثل F = ma)، وإلا فسؤال MC رابع. افصل الحقول بـ | .\n" +
          "القواعد:\n" +
          "1. اختم كل سطر بـ QUOTE: [S#] ثم جملة كاملة واحدة من المقطع (ست كلمات على الأقل) منسوخة حرفيًا بلغتها مع ما بين الأقواس، دون ترجمة أو تصحيح أو دمج جملتين.\n" +
          "2. هذه الجملة تنص على الجواب مباشرة؛ لا استنتاج ولا عكس حالة مذكورة.\n" +
          "3. خيار واحد فقط صحيح؛ لا خياران بالمعنى نفسه، ولا خيار خاطئ تنص عليه المقاطع.\n" +
          "4. لا شيء من خارج المقاطع.\n" +
          "5. عبارة TF الخاطئة جملة من المقطع غُيّرت فيها كلمة أو رقم واحد فقط، ثم الجملة الصحيحة.\n" +
          "6. في NUM: اذكر \"القوة المحصلة\" مع F = ma، وكل رقم مع وحدته، والجواب رقم مع وحدته.\n" +
          "7. لا حقول إضافية.\n" +
          "الأشكال (للشكل فقط، موضوع آخر):\n" +
          "MC|ما وحدة قياس الكتلة في النظام الدولي؟|المتر|الكيلوغرام|الثانية|الأمبير|2|الكيلوغرام وحدة الكتلة الأساسية|QUOTE: [S1] جملة من المقطع\n" +
          "TF|وحدة قياس الزمن هي الثانية|true|الثانية من الوحدات الأساسية|QUOTE: [S1] جملة من المقطع\n" +
          "TF|وحدة قياس الطول هي الكيلوغرام|false|وحدة قياس الطول هي المتر|الكيلوغرام وحدة للكتلة|QUOTE: [S1] جملة من المقطع\n" +
          "NUM|تؤثر قوة محصلة مقدارها 6 N في جسم كتلته 2 kg. ما تسارعه؟|3 m/s²|التسارع يساوي القوة المحصلة مقسومة على الكتلة|QUOTE: [S1] جملة من المقطع"
        : "Create a short quiz about this topic, only from the attached passages: " + topic + "\n\n" +
          "Write exactly six lines, in English: three MC, two TF (at least one false), and one NUM only if the passages print the relation itself " +
          "(e.g. F = ma), otherwise a fourth MC. Separate fields with |.\n" +
          "Rules:\n" +
          "1. End each line with QUOTE: [S#] then ONE complete passage sentence (6+ words) copied exactly in the passage's own language, brackets included; never translate, correct or join sentences.\n" +
          "2. That sentence states the answer directly; no reasoning steps, no reversed cases.\n" +
          "3. Exactly one option is correct; no two options with the same meaning; no wrong option the passages state.\n" +
          "4. Nothing from outside the passages.\n" +
          "5. A false TF is a passage sentence with ONE word or number changed; then give the true sentence.\n" +
          "6. NUM: say \"net force\" for F = ma, give every number with its unit, answer as a number with its unit.\n" +
          "7. No extra fields.\n" +
          "Layouts (format only, another topic):\n" +
          "MC|What is the SI unit of mass?|metre|kilogram|second|ampere|2|The kilogram is the base unit of mass|QUOTE: [S1] sentence from the passage\n" +
          "TF|The SI unit of time is the second|true|The second is a base unit|QUOTE: [S1] sentence from the passage\n" +
          "TF|The SI unit of length is the kilogram|false|The SI unit of length is the metre|The kilogram measures mass|QUOTE: [S1] sentence from the passage\n" +
          "NUM|A net force of 6 N acts on a 2 kg body. What is its acceleration?|3 m/s²|Divide the net force by the mass|QUOTE: [S1] sentence from the passage";
}

/// <summary>Reads the quiz lines the model writes (see <see cref="StudentAiLearningService.QuizRequest"/>). Unreadable lines are dropped.</summary>
public static partial class QuizParser
{
    [GeneratedRegex(@"^\s*QUOTE\s*[:：]\s*(?:\[S\d+\]\s*)?", RegexOptions.IgnoreCase)] private static partial Regex QuotePrefix();
    [GeneratedRegex(@"\s*\[S\d+\]\s*")] private static partial Regex Markers();
    [GeneratedRegex(@"QUOTE\s*[:：]", RegexOptions.IgnoreCase)] private static partial Regex QuoteToken();

    public static IReadOnlyList<QuizCandidate> Parse(string text, string language)
    {
        var result = new List<QuizCandidate>();
        Dropped = 0;
        foreach (var raw in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.TrimStart('-', '*', '•', ' ');
            var fields = line.Split('|').Select(f => f.Trim()).ToList();
            // F6 (fourth layout, real gemma4:12b output): "...|explanation [S1] QUOTE: [S1] sentence" without the "|" before QUOTE. The last
            // field is split at the literal token, only when it occurs exactly once (two QUOTE: tokens are ambiguous and the line is dropped).
            if (fields.Count >= 4 && !QuotePrefix().IsMatch(fields[^1]) && QuoteToken().Matches(fields[^1]) is { Count: 1 } token)
            {
                var last = fields[^1];
                fields[^1] = last[..token[0].Index].Trim();
                fields.Add(last[token[0].Index..].Trim());
            }
            if (fields.Count < 5 || !QuotePrefix().IsMatch(fields[^1])) { if (fields.Count >= 3) Dropped++; continue; }
            var quote = QuotePrefix().Replace(fields[^1], "").Trim().Trim('"', '“', '”', '«', '»');
            string Clean(string f) => Markers().Replace(f, " ").Trim();
            var kind = fields[0].ToUpperInvariant();
            QuizCandidate? candidate = kind switch
            {
                "MC" when fields.Count is 8 or 9 => new QuizCandidate(NewId(), QuizKind.MultipleChoice, language, Clean(fields[1]),
                    fields.Skip(2).Take(fields.Count - 5).Select(Clean).ToList(), fields[^3], quote, null, Clean(fields[^2])),
                "TF" when fields.Count == 5 && fields[2].Equals("true", StringComparison.OrdinalIgnoreCase) =>
                    new QuizCandidate(NewId(), QuizKind.TrueFalse, language, Clean(fields[1]), [], "true", quote, null, Clean(fields[3])),
                "TF" when fields.Count == 6 && fields[2].Equals("false", StringComparison.OrdinalIgnoreCase) =>
                    new QuizCandidate(NewId(), QuizKind.TrueFalse, language, Clean(fields[1]), [], "false", quote, Clean(fields[3]), Clean(fields[4])),
                "NUM" when fields.Count == 5 => new QuizCandidate(NewId(), QuizKind.Numerical, language, Clean(fields[1]), [], Clean(fields[2]), quote,
                    null, Clean(fields[3])),
                // F6. Three extra-field layouts seen in real gemma4:12b output, each accepted only when it is unambiguous:
                // TF|statement|true|<extra>|explanation|QUOTE - the key is explicit; the extra field is discarded (never shown or used).
                "TF" when fields.Count == 6 && fields[2].Equals("true", StringComparison.OrdinalIgnoreCase) =>
                    new QuizCandidate(NewId(), QuizKind.TrueFalse, language, Clean(fields[1]), [], "true", quote, null, Clean(fields[4])),
                // NUM|question|answer|explanation|<extra>|QUOTE - only when the answer is one quantity with its unit.
                "NUM" when fields.Count == 6 && OneQuantity(Clean(fields[2])) =>
                    new QuizCandidate(NewId(), QuizKind.Numerical, language, Clean(fields[1]), [], Clean(fields[2]), quote, null, Clean(fields[3])),
                // NUM written in the multiple-choice layout: NUM|question|o1|o2|o3[|o4]|k|explanation|QUOTE - only when every option is one
                // quantity and k names one of them; that option is the answer (the options themselves are not used: the student types it).
                "NUM" when fields.Count is 8 or 9 && NumericOptionKey(fields) is { } key =>
                    new QuizCandidate(NewId(), QuizKind.Numerical, language, Clean(fields[1]), [], key, quote, null, Clean(fields[^2])),
                _ => null
            };
            if (candidate is null) { Dropped++; continue; }
            if (candidate is null || candidate.Prompt.Length is < 5 or > 400 || candidate.Options.Any(o => o.Length is 0 or > 200) || quote.Length > 600)
                continue;
            if (result.Any(r => SameQuestion(r.Prompt, candidate.Prompt))) continue;
            result.Add(candidate);
        }
        return result;
    }

    /// <summary>Lines that could not be read unambiguously in the last call to <see cref="Parse"/> (for logs and measurements).</summary>
    [ThreadStatic] public static int Dropped;

    private static bool OneQuantity(string text) => CalculationCheck.SameQuantity(text, text);

    private static string? NumericOptionKey(List<string> fields)
    {
        var options = fields.Skip(2).Take(fields.Count - 5).Select(f => Markers().Replace(f, " ").Trim()).ToList();
        if (!int.TryParse(fields[^3].Trim(), out var k) || k < 1 || k > options.Count || !options.All(OneQuantity)) return null;
        return options[k - 1];
    }

    public static bool SameQuestion(string a, string b) =>
        new string(Orbit.Ai.Text.ArabicText.Normalize(a).Where(char.IsLetterOrDigit).ToArray()) ==
        new string(Orbit.Ai.Text.ArabicText.Normalize(b).Where(char.IsLetterOrDigit).ToArray());

    public static string KindCode(QuizKind kind) => kind switch { QuizKind.MultipleChoice => "mcq", QuizKind.TrueFalse => "tf", _ => "num" };

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];
}
