using System.Globalization;
using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Text;

namespace Orbit.Ai.Rag;

public sealed record VerifiedConversion(decimal Input, string From, string To, CalculationResult Result,
    RetrievedChunk Source, int SourceNumber, string Evidence);

/// <summary>
/// Solves an explicit unit conversion only when the cited source region contains the
/// conversion relation. The relation is checked numerically, not inferred from nearby words.
/// </summary>
public static partial class SourceConversionSolver
{
    internal static bool TryFindRelation(string from, string to, IReadOnlyList<RetrievedChunk> chunks,
        out RetrievedChunk? source, out int sourceNumber)
    {
        source = null; sourceNumber = 0;
        for (var index = 0; index < chunks.Count; index++)
        foreach (var span in ClaimSupport.RegionSpans(chunks[index]))
        {
            if (!Relations(span).ContainsKey(Key(from, to))) continue;
            source = chunks[index]; sourceNumber = index + 1; return true;
        }
        return false;
    }
    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?<value>[0-9٠-٩۰-۹]+(?:[.,٫][0-9٠-٩۰-۹]+)?)\s*\(?\s*(?<unit>[A-Za-zµμ]+(?:/[A-Za-zµμ]+)?)")]
    private static partial Regex Quantity();
    [GeneratedRegex(@"[\p{L}µμ]+(?:/[\p{L}µμ]+)*")]
    private static partial Regex UnitToken();
    [GeneratedRegex(@"ساعتان|ساعتين|ساعتي", RegexOptions.IgnoreCase)]
    private static partial Regex ArabicDualHour();

    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["hour"] = "h", ["hours"] = "h", ["minute"] = "min", ["minutes"] = "min",
        ["second"] = "s", ["seconds"] = "s", ["hertz"] = "Hz", ["gram"] = "g",
        ["grams"] = "g", ["kilogram"] = "kg", ["kilograms"] = "kg",
        ["ساعه"] = "h", ["ساعات"] = "h", ["دقيقه"] = "min", ["دقائق"] = "min",
        ["ثانيه"] = "s", ["ثوان"] = "s", ["ثواني"] = "s", ["غرام"] = "g",
        ["غرامات"] = "g", ["كيلوغرام"] = "kg", ["كيلوجرام"] = "kg"
    };

    public static bool TrySolve(string question, IReadOnlyList<RetrievedChunk> chunks, out VerifiedConversion? solved)
    {
        solved = null;
        if (chunks.Count == 0 || question.Length > 2000) return false;
        if (!TryReadInput(question, out var input, out var from, out var after)) return false;
        var target = UnitToken().Matches(question[after..]).Select(m => Canonical(m.Value))
            .Where(unit => unit is not null && unit != from)
            .LastOrDefault(unit => ScientificCalculator.TryConvert(input, from, unit!, out _));
        if (target is null || !ScientificCalculator.TryConvert(input, from, target, out var result)) return false;

        for (var index = 0; index < chunks.Count; index++)
        foreach (var span in ClaimSupport.RegionSpans(chunks[index]))
        {
            var relations = Relations(span);
            var fromParts = from.Split('/');
            var targetParts = target.Split('/');
            if (fromParts.Length != targetParts.Length) continue;
            var evidence = new List<string>();
            foreach (var pair in fromParts.Zip(targetParts))
            {
                if (pair.First == pair.Second) continue;
                if (!relations.TryGetValue(Key(pair.First, pair.Second), out var excerpt))
                { evidence.Clear(); break; }
                evidence.Add(excerpt);
            }
            if (evidence.Count == 0) continue;
            solved = new VerifiedConversion(input, from, target, result, chunks[index], index + 1,
                string.Join(" … ", evidence.Distinct()));
            return true;
        }
        return false;
    }

    private static bool TryReadInput(string question, out decimal input, out string from, out int after)
    {
        input = 0; from = ""; after = 0;
        foreach (Match match in Quantity().Matches(question))
        {
            var unit = Canonical(match.Groups["unit"].Value);
            if (unit is null || !TryNumber(match.Groups["value"].Value, out input)) continue;
            from = unit; after = match.Index + match.Length; return true;
        }
        var dual = ArabicDualHour().Match(question);
        if (!dual.Success) return false;
        input = 2; from = "h"; after = dual.Index + dual.Length; return true;
    }

    private static Dictionary<string, string> Relations(string source)
    {
        var quantities = Quantity().Matches(source).Select(m => new
        {
            ValueText = m.Groups["value"].Value, Unit = Canonical(m.Groups["unit"].Value),
            Start = m.Index, End = m.Index + m.Length
        }).Where(x => x.Unit is not null && TryNumber(x.ValueText, out _)).ToList();
        var relations = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < quantities.Count; i++)
        for (var j = i + 1; j < quantities.Count && quantities[j].Start - quantities[i].End <= 100; j++)
        {
            var a = quantities[i]; var b = quantities[j];
            var between = source[a.End..b.Start];
            if (!Regex.IsMatch(between, @"[=/×]|كاف|تساو|تعادل|equal|equiv", RegexOptions.IgnoreCase)) continue;
            TryNumber(a.ValueText, out var av); TryNumber(b.ValueText, out var bv);
            if (ScientificCalculator.TryConvert(av, a.Unit!, b.Unit!, out var converted) &&
                converted.Value == bv)
                relations[Key(a.Unit!, b.Unit!)] = source[Math.Max(0, a.Start - 35)..Math.Min(source.Length, b.End + 35)];
        }
        return relations;
    }

    private static string Key(string a, string b) => string.CompareOrdinal(a, b) <= 0 ? a + "|" + b : b + "|" + a;
    private static string? Canonical(string token)
    {
        if (ScientificCalculator.TryConvert(1, token, token, out _)) return token;
        return Names.GetValueOrDefault(ArabicText.Normalize(token));
    }

    private static bool TryNumber(string text, out decimal value) => decimal.TryParse(
        ArabicText.Normalize(text).Replace('٫', '.').Replace(",", ""), NumberStyles.AllowDecimalPoint,
        CultureInfo.InvariantCulture, out value);
}
