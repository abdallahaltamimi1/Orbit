using System.Data;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Web.Data;

namespace Orbit.Web.Controllers;

[ApiController, Authorize(Roles = "Student")]
[Route("api/student-learning")]
public sealed class StudentLearningController(OrbitIdentityContext db) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        var userId = UserId;
        var awards = await db.StudentAchievements.AsNoTracking().Where(x => x.UserId == userId)
            .Select(x => new { x.Key, x.Xp }).ToListAsync(ct);
        var quiz = await db.StudentQuizAttempts.AsNoTracking().Where(x => x.UserId == userId)
            .OrderByDescending(x => x.SubmittedAt).ThenByDescending(x => x.Id)
            .Select(x => new { x.Correct, x.Score, Date = x.SubmittedAt }).FirstOrDefaultAsync(ct);
        var topics = await db.StudentLearningProgress.AsNoTracking().Where(x => x.UserId == userId && !x.TopicKey.StartsWith("quest-"))
            .Select(x => new { x.TopicKey, x.Understood, x.CorrectQuestions }).ToListAsync(ct);
        return Ok(new { xp = awards.Sum(x => x.Xp), done = awards.Select(x => x.Key), quiz,
            topics = topics.ToDictionary(x => x.TopicKey,
                x => new { understood = x.Understood, correct = StudentLearningRules.ParseCorrect(x.CorrectQuestions) }) });
    }

    [HttpGet("topics/{topicKey}")]
    public async Task<IActionResult> Topic(string topicKey, CancellationToken ct)
    {
        if (!StudentLearningRules.TryAnswers(topicKey, out _)) return NotFound();
        var userId = UserId;
        var row = await db.StudentLearningProgress.AsNoTracking()
            .SingleOrDefaultAsync(x => x.UserId == userId && x.TopicKey == topicKey, ct);
        return Ok(new { understood = row?.Understood ?? false, correct = StudentLearningRules.ParseCorrect(row?.CorrectQuestions) });
    }

    public sealed record TopicSubmission(double? Answer, int? Question, bool Understood);

    [HttpPost("topics/{topicKey}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateTopic(string topicKey, TopicSubmission request, CancellationToken ct)
    {
        if (!StudentLearningRules.TryAnswers(topicKey, out var answers)) return NotFound();
        if ((!request.Understood && request.Question is null) ||
            (request.Question is not null && (request.Question < 0 || request.Question >= answers.Length ||
                request.Answer is null || !double.IsFinite(request.Answer.Value)))) return BadRequest();
        var userId = UserId;
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var row = await db.StudentLearningProgress.SingleOrDefaultAsync(x => x.UserId == userId && x.TopicKey == topicKey, ct);
        if (row is null)
        {
            row = new StudentLearningProgress { UserId = userId, TopicKey = topicKey };
            db.StudentLearningProgress.Add(row);
        }
        if (request.Understood)
        {
            row.Understood = true;
            await StudentLearningAwardWriter.Award(db, userId, "lesson", 20, ct);
        }
        var correct = StudentLearningRules.ParseCorrect(row.CorrectQuestions).ToHashSet();
        bool? answerCorrect = null;
        if (request.Question is int question)
        {
            answerCorrect = Math.Abs(request.Answer!.Value - answers[question]) < 1e-6;
            if (answerCorrect.Value) correct.Add(question);
        }
        row.CorrectQuestions = string.Join(',', correct.Order());
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Ok(new { understood = row.Understood, correct = correct.Order(), answerCorrect });
    }

    public sealed record PracticeSubmission(string Kind, double Answer);

    [HttpPost("practice"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Practice(PracticeSubmission request, CancellationToken ct)
    {
        if (request.Kind is not ("practice" or "homework") || !double.IsFinite(request.Answer)) return BadRequest();
        var correct = Math.Abs(request.Answer - 5) < 1e-6;
        if (!correct) return Ok(new { correct = false });
        await AwardOnce(request.Kind, request.Kind == "homework" ? 30 : 50, ct);
        return Ok(new { correct = true });
    }

    public sealed record QuizSubmission(int[] Answers);

    public sealed record ForcesLabSubmission(double Mass, double Force);

    [HttpPost("forces-lab"), ValidateAntiForgeryToken]
    public async Task<IActionResult> ForcesLab(ForcesLabSubmission request, CancellationToken ct)
    {
        if (!StudentLearningRules.ValidForcesLab(request.Mass, request.Force)) return BadRequest();
        await StudentLearningAwardWriter.Award(db, UserId, "lab", 15, ct);
        return Ok(new { acceleration = request.Force / request.Mass });
    }

    [HttpPost("quiz"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Quiz(QuizSubmission request, [FromServices] IConfiguration settings, CancellationToken ct)
    {
        if (!LegacyForcesQuiz.Enabled(settings)) return NotFound();
        if (!StudentLearningRules.ValidQuiz(request.Answers)) return BadRequest();
        var userId = UserId;
        var correct = StudentLearningRules.ScoreQuiz(request.Answers);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        db.StudentQuizAttempts.Add(new StudentQuizAttempt
        {
            Id = Guid.NewGuid(), UserId = userId, Answers = string.Join(',', request.Answers),
            Correct = correct, Score = (int)Math.Round(correct * 100.0 / 3, MidpointRounding.AwayFromZero),
            SubmittedAt = DateTimeOffset.UtcNow
        });
        await StudentLearningAwardWriter.Award(db, userId, "quiz", 30, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Ok(new { correct, score = (int)Math.Round(correct * 100.0 / 3, MidpointRounding.AwayFromZero) });
    }

    private async Task AwardOnce(string key, int xp, CancellationToken ct)
    {
        var userId = UserId;
        await StudentLearningAwardWriter.Award(db, userId, key, xp, ct);
    }
}

internal static class StudentLearningAwardWriter
{
    public static Task<int> Award(OrbitIdentityContext db, Guid userId, string key, int xp, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($@"INSERT INTO [dbo].[StudentAchievements] ([UserId], [Key], [Xp], [AwardedAt])
            SELECT {userId}, {key}, {xp}, TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00')
            WHERE NOT EXISTS (SELECT 1 FROM [dbo].[StudentAchievements] WITH (UPDLOCK, HOLDLOCK)
                WHERE [UserId] = {userId} AND [Key] = {key})", ct);
}

public static class StudentLearningRules
{
    private static readonly int[] QuizAnswers = [0, 1, 0];
    private static readonly Dictionary<string, double[]> TopicAnswers = new(StringComparer.Ordinal)
    {
        ["forces-primary"] = [3], ["energy-primary"] = [4], ["waves-primary"] = [3], ["circuits-primary"] = [3],
        ["forces-secondary"] = [10, 4], ["energy-secondary"] = [9, 8], ["waves-secondary"] = [6, 3], ["circuits-secondary"] = [3, 10],
        ["forces-university"] = [5, 10, 4], ["energy-university"] = [10, 9, 8], ["waves-university"] = [3, 6, 3], ["circuits-university"] = [2, 3, 10]
    };
    public static bool ValidQuiz(int[]? answers) => answers is { Length: 3 } && answers.All(x => x is >= 0 and <= 2);
    public static bool ValidForcesLab(double mass, double force) =>
        double.IsFinite(mass) && mass is >= 1 and <= 10 && double.IsFinite(force) && force is >= 0 and <= 50;
    public static int ScoreQuiz(int[] answers) => answers.Where((answer, index) => answer == QuizAnswers[index]).Count();
    public static bool TryAnswers(string key, out double[] answers) => TopicAnswers.TryGetValue(key, out answers!);
    public static int[] ParseCorrect(string? value) => (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
        .Select(x => int.TryParse(x, out var n) ? n : -1).Where(x => x >= 0).Distinct().Order().ToArray();
}
