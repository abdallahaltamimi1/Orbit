using System.Text.RegularExpressions;
using System.Text.Json;
using Orbit.Ai.Calculation;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Text;

namespace Orbit.Ai.Rag;

/// <summary>
/// Conservative checks for cited answers. This rejects unsupported quantities and equations;
/// word overlap is a screening signal, not proof that a scientific claim is true.
/// </summary>
public static partial class ClaimSupport
{
    [GeneratedRegex(@"\[S(\d+)\]")] private static partial Regex Marker();
    [GeneratedRegex(@"(?<![\p{L}\p{N}])\d+(?:[.,٫]\d+)?(?:[eE][+-]?\d+)?")] private static partial Regex Number();
    [GeneratedRegex(@"(?<=[.!?؟])\s+|\r?\n+")] private static partial Regex Sentence();

    public static bool HasSupportedClaims(string answer, string question, IReadOnlyList<string> citedChunks, string language)
        => Check(answer, question, citedChunks.Select(text => (IReadOnlyList<string>)[text]).ToList());

    public static bool HasSupportedClaims(string answer, string question, IReadOnlyList<RetrievedChunk> citedChunks)
        => Check(answer, question, citedChunks.Select(chunk =>
            IsUnansweredMultipleChoice(chunk.Chunk.Text) ? (IReadOnlyList<string>)[] : RegionSpans(chunk)).ToList());

    private static bool IsUnansweredMultipleChoice(string text)
    {
        var normalized = ArabicText.Normalize(text);
        if (!normalized.Contains('?') && !normalized.Contains('؟')) return false;
        if (normalized.Contains("الاجابه الصحيحه") || normalized.Contains("answer key", StringComparison.OrdinalIgnoreCase))
            return false;
        var arabicOptions = Regex.Matches(normalized, @"(?:^|\s)[ابجد]\s*[.)]", RegexOptions.Multiline).Count;
        var englishOptions = Regex.Matches(normalized, @"(?:^|\s)[A-D]\s*[.)]",
            RegexOptions.Multiline | RegexOptions.IgnoreCase).Count;
        return arabicOptions >= 3 || englishOptions >= 3;
    }

    private static bool Check(string answer, string question, IReadOnlyList<IReadOnlyList<string>> sources)
    {
        if (sources.Count == 0 || string.IsNullOrWhiteSpace(answer)) return false;
        var questionNumbers = Numbers(question);
        foreach (var sentence in Sentence().Split(answer).Where(s => !string.IsNullOrWhiteSpace(s)))
        {
            var indices = Marker().Matches(sentence).Select(m => int.Parse(m.Groups[1].Value))
                .Where(n => n >= 1 && n <= sources.Count).Distinct().ToArray();
            if (indices.Length == 0) return false;
            var text = Marker().Replace(sentence, "");
            var spans = indices.SelectMany(n => sources[n - 1]);
            if (!spans.Any(evidence => Supports(text, evidence, questionNumbers))) return false;
        }
        return true;
    }

    private static bool Supports(string text, string evidence, HashSet<string> questionNumbers)
    {
        if (!Numbers(text).All(n => questionNumbers.Contains(n) || Numbers(evidence).Contains(n) ||
                IsVerifiedArithmeticResult(n, text))) return false;
        if (HasUnverifiedEquation(text, evidence)) return false;
        var terms = ArabicText.Tokenize(text).Where(t => t.Length >= 3 && !decimal.TryParse(t, out _)).ToList();
        if (terms.Count < 3) return true;
        var sourceTerms = new HashSet<string>(ArabicText.Tokenize(evidence));
        return terms.Count(t => sourceTerms.Contains(t)) / (double)terms.Count >= 0.55;
    }

    internal static IReadOnlyList<string> RegionSpans(RetrievedChunk retrieved)
    {
        var chunk = retrieved.Chunk;
        if (string.IsNullOrWhiteSpace(chunk.RegionMetadata)) return [chunk.Text];
        try
        {
            using var document = JsonDocument.Parse(chunk.RegionMetadata);
            var spans = new List<(int Page, int Region, int Start, int Length)>();
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (!item.TryGetProperty("TextStart", out var startElement) ||
                    !item.TryGetProperty("TextLength", out var lengthElement)) return [];
                var start = startElement.GetInt32();
                var length = lengthElement.GetInt32();
                if (start < 0 || length <= 0 || length > chunk.Text.Length || start > chunk.Text.Length - length) return [];
                spans.Add((item.GetProperty("Page").GetInt32(), item.GetProperty("Number").GetInt32(), start, length));
            }
            return spans.GroupBy(s => (s.Page, s.Region))
                .Select(group => string.Join(" ", group.OrderBy(s => s.Start)
                    .Select(s => chunk.Text.Substring(s.Start, s.Length)))).ToList();
        }
        catch (JsonException) { return []; }
        catch (InvalidOperationException) { return []; }
        catch (KeyNotFoundException) { return []; }
        catch (FormatException) { return []; }
    }

    private static HashSet<string> Numbers(string text) =>
        Number().Matches(ArabicText.Normalize(text)).Select(m => m.Value.Replace('٫', '.').Replace(",", ""))
            .ToHashSet(StringComparer.Ordinal);

    private static bool IsVerifiedArithmeticResult(string number, string text)
    {
        var equation = text.IndexOf('=');
        if (equation < 0) return false;
        var left = text[..equation].Trim();
        var right = text[(equation + 1)..].Trim();
        if (!ScientificCalculator.TryEvaluate(left, out var calculated)) return false;
        if (!ScientificCalculator.TryEvaluate(right, out var stated)) return false;
        return calculated == stated && decimal.TryParse(number, out var parsed) && parsed == stated;
    }

    /// <summary>
    /// The formulas printed in a source passage, as "symbol = right side". The right side stops at punctuation, a bracket, another "=",
    /// Arabic text or an ordinary word of four or more letters, so "WF = F d في وحدة الزمن" gives "WF = F d". A piece that is not a clean
    /// formula is simply not equivalent to anything (FormulaEquivalence returns null for it).
    /// </summary>
    internal static IEnumerable<string> EvidenceFormulas(string evidence)
    {
        foreach (Match match in SourceFormula().Matches(evidence))
        {
            // A sentence end ("F = ma. The ...") or an ordinary word ("F = m a where ...") ends the formula.
            var right = Regex.Replace(match.Groups["right"].Value, @"[.!?](?:\s.*)?$|\s\p{Ll}{4,}.*$", "").Trim();
            if (right.Length > 0) yield return match.Groups["left"].Value + " = " + right;
        }
    }

    [GeneratedRegex(@"(?<left>(?<![\p{L}\p{N}])[\p{L}Δ][\p{L}\p{N}]{0,7})\s*=\s*(?<right>[^=\n\r،,;:؛()\[\]\u0600-\u06FF]+)")]
    private static partial Regex SourceFormula();

    private static bool HasUnverifiedEquation(string text, string evidence)
    {
        var at = text.IndexOf('=');
        if (at < 0) return false;
        var left = text[..at].Trim();
        var right = text[(at + 1)..].Trim().TrimEnd('.', '!', '?', '؟', ':');
        var lastLeftTerm = Regex.Match(left, @"[\p{L}\p{N}_]+$").Value;
        static string Compact(string value)
        {
            var noSpaces = new string(value.Where(c => !char.IsWhiteSpace(c)).ToArray());
            // Parentheses around one denominator atom do not change an equation.
            return Regex.Replace(noSpaces, @"/\(([\p{L}\p{N}Δ]+)\)", "/$1");
        }
        var compact = Compact(lastLeftTerm + "=" + right);
        var sourceCompact = Compact(evidence);
        if (sourceCompact.Contains(compact, StringComparison.OrdinalIgnoreCase)) return false;
        // The same relationship rearranged ("a = F / m" where the source prints "F = ma") is supported too; anything that is not an
        // exact algebraic equivalent of a formula printed in the source is still refused (see FormulaEquivalence).
        if (FormulaEquivalence.EquivalentToAny(lastLeftTerm + " = " + right, EvidenceFormulas(evidence))) return false;
        return !ScientificCalculator.TryEvaluate(left, out var l) ||
               !ScientificCalculator.TryEvaluate(right, out var r) || l != r;
    }
}
