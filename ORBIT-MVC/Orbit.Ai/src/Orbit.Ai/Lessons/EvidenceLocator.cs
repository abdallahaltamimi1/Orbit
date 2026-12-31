using Orbit.Ai.Knowledge;
using System.Text.RegularExpressions;
using Orbit.Ai.Rag;

namespace Orbit.Ai.Lessons;

/// <summary>The source sentence that says what one statement of a lesson says.</summary>
/// <param name="Source">The number of the passage ([S1] = 1).</param>
/// <param name="Sentence">The whole sentence, as the source prints it.</param>
/// <param name="Quoted">True when the model named this sentence and ORBIT found it in the source; false when ORBIT found it by itself.</param>
public sealed record EvidenceSentence(int Source, string Sentence, bool Quoted);

/// <summary>
/// Finds the exact supporting sentence of a statement that already passed its source check. A model's quotation is only a hint: it counts when it stands
/// in the source word for word and speaks about the statement. Otherwise the closest sentence of the cited passage is taken, and when none is close
/// enough the answer is null: the reference then stays a reference to the page, and no sentence is claimed.
/// </summary>
public static partial class EvidenceLocator
{
    [GeneratedRegex(@"\s*\([\p{L}°/²³Ω]{1,3}\)")] private static partial Regex Symbol();

    /// <summary>Share of the statement's words a sentence needs when the model quoted it, and when only ORBIT found it.</summary>
    private const double Quoted = 0.35, Found = 0.6;
    private const int MaxSentence = 400;

    public static EvidenceSentence? Find(string statement, int source, SourceQuote? quote, IReadOnlyList<RetrievedChunk> passages)
    {
        if (source < 1 || source > passages.Count) return null;
        var text = passages[source - 1].Chunk.Text;
        if (quote is { Source: var named } && named == source && QuoteResolver.Resolve(quote.Quote, passages, _ => true, [source]) is { Kind: QuoteResolver.Kind.Resolved } place && place.Passage == source &&
            QuoteResolver.QuotedSentence(quote.Quote, text) is { } whole && Closest(statement, whole.Sentence, Quoted) is { } quoted)
            return Sentence(source, quoted, true);
        return Closest(statement, text, Found) is { } found ? Sentence(source, found, false) : null;
    }

    /// <summary>
    /// Whether a sentence of the cited passage IS this statement: the same words in the same order, and nothing else in that sentence. For a definition the
    /// sentence may begin with the term. The word comparison can read a "not" of the next sentence into a short statement; a copy of the source cannot differ from it.
    /// </summary>
    public static bool IsPrinted(string statement, int source, IReadOnlyList<RetrievedChunk> passages, string? term = null)
    {
        if (source < 1 || source > passages.Count) return false;
        static string Words(string text) => GeneratedLessonReader.Letters(text);
        var wanted = Words(statement);
        if (wanted.Length < 8) return false;
        // "Resistance is measured in ohms (Ω)." is also the sentence without the symbol in brackets. Longer brackets may hold a condition.
        var sentences = LessonClaimSupport.Sentences(passages[source - 1].Chunk.Text).SelectMany(x => new[] { Words(x), Words(Symbol().Replace(x, "")), Words(ExampleLabel().Replace(x, "")) });
        return term is null ? sentences.Contains(wanted) : new[] { "", "هي", "هو", "is", "are" }.Any(x => sentences.Contains(Words(term) + x + wanted));
    }

    // "For example: She was at home." prints "She was at home.".
    [GeneratedRegex(@"^\W*(?:for\s+example|example|e\.g\.|(?:و?مثال\s*(?:ذلك|على\s+ذلك)?|و?نقول|مثل))\s*[:،,]\s*", RegexOptions.IgnoreCase)] private static partial Regex ExampleLabel();

    /// <summary>
    /// Whether the cited passage really says what a term means: one sentence names the term and has most words of the meaning. A true fact
    /// about the term ("it is measured in grams") does not carry a meaning that the source never gives.
    /// </summary>
    public static bool Defines(string term, string meaning, int source, IReadOnlyList<RetrievedChunk> passages)
    {
        if (source < 1 || source > passages.Count) return false;
        var (name, terms) = (SourceSupport.ContentTerms(term), SourceSupport.ContentTerms(meaning));
        return LessonClaimSupport.Sentences(passages[source - 1].Chunk.Text)
            .Any(x => SourceSupport.LexicalCoverage(name, x) > 0 && SourceSupport.LexicalCoverage(terms, x) >= Found);
    }

    /// <summary>The one sentence of <paramref name="text"/> that says most of the statement (a model often quotes two or three), or null.</summary>
    private static string? Closest(string statement, string text, double least) =>
        LessonClaimSupport.Sentences(text).Select(x => (Text: x, Share: Says(statement, x, least))).Where(x => x.Share > 0).OrderByDescending(x => x.Share).Select(x => x.Text).FirstOrDefault();

    private static EvidenceSentence? Sentence(int source, string text, bool quoted) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) is { Length: > 0 and <= MaxSentence } line ? new(source, line, quoted) : null;

    /// <summary>How much of the statement the sentence says; 0 when it is too little, or when a "not", "only" or "without" differs.</summary>
    private static double Says(string statement, string sentence, double least)
    {
        // A relation has almost no words. It is found by its own signs.
        if (statement.Contains('=') && Signs(statement) is { Length: >= 3 } relation && Signs(sentence).Contains(relation, StringComparison.Ordinal)) return 1;
        var terms = SourceSupport.ContentTerms(statement);
        if (terms.Count < 2) return 0;
        var share = SourceSupport.LexicalCoverage(terms, sentence);
        return share >= least && SourceSupport.Conflicts(statement, terms, sentence) is null ? share : 0;
    }

    private static string Signs(string text) => new(text.Where(x => !char.IsWhiteSpace(x) && x is not ('.' or '،' or ',')).ToArray());
}
