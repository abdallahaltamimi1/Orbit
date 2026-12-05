using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Admin;
using Orbit.Web.Data;

namespace Orbit.Web.Ai.StudentLearning;

public sealed record LearningResult(string Status, Guid? SessionId = null);
public sealed record LearningPage(AiLearningSession Session, LearningState State, bool ContentAvailable, string? LabHref);

/// <summary>
/// A persistent lesson around the shared RAG engine. The browser supplies only a topic, a curriculum node and answers;
/// this service resolves identity and source permissions again on every read and write.
/// </summary>
public sealed class StudentAiLearningService(OrbitIdentityContext db, AiCurriculumService curriculum,
    IKnowledgeStore sources, RagService engine, IAiQuotaPolicy quota, IAiUsageLog usage, ILogger<StudentAiLearningService> log)
{
    private static readonly HashSet<string> Modes = ["Smart", "FromScratch", "QuickReview", "Examples"];
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task<List<AiLearningSession>> HistoryAsync(AiPrincipal who, CancellationToken ct)
    {
        if (!Guid.TryParse(who.UserId, out var studentId)) return Task.FromResult(new List<AiLearningSession>());
        Guid? schoolId = Guid.TryParse(who.SchoolId, out var school) ? school : null;
        return db.Set<AiLearningSession>().AsNoTracking()
            .Where(x => x.StudentUserId == studentId && x.SchoolId == schoolId)
            .OrderByDescending(x => x.LastActivityAt).Take(30).ToListAsync(ct);
    }

    public Task<string?> SchoolGradeAsync(AiPrincipal who, CancellationToken ct) => VerifiedSchoolGradeAsync(who, ct);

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
        if (await db.Set<AiLearningSession>().CountAsync(x => x.StudentUserId == studentId, ct) >= 100)
            return new("Limit");
        var now = DateTimeOffset.UtcNow;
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
        var prompt = page.Session.Mode switch
        {
            "FromScratch" => "Explain the basic ideas from the beginning: ",
            "QuickReview" => "Give a brief review of: ",
            "Examples" => "Explain using worked examples where the sources support them: ",
            _ => "Help me understand: "
        } + page.Session.Topic;
        var (status, answer) = await AskAsync(who, page.Session, EducationalTask.Explain, prompt, ct);
        if (answer is null) return new(status);
        page.State.Explanation = answer.Text[..Math.Min(answer.Text.Length, 6000)];
        page.State.ExplanationCitations = LearningPracticeParser.Citations(answer);
        AddSources(page.State, answer);
        page.Session.Stage = "Learn";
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
        var (status, answer) = await AskAsync(who, page.Session, EducationalTask.PracticeQuestions,
            "Create two formative practice questions about " + page.Session.Topic, ct);
        if (answer is null) return new(status);
        var questions = LearningPracticeParser.Parse(answer.Text, 2);
        if (questions.Count != 2) return new("InvalidModelOutput");
        page.State.Questions = questions.ToList();
        AddSources(page.State, answer);
        page.Session.Stage = "Practice";
        return await SaveAsync(page, ct);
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
            : string.Equals(Normalize(text), Normalize(question.CorrectAnswer), StringComparison.OrdinalIgnoreCase);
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
            ". Do not solve the practice question or give its final answer.", ct);
        if (answer is null) return new(status);
        var current = page.State.Questions.FirstOrDefault(q => page.State.Attempts.Any(a => a.Number == q.Number && !a.Correct) &&
            page.State.Attempts.All(a => a.Number != q.Number || !a.Correct));
        var forbidden = current?.Kind == "MC" && int.TryParse(current.CorrectAnswer, out var index)
            ? current.Options.ElementAtOrDefault(index - 1) : current?.CorrectAnswer;
        if (!string.IsNullOrWhiteSpace(forbidden) && answer.Text.Contains(forbidden, StringComparison.OrdinalIgnoreCase))
            return new("AnswerRevealed");
        page.State.AlternativeExplanation = answer.Text[..Math.Min(answer.Text.Length, 1500)];
        AddSources(page.State, answer);
        return await SaveAsync(page, ct);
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

    private async Task<(string Status, AiAnswer? Answer)> AskAsync(AiPrincipal who, AiLearningSession session,
        EducationalTask task, string input, CancellationToken ct, IReadOnlyList<ChatMessage>? history = null)
    {
        if (!await quota.TryConsumeAsync(who, task, ct)) return ("QuotaClosed", null);
        var answer = await engine.AskAsync(new AiRequest(who, task, input,
            Subject: session.SubjectCode, GradeLevel: session.GradeCode, ResponseLanguage: session.Language,
            Count: 2, CurriculumEditionId: session.CurriculumEditionId.ToString(), History: history,
            RetrievalQuery: session.Topic), ct);
        try
        {
            await usage.RecordAsync(new AiUsageEntry(who.UserId, who.SchoolId, who.Role, task, answer.Status,
                answer.Model, answer.Elapsed, answer.Citations.Count, DateTimeOffset.UtcNow), ct);
        }
        catch (Exception ex) { log.LogWarning(ex, "Student AI usage could not be recorded."); }
        if (answer.Status != AnswerStatus.Grounded) return (answer.Status.ToString(), null);
        if (!answer.Citations.Any(c => c.Cited)) return ("NoSources", null);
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

    private static string Normalize(string text) => string.Join(' ', text.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));

    // Existing MVC routes, never model-generated links. No suggestion is shown when the topic does not match.
    private static string? LabFor(string topic) =>
        topic.Contains("force", StringComparison.OrdinalIgnoreCase) || topic.Contains("قوى") || topic.Contains("نيوتن")
            ? "/lab/forces.html"
            : topic.Contains("motion", StringComparison.OrdinalIgnoreCase) || topic.Contains("حركة")
                ? "/car-lab/car-lab.html" : null;
}
