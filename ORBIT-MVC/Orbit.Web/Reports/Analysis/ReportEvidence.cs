using System.Globalization;
using System.Text.RegularExpressions;
using Orbit.Ai.Text;

namespace Orbit.Web.Reports.Analysis;

public enum EvidenceRank { None, Highest, Lowest }

/// <summary>
/// One calculated figure. The model sees <see cref="Id"/> and <see cref="ModelLabel"/>, where a person is only "Student 2"; the page shows
/// <see cref="Label"/> with the real name. So a name never leaves the server.
/// </summary>
public sealed record EvidenceItem(string Id, string Label, string ModelLabel, string Value)
{
    /// <summary>The real name behind the figure. The model may ask for it as {{E1.name}}; the server puts it in.</summary>
    public string? Name { get; init; }
    public decimal? Number { get; init; }
    /// <summary>What was measured. Only figures of the same series may be compared: a rate says nothing about a count.</summary>
    public string Series { get; init; } = "";
    /// <summary>Earlier or later, when the figure belongs to a moment.</summary>
    public int? Time { get; init; }
    public EvidenceRank Rank { get; init; }
    public string? Source { get; init; }
    /// <summary>The figure stays in ORBIT: it is about one person or a very small group, so no model outside may get it.</summary>
    public bool Inside { get; init; }
}

/// <summary>A figure with no data behind it, with the text for the page and the one for the model (without names).</summary>
public sealed record MissingFigure(string Label, string ModelLabel);

/// <summary>Every figure collected for one answer. Nothing outside this list can appear in the answer as a number.</summary>
public sealed class EvidenceBook
{
    public const int Limit = 80;
    private readonly List<EvidenceItem> items = [];
    public IReadOnlyList<EvidenceItem> Items => items;
    /// <summary>Figures that could not be calculated because nothing is recorded. They are named, and never turned into 0.</summary>
    public List<MissingFigure> Missing { get; } = [];

    public EvidenceItem Add(string label, string modelLabel, string value, Func<EvidenceItem, EvidenceItem>? more = null)
    {
        var item = new EvidenceItem($"E{items.Count + 1}", label, modelLabel, value);
        items.Add(item = more?.Invoke(item) ?? item);
        return item;
    }

    /// <summary>Marks the figures added since <paramref name="from"/> that fit as ones that stay in ORBIT.</summary>
    public void KeepInside(int from, Func<EvidenceItem, bool> which)
    {
        for (var i = from; i < items.Count; i++) if (which(items[i])) items[i] = items[i] with { Inside = true };
    }
}

/// <summary>Turns a finished report into figures. It reads the report's own values and adds no calculation except a difference and a rank.</summary>
internal static class ReportFigures
{
    /// <param name="order">"highest", "lowest" or both.</param>
    /// <param name="listShort">Lists every row when there are few, instead of only the first and last ones.</param>
    public static void Add(EvidenceBook book, ReportResult report, string? measure, int top, string order = "both", bool listShort = false, string? source = null)
    {
        var c = report.Context;
        // Facts about a person or a class are words, not figures, and could hold a name.
        foreach (var fact in report.View.Facts.Where(IsFigure))
        {
            if (fact.Value is null) { book.Missing.Add(new(source is null ? fact.Label : $"{source}: {fact.Label}", fact.Label)); continue; }
            book.Add(fact.Label, fact.Label, ReportExport.Text(fact.Value, fact.Kind) + (fact.Note is null ? "" : $" ({fact.Note})"), e => e with { Number = Number(fact.Value), Series = fact.Key, Source = source });
        }

        if (measure is not null && report.View.Columns.FirstOrDefault(column => column.Key == measure) is { } column && report.View.Columns[0] is var subject)
        {
            var ranked = report.AllRows.Where(row => row.Values.GetValueOrDefault(measure) is not null).OrderByDescending(row => Number(row.Values[measure])).ToList();
            var (max, min) = ranked.Count < 2 ? (null, null) : (Number(ranked[0].Values[measure]), Number(ranked[^1].Values[measure]));
            void AddRows(IEnumerable<ReportRow> rows, string? rank)
            {
                foreach (var row in rows)
                {
                    var name = ReportExport.Text(row.Values.GetValueOrDefault(subject.Key), subject.Kind);
                    // A person, and any text people typed themselves, is replaced by a number for the model.
                    var code = subject.Kind == ReportValueKind.Date ? name : $"{subject.Label} {ranked.IndexOf(row) + 1}";
                    var counts = column.CountColumn is null ? "" : $" ({row.Values.GetValueOrDefault(column.CountColumn)}/{row.Values.GetValueOrDefault(column.TotalColumn!)})";
                    var number = Number(row.Values[measure]);
                    var start = rank is null ? "" : rank + " · ";
                    book.Add($"{start}{column.Label} · {name}", $"{start}{column.Label} · {code}", ReportExport.Text(row.Values[measure], column.Kind) + counts, e => e with
                    {
                        Name = name, Number = number, Series = measure, Source = source, Rank = max == min ? EvidenceRank.None : number == max ? EvidenceRank.Highest : number == min ? EvidenceRank.Lowest : EvidenceRank.None
                    });
                }
            }
            if (listShort && ranked.Count <= top * 2) AddRows(ranked, null);
            else
            {
                // With few rows the highest and the lowest would be the same ones.
                var take = Math.Min(top, ranked.Count / 2);
                if (order != "lowest") AddRows(ranked.Take(take), c.T("الأعلى", "Highest"));
                if (order != "highest") AddRows(ranked.TakeLast(take), c.T("الأدنى", "Lowest"));
            }
        }

        foreach (var chart in report.View.Charts.Where(chart => chart.Type == "line" && chart.Categories.Count > 1))
            foreach (var series in chart.Series.Where(s => s.Values[0] is not null && s.Values[^1] is not null))
            {
                var (first, last, key) = (series.Values[0]!.Value, series.Values[^1]!.Value, $"{chart.Id}:{series.Name}");
                book.Add($"{series.Name} · {chart.Categories[0]}", $"{series.Name} · {c.T("البداية", "start")}", ReportExport.Text(first, ReportValueKind.Number), e => e with { Name = chart.Categories[0], Number = first, Series = key, Time = 0, Source = source });
                book.Add($"{series.Name} · {chart.Categories[^1]}", $"{series.Name} · {c.T("النهاية", "end")}", ReportExport.Text(last, ReportValueKind.Number), e => e with { Name = chart.Categories[^1], Number = last, Series = key, Time = 1, Source = source });
                book.Add($"{series.Name} · {c.T("التغير", "Change")}", $"{series.Name} · {c.T("التغير", "Change")}", Signed(last - first), e => e with { Number = last - first, Series = key + ":change", Source = source });
            }
    }

    public static bool IsFigure(ReportFact fact) => fact.Kind is ReportValueKind.Number or ReportValueKind.Percent;
    public static decimal? Number(object? value) => value is null ? null : Convert.ToDecimal(value, CultureInfo.InvariantCulture);
    public static string Signed(decimal value) => value.ToString("+0.##;-0.##;0", CultureInfo.InvariantCulture);
}

/// <summary>A comparison the model claims. The server calculates it again from the figures.</summary>
public sealed record EvidenceComparison(string Left, string Relation, string Right);

/// <summary>
/// Checks a sentence written by a model before anybody sees it. A number may come only from a placeholder, a direction ("higher", "fell") only from a
/// comparison that is true in the figures, and a sentence may not explain causes or judge a student. Problem returns the reason, or null when it is good.
/// </summary>
internal static partial class EvidenceText
{
    [GeneratedRegex(@"\{\{\s*(E\d{1,3})(\.name)?\s*\}\}")] private static partial Regex Placeholder();
    [GeneratedRegex(@"[^\p{L}]+")] private static partial Regex NotLetters();

    private static HashSet<string> Words(string list) => ArabicText.Normalize(list).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
    // "one" is missing on purpose: it is mostly a pronoun.
    private static readonly HashSet<string> NumberWords = Words("two three four five six seven eight nine ten eleven twelve twenty thirty forty fifty sixty seventy eighty ninety dozen hundred thousand million half third thirds quarter quarters double doubled twice triple tripled majority " +
        "اثنان اثنين اثنتان اثنتين طالبان طالبين ثلاثة ثلاث أربعة أربع خمسة خمس ستة ست سبعة سبع ثمانية ثماني تسعة تسع عشرة عشر عشرون عشرين ثلاثون ثلاثين أربعون أربعين خمسون خمسين ستون ستين سبعون سبعين ثمانون ثمانين تسعون تسعين مئة مائة مئتان مئتين ألف آلاف نصف ثلث ثلثا ثلثي ربع ضعفي ضعفا أضعاف تضاعف تضاعفت مضاعف معظم غالبية أغلبية أغلب");
    private static readonly HashSet<string> Rise = Words("increase increased increases increasing rise rose rises rising grew growth grown improved improves improvement climbed gained ارتفع ارتفعت ارتفاع زاد زادت زيادة ازداد ازدادت ازدياد تحسن تحسنت نما نمت نمو");
    private static readonly HashSet<string> Fall = Words("decrease decreased decreases decreasing fall fell falls falling fallen drop dropped drops declined decline declines declining shrank reduced lost انخفض انخفضت انخفاض تراجع تراجعت هبط هبطت هبوط نقص نقصت تناقص تدنى تدنت");
    private static readonly HashSet<string> More = Words("higher more greater larger above better exceeds exceeded exceed outperformed أكبر أفضل يفوق تفوق تتجاوز يتجاوز");
    private static readonly HashSet<string> Less = Words("lower less fewer smaller below worse behind أصغر أسوأ دون");
    private static readonly HashSet<string> Highest = Words("highest most best largest greatest top الأعلى الأكثر الأكبر الأفضل");
    private static readonly HashSet<string> Lowest = Words("lowest least worst fewest smallest bottom الأقل الأدنى الأصغر الأسوأ");
    // In Arabic the same word means "higher" before من and "the highest" otherwise.
    private static readonly HashSet<string> ArabicMore = Words("أعلى أكثر أكبر أفضل"), ArabicLess = Words("أقل أدنى أصغر أسوأ");
    private static readonly HashSet<string> Not = Words("not no never without neither nor didn doesn isn wasn لم لا ليس ليست لن غير بدون");
    private static readonly string[] Explains = [.. new[] { "because", "due to", "caused by", "as a result of", "reason for", "owing to", "thanks to", "learning difficult", "learning disabilit", "struggl", "weak student", "lazy", "unmotivated", "not interested", "careless",
        "بسبب", " لأن", "نتيجة ل", "يعود إلى", "يرجع إلى", "تعود إلى", "ترجع إلى", "صعوبات تعلم", "صعوبات التعلم", "يعاني", "تعاني", "كسول", "مهمل", "ضعيف", "غير مهتم" }.Select(ArabicText.Normalize)];

    public static IEnumerable<string> Ids(string text) => Placeholder().Matches(text).Select(m => m.Groups[1].Value);

    public static string? Problem(string? text, IReadOnlyDictionary<string, EvidenceItem> known, int maximum = 800)
    {
        if (string.IsNullOrWhiteSpace(text)) return "A sentence is empty.";
        if (text.Length > maximum) return $"A sentence is longer than {maximum} characters.";
        foreach (Match m in Placeholder().Matches(text))
        {
            if (!known.TryGetValue(m.Groups[1].Value, out var item)) return $"{m.Value} does not exist.";
            if (m.Groups[2].Success && item.Name is null) return $"{m.Value}: this figure has no name.";
        }
        var own = Placeholder().Replace(text, " ");
        if (own.Any(char.IsNumber)) return "A number was written directly. Use its placeholder.";
        if (own.IndexOfAny(['{', '}', '<', '>', '%', '٪']) >= 0) return "Only plain text and placeholders such as {{E1}} are allowed. A percent sign is part of the figure.";
        if (Tokens(own).FirstOrDefault(NumberWords.Contains) is { } word) return $"The amount '{word}' was written as a word. Use a placeholder.";
        var normal = ArabicText.Normalize(" " + own);
        if (Explains.FirstOrDefault(x => normal.Contains(x, StringComparison.Ordinal)) is { } phrase) return $"'{phrase.Trim()}' states a cause or judges a person. The figures do not show that.";
        return null;
    }

    /// <summary>Checks the direction words of a sentence against the figures.</summary>
    /// <param name="cited">The figures the sentence rests on, for "highest" and "lowest".</param>
    public static string? DirectionProblem(string text, EvidenceComparison? compare, IReadOnlyCollection<EvidenceItem> cited, IReadOnlyDictionary<string, EvidenceItem> known)
    {
        var words = Tokens(Placeholder().Replace(text, " "));
        bool rise = words.Any(Rise.Contains), fall = words.Any(Fall.Contains), more = words.Any(More.Contains), less = words.Any(Less.Contains), high = words.Any(Highest.Contains), low = words.Any(Lowest.Contains);
        for (var i = 0; i < words.Count; i++)
        {
            var than = words.Skip(i + 1).Take(4).Contains("من");
            if (ArabicMore.Contains(words[i])) { if (than) more = true; else if (!More.Contains(words[i])) high = true; }
            if (ArabicLess.Contains(words[i])) { if (than) less = true; else if (!Less.Contains(words[i])) low = true; }
        }
        // "Did not rise" says the opposite of the word. A negation elsewhere in the sentence is about something else.
        bool Direction(string word) => new[] { Rise, Fall, More, Less, Highest, Lowest, ArabicMore, ArabicLess }.Any(list => list.Contains(word));
        if (words.Where((word, i) => Direction(word) && words.Skip(Math.Max(0, i - 3)).Take(Math.Min(i, 3)).Any(Not.Contains)).Any()) return "Do not combine a negation with a comparison.";
        if (high && !cited.Any(e => e.Rank == EvidenceRank.Highest)) return "'Highest' needs the figure of the highest row in evidence.";
        if (low && !cited.Any(e => e.Rank == EvidenceRank.Lowest)) return "'Lowest' needs the figure of the lowest row in evidence.";

        var (up, down) = (rise || more, fall || less);
        if (up && down) return "Use one direction per sentence.";
        if (compare is null) return up || down ? "A sentence with a direction (higher, fell, ...) needs compare." : null;
        if (!known.TryGetValue(compare.Left, out var left) || !known.TryGetValue(compare.Right, out var right)) return "compare names a figure that does not exist.";
        if (left.Number is not { } a || right.Number is not { } b || left.Series != right.Series || left.Id == right.Id) return "compare needs two figures that measure the same thing.";
        var actual = a > b ? "higher" : a < b ? "lower" : "equal";
        if (compare.Relation != actual) return $"compare is wrong: {left.Id} is {actual} than {right.Id}.";
        if (up && actual != "higher" || down && actual != "lower") return "The sentence and compare have different directions.";
        if ((rise || fall) && !(left.Time > right.Time)) return "A change over time needs the later figure as left and the earlier one as right.";
        // "A is higher than B": the first figure in the sentence must be the one that is higher.
        if ((more || less) && !rise && !fall && Ids(text).FirstOrDefault(id => id == left.Id || id == right.Id) is { } first && first != left.Id) return "Name the left figure of compare first.";
        return null;
    }

    public static string Fill(string text, IReadOnlyDictionary<string, EvidenceItem> known) =>
        Placeholder().Replace(text, m => m.Groups[2].Success ? known[m.Groups[1].Value].Name! : known[m.Groups[1].Value].Value).Trim();

    private static List<string> Tokens(string text)
    {
        var tokens = NotLetters().Split(ArabicText.Normalize(text)).Where(t => t.Length > 0).ToList();
        // "وارتفعت" is "and rose": the joined "and" or "so" is taken off when the rest is a word of the lists.
        return tokens.Select(t => t.Length > 3 && t[0] is 'و' or 'ف' && Known(t[1..]) ? t[1..] : t).ToList();
    }

    private static bool Known(string word) => new[] { NumberWords, Rise, Fall, More, Less, Highest, Lowest, ArabicMore, ArabicLess }.Any(list => list.Contains(word));
}
