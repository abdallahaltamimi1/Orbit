namespace Orbit.Web.Controllers;

/// <summary>
/// The fixed-answer Forces quiz (three hard-coded questions, POST api/student-learning/quiz, /quiz/quiz.html, /result/result.html) is
/// retired: the visible Forces path is class, lesson, practice and lab (frontend 9e3f92f). The code and stored attempts are kept;
/// the endpoint and both pages answer 404 unless Orbit:LegacyForcesQuiz:Enabled is true. Experimental AI quizzes are separate
/// (Orbit:Ai:StudentQuizzes:Enabled) and unchanged.
/// </summary>
public static class LegacyForcesQuiz
{
    public const string Setting = "Orbit:LegacyForcesQuiz:Enabled";
    public static bool Enabled(IConfiguration settings) => settings.GetValue<bool>(Setting);
}
