using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Web.Areas.Student.Models.StudentDashboard;
using Orbit.Web.Controllers;

namespace Orbit.Web.Data;

/// <summary>The points and levels of the Achievements page. Every number can be changed in appsettings under "Orbit:StudentRewards".</summary>
public sealed class StudentRewardOptions
{
    public int SessionXp { get; set; } = 20;
    public int AssignmentXp { get; set; } = 30;
    public int ParticipationXp { get; set; } = 5;
    public int ChallengeXp { get; set; } = 50;
    /// <summary>Limits against collecting points by repeating the same thing.</summary>
    public int SessionsPerDay { get; set; } = 3;
    public int ParticipationsPerWeek { get; set; } = 5;
    /// <summary>The points at which levels 2 to 5 begin. Level 1 begins at 0.</summary>
    public int Level2 { get; set; } = 100;
    public int Level3 { get; set; } = 300;
    public int Level4 { get; set; } = 700;
    public int Level5 { get; set; } = 1500;

    public bool IsValid() => new[] { SessionXp, AssignmentXp, ParticipationXp, ChallengeXp }.All(xp => xp is >= 0 and <= 1000) &&
        SessionsPerDay > 0 && ParticipationsPerWeek > 0 && 0 < Level2 && Level2 < Level3 && Level3 < Level4 && Level4 < Level5;
}

/// <summary>The recorded activities that count. A like, a page view or a comment that nobody answered is not among them.</summary>
public sealed record StudentFacts
{
    /// <summary>AI lessons that were finished, or whose quiz was passed. Lesson is the topic, so the same lesson counts once.</summary>
    public IReadOnlyList<(string Lesson, string Subject, DateTimeOffset At)> Sessions { get; init; } = [];
    public IReadOnlyList<(DateTimeOffset At, bool Late)> Submissions { get; init; } = [];
    /// <summary>Comments that the teacher of the channel, or the author of the post, answered.</summary>
    public IReadOnlyList<(Guid Post, DateTimeOffset At)> Answered { get; init; } = [];
    /// <summary>AI lessons with a quiz result of 80% or more.</summary>
    public int StrongQuizzes { get; init; }
    /// <summary>Lessons of the library that were read and whose questions are all correct. All of them are physics.</summary>
    public int LibraryLessons { get; init; }
    /// <summary>What was awarded and stored before. It is shown and counted exactly as it was stored.</summary>
    public IReadOnlyList<StudentAchievement> Awards { get; init; } = [];
    /// <summary>Every moment of learning, for the days in a row.</summary>
    public IReadOnlyList<DateTimeOffset> Activity { get; init; } = [];
}

/// <summary>
/// The learning progress of one student. Nothing here is stored: it is calculated from the recorded activities on every visit, so opening the page twice
/// or sending a form twice can never add points. It has nothing to do with school grades and is shown to the student only.
/// </summary>
public sealed record StudentProgress(int Xp, int Level, int LevelStart, int? NextLevel, int CompletedLessons, int Streak,
    IReadOnlyList<StudentProgress.Badge> Badges, IReadOnlyList<StudentProgress.Challenge> Challenges, IReadOnlyList<StudentProgress.Source> Sources,
    IReadOnlyList<StudentAchievement> Awards)
{
    public const int Levels = 5;
    public int EarnedBadges => Badges.Count(badge => badge.Earned);
    public int LevelPercent => NextLevel is int next ? (Xp - LevelStart) * 100 / (next - LevelStart) : 100;

    public sealed record Badge(string Key, string Icon, string Tone, int Count, int Target)
    {
        public bool Earned => Count >= Target;
        public int Shown => Math.Min(Count, Target);
    }
    public sealed record Challenge(string Key, string Icon, int Count, int Target, int Xp)
    {
        public bool Done => Count >= Target;
        public int Shown => Math.Min(Count, Target);
    }
    public sealed record Source(string Key, int Count, int Each, int Total);

    private static readonly TimeZoneInfo Amman = TimeZoneInfo.FindSystemTimeZoneById("Asia/Amman");
    private static DateOnly Day(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, Amman).DateTime);
    /// <summary>The Sunday on which the school week of this day began.</summary>
    private static DateOnly Week(DateOnly day) => day.AddDays(-(int)day.DayOfWeek);

    public static StudentProgress Calculate(StudentFacts facts, StudentRewardOptions rules, DateTimeOffset now)
    {
        var today = Day(now);
        // The same lesson counts once, on the day it was finished first.
        var lessons = facts.Sessions.GroupBy(x => x.Lesson).Select(same => same.MinBy(x => x.At)).ToList();
        var sessionDays = lessons.GroupBy(x => Day(x.At)).SelectMany(day => day.Take(rules.SessionsPerDay).Select(_ => day.Key)).ToList();
        var onTimeDays = facts.Submissions.Where(x => !x.Late).Select(x => Day(x.At)).ToList();
        // One answered comment for each post, and only some in a week.
        var discussions = facts.Answered.GroupBy(x => x.Post).Select(same => Day(same.Min(x => x.At))).ToList();
        var participation = discussions.GroupBy(Week).Sum(week => Math.Min(week.Count(), rules.ParticipationsPerWeek));
        var days = facts.Activity.Select(Day).Where(day => day <= today).Distinct().Order().ToList();

        Challenge[] ChallengesOf(DateOnly week) =>
        [
            new("sessions", "sparkles", sessionDays.Count(day => Week(day) == week), 3, rules.ChallengeXp),
            new("assignments", "clipboard", onTimeDays.Count(day => Week(day) == week), 2, rules.ChallengeXp),
            new("days", "calendar", days.Count(day => Week(day) == week), 4, rules.ChallengeXp)
        ];
        var challengesDone = days.Concat(sessionDays).Concat(onTimeDays).Select(Week).Distinct().Sum(week => ChallengesOf(week).Count(x => x.Done));

        var stored = facts.Awards.Sum(award => award.Xp);
        Source[] sources =
        [
            new("session", sessionDays.Count, rules.SessionXp, sessionDays.Count * rules.SessionXp),
            new("assignment", onTimeDays.Count, rules.AssignmentXp, onTimeDays.Count * rules.AssignmentXp),
            new("participation", participation, rules.ParticipationXp, participation * rules.ParticipationXp),
            new("challenge", challengesDone, rules.ChallengeXp, challengesDone * rules.ChallengeXp),
            new("earlier", facts.Awards.Count, 0, stored)
        ];
        var xp = sources.Sum(source => source.Total);
        int[] starts = [0, rules.Level2, rules.Level3, rules.Level4, rules.Level5];
        var level = starts.Count(start => xp >= start);

        var completed = lessons.Count + facts.LibraryLessons;
        var (longest, current) = Runs(days, today);
        Badge[] badges =
        [
            new("science", "atom", "teal", lessons.Count(x => IsScience(x.Subject)) + facts.LibraryLessons, 3),
            new("lab", "flask", "blue", facts.Awards.Any(award => award.Key is "lab" or "lab-explorer") ? 1 : 0, 1),
            new("committed", "clipboard", "green", onTimeDays.Count, 5),
            new("smart", "sparkles", "gold", facts.StrongQuizzes, 3),
            new("participant", "comment", "rose", discussions.Count, 3),
            new("week", "calendar", "gold", longest, 7),
            new("seeker", "book", "teal", completed, 10)
        ];
        return new(xp, level, starts[level - 1], level < Levels ? starts[level] : null, completed, current, badges, ChallengesOf(Week(today)), sources,
            facts.Awards.OrderByDescending(award => award.AwardedAt).ToList());
    }

    /// <summary>The longest run of days, and the one that is still going: it ends today, or yesterday when today has no activity yet.</summary>
    private static (int Longest, int Current) Runs(List<DateOnly> days, DateOnly today)
    {
        int longest = 0, run = 0;
        for (var i = 0; i < days.Count; i++)
        {
            run = i > 0 && days[i - 1].AddDays(1) == days[i] ? run + 1 : 1;
            longest = Math.Max(longest, run);
        }
        return (longest, days.Count > 0 && days[^1] >= today.AddDays(-1) ? run : 0);
    }

    // A curriculum was once imported with the code "physcis"; "phys" covers both spellings.
    private static bool IsScience(string subject) => new[] { "phys", "chem", "bio", "science", "earth" }
        .Any(part => subject.Contains(part, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Reads the recorded activities of one student. It only reads: the page never writes points.</summary>
public sealed class StudentProgressReader(OrbitIdentityContext db, IOptions<StudentRewardOptions> rules)
{
    public async Task<StudentProgress> ReadAsync(Guid user, DateTimeOffset now, CancellationToken ct) =>
        StudentProgress.Calculate(await FactsAsync(user, ct), rules.Value, now);

    private async Task<StudentFacts> FactsAsync(Guid user, CancellationToken ct)
    {
        var sessions = await db.Set<AiLearningSession>().AsNoTracking().Where(x => x.StudentUserId == user)
            .Select(x => new { x.Id, x.CurriculumNodeId, x.Topic, x.SubjectCode, x.CorrectCount, x.CreatedAt, x.LastActivityAt, x.CompletedAt }).ToListAsync(ct);
        var quizzes = await db.Set<LearningQuizAttempt>().AsNoTracking().Where(x => x.StudentUserId == user && x.Total > 0)
            .Select(x => new { x.SessionId, x.Score, x.Total, x.SubmittedAt }).ToListAsync(ct);
        // Finished means: the last step was reached with at least one correct answer, or half of a quiz was correct.
        var finished = new List<(string, string, DateTimeOffset)>();
        foreach (var session in sessions)
        {
            var moments = quizzes.Where(x => x.SessionId == session.Id && x.Score * 2 >= x.Total).Select(x => x.SubmittedAt).ToList();
            if (session.CompletedAt is { } completed && session.CorrectCount > 0) moments.Add(completed);
            if (moments.Count > 0) finished.Add(($"{session.CurriculumNodeId:N} {session.Topic.Trim().ToLowerInvariant()}", session.SubjectCode, moments.Min()));
        }

        var submissions = await (from submission in db.Set<AssignmentSubmission>().AsNoTracking()
                                 join student in db.Set<StudentRecord>() on submission.StudentId equals student.Id
                                 where student.UserId == user
                                 select new { submission.SubmittedAt, submission.Late }).ToListAsync(ct);
        var answered = await (from comment in db.Set<ChannelComment>().AsNoTracking()
                              join post in db.Set<ChannelPost>() on comment.PostId equals post.Id
                              join channel in db.Set<EducationalChannel>() on post.ChannelId equals channel.Id
                              where comment.AuthorId == user && comment.DeletedAt == null && post.DeletedAt == null && !post.IsHidden && post.AuthorId != user &&
                                  db.Set<ChannelComment>().Any(reply => reply.ParentId == comment.Id && reply.DeletedAt == null &&
                                      (reply.AuthorId == channel.OwnerUserId || reply.AuthorId == post.AuthorId))
                              select new { comment.PostId, comment.CreatedAt }).ToListAsync(ct);
        var topics = await db.StudentLearningProgress.AsNoTracking().Where(x => x.UserId == user).ToListAsync(ct);
        var oldQuizzes = await db.StudentQuizAttempts.AsNoTracking().Where(x => x.UserId == user).Select(x => x.SubmittedAt).ToListAsync(ct);
        var awards = await db.StudentAchievements.AsNoTracking().Where(x => x.UserId == user).ToListAsync(ct);

        return new StudentFacts
        {
            Sessions = finished,
            Submissions = submissions.Select(x => (x.SubmittedAt, x.Late)).ToList(),
            Answered = answered.Select(x => (x.PostId, x.CreatedAt)).ToList(),
            StrongQuizzes = quizzes.Where(x => x.Score * 5 >= x.Total * 4).Select(x => x.SessionId).Distinct().Count(),
            LibraryLessons = topics.Count(row => LearningCatalog.All.FirstOrDefault(topic => topic.Key == row.TopicKey) is { } topic &&
                LearningCatalog.Percent(topic, row.Understood, StudentLearningRules.ParseCorrect(row.CorrectQuestions).Length) == 100),
            Awards = awards,
            Activity = [.. sessions.SelectMany(x => new[] { x.CreatedAt, x.LastActivityAt }), .. quizzes.Select(x => x.SubmittedAt),
                .. submissions.Select(x => x.SubmittedAt), .. topics.Select(x => x.UpdatedAt), .. oldQuizzes, .. awards.Select(x => x.AwardedAt)]
        };
    }
}
