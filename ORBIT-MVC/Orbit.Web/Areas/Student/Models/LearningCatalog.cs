using Orbit.Web.Routing;
namespace Orbit.Web.Areas.Student.Models.StudentDashboard;

/// <summary>
/// The physics topics the learning API accepts (see StudentLearningRules.TopicAnswers), in the order a student should meet
/// them. Questions is the number of practice questions per topic and level.
/// </summary>
public sealed record LearningTopic(string Key, string Topic, string Level, int Questions)
{
    public string TitleKey => $"Student.Topic.{Topic}";
    public string SubjectKey => "Student.Subject.physics";
    public string LevelKey => $"Student.Level.{Level}";
    public string Url => $"{AppRoutes.Lesson}?topic={Topic}&subject=physics&level={Level}";
    public string Image => Topic switch { "forces" => "experiment-newton.png", "circuits" => "experiment-ohm.png", _ => "experiment-motion.png" };
}

public static class LearningCatalog
{
    private static readonly string[] Topics = ["forces", "energy", "waves", "circuits"];

    public static readonly IReadOnlyList<LearningTopic> All =
    [
        .. Topics.Select(topic => new LearningTopic($"{topic}-secondary", topic, "secondary", 2)),
        .. Topics.Select(topic => new LearningTopic($"{topic}-primary", topic, "primary", 1)),
        .. Topics.Select(topic => new LearningTopic($"{topic}-university", topic, "university", 3))
    ];

    public static int Percent(LearningTopic topic, bool understood, int correctQuestions) =>
        (int)Math.Round(100.0 * Math.Min(topic.Questions + 1, (understood ? 1 : 0) + correctQuestions) / (topic.Questions + 1));

    /// <summary>The most recently touched unfinished topic; otherwise the first topic not started yet; null when everything is finished.</summary>
    public static ContinueTopic? Next(IReadOnlyCollection<(string Key, bool Understood, int Correct, DateTimeOffset UpdatedAt)> rows)
    {
        var byKey = rows.ToDictionary(row => row.Key);
        var unfinished = All.Where(topic => byKey.ContainsKey(topic.Key))
            .Select(topic => (Topic: topic, Row: byKey[topic.Key], Percent: Percent(topic, byKey[topic.Key].Understood, byKey[topic.Key].Correct)))
            .Where(item => item.Percent < 100)
            .OrderByDescending(item => item.Row.UpdatedAt).FirstOrDefault();
        if (unfinished.Topic is not null)
            return new ContinueTopic(unfinished.Topic.Key, unfinished.Topic.Url, unfinished.Topic.TitleKey, unfinished.Topic.SubjectKey,
                unfinished.Topic.LevelKey, unfinished.Topic.Image, unfinished.Percent);
        var fresh = All.FirstOrDefault(topic => !byKey.ContainsKey(topic.Key));
        return fresh is null ? null
            : new ContinueTopic(fresh.Key, fresh.Url, fresh.TitleKey, fresh.SubjectKey, fresh.LevelKey, fresh.Image, 0);
    }
}
