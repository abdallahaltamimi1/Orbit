using System.Text.RegularExpressions;
using Orbit.Ai.Rag;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// Step 4: is a generated teacher document COMPLETE? Read-only checks of the model's existing output; nothing is asked of the model and the
/// Create Lesson prompt and output contract are unchanged. Two signals, both deterministic:
///   1. The provider's own completion signal: the engine adds the warning "The answer reached the length limit and may be cut off" when the
///      model stopped at its output limit (Ollama done_reason = "length"). Such an answer is never accepted, for Create as for Prepare.
///   2. The text itself, for providers that do not report truncation: a Create Lesson whose LAST section (Summary) ends in an unfinished
///      way - a trailing comma, colon, dash or opening bracket/quote, unbalanced brackets or quotes in its last line, or a dangling
///      connector word ("and", "of", "و", "في") - is incomplete. A cut inside sections 1-6 already fails the parser (a later heading is missing).
/// Nothing is repaired or trimmed: an incomplete answer is refused (and retried once by the caller), never shortened to its last sentence.
/// </summary>
public static partial class LessonCompletion
{
    /// <summary>The engine's warning for an answer that hit the output limit (see RagService).</summary>
    public static bool ReachedLengthLimit(AiAnswer answer) =>
        answer.Warnings.Any(warning => warning.Contains("length limit", StringComparison.OrdinalIgnoreCase));

    // Citation markers and closing emphasis at the very end are not content ("... in the textbook. [S1]", "**").
    [GeneratedRegex(@"(?:\s*(?:\[S\d+\]|\*+|_+))+\s*$")] private static partial Regex TrailingDecoration();
    [GeneratedRegex(@"[,،;؛:\-–—(\[{«“""'/]$")] private static partial Regex OpenEnding();
    [GeneratedRegex(@"[\p{L}]+$")] private static partial Regex LastWord();

    private static readonly HashSet<string> DanglingWords = new(
        ["and", "or", "the", "a", "an", "of", "to", "with", "for", "in", "on", "by", "from", "that", "which", "is", "are", "as", "but", "because",
         "و", "أو", "او", "في", "من", "على", "إلى", "الى", "عن", "مع", "ثم", "أن", "ان", "الذي", "التي", "لأن", "لان", "بين", "حتى", "كما", "لكن", "هو", "هي"],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The completion problem of a Create Lesson answer (a short English reason for the log), or null when it is complete or cannot be read
    /// (an unreadable answer is left to the parser, exactly as before).
    /// </summary>
    public static string? CreateProblem(AiAnswer answer)
    {
        if (ReachedLengthLimit(answer)) return "the answer reached the output limit";
        var sections = TeacherStudioParser.Parse(answer.Text, "Create");
        if (sections.Count != TeacherStudioParser.CreateKeys.Length) return null;
        return UnfinishedEnding(sections[^1].Body) ? "the last section ends unfinished" : null;
    }

    /// <summary>The completion problem of a Prepare answer: only the provider signal (its last part is the evidence list, checked by the engine).</summary>
    public static string? PrepareProblem(AiAnswer answer) => ReachedLengthLimit(answer) ? "the answer reached the output limit" : null;

    /// <summary>Whether a section's text visibly stops in the middle of a sentence.</summary>
    public static bool UnfinishedEnding(string body)
    {
        var lines = body.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (lines.Count == 0) return true;
        var last = TrailingDecoration().Replace(lines[^1], "").TrimEnd();
        if (last.Length == 0) return lines.Count == 1;
        if (OpenEnding().IsMatch(last)) return true;
        if (Unbalanced(last, '(', ')') || Unbalanced(last, '[', ']') || Unbalanced(last, '«', '»') || Unbalanced(last, '“', '”')) return true;
        if (last.Count(ch => ch == '"') % 2 == 1) return true;
        var word = LastWord().Match(last);
        return word.Success && DanglingWords.Contains(word.Value);
    }

    private static bool Unbalanced(string text, char open, char close) => text.Count(ch => ch == open) > text.Count(ch => ch == close);
}
