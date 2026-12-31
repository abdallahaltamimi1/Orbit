using System.Text.RegularExpressions;
using Orbit.Ai.Text;

namespace Orbit.Web.Reports.Analysis.Smart;

/// <summary>
/// The steps of AI Reports around the shared checks of <see cref="EvidenceText"/>. A placeholder already guarantees that a number is the server's number.
/// These steps make sure that it is also the number of the right row and of the right thing:
/// <code>
/// "Section 1 had a higher rate than Section 2"  ->  "{{E4.name}} had a higher rate than {{E5.name}}"   (Named)
///                                               ->  E4 is higher than E5, calculated here              (Comparison)
/// </code>
/// </summary>
internal static partial class SmartSentences
{
    /// <summary>The series of the number of students in the scope, and of the number of students on a list such as "students to follow up".</summary>
    public const string Everyone = "students", Listed = "listed";

    [GeneratedRegex(@"\{\{\s*(E\d{1,3})(\.name)?\s*\}\}")] private static partial Regex Placeholder();

    // Needing something is said about the whole sentence. "Late" and "missing" are also names of other figures, so only the words next to the number count.
    private static readonly string[] Needs = Normal("follow", "need", "require", "attention", "at risk", "متابعة", "يحتاج", "تحتاج", "بحاجة"), Lacks = Normal("missing", "late", "ناقص", "متأخر", "تأخر", "لم يسلم");
    private static string[] Normal(params string[] words) => [.. words.Select(ArabicText.Normalize)];
    // Other things a school measures. Written beside a figure they would rename it: a model once called the submission rate "registration rate".
    private static readonly string[] OtherMeasures = Normal("registration", "enrollment", "enrolment", "attendance", "absence", "التسجيل", "الالتحاق", "الحضور", "الغياب");
    [GeneratedRegex(@"\bcompared (?:with|to)\b|\bversus\b|\bvs\b|مقارنة ب|مقابل", RegexOptions.IgnoreCase)] private static partial Regex Against();
    [GeneratedRegex(@"[,،;؛.]|\band\b|(?<!\p{L})و")] private static partial Regex Clauses();

    /// <summary>
    /// The model knows a class only as "Section 1", and often writes just that. The server knows which row it is, so it puts the placeholder of the name there.
    /// Two tables can each have a "Section 1": then the evidence of the sentence decides, and without a clear answer the words stay and the check refuses them.
    /// </summary>
    public static string Named(string text, IReadOnlyCollection<string> evidence, IReadOnlyDictionary<string, EvidenceItem> known)
    {
        // The longest first, so that "Section 1" does not take a part of "Section 12".
        foreach (var rows in known.Values.Where(e => e.Name is not null).GroupBy(Code).OrderByDescending(g => g.Key.Length))
        {
            if (!rows.Key.Any(char.IsDigit)) continue;
            var cited = rows.Where(e => evidence.Contains(e.Id)).ToList();
            var fitting = cited.Count > 0 ? cited : rows.ToList();
            if (fitting.Select(e => e.Name).Distinct().Count() != 1) continue;
            var name = $"{{{{{fitting[0].Id}.name}}}}";
            text = Regex.Replace(text, $@"(?<![\p{{L}}\d])([وفبك]?){Regex.Escape(rows.Key)}(?![\p{{L}}\d])", m => m.Groups[1].Value + name);
            // "for the section": in Arabic the two words are joined, "ل" + "الشعبة" = "للشعبة".
            if (rows.Key.StartsWith("ال", StringComparison.Ordinal)) text = Regex.Replace(text, $@"(?<![\p{{L}}\d])لل{Regex.Escape(rows.Key[2..])}(?![\p{{L}}\d])", _ => "ل" + name);
        }
        return text;
    }

    private static string Code(EvidenceItem item) => item.ModelLabel[(item.ModelLabel.LastIndexOf(" · ", StringComparison.Ordinal) is var at and >= 0 ? at + 3 : 0)..];

    /// <summary>Finds a figure that is given to the wrong row, or that counts something else than the sentence says.</summary>
    public static string? Problem(string text, IReadOnlyDictionary<string, EvidenceItem> known)
    {
        var parts = Placeholder().Matches(text).Where(m => known.ContainsKey(m.Groups[1].Value)).Select(m => (Item: known[m.Groups[1].Value], IsName: m.Groups[2].Success)).ToList();
        var (names, values) = (parts.Where(p => p.IsName).Select(p => p.Item.Name).ToList(), parts.Where(p => !p.IsName).Select(p => p.Item).ToList());
        if (names.Count > 0)
        {
            // "A and B had 80% and 60%" is right when both lists have the same order. Otherwise a figure belongs to the name before it.
            var inOrder = values.All(v => v.Name is not null) && values.Select(v => v.Name).SequenceEqual(names);
            string? open = null, last = null;
            foreach (var (item, isName) in inOrder ? [] : parts)
            {
                if (isName) { open = last = item.Name; continue; }
                if (item.Name is null && open is not null) return $"{{{{{item.Id}}}}} is a figure of the whole scope, not of the row named before it.";
                // "A and B both had 50%": one figure is right for every row that really has the same one.
                if (item.Name is not null && item.Name != (last ?? names[0]) && !known.Values.Any(e => e.Name == (last ?? names[0]) && e.Series == item.Series && e.Source == item.Source && e.Number == item.Number)) return $"{{{{{item.Id}}}}} belongs to another row than the one named with it.";
                open = null;
            }
        }
        static bool Says(string part, string[] words) => ArabicText.Normalize(part) is var normal && words.Any(word => normal.Contains(word, StringComparison.OrdinalIgnoreCase));
        if (OtherMeasures.FirstOrDefault(word => Says(text, [word]) && !known.Values.Any(e => Says(e.ModelLabel, [word]))) is { } other) return $"'{other}' is not one of the figures. Use the name that is written beside the figure.";
        if (values.FirstOrDefault(v => v.Series == Everyone) is { } everyone && values.All(v => v.Series != Listed) && (Says(text, Needs) || Clauses().Split(text).Any(part => EvidenceText.Ids(part).Contains(everyone.Id) && Says(part, Lacks))))
            return "The number of students in the scope counts everyone. It is not the number of students who need something or miss something.";
        // "11 subscribers, compared with 0 accounts" puts two different things side by side. The figure before and the one after must measure the same.
        foreach (Match phrase in Against().Matches(text))
        {
            EvidenceItem? Figure(IEnumerable<string> ids) => ids.Where(known.ContainsKey).Select(id => known[id]).FirstOrDefault(e => e.Number is not null);
            var (left, right) = (Figure(EvidenceText.Ids(text[..phrase.Index]).Reverse()), Figure(EvidenceText.Ids(text[phrase.Index..])));
            if (left is not null && right is not null && left.Series != right.Series) return $"{left.Id} and {right.Id} measure different things and cannot be compared.";
        }
        return null;
    }

    /// <summary>
    /// The comparison a sentence makes, when the model did not list it: the two rows (or the two moments) in the order of the sentence. Which one is higher is
    /// calculated from the figures, and <see cref="EvidenceText.DirectionProblem"/> then compares that with the words. Dates and the size of a change are no side of a
    /// comparison. "Submissions fell by E9" or "fell to E3" shows one side only; the other one is the same measure in the other period.
    /// </summary>
    public static IEnumerable<EvidenceComparison> Comparisons(string text, IReadOnlyDictionary<string, EvidenceItem> known)
    {
        const string Size = ":change";
        var cited = EvidenceText.Ids(text).Where(known.ContainsKey).Select(id => known[id]).Where(e => e.Number is not null).ToList();
        var items = cited.Where(e => !e.Series.EndsWith(Size, StringComparison.Ordinal)).DistinctBy(e => e.Name is null ? e.Id : e.Series + e.Name).ToList();
        var measures = cited.Select(e => e.Series.Replace(Size, "")).Distinct().ToList();
        if (measures is not [var measure]) yield break;
        if (items.Count < 2 && items.All(e => e.Name is null && e.Time is not null))
        {
            var periods = known.Values.Where(e => e.Series == measure && e.Name is null && e.Number is not null).ToList();
            if (periods.Where(e => e.Time == 1).ToList() is [var later] && periods.Where(e => e.Time == 0).ToList() is [var earlier])
                yield return new(later.Id, later.Number > earlier.Number ? "higher" : later.Number < earlier.Number ? "lower" : "equal", earlier.Id);
            yield break;
        }
        if (items is not [{ Number: { } a } first, { Number: { } b } second] || first.Series != second.Series) yield break;
        yield return new(first.Id, a > b ? "higher" : a < b ? "lower" : "equal", second.Id);
        yield return new(second.Id, b > a ? "higher" : b < a ? "lower" : "equal", first.Id);   // "rose from E2 to E1": the later figure comes second in the sentence
    }
}
