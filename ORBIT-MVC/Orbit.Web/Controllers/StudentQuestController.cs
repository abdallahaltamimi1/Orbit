using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Orbit.Web.Data;
using Orbit.Web.Routing;

namespace Orbit.Web.Controllers;

[Authorize(Roles = "Student")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class StudentQuestController(OrbitIdentityContext db, StudentProgressReader progress) : Controller
{
    // One bounded, expiring flight per student. A lost flight can be restarted without
    // touching lesson history. Neither answer keys nor student text go into lesson records.
    private static readonly MemoryCache Flights = new(new MemoryCacheOptions { SizeLimit = 4096 });
    private static readonly object FlightLock = new();
    private static readonly TimeZoneInfo Amman = TimeZoneInfo.FindSystemTimeZoneById("Asia/Amman");
    private static DateOnly Day(DateTimeOffset time) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time, Amman).DateTime);

    private sealed class Flight
    {
        public readonly SemaphoreSlim Gate = new(1, 1);
        public readonly List<QuestCard> Review = [];
        public Guid Token;
        public string Region = "";
        public string Mode = "";
        public int Mission, Step, At, Correct, Mistakes;
        public bool Retrying, Timed;
        public DateTimeOffset Started;
        public QuestCard[] Deck = [];
        public object? LastReply;
        public object? Receipt;
    }

    private static Flight ForStudent(Guid id)
    {
        lock (FlightLock)
        {
            if (Flights.TryGetValue(id, out Flight? flight) && flight != null) return flight;
            return Flights.Set(id, new Flight(), new MemoryCacheEntryOptions().SetSize(1)
                .SetSlidingExpiration(TimeSpan.FromHours(2)));
        }
    }

    private bool IdentityOf(out Guid student) => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out student);

    [HttpGet(AppRoutes.StudentQuest)]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (!IdentityOf(out var id)) return Challenge();
        var record = await progress.ReadAsync(id, DateTimeOffset.UtcNow, ct);
        return View(new StudentQuestPage(id, record, await Snapshot(id, record, ForStudent(id).Review.Count, ct)));
    }

    private async Task<object> Snapshot(Guid id, StudentProgress record, int pending, CancellationToken ct)
    {
        var awards = record.Awards.Where(x => x.Key.StartsWith("quest-", StringComparison.Ordinal)).ToList();
        var today = Day(DateTimeOffset.UtcNow);
        var week = today.AddDays(-(int)today.DayOfWeek);
        var midnight = today.ToDateTime(TimeOnly.MinValue);
        var since = new DateTimeOffset(midnight, Amman.GetUtcOffset(midnight));
        var completed = await db.StudentLearningProgress.AsNoTracking()
            .Where(x => x.UserId == id && x.TopicKey.StartsWith("quest-skill-") && x.Understood)
            .ToDictionaryAsync(x => x.TopicKey, x => x.CorrectQuestions, ct);
        var stars = new Dictionary<string, int>();
        var badges = new HashSet<string>();
        foreach (var path in QuestDeck.Paths)
        foreach (var region in path)
        for (int i = 0; i < 4; i++)
        {
            var award = awards.FirstOrDefault(a => a.Key == QuestDeck.Key(region, i));
            if (award == null) continue;
            var marks = StudentLearningRules.ParseCorrect(completed.GetValueOrDefault($"quest-skill-{region}-{i}"));
            int best = marks.Where(x => x <= 3).DefaultIfEmpty(award.Xp >= 30 ? 3 : award.Xp == 20 ? 2 : 1).Max();
            stars[$"{region}-m{i}"] = best;
            badges.Add("liftoff");
            if (best == 3) badges.Add("flawless");
            if (marks.Contains(4)) badges.Add("brave");
            if (i == 3 && region != path[^1]) badges.Add("pathfinder");
        }
        if (QuestDeck.Paths.All(path => stars.ContainsKey(path[0] + "-m0"))) badges.Add("bilingual");
        if (completed.ContainsKey("quest-skill-review")) badges.Add("comeback");
        return new
        {
            xp = record.Xp, level = record.Level, streak = record.Streak, stars, badges, pending,
            weekXp = awards.Where(x => Day(x.AwardedAt) >= week).Sum(x => x.Xp),
            daily = awards.Any(x => Day(x.AwardedAt) == today) ||
                await db.StudentLearningProgress.AnyAsync(x => x.UserId == id && x.TopicKey.StartsWith("quest-skill-") &&
                    x.Understood && x.UpdatedAt >= since, ct),
            earned = record.Badges.Select(x => new { shown = x.Shown, earned = x.Earned }),
            challenges = record.Challenges.Select(x => x.Shown)
        };
    }

    public sealed record StartRequest(string Region, int Mission, string Mode, bool Timed);
    public sealed record AnswerRequest(Guid Token, int Step, string Answer);
    public sealed record FinishRequest(Guid Token);

    [HttpPost(AppRoutes.StudentQuest + "/start"), ValidateAntiForgeryToken, RequestSizeLimit(4096)]
    public async Task<IActionResult> Start([FromBody] StartRequest? request, CancellationToken ct)
    {
        if (!IdentityOf(out var id)) return Challenge();
        if (!ModelState.IsValid || request == null || request.Mode is not ("learn" or "challenge" or "practice")) return BadRequest();
        var f = ForStudent(id);
        await f.Gate.WaitAsync(ct);
        try
        {
            var review = request.Mode == "practice";
            QuestCard[] cards;
            if (review)
            {
                cards = f.Review.Take(5).ToArray();
                if (cards.Length == 0) return Conflict();
            }
            else
            {
                var earned = await db.StudentAchievements.AsNoTracking().Where(x => x.UserId == id && x.Key.StartsWith("quest-"))
                    .Select(x => x.Key).ToListAsync(ct);
                if (!QuestDeck.Unlocked(request.Region, request.Mission, earned.ToHashSet())) return Forbid();
                cards = QuestDeck.Create(request.Region, request.Mission, Random.Shared);
                // Start with an earlier miss on this planet, unless it is already in this round.
                bool math = QuestDeck.Paths[0].Contains(request.Region);
                var weak = f.Review.FirstOrDefault(x => x.IsArithmetic == math && !cards.Any(x.SameAs));
                if (weak != null) cards = [weak, .. cards];
            }
            f.Token = Guid.NewGuid();
            f.Region = review ? "review" : request.Region;
            f.Mission = review ? 0 : request.Mission;
            f.Mode = request.Mode;
            f.Deck = cards;
            f.Step = f.At = f.Correct = f.Mistakes = 0;
            f.Retrying = false;
            f.Receipt = f.LastReply = null;
            f.Timed = request.Timed && request.Mode == "challenge" && QuestDeck.Paths[0].Contains(request.Region);
            f.Started = DateTimeOffset.UtcNow;
            return Ok(new { f.Token, f.Timed, questions = cards.Select(x => x.Exercise).ToArray() });
        }
        finally { f.Gate.Release(); }
    }

    private static bool Active(Flight f, Guid token) => token != Guid.Empty && token == f.Token &&
        DateTimeOffset.UtcNow - f.Started < TimeSpan.FromMinutes(45);

    [HttpPost(AppRoutes.StudentQuest + "/answer"), ValidateAntiForgeryToken, RequestSizeLimit(4096)]
    public async Task<IActionResult> Answer([FromBody] AnswerRequest? request, CancellationToken ct)
    {
        if (!IdentityOf(out var id)) return Challenge();
        if (!ModelState.IsValid || request == null || string.IsNullOrWhiteSpace(request.Answer) || request.Answer.Length > 160) return BadRequest();
        var f = ForStudent(id);
        await f.Gate.WaitAsync(ct);
        try
        {
            if (!Active(f, request.Token)) return Conflict();
            // Replaying a request after a lost response returns the original verdict, never a second attempt.
            if (request.Step == f.Step - 1 && f.LastReply != null) return Ok(f.LastReply);
            if (request.Step != f.Step || f.At >= f.Deck.Length || f.Mode == "challenge" && f.Mistakes >= 3) return Conflict();
            var card = f.Deck[f.At];
            bool correct = card.Accepts(request.Answer);
            if (correct)
            {
                if (!f.Retrying) f.Correct++;
                if (f.Mode == "practice" || !f.Retrying) f.Review.RemoveAll(x => x.SameAs(card));
            }
            else
            {
                f.Mistakes++;
                if (!f.Review.Any(x => x.SameAs(card)))
                {
                    if (f.Review.Count == 24) f.Review.RemoveAt(0);
                    f.Review.Add(card);
                }
            }
            f.Retrying = !correct && f.Mode == "learn";
            if (!f.Retrying) f.At++;
            f.Step++;
            f.LastReply = new { correct, retry = f.Retrying, card.Why, f.Step, f.At, pending = f.Review.Count,
                failed = f.Mode == "challenge" && f.Mistakes >= 3, done = f.At == f.Deck.Length };
            return Ok(f.LastReply);
        }
        finally { f.Gate.Release(); }
    }

    [HttpPost(AppRoutes.StudentQuest + "/finish"), ValidateAntiForgeryToken, RequestSizeLimit(4096)]
    public async Task<IActionResult> Finish([FromBody] FinishRequest? request, CancellationToken ct)
    {
        if (!IdentityOf(out var id)) return Challenge();
        if (!ModelState.IsValid || request == null) return BadRequest();
        var f = ForStudent(id);
        await f.Gate.WaitAsync(ct);
        try
        {
            if (!Active(f, request.Token) || f.At != f.Deck.Length) return Conflict();
            if (f.Receipt != null) return Ok(f.Receipt);
            bool review = f.Mode == "practice";
            bool passed = review ? f.Correct > 0 : f.Correct * 5 >= f.Deck.Length * 3;
            int stars = !passed ? 0 : f.Mistakes == 0 ? 3 : f.Mistakes == 1 ? 2 : 1;
            int points = stars switch { 3 => f.Mission == 3 ? 50 : 30, 2 => 20, _ => 15 };
            int xp = 0;
            var seconds = (int)(DateTimeOffset.UtcNow - f.Started).TotalSeconds;
            if (passed)
            {
                await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
                if (!review && await StudentLearningAwardWriter.Award(db, id, QuestDeck.Key(f.Region, f.Mission), points, ct) > 0)
                    xp = points;

                // Reuse the existing progress format. Marks 1–3 are earned stars, 4 is a challenge clear.
                var key = review ? "quest-skill-review" : $"quest-skill-{f.Region}-{f.Mission}";
                var row = await db.StudentLearningProgress.SingleOrDefaultAsync(x => x.UserId == id && x.TopicKey == key, ct);
                if (row == null)
                {
                    row = new StudentLearningProgress { UserId = id, TopicKey = key };
                    db.StudentLearningProgress.Add(row);
                }
                var marks = StudentLearningRules.ParseCorrect(row.CorrectQuestions).ToHashSet();
                marks.Add(stars);
                if (f.Mode == "challenge") marks.Add(4);
                row.CorrectQuestions = string.Join(',', marks.Order());
                row.Understood = true;
                row.UpdatedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            var record = await progress.ReadAsync(id, DateTimeOffset.UtcNow, ct);
            f.Receipt = new { passed, stars, xp, seconds, f.Correct, snapshot = await Snapshot(id, record, f.Review.Count, ct) };
            return Ok(f.Receipt);
        }
        finally { f.Gate.Release(); }
    }
}

public sealed record StudentQuestPage(Guid StudentId, StudentProgress Record, object Snapshot);
