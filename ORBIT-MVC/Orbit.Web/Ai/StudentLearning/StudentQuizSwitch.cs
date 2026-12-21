using Microsoft.Extensions.Configuration;

namespace Orbit.Web.Ai.StudentLearning;

/// <summary>
/// AI interactive quizzes are unfinished (no student UI yet, migration not applied to the live database), so they are OFF unless
/// "Orbit:Ai:StudentQuizzes:Enabled" is true in configuration. Off: the quiz API answers 404 and the StudentQuiz job is refused.
/// </summary>
public static class StudentQuizSwitch
{
    public const string Key = "Orbit:Ai:StudentQuizzes:Enabled";
    public static bool Enabled(IConfiguration configuration) => configuration.GetValue<bool>(Key);
}
