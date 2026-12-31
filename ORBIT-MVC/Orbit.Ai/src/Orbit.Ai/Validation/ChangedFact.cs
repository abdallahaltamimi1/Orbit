using System.Text.RegularExpressions;
using Orbit.Ai.Rag;
using Orbit.Ai.Text;

namespace Orbit.Ai.Validation;

/// <summary>
/// Finds a statement that says what one source fact says, with something exchanged: another word of the same source ("in series" where the source has "in
/// parallel"), or the direction of a change ("decreases" where it has "increases"). A comparison of words with a whole passage cannot see it, because the
/// passage has all these words. It gives a doubt, never a refusal: a paraphrase may do the same, and then the correction or the teacher decides.
/// </summary>
public static partial class ChangedFact
{
    [GeneratedRegex(@"(?<=[.!?؟])\s+|\r?\n+")] private static partial Regex SentenceEnd();
    [GeneratedRegex(@"\s*\([^)]{0,20}\)")] private static partial Regex Brackets();
    // The facts of a sentence: "A is measured in x, and B in y", «الأولى هي الألف، والثانية هي الواو».
    [GeneratedRegex(@"[،؛,;:]\s+|\s+(?:and|but|so|because)\s+|\s+(?:لان|لأن|لكن|لأنه|لأنها)\s+", RegexOptions.IgnoreCase)] private static partial Regex FactEnd();

    private const int MinShared = 2;
    private const double MinShare = 0.6;

    /// <summary>What the source says instead, or null.</summary>
    public static string? Find(string statement, IReadOnlyList<string> sources)
    {
        var sentences = sources.SelectMany(x => SentenceEnd().Split(x)).Select(x => Brackets().Replace(x, "").Trim()).Where(x => x.Any(char.IsLetter)).ToList();
        var plain = Brackets().Replace(statement, "");
        return (Swapped(plain, sentences) ?? Turned(plain, sentences) ?? Ending(plain, sources)) is { } said ? $"the source says \"{(said.Length <= 160 ? said : said[..160] + "...")}\"" : FactSupport.Doubt(plain, sources);
    }

    // ---- A word exchanged for another word of the source --------------------------------------------------------------------------------------

    private static string? Swapped(string statement, IReadOnlyList<string> sentences)
    {
        var known = sentences.SelectMany(Terms).Distinct().ToList();
        var facts = sentences.SelectMany(Facts).Select(x => (Text: x, Terms: Terms(x))).ToList();
        foreach (var clause in Facts(statement))
        {
            var said = Terms(clause);
            if (said.Count < MinShared + 1 || facts.Any(x => Missing(said, x.Terms).Count == 0)) continue;
            // One fact with all words but one, and one or two words of its own in that place.
            var close = facts.Select(x => (x.Text, Without: Missing(said, x.Terms), Instead: Missing(x.Terms, said)))
                .Where(x => x.Without.Count == 1 && x.Instead.Count is 1 or 2 && said.Count - 1 >= MinShared && (said.Count - 1.0) / said.Count >= MinShare && known.Any(y => Same(y, x.Without[0])))
                .OrderBy(x => x.Instead.Count).FirstOrDefault();
            if (close.Text is null) continue;
            // The rest of the same sentence may have the word («ما لم», "If the frogs disappear, ..."). It counts unless it stands in a fact of the same form.
            if (sentences.Any(x => Missing(said, Terms(x)).Count == 0 && !Facts(x).Select(Terms).Any(y => y.Any(z => Same(z, close.Without[0])) && said.Count - Missing(said, y).Count >= Math.Max(MinShared, said.Count / 2.0)))) continue;
            return close.Text;
        }
        return null;
    }

    // ---- Another ending of the same Arabic word ----------------------------------------------------------------------------------------------

    [GeneratedRegex(@"\p{L}[\p{L}\u064B-\u0652\u0670]*")] private static partial Regex MarkedWord();

    /// <summary>
    /// A word with a case ending that the source never gives it («العلمَ» where it always writes «العلمُ»), and the word as the source writes it. Words that
    /// either side leaves unmarked are not compared.
    /// </summary>
    public static string? Ending(string text, IReadOnlyList<string> sources)
    {
        static (string Word, char Mark, string Written)? Read(string word)
        {
            var end = word.TrimEnd('\u0651');
            return end.Length > 2 && end[^1] is >= '\u064B' and <= '\u0650' or '\u0652' ? (ArabicText.Normalize(word), end[^1], word) : null;
        }
        var said = MarkedWord().Matches(text).Select(x => Read(x.Value)).OfType<(string Word, char Mark, string Written)>().ToList();
        if (said.Count == 0) return null;
        var known = sources.SelectMany(x => MarkedWord().Matches(x)).Select(x => Read(x.Value)).OfType<(string Word, char Mark, string Written)>().ToLookup(x => x.Word);
        foreach (var x in said)
            if (known[x.Word].ToList() is { Count: > 0 } written && written.All(y => y.Mark != x.Mark)) return written[0].Written;
        return null;
    }

    // ---- A change in the other direction -----------------------------------------------------------------------------------------------------

    // Against ArabicText.Normalize.
    [GeneratedRegex(@"\b(?:increas\p{L}*|ris(?:e|es|en|ing)|grow(?:s|n|ing)?|doubl\p{L}*|larger|greater|bigger|higher|more)\b|(?<!\p{L})(?:و|ف)?(?:[يت]زداد|ازداد\p{L}*|زادت?|[يت]زيد|زياده|اكبر|[يت]رتفع|ارتفع\p{L}*|[يت]تضاعف|تضاعف\p{L}*|اعلي|اكثر)(?!\p{L})")] private static partial Regex Up();
    [GeneratedRegex(@"\b(?:decreas\p{L}*|reduc\p{L}*|fall(?:s|ing)?|halv\p{L}*|smaller|lower|less|fewer)\b|(?<!\p{L})(?:و|ف)?(?:[يت]قل|قلت?|[يت]نقص|نقصت?|نقصان|[يت]نخفض|انخفض\p{L}*|اصغر|اقل|ادني)(?!\p{L})")] private static partial Regex Down();
    [GeneratedRegex(@"\bdirectly\b|(?<!\p{L})طردي\p{L}*")] private static partial Regex Direct();
    [GeneratedRegex(@"\binverse(?:ly)?\b|(?<!\p{L})عكسي(?:ا)?(?!\p{L})")] private static partial Regex Inverse();

    private static string? Turned(string statement, IReadOnlyList<string> sentences)
    {
        var (directions, proportion) = (Directions(statement), Proportion(statement));
        if (directions.Count is 0 or > 2 && proportion == 0) return null;
        var about = Terms(Bare(statement));
        if (about.Count < MinShared) return null;
        var alike = sentences.Select(x => (Text: x, Share: 1 - Missing(about, Terms(x)).Count / (double)about.Count)).Where(x => x.Share >= MinShare && Missing(about, Terms(x.Text)).Count < about.Count - 1)
            .OrderByDescending(x => x.Share).ToList();
        if (alike.Count == 0) return null;
        // "The more A, the less B" and "the less A, the more B" are the same relation, so two directions are compared as a pair.
        static int Way(List<int> x) => x.Aggregate(1, (a, b) => a * b);
        // Only sentences that say as many changes can be compared; of these the ones that share the most words.
        var same = alike.Where(x => proportion != 0 ? Proportion(x.Text) != 0 : Directions(x.Text).Count == directions.Count).ToList();
        if (same.Count == 0) return null;
        var closest = same.Where(x => x.Share >= same[0].Share - 0.001).ToList();
        return closest.Any(x => proportion != 0 ? Proportion(x.Text) == proportion : Way(Directions(x.Text)) == Way(directions)) ? null : closest[0].Text;
    }

    /// <summary>1 for every word such as "increases", "larger", -1 for every word such as "decreases", "smaller", in the order of the text.</summary>
    public static List<int> Directions(string text)
    {
        var plain = ArabicText.Normalize(text);
        return Up().Matches(plain).Select(x => (x.Index, Way: 1)).Concat(Down().Matches(plain).Select(x => (x.Index, Way: -1))).OrderBy(x => x.Index).Select(x => x.Way).ToList();
    }
    private static int Proportion(string text) => ArabicText.Normalize(text) is var plain && Direct().IsMatch(plain) ? 1 : Inverse().IsMatch(plain) ? -1 : 0;
    private static string Bare(string text) => Inverse().Replace(Direct().Replace(WithoutDirections(text), " "), " ");
    /// <summary>The normalized text without the words that <see cref="Directions"/> counts.</summary>
    public static string WithoutDirections(string text) => Down().Replace(Up().Replace(ArabicText.Normalize(text), " "), " ");

    // ---- Words ------------------------------------------------------------------------------------------------------------------------------

    private static List<string> Facts(string text) => FactEnd().Split(text).Select(x => x.Trim(' ', '.', '!', '?', '؟')).Where(x => x.Any(char.IsLetterOrDigit)).ToList();
    // Repeated words stay: «في جملة «العلم نافع» الخبر هو نافع» and «... الخبر هو العلم» differ only in how often each word stands there.
    private static List<string> Terms(string text) => ArabicText.Tokenize(text).Where(x => x.Length >= 2 || char.IsDigit(x[0])).ToList();
    private static bool Same(string a, string b) => char.IsDigit(a[0]) || char.IsDigit(b[0]) ? a == b : SourceSupport.StemsMatch(a, b);
    private static List<string> Missing(IReadOnlyList<string> of, IReadOnlyList<string> from)
    {
        var left = from.ToList();
        return of.Where(x => left.FindIndex(y => Same(x, y)) is var at && (at < 0 || Take(at))).ToList();
        bool Take(int at) { left.RemoveAt(at); return false; }
    }
}
