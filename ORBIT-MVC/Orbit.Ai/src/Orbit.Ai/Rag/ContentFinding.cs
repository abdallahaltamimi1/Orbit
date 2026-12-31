using System.Text.RegularExpressions;
using Orbit.Ai.Text;

namespace Orbit.Ai.Rag;

/// <summary>
/// Something about an accepted lesson that a person has to look at. The lesson passed every fixed source check; a finding never replaces one of
/// those and never lets refused content through.
/// </summary>
/// <param name="Rule">One of the names below.</param>
/// <param name="Text">The line it is about, without its label and markers. Empty for a finding about the whole text.</param>
/// <param name="Reason">Why, in the words of the check that found it.</param>
public sealed partial record ContentFinding(string Rule, string Text, string? Reason = null)
{
    /// <summary>The AI review thinks the line does not mean what its source says, and a correction did not settle it.</summary>
    public const string Statement = "Statement";
    /// <summary>The AI review could not read all the lines, so nobody compared their meaning with the source.</summary>
    public const string ReviewIncomplete = "ReviewIncomplete";
    /// <summary>The line failed a source check, could not be corrected and is NOT in the lesson. The teacher may write it again.</summary>
    public const string LeftOut = "LeftOut";
    /// <summary>An English word is left in an Arabic line.</summary>
    public const string ForeignWord = "ForeignWord";

    /// <summary>The part of a typed lesson it is about, when one is known. Two parts may hold the same words, and then only this one is meant.</summary>
    public string? ItemId { get; init; }

    // Words that only join a subject to what is said about it, or only report it («ينص القانون على», "the law states that"), wherever they stand.
    private static readonly HashSet<string> Joining = new(["هو", "هي", "ينص", "تنص", "على", "علي", "ان", "is", "are", "the", "a", "an", "states", "state", "that"], StringComparer.Ordinal);
    // "equals 6 N ÷ 0.03 m = 200 N/m" also says "equals 200 N/m": the values between the words and the last result.
    [GeneratedRegex(@"(?<![\p{L}\p{Nd}.])\p{Nd}(?:[^\p{L}=\n]|(?<!\p{L})\p{L}{1,3}(?!\p{L}))*=\s*(?=\p{Nd})")] private static partial Regex WorkedOut();

    /// <summary>The sentence, and what it also says without the values of a printed calculation or without a heading that stands in front of it.</summary>
    private static IEnumerable<string> Readings(string sentence)
    {
        yield return sentence;
        if (WorkedOut().Replace(sentence, "") is var result && result != sentence) yield return result;
        // Extracted text has no line break after a heading: "Force and motion Force is a push ...". Only before a definition, and only a few words.
        var words = sentence.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var plain = words.Select(ArabicText.Normalize).ToArray();
        var at = plain.Length < 4 ? -1 : Array.IndexOf(plain, plain[0], 1);
        if (at is >= 2 and <= 5 && Enumerable.Range(at + 1, 3).Any(i => i < plain.Length && plain[i] is "هو" or "هي" or "is" or "are")) yield return string.Join(' ', words[at..]);
    }

    /// <summary>
    /// Whether one source sentence says the line in the same words and in the same order, with at most one content word more. Then a doubt of the AI
    /// review is not followed. The order matters: "A causes B" and "B causes A" have the same words.
    /// </summary>
    public static bool SaidBySource(string line, IEnumerable<string> passages)
    {
        static List<string> Words(string text) => ArabicText.Tokenize(text, dropStopWords: false).Where(x => !Joining.Contains(x)).ToList();
        var words = Words(line);
        var terms = SourceSupport.ContentTerms(line);
        if (terms.Count < 3) return false;
        foreach (var sentence in passages.SelectMany(LessonClaimSupport.Sentences).SelectMany(Readings))
        {
            var next = 0;
            foreach (var word in Words(sentence)) if (next < words.Count && word == words[next]) next++;
            if (next < words.Count || SourceSupport.Conflicts(line, terms, sentence) is not null || SourceSupport.DroppedCondition(line, sentence, "") is not null) continue;
            if (SourceSupport.ContentTerms(sentence).Count(x => !terms.Any(y => SourceSupport.StemsMatch(x, y))) <= 1) return true;
        }
        return false;
    }
}
