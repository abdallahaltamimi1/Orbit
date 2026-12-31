using System.Text.RegularExpressions;
using Orbit.Ai.Text;

namespace Orbit.Ai.Rag;

/// <summary>
/// Finds a statement that gives one thing's property to another thing. The word comparison in <see cref="SourceSupport"/> looks at the whole
/// passage, so a sentence made of the passage's own words passes even when the words come from two different statements.
/// Here one clause is compared with single source sentences: the source must say it about the same subject.
/// Example: "The red planet has two small moons" is refused when the source says that about another planet.
/// It only refuses when the source clearly says the same about something else, so a normal paraphrase is not touched.
/// </summary>
public static partial class StatementSubject
{
    /// <summary>With fewer words than this, too many sentences say something similar by chance.</summary>
    private const int MinPredicateTerms = 3;
    /// <summary>The subject's own sentences share less than this part of the statement, and another sentence shares at least the second part.</summary>
    private const double OwnSentence = 0.5, OtherSentence = 0.75;

    [GeneratedRegex(@"[،؛;:\n]|[.,!?؟](?=\s|$)")] private static partial Regex ClauseBreak();
    [GeneratedRegex(@"(?<=[.!?؟])\s+|\r?\n+")] private static partial Regex SentenceBreak();
    [GeneratedRegex(@"[\p{L}\p{Nd}]+")] private static partial Regex Word();
    // A sentence that starts like this still speaks about the subject of the sentence before it.
    [GeneratedRegex(@"^\W*(?:و?هو|و?هي|و?هما|و?هم|it|they|this|these)(?!\p{L})")] private static partial Regex SameSubject();

    /// <summary>Whether a clause of the statement says about its subject what the sources only say about something else.</summary>
    public static bool Changed(string statement, IReadOnlyList<string> sources)
    {
        var sentences = sources.SelectMany(x => SentenceBreak().Split(x)).Where(x => x.Any(char.IsLetter)).ToList();
        return ClauseBreak().Split(LessonClaimSupport.WithoutMarkers(statement)).Any(clause => Changed(clause, sentences, sources));
    }

    private static bool Changed(string clause, List<string> sentences, IReadOnlyList<string> sources)
    {
        if (SubjectOf(clause, sources) is not { } subject) return false;
        var predicate = SourceSupport.ContentTerms(clause).Where(x => !subject.Words.Any(word => SourceSupport.StemsMatch(word, x))).ToList();
        if (predicate.Count < MinPredicateTerms) return false;
        double own = 0, other = 0;
        var known = false;
        var before = false;
        foreach (var sentence in sentences)
        {
            var words = ArabicText.Tokenize(sentence, dropStopWords: false);
            var mentions = subject.Name.All(name => words.Any(x => SourceSupport.StemsMatch(x, name))) ||
                           before && SameSubject().IsMatch(ArabicText.Normalize(sentence));
            var share = SourceSupport.LexicalCoverage(predicate, sentence);
            if (mentions) (known, own) = (true, Math.Max(own, share));
            else other = Math.Max(other, share);
            before = mentions;
        }
        // A subject the sources never name is judged by the other checks.
        return known && own < OwnSentence && other >= OtherSentence;
    }

    /// <summary>
    /// The words of a clause's subject, and the ones a sentence must have to speak about it: «المحصلة» for «القوة المحصلة», both words of "cell wall".
    /// Null when the subject is not clear.
    /// </summary>
    private static (IReadOnlyList<string> Name, IReadOnlyList<string> Words)? SubjectOf(string clause, IReadOnlyList<string> sources)
    {
        if (ArabicText.ArabicRatio(clause) >= 0.4)
        {
            // An Arabic subject is a definite noun, after the verb or before it. A definite word right after it describes it.
            var words = Word().Matches(ArabicText.Normalize(clause)).Select(x => x.Value).Take(4).ToList();
            static bool Definite(string word) => word.Length >= 5 && (word.StartsWith("ال", StringComparison.Ordinal) || word.StartsWith("وال", StringComparison.Ordinal));
            var at = words.FindIndex(Definite);
            if (at is < 0 or > 2) return null;
            var noun = ArabicText.Stem(words[at]);
            return at + 1 < words.Count && words[at + 1].StartsWith("ال", StringComparison.Ordinal) && Definite(words[at + 1])
                ? ([ArabicText.Stem(words[at + 1])], [noun, ArabicText.Stem(words[at + 1])]) : ([noun], [noun]);
        }
        // An English subject comes first. Two words are one name when a source prints them together ("net force").
        var terms = Word().Matches(ArabicText.Normalize(clause)).Select(x => x.Value).SkipWhile(x => x is "the" or "a" or "an" or "each" or "every").Take(2).ToList();
        if (terms.Count < 2 || terms[0].Length < 3) return null;
        var together = terms[0] + " " + terms[1];
        var first = ArabicText.Stem(terms[0]);
        return sources.Any(x => ArabicText.Normalize(x).Contains(together, StringComparison.Ordinal)) 
            ? ([first, ArabicText.Stem(terms[1])], [first, ArabicText.Stem(terms[1])]) : ([first], [first]);
    }
}
