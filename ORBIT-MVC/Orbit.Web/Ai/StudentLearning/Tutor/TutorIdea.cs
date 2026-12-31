using System.Text.RegularExpressions;
using Orbit.Ai.Text;

namespace Orbit.Web.Ai.StudentLearning.Tutor;

/// <summary>
/// The exact idea a question checks: how one quantity follows another while the third stays constant. "F = m a" holds two different ideas
/// about acceleration (with force, and with mass), so the relation alone is not enough to ask about the same thing again.
/// Quantities are the symbols of the relation: F, m, a, W, d, v, t, P.
/// </summary>
public sealed partial record TutorIdea(string Relation, string Cause, string Effect, string Constant)
{
    // The quantity that a question about two of them asks for comes first.
    private static readonly (string Relation, string[] Quantities)[] Known =
        [("F = m a", ["a", "F", "m"]), ("W = F d", ["W", "F", "d"]), ("v = d / t", ["d", "t", "v"]), ("P = W / t", ["P", "W", "t"])];

    private static readonly string[] Symbols = ["F", "m", "a", "d", "v", "t", "W", "P"];

    private const string Before = @"(?<!\p{L})(?:و|ف)?(?:لل|ل|ب|ك)?(?:ال)?", After = @"(?!\p{L})";
    [GeneratedRegex(Before + @"(?:(?<F>قو(?:ه|ته|تها)|forces?)|(?<m>كتل(?:ه|ته|تها|تهما)|mass(?:es)?)|(?<a>تسارع(?:ه|ها|هما|ا)?|accelerat\w*)" +
        @"|(?<d>مساف(?:ه|ته|تها)|ازاح(?:ه|ته|تها)|distances?|displacements?)|(?<v>سرع(?:ه|ته|تها)|speeds?|velocit(?:y|ies))|(?<t>زمن(?:ه|ها|ا)?|time)" +
        @"|(?<W>شغل(?:ه|ها|ا)?|work)|(?<P>(?<=ال|لل)قدره|قدرت(?:ه|ها)|power))" + After)]
    private static partial Regex Quantity();
    [GeneratedRegex(@"(?<!\p{L})(?:(?:و|ب)?ثبات|ثبوت|نفس|نفسها|نفسه|ثابت(?:ه|ا)?|كما\s+ه[يو]|constant|same|fixed|unchanged)(?!\p{L})")] private static partial Regex ConstantWord();
    // "in the direction of the force" does not make force one of the quantities that the question compares.
    [GeneratedRegex(@"(?:ب|في\s+)?(?:نفس\s+)?اتجاه(?:ها|ه)?(?:\s+(?:ال)?(?:قوه|حركه|تسارع)(?:\s+المحصله)?)?|(?:in\s+)?(?:the\s+)?(?:same\s+)?direction(?:\s+(?:of|as)\s+(?:the\s+|its\s+)?(?:net\s+)?\w+)?")] private static partial Regex Direction();
    [GeneratedRegex(@"زاد|زياد|زداد|زيد|يقل|تقل|نقص|ضعف|ضاعف|علاق|طردي|عكسي|تغير|يحدث|اكبر|اصغر|اكثر|اقل|\b(?:more|less|larger|smaller|greater|doubl\w*|triple\w*|half|halv\w*|increas\w*|decreas\w*|proportion\w*|relat\w*|chang\w*|happens?)\b")] private static partial Regex Change();
    // Nothing moves, or a result of zero: a different idea from proportion.
    [GeneratedRegex(@"صفر|(?:لا|لم)\s+[يت]تحرك|\bzero\b|not\s+move")] private static partial Regex Zero();

    /// <summary>The idea in a question and its verified answer, or null when it cannot be read with certainty.</summary>
    public static TutorIdea? Detect(string question, string? expected)
    {
        var text = Direction().Replace(ArabicText.Normalize(TutorText.Clean(question) + " . " + TutorText.Clean(expected ?? "")), " ");
        if (!Change().IsMatch(text) || Zero().IsMatch(text)) return null;
        var found = Quantity().Matches(text).Select(m => (Symbol: Symbols.First(s => m.Groups[s].Success), m.Index, End: m.Index + m.Length)).ToList();
        var constants = new HashSet<string>();
        foreach (Match word in ConstantWord().Matches(text))
        {
            // "constant mass", «نفس القوة»: directly after the word. Otherwise the nearest quantity before it: "the mass stays the same".
            var next = found.FirstOrDefault(q => q.Index >= word.Index + word.Length && text[(word.Index + word.Length)..q.Index].Trim() is "" or "net" or "resultant");
            var previous = found.LastOrDefault(q => q.End <= word.Index && word.Index - q.End <= 30);
            if ((next.Symbol ?? previous.Symbol) is { } symbol) constants.Add(symbol);
        }
        var changing = found.Select(q => q.Symbol).Distinct().Where(s => !constants.Contains(s)).ToList();
        if (changing.Count != 2) return null;
        foreach (var (relation, quantities) in Known)
        {
            if (!changing.All(quantities.Contains) || !constants.All(quantities.Contains)) continue;
            var effect = quantities.First(changing.Contains);
            return new(relation, changing.First(s => s != effect), effect, quantities.First(s => !changing.Contains(s)));
        }
        return null;
    }

    public bool Same(TutorIdea? other) => other is not null && other.Relation == Relation && other.Constant == Constant;
}
