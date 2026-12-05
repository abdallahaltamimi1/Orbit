using System.Text.RegularExpressions;
using Orbit.Ai.Rag;

namespace Orbit.Web.Ai.StudentLearning;

/// <summary>Only the server reads this JSON. Correct answers are never copied into a browser model.</summary>
public sealed class LearningState
{
    public string? Explanation { get; set; }
    public List<LearningCitation> ExplanationCitations { get; set; } = [];
    public string? Summary { get; set; }
    public List<LearningCitation> SummaryCitations { get; set; } = [];
    public List<LearningQuestion> Questions { get; set; } = [];
    public List<LearningAttempt> Attempts { get; set; } = [];
    public List<LearningTurn> Turns { get; set; } = [];
    public List<LearningSourceStamp> Sources { get; set; } = [];
    public string? AlternativeExplanation { get; set; }
}

public sealed record LearningCitation(string Marker, string SourceTitle, int Version, int PageStart, int PageEnd);
public sealed record LearningSourceStamp(string SourceId, int Version);
public sealed record LearningQuestion(int Number, string Kind, string Prompt, List<string> Options,
    string CorrectAnswer, string Hint, string Misconception);
public sealed record LearningAttempt(int Number, string GivenAnswer, bool Correct, DateTimeOffset At);
public sealed record LearningTurn(string Question, string Answer, List<LearningCitation> Citations);

/// <summary>Rejects malformed model output instead of showing a question with a missing or exposed answer.</summary>
public static partial class LearningPracticeParser
{
    [GeneratedRegex(@"\[S\d+\]")]
    private static partial Regex CitationMarker();

    public static IReadOnlyList<LearningQuestion> Parse(string text, int expectedCount)
    {
        var lines = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length != expectedCount || text.Length > 6000) return [];
        var questions = new List<LearningQuestion>();
        foreach (var line in lines)
        {
            if (!CitationMarker().IsMatch(line)) return [];
            var clean = CitationMarker().Replace(line, "").Trim();
            var parts = clean.Split('|', StringSplitOptions.TrimEntries);
            if (parts.Length == 8 && parts[0] == "MC")
            {
                if (!int.TryParse(parts[5], out var choice) || choice is < 1 or > 3 ||
                    new[] { parts[1], parts[2], parts[3], parts[4], parts[6], parts[7] }
                        .Any(p => p.Length is < 2 or > 300) ||
                    new HashSet<string>(parts.Skip(2).Take(3), StringComparer.OrdinalIgnoreCase).Count != 3 ||
                    parts[6].Contains(parts[choice + 1], StringComparison.OrdinalIgnoreCase)) return [];
                questions.Add(new LearningQuestion(questions.Count + 1, "MC", parts[1],
                    parts.Skip(2).Take(3).ToList(), choice.ToString(), parts[6], parts[7]));
            }
            else if (parts.Length == 5 && parts[0] == "SHORT")
            {
                if (parts.Skip(1).Any(p => p.Length is < 2 or > 300) ||
                    parts[3].Contains(parts[2], StringComparison.OrdinalIgnoreCase)) return [];
                questions.Add(new LearningQuestion(questions.Count + 1, "SHORT", parts[1], [],
                    parts[2], parts[3], parts[4]));
            }
            else return [];
        }
        return questions.Count == expectedCount && questions.Any(q => q.Kind == "MC") && questions.Any(q => q.Kind == "SHORT")
            ? questions : [];
    }

    public static List<LearningCitation> Citations(AiAnswer answer) =>
        answer.Citations.Where(c => c.Cited).Take(5)
            .Select(c => new LearningCitation(c.Marker, c.SourceTitle, c.Version, c.PageStart, c.PageEnd)).ToList();
}
