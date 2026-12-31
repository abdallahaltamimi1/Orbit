using System.Text.RegularExpressions;
using Orbit.Ai.Rag;
using Orbit.Web.Ai.StudentLearning;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// "Only" in a question or its key says more than "the tool determines the precision": it excludes everything else. A model adds the word by habit.
/// It is taken out where that changes nothing else; otherwise the question is refused. The check of the answer itself is not changed by this.
/// </summary>
public static partial class RestrictiveWording
{
    public const string UnsupportedKey = "the answer has a restrictive word that no source sentence uses for it";
    public const string UnsupportedPrompt = "the question has a restrictive word that its source sentence does not use";

    // «وحده» is left out: it looks like «وحدة» (unit) in a text without the two dots.
    [GeneratedRegex(@"(?<!\p{L})[وف]?(?:فقط|حصرًا|حصرا|لا\s+غير|وحدها|وحدهما|الوحيد|الوحيدة)(?!\p{L})|\b(?:only|solely|exclusively)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Word();
    [GeneratedRegex(@"(?<=[.!?؟])\s+|\r?\n+")] private static partial Regex SentenceEnd();
    [GeneratedRegex(@"\s{2,}")] private static partial Regex Spaces();

    public static bool Has(string text) => Word().IsMatch(text);
    private static string Without(string text) => Spaces().Replace(Word().Replace(text, " "), " ").Trim(' ', '،', ',');

    private static string? Key(LearningQuestion question) => question.Kind != "MC" ? question.CorrectAnswer
        : int.TryParse(question.CorrectAnswer, out var number) ? question.Options.ElementAtOrDefault(number - 1) : null;

    /// <summary>Whether the key has such a word and no single source sentence uses one for the same thing.</summary>
    public static bool Unsupported(LearningQuestion question, IReadOnlyList<string> passages)
    {
        if (Key(question) is not { } key || !Has(key)) return false;
        var terms = SourceSupport.ContentTerms(Without(key));
        return terms.Count == 0 || !passages.SelectMany(x => SentenceEnd().Split(x)).Any(x => Has(x) && SourceSupport.LexicalCoverage(terms, x) >= 1);
    }

    /// <summary>
    /// The question without an unsupported restrictive word in its key. In a multiple choice question the word only leaves when every choice has it and
    /// no choice is then a part of the right one: "the tool" would be half right next to "the tool and its use", where "the tool only" was wrong.
    /// </summary>
    public static LearningQuestion Clean(LearningQuestion question, IReadOnlyList<string> passages)
    {
        if (!Unsupported(question, passages)) return question;
        if (question.Kind != "MC") return Without(question.CorrectAnswer) is { Length: > 0 } key ? question with { CorrectAnswer = key } : question;
        if (!question.Options.All(Has)) return question;
        var options = question.Options.Select(Without).ToList();
        var right = int.Parse(question.CorrectAnswer) - 1;
        if (options.Any(x => x.Length == 0) || options.Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Count) return question;
        var terms = options.Select(x => SourceSupport.ContentTerms(x)).ToList();
        bool PartOf(IReadOnlyList<string> part, IReadOnlyList<string> whole) => part.Count == 0 || part.All(x => whole.Any(y => SourceSupport.StemsMatch(x, y)));
        return Enumerable.Range(0, options.Count).Any(i => i != right && (PartOf(terms[i], terms[right]) || PartOf(terms[right], terms[i]))) ? question : question with { Options = options };
    }

    /// <summary>
    /// Whether the question itself restricts ("the only factor ...") although its source sentence does not. A question with numbers describes a situation
    /// ("only one force of 10 N acts"), which is not a claim about the source.
    /// </summary>
    public static bool PromptUnsupported(string prompt, string? evidence) => Has(prompt) && !prompt.Any(char.IsDigit) && (evidence is null || !Has(evidence));
}
