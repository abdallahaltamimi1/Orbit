using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Orbit.Ai.Text;

namespace Orbit.Web.Ai.Records;

/// <summary>
/// Checks an AI-worded answer against the records it was given, and substitutes the real values.
///
/// The model never writes a value itself. It writes PLACEHOLDERS - {{r2.name}}, {{r2.absent}}, {{f.total}}, {{count}} - and the server puts
/// the values in. So a name, number, date or status in the final answer is always copied from the returned record. The answer is refused
/// (and the plain, deterministic result is shown instead) when:
///   - a placeholder points at a row, column or figure that does not exist;
///   - the model's own words contain a digit (Western or Arabic-Indic), braces, a link or markup;
///   - the model's own words repeat a value from the records instead of using its placeholder (that is how a name gets attached to the
///     wrong row), or name a person from the caller's scope that the answer does not take from the records;
///   - one sentence mixes values of two different rows (a relationship the records do not state).
/// </summary>
public static partial class RecordAnswerValidator
{
    [GeneratedRegex(@"\{\{\s*(?:r(?<row>\d{1,3})\.(?<col>[A-Za-z][A-Za-z0-9_]*)|f\.(?<fact>[A-Za-z][A-Za-z0-9_]*)|(?<count>count))\s*\}\}")]
    private static partial Regex Placeholder();
    [GeneratedRegex(@"[.!?؟؛;\n]+")] private static partial Regex SentenceBreak();

    public sealed record Verdict(bool Valid, string Text, string? Problem);

    /// <param name="knownNames">Names of real people known to ORBIT (students, teachers, accounts), read from the database. None of their words
    /// may appear in the model's own text: a person is named only through a placeholder of the returned records.</param>
    /// <param name="question">The person's question: its own words (for example a name they typed) are not treated as invented names.</param>
    public static Verdict Check(string answer, RecordResult result, IReadOnlyCollection<string>? knownNames = null, string? question = null, int maxChars = 700)
    {
        var text = (answer ?? "").Trim();
        if (text.Length == 0) return new(false, "", "empty");
        if (text.Length > maxChars) return new(false, "", "too long");
        // An empty result is stated by the backend, never by the model (see RecordAssistant); and an answer about returned records must take
        // its content from them: without a single placeholder it can only be the model's own claim (for example "there is no data").
        if (result.IsEmpty) return new(false, "", "empty results are stated by the backend");
        if (!Placeholder().IsMatch(text)) return new(false, "", "the answer does not use the returned records");

        // 1. Every placeholder resolves; one sentence uses at most one row. Sentence ends are found on a copy where each placeholder is masked,
        //    so the dot inside "r1.name" never splits a sentence.
        var placeholders = Placeholder().Matches(text).ToList();
        var masked = Placeholder().Replace(text, m => new string('x', m.Length));
        var breaks = SentenceBreak().Matches(masked).Select(b => b.Index).ToList();
        var rowsBySentence = new Dictionary<int, HashSet<int>>();
        foreach (var m in placeholders)
        {
            if (m.Groups["row"].Success)
            {
                var row = int.Parse(m.Groups["row"].Value, CultureInfo.InvariantCulture);
                if (row < 1 || row > result.Rows.Count || !result.Rows[row - 1].ContainsKey(m.Groups["col"].Value)) return new(false, "", "unknown placeholder");
                var sentence = breaks.Count(b => b < m.Index);
                (rowsBySentence.TryGetValue(sentence, out var set) ? set : rowsBySentence[sentence] = []).Add(row);
            }
            else if (m.Groups["fact"].Success && result.Facts.All(f => f.Key != m.Groups["fact"].Value)) return new(false, "", "unknown placeholder");
        }
        if (rowsBySentence.Values.Any(rows => rows.Count > 1)) return new(false, "", "one sentence mixes two records");

        // 2. The model's own words: no digits, no braces, no links or markup.
        var literal = Placeholder().Replace(text, " ");
        if (literal.Any(char.IsDigit)) return new(false, "", "a number not taken from the records");
        if (literal.IndexOfAny(['{', '}', '<', '>']) >= 0 || literal.Contains("http", StringComparison.OrdinalIgnoreCase) || literal.Contains("](", StringComparison.Ordinal))
            return new(false, "", "markup");

        // 3. No value written out by hand: names, statuses, dates and labels of the records come only through placeholders.
        var literalWords = Words(literal);
        var literalKey = " " + string.Join(' ', literalWords) + " ";
        var values = result.Rows.SelectMany(r => result.Columns.Where(c => c.Kind is not RecordValueKind.Number).Select(c => r.TryGetValue(c.Key, out var v) ? v : ""));
        foreach (var value in values)
        {
            var words = Words(value);
            if (words.Count == 0 || words.Sum(w => w.Length) < 3) continue;
            if (literalKey.Contains(" " + string.Join(' ', words) + " ", StringComparison.Ordinal)) return new(false, "", "a value written without its placeholder");
        }

        // 4. No person named in the model's own words. Any word of a real person's name (from the returned rows, or any person ORBIT knows) means
        //    a name the backend did not supply in that place: refused, even a first name alone, and even when the person typed it (a typed name
        //    written next to another row's value would attach it to the wrong person).
        var personWords = result.Rows.SelectMany(r => result.Columns.Where(c => c.Kind == RecordValueKind.Person).Select(c => r.GetValueOrDefault(c.Key, "")))
            .Concat(knownNames ?? []).SelectMany(Words).Where(w => w.Length >= 3).ToHashSet(StringComparer.Ordinal);
        // Arabic joins a one-letter conjunction or preposition to the next word («وسارة», «لسارة»): that letter is looked through.
        static bool Prefixed(string w) => w.Length > 3 && "وفبل".Contains(w[0]);
        if (literalWords.Any(w => personWords.Contains(w) || (Prefixed(w) && personWords.Contains(w[1..])))) return new(false, "", "a person named without the records");

        // 5. An unknown proper name in English: a capitalized word inside a sentence that is neither in the question nor in the result's own
        //    labels (title, columns, figures, scope). Words at the start of a sentence and acronyms are ordinary.
        var allowed = Words(string.Join(' ', new[] { question ?? "", result.TitleEn, result.TitleAr, result.ScopeEn ?? "", result.ScopeAr ?? "" }
            .Concat(result.Columns.SelectMany(c => new[] { c.LabelEn, c.LabelAr })).Concat(result.Facts.SelectMany(f => new[] { f.LabelEn, f.LabelAr })))).ToHashSet(StringComparer.Ordinal);
        foreach (var sentence in SentenceBreak().Split(Placeholder().Replace(text, " , ")))
        {
            var tokens = Regex.Matches(sentence, @"[\p{L}][\p{L}'’\-]*").Select(m => m.Value).ToList();
            foreach (var token in tokens.Skip(1))
                if (char.IsUpper(token[0]) && token.Skip(1).Any(char.IsLower) && !allowed.Contains(Words(token).FirstOrDefault() ?? ""))
                    return new(false, "", "an unknown name");
        }

        // 6. Substitute.
        var filled = Placeholder().Replace(text, m =>
            m.Groups["count"].Success ? RecordArgs.Number(result.TotalRows)
            : m.Groups["fact"].Success ? result.Facts.First(f => f.Key == m.Groups["fact"].Value).Value
            : result.Rows[int.Parse(m.Groups["row"].Value, CultureInfo.InvariantCulture) - 1][m.Groups["col"].Value]);
        return new(true, filled, null);
    }

    private static List<string> Words(string text) =>
        Regex.Matches(ArabicText.Normalize(text ?? ""), @"[\p{L}\p{N}]+").Select(m => m.Value).ToList();
}

/// <summary>The plain answer shown when the AI wording is not used. Built only from the result.</summary>
public static class RecordText
{
    public static string Deterministic(RecordResult r, string language)
    {
        var ar = language == "ar";
        var sb = new StringBuilder();
        if (r.Lead(language) is { } lead) sb.Append(lead).Append('\n');
        sb.Append(r.Title(language)).Append(": ");
        if (r.Columns.Count > 0 || r.Facts.Count == 0) sb.Append(r.TotalRows == 0 ? (ar ? "لا توجد سجلات مطابقة." : "no matching records.")
            : ar ? $"{RecordArgs.Number(r.TotalRows)} {(r.TotalRows % 100 is >= 3 and <= 10 ? "سجلات" : "سجل")}." : $"{RecordArgs.Number(r.TotalRows)} record{(r.TotalRows == 1 ? "" : "s")}.");
        foreach (var fact in r.Facts) sb.Append(' ').Append(fact.Label(language)).Append(": ").Append(fact.Value).Append('.');
        if (r.IsEmpty && r.Scope(language) is { } scope) sb.Append(" (").Append(scope).Append(')');
        return sb.ToString();
    }

    /// <summary>"Showing 1-25 of 120 ..." so a paged or capped result is never silently cut.</summary>
    public static string? PageNotice(RecordResult r, string language)
    {
        if (!r.HasMore && r.Page == 1) return null;
        return language == "ar"
            ? $"يعرض السجلات {RecordArgs.Number(r.FirstRow)}–{RecordArgs.Number(r.LastRow)} من {RecordArgs.Number(r.TotalRows)}." + (r.HasMore ? " اطلب المزيد أو ضيّق البحث (مثلًا حسب الشعبة أو التاريخ)." : "")
            : $"Showing records {RecordArgs.Number(r.FirstRow)}–{RecordArgs.Number(r.LastRow)} of {RecordArgs.Number(r.TotalRows)}." + (r.HasMore ? " Ask for more, or narrow it down (for example by class or date)." : "");
    }
}
