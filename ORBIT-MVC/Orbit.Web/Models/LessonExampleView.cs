using Orbit.Web.Ai.StudentLearning;
using Orbit.Web.Ai.TeacherStudio.PresentationEngine.Model;

namespace Orbit.Web.Models;

/// <summary>Presentation only. Never infers an answer, computes a quantity or changes the stored lesson.</summary>
public sealed record LessonExampleView(WorkedExampleContent Example, string Language, IReadOnlyList<LearningCitation> Sources)
{
    private static string Plain(string text) =>
        PersonalLessonBuilder.WithoutMarkers(text).TrimEnd('.', '؟', '?', '。').Trim();

    // Require a distinct problem, calculation and result before presenting a numerical solution.
    // Unsupported or ambiguous examples retain their original text under a neutral heading.
    public static bool HasSolution(WorkedExampleContent example)
    {
        var given = Plain(example.Given);
        var find = Plain(example.Find);
        var answer = Plain(example.Answer);
        if (find.Length == 0 || !given.Any(char.IsDigit) || !answer.Any(char.IsDigit)) return false;
        var fields = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { given, find, answer };
        if (fields.Count != 3) return false;
        foreach (var step in example.Steps)
        {
            var text = Plain(step.Text);
            if (fields.Contains(text) || !text.Any(char.IsDigit)) continue;
            // A unit such as m/s alone is not evidence of a calculation.
            if (text.Contains('=') || (text.Count(char.IsDigit) >= 2 &&
                text.IndexOfAny(['×', '÷', '*', '/', '+', '−', '-']) >= 0)) return true;
        }
        return false;
    }

    public IEnumerable<string> ConceptLines()
    {
        // Drop repetitions only. Retain markers on each distinct line.
        var lines = new[] { Example.Given, Example.Find }
            .Concat(Example.Steps.Select(step => step.Text)).Append(Example.Answer);
        return lines.Where(line => Plain(line).Length > 0).DistinctBy(Plain, StringComparer.OrdinalIgnoreCase);
    }
}
