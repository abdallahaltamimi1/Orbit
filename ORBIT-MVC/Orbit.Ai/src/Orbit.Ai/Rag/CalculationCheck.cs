using System.Globalization;
using System.Text.RegularExpressions;
using Orbit.Ai.Text;

namespace Orbit.Ai.Rag;

/// <summary>
/// P5: deterministic checks of the calculations a teacher document states. They complement <see cref="LessonClaimSupport.CheckSymbols"/>
/// (every number, formula and quantity must be printed in the sources): a sentence can reuse numbers from the book and still compute them wrongly.
///
///   1. Conversions: "a [unit] = b [unit]" (also ≡, "تساوي", "equals", "is equal to"). Both sides are converted to SI; different dimensions
///      ("5 kg = 5 m") or a wrong value ("2.5 km = 250 m") are refused.
///   2. Worked relations: when a sentence states exactly one quantity of each dimension of a known relation - F = m a, W = F d, v = d / t,
///      P = W / t - the stated result must agree with the others. Two quantities of the same dimension, or a missing one, mean the sentence is
///      not one calculation: nothing is checked (never guessed).
/// Values are compared with a relative tolerance of 2% (5% when the sentence says "approximately" / "تقريبا"), so rounding the book itself uses
/// passes and a wrong result (a wrong factor, a wrong operation) does not. Lesson timings ("20 دقيقة", "20 minutes") are not quantities.
/// </summary>
public static partial class CalculationCheck
{
    private enum Dim { Length, Mass, Time, Speed, Acceleration, Force, Energy, Power }

    private sealed record Unit(Dim Dim, double ToSi);

    private static readonly Dictionary<string, Unit> Units = new(StringComparer.Ordinal)
    {
        ["m"] = new(Dim.Length, 1), ["cm"] = new(Dim.Length, 0.01), ["mm"] = new(Dim.Length, 0.001), ["km"] = new(Dim.Length, 1000),
        ["متر"] = new(Dim.Length, 1), ["سم"] = new(Dim.Length, 0.01), ["مم"] = new(Dim.Length, 0.001), ["كم"] = new(Dim.Length, 1000),
        ["kg"] = new(Dim.Mass, 1), ["g"] = new(Dim.Mass, 0.001), ["mg"] = new(Dim.Mass, 1e-6), ["كغ"] = new(Dim.Mass, 1), ["غرام"] = new(Dim.Mass, 0.001),
        ["s"] = new(Dim.Time, 1), ["min"] = new(Dim.Time, 60), ["h"] = new(Dim.Time, 3600), ["ثانية"] = new(Dim.Time, 1),
        ["m/s"] = new(Dim.Speed, 1), ["km/h"] = new(Dim.Speed, 1000.0 / 3600), ["م/ث"] = new(Dim.Speed, 1),
        ["m/s²"] = new(Dim.Acceleration, 1), ["m/s2"] = new(Dim.Acceleration, 1), ["m/s^2"] = new(Dim.Acceleration, 1), ["م/ث²"] = new(Dim.Acceleration, 1),
        ["N"] = new(Dim.Force, 1), ["kN"] = new(Dim.Force, 1000), ["نيوتن"] = new(Dim.Force, 1),
        ["J"] = new(Dim.Energy, 1), ["kJ"] = new(Dim.Energy, 1000), ["جول"] = new(Dim.Energy, 1),
        ["W"] = new(Dim.Power, 1), ["kW"] = new(Dim.Power, 1000), ["واط"] = new(Dim.Power, 1),
    };

    // A number (decimal point or comma, optional "× 10^n" / "× 10⁻ⁿ") directly followed by a unit, the unit longest-first so "m/s²" wins over "m".
    [GeneratedRegex(@"(?<![\p{L}\p{N}.,])(?<num>\d+(?:[.,]\d+)?)(?:\s*[×x]\s*10\s*(?:\^\s*)?(?<exp>[-−⁻]?[\d⁰¹²³⁴⁵⁶⁷⁸⁹]+))?\s*\(?\s*(?<unit>m/s²|m/s\^2|m/s2|m/s|km/h|م/ث²|م/ث|kg|mg|km|cm|mm|min|kN|kJ|kW|كغ|غرام|كم|سم|مم|متر|ثانية|نيوتن|جول|واط|m|g|s|h|N|J|W)(?![\p{L}/²^])")]
    private static partial Regex QuantityRx();
    [GeneratedRegex(@"\s*(?:=|≡|تساوي|يساوي|equals|is equal to)\s*")] private static partial Regex EqualsRx();
    [GeneratedRegex(@"تقريب|approx|≈|about|نحو", RegexOptions.IgnoreCase)] private static partial Regex ApproxRx();

    private sealed record Quantity(int Index, int Length, double Si, Dim Dim, string Text);

    // ---- Numeric equalities ("6 N ÷ 2 kg = 3 m/s²", "6 N = 2 kg × 3 m/s²", "72 km/h = 20 m/s") ---------------------------------------
    // Each side is only quantities joined by × ÷ / · * + −. Not preceded or followed by another operator or a unit fragment ("1 N = 1 kg·m/s²"
    // is a unit identity, not arithmetic, and stays with the formula check). An ordinary word of four letters may stand before it ("the mass 48 g + ...").
    [GeneratedRegex(@"(?:(?<![\p{L}\p{N}.,×÷/·*+−\-]\s*)|(?<=\p{L}{4}\s))(?<l>\d+(?:[.,٫]\d+)?(?:\s*[×x]\s*10\s*(?:\^\s*)?[-−⁻]?[\d⁰¹²³⁴⁵⁶⁷⁸⁹]+)?\s*(?:m/s²|m/s\^2|m/s2|m/s|km/h|م/ث²|م/ث|kg|mg|km|cm|mm|min|kN|kJ|kW|كغ|غرام|كم|سم|مم|متر|ثانية|نيوتن|جول|واط|m|g|s|h|N|J|W)(?![\p{L}/²^])(?:\s*[×÷/·*+−-]\s*\d+(?:[.,٫]\d+)?(?:\s*[×x]\s*10\s*(?:\^\s*)?[-−⁻]?[\d⁰¹²³⁴⁵⁶⁷⁸⁹]+)?\s*(?:m/s²|m/s\^2|m/s2|m/s|km/h|م/ث²|م/ث|kg|mg|km|cm|mm|min|kN|kJ|kW|كغ|غرام|كم|سم|مم|متر|ثانية|نيوتن|جول|واط|m|g|s|h|N|J|W)(?![\p{L}/²^]))*)\s*=\s*(?<r>\d+(?:[.,٫]\d+)?(?:\s*[×x]\s*10\s*(?:\^\s*)?[-−⁻]?[\d⁰¹²³⁴⁵⁶⁷⁸⁹]+)?\s*(?:m/s²|m/s\^2|m/s2|m/s|km/h|م/ث²|م/ث|kg|mg|km|cm|mm|min|kN|kJ|kW|كغ|غرام|كم|سم|مم|متر|ثانية|نيوتن|جول|واط|m|g|s|h|N|J|W)(?![\p{L}/²^])(?:\s*[×÷/·*+−-]\s*\d+(?:[.,٫]\d+)?(?:\s*[×x]\s*10\s*(?:\^\s*)?[-−⁻]?[\d⁰¹²³⁴⁵⁶⁷⁸⁹]+)?\s*(?:m/s²|m/s\^2|m/s2|m/s|km/h|م/ث²|م/ث|kg|mg|km|cm|mm|min|kN|kJ|kW|كغ|غرام|كم|سم|مم|متر|ثانية|نيوتن|جول|واط|m|g|s|h|N|J|W)(?![\p{L}/²^]))*)(?!\s*[×÷/·*+−]|\s*-\s*\d|[·\p{L}/²^\d])")]
    private static partial Regex NumericEqualityRx();
    [GeneratedRegex(@"\d+(?:[.,٫]\d+)?(?:\s*[×x]\s*10\s*(?:\^\s*)?[-−⁻]?[\d⁰¹²³⁴⁵⁶⁷⁸⁹]+)?\s*(?:m/s²|m/s\^2|m/s2|m/s|km/h|م/ث²|م/ث|kg|mg|km|cm|mm|min|kN|kJ|kW|كغ|غرام|كم|سم|مم|متر|ثانية|نيوتن|جول|واط|m|g|s|h|N|J|W)(?![\p{L}/²^])")] private static partial Regex OperandRx();

    /// <summary>A numeric equality found in a sentence: its span, its quantities as written, and its problem (null when the arithmetic is right).</summary>
    public sealed record NumericEquality(int Index, int Length, IReadOnlyList<string> Quantities, string? Problem);

    /// <summary>
    /// Every equality between quantities in <paramref name="sentence"/>, each evaluated in SI with its dimension: different dimensions give
    /// "inconsistent units (…)", a wrong value "incorrect calculation (…)". Nothing is guessed: an equality that cannot be read whole (a unit
    /// outside the table, a symbol) is not returned here and stays with the formula check, which refuses it unless the sources print it.
    /// The quantities themselves are still checked against the sources by the caller.
    /// </summary>
    public static IReadOnlyList<NumericEquality> NumericEqualities(string sentence)
    {
        var tolerance = ApproxRx().IsMatch(sentence) ? 0.05 : 0.02;
        var found = new List<NumericEquality>();
        foreach (Match m in NumericEqualityRx().Matches(sentence))
        {
            var left = Evaluate(m.Groups["l"].Value);
            var right = Evaluate(m.Groups["r"].Value);
            var shown = $"{m.Groups["l"].Value.Trim()} = {m.Groups["r"].Value.Trim()}";
            var quantities = OperandRx().Matches(m.Value).Select(q => q.Value.Trim()).ToList();
            string? problem = left is null || right is null ? $"inconsistent units ({shown})"
                : left.Value.Dim != right.Value.Dim ? $"inconsistent units ({shown})"
                : !Close(left.Value.Si, right.Value.Si, tolerance) ? $"incorrect calculation ({shown})" : null;
            found.Add(new NumericEquality(m.Index, m.Length, quantities, problem));
        }
        return found;
    }

    private readonly record struct Value(double Si, (int L, int M, int T) Dim);

    private static (int L, int M, int T) Vector(Dim dim) => dim switch
    {
        Dim.Length => (1, 0, 0), Dim.Mass => (0, 1, 0), Dim.Time => (0, 0, 1), Dim.Speed => (1, 0, -1),
        Dim.Acceleration => (1, 0, -2), Dim.Force => (1, 1, -2), Dim.Energy => (2, 1, -2), _ => (2, 1, -3)
    };

    /// <summary>Sums of products and quotients of quantities, in SI with dimension vectors; null when a sum mixes dimensions.</summary>
    private static Value? Evaluate(string expression)
    {
        var text = Digits(expression);
        var operands = OperandRx().Matches(text).ToList();
        Value? total = null;
        Value term = default;
        for (var k = 0; k < operands.Count; k++)
        {
            var q = Quantities(operands[k].Value).Single();
            var v = new Value(q.Si, Vector(q.Dim));
            var op = k == 0 ? '+' : text[(operands[k - 1].Index + operands[k - 1].Length)..operands[k].Index].Trim()[0];
            if (k == 0) { term = v; continue; }
            if (op is '×' or 'x' or '·' or '*') term = new(term.Si * v.Si, (term.Dim.L + v.Dim.L, term.Dim.M + v.Dim.M, term.Dim.T + v.Dim.T));
            else if (op is '÷' or '/') term = new(term.Si / v.Si, (term.Dim.L - v.Dim.L, term.Dim.M - v.Dim.M, term.Dim.T - v.Dim.T));
            else
            {
                if (Add(ref total, term) is false) return null;
                term = op is '-' or '−' ? v with { Si = -v.Si } : v;
            }
        }
        return Add(ref total, term) ? total : null;
    }

    private static bool Add(ref Value? total, Value term)
    {
        if (total is null) { total = term; return true; }
        if (total.Value.Dim != term.Dim) return false;
        total = total.Value with { Si = total.Value.Si + term.Si };
        return true;
    }

    private static string Digits(string s) =>
        new(s.Select(ch => ch is >= '٠' and <= '٩' ? (char)('0' + ch - '٠') : ch is >= '۰' and <= '۹' ? (char)('0' + ch - '۰') : ch == '٫' ? '.' : ch).ToArray());

    /// <summary>The calculation problem of one sentence, or null. Applied to the plan's own sentences (evidence quotes are checked as quotations).</summary>
    public static string? Problem(string sentence)
    {
        // Only digits are normalized: case matters for units (N, J, W vs n, m).
        var text = new string(sentence.Select(ch => ch is >= '٠' and <= '٩' ? (char)('0' + ch - '٠') : ch is >= '۰' and <= '۹' ? (char)('0' + ch - '۰') : ch == '٫' ? '.' : ch).ToArray());
        var quantities = Quantities(text);
        if (quantities.Count < 2) return null;
        var tolerance = ApproxRx().IsMatch(text) ? 0.05 : 0.02;

        // 1. Conversions: neighbouring quantities joined only by an equals sign or word.
        for (var i = 0; i + 1 < quantities.Count; i++)
        {
            var (a, b) = (quantities[i], quantities[i + 1]);
            var between = text[(a.Index + a.Length)..b.Index];
            if (!EqualsRx().IsMatch(between) || EqualsRx().Replace(between, "").Trim(' ', ')', '(', ',', '،').Length > 0) continue;
            // Each side must be a lone quantity: "5 m + 6 m = 11 m" or "1000 m = 2000 m × 2 km" are parts of longer expressions, not conversions.
            if (OperatorBefore(text, a.Index) || OperatorAfter(text, b.Index + b.Length)) continue;
            if (a.Dim != b.Dim) return $"inconsistent units ({a.Text} = {b.Text})";
            if (!Close(a.Si, b.Si, tolerance)) return $"incorrect conversion ({a.Text} = {b.Text})";
        }

        // 2. Worked relations: exactly one quantity of each dimension involved.
        Quantity? One(Dim dim) => quantities.Count(q => q.Dim == dim) == 1 ? quantities.Single(q => q.Dim == dim) : null;
        string? Relation(string name, Dim result, Dim x, Dim y, Func<double, double, double> compute)
        {
            if (One(result) is not { } r || One(x) is not { } p || One(y) is not { } q) return null;
            var expected = compute(p.Si, q.Si);
            return double.IsFinite(expected) && expected != 0 && !Close(r.Si, expected, tolerance) ? $"incorrect calculation ({name}: {r.Text})" : null;
        }
        return Relation("F = m a", Dim.Force, Dim.Mass, Dim.Acceleration, (m, a) => m * a)
            ?? Relation("W = F d", Dim.Energy, Dim.Force, Dim.Length, (f, d) => f * d)
            ?? Relation("v = d / t", Dim.Speed, Dim.Length, Dim.Time, (d, t) => d / t)
            ?? Relation("P = W / t", Dim.Power, Dim.Energy, Dim.Time, (w, t) => w / t);
    }

    // Any whitespace counts (models write narrow no-break spaces, U+202F: "6 N = 2 kg × 3 m/s²").
    private static bool IsOperator(char ch) => ch is '+' or '-' or '−' or '×' or 'x' or '*' or '/' or '÷' or '·';

    /// <summary>Whether a calculation was actually checked: <see cref="Problem"/> also returns null when there was nothing to check.</summary>
    public enum Verdict { NotChecked, Consistent, Inconsistent }

    /// <summary>
    /// Quizzes: the same rules as <see cref="Problem"/>, but "consistent" only when a conversion or one of the known relations was really
    /// evaluated (exactly one quantity of each dimension it needs). A numerical quiz key is accepted only with <see cref="Verdict.Consistent"/>.
    /// </summary>
    public static (Verdict Verdict, string? Detail) Verify(string sentence)
    {
        if (Problem(sentence) is { } problem) return (Verdict.Inconsistent, problem);
        var text = Digits(sentence);
        var quantities = Quantities(text);
        if (quantities.Count < 2) return (Verdict.NotChecked, null);
        for (var i = 0; i + 1 < quantities.Count; i++)
        {
            var (a, b) = (quantities[i], quantities[i + 1]);
            var between = text[(a.Index + a.Length)..b.Index];
            if (EqualsRx().IsMatch(between) && EqualsRx().Replace(between, "").Trim(' ', ')', '(', ',', '،').Length == 0 &&
                !OperatorBefore(text, a.Index) && !OperatorAfter(text, b.Index + b.Length) && a.Dim == b.Dim)
                return (Verdict.Consistent, "conversion");
        }
        bool One(Dim dim) => quantities.Count(q => q.Dim == dim) == 1;
        foreach (var (name, result, x, y) in new[]
                 {
                     ("F = m a", Dim.Force, Dim.Mass, Dim.Acceleration), ("W = F d", Dim.Energy, Dim.Force, Dim.Length),
                     ("v = d / t", Dim.Speed, Dim.Length, Dim.Time), ("P = W / t", Dim.Power, Dim.Energy, Dim.Time)
                 })
            if (One(result) && One(x) && One(y)) return (Verdict.Consistent, name);
        return (Verdict.NotChecked, null);
    }

    /// <summary>
    /// Grading a numerical answer: the student's quantity equals the key within 2% after converting both to SI. A bare number is read in
    /// the key's unit; a unit of another dimension ("3 kg" for "3 m/s²") is wrong.
    /// </summary>
    public static bool SameQuantity(string given, string expected)
    {
        var key = Quantities(Digits(expected));
        if (key.Count != 1) return false;
        var text = Digits(given).Trim();
        var answer = Quantities(text);
        if (answer.Count == 1) return answer[0].Dim == key[0].Dim && Close(answer[0].Si, key[0].Si, 0.02);
        if (answer.Count > 1 || !double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var bare)) return false;
        var unit = QuantityRx().Match(key[0].Text).Groups["unit"].Value;
        return Units.TryGetValue(unit, out var u) && Close(bare * u.ToSi, key[0].Si, 0.02);
    }

    /// <summary>Whether an answer can be marked at all: one number, with or without a unit ORBIT knows.</summary>
    public static bool IsOneQuantity(string given) => Quantities(Digits(given)).Count == 1 ||
        double.TryParse(Digits(given).Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    private static bool OperatorBefore(string text, int index) { var i = index - 1; while (i >= 0 && (char.IsWhiteSpace(text[i]) || text[i] == '(')) i--; return i >= 0 && (IsOperator(text[i]) || char.IsDigit(text[i])); }
    private static bool OperatorAfter(string text, int index) { var i = index; while (i < text.Length && (char.IsWhiteSpace(text[i]) || text[i] == ')')) i++; return i < text.Length && IsOperator(text[i]); }

    private static bool Close(double stated, double expected, double tolerance) =>
        Math.Abs(stated - expected) <= tolerance * Math.Max(Math.Abs(stated), Math.Abs(expected)) + 1e-12;

    private static List<Quantity> Quantities(string text)
    {
        var list = new List<Quantity>();
        foreach (Match m in QuantityRx().Matches(text))
        {
            if (!Units.TryGetValue(m.Groups["unit"].Value, out var unit)) continue;
            if (!double.TryParse(m.Groups["num"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) continue;
            if (m.Groups["exp"].Success && int.TryParse(Superscripts(m.Groups["exp"].Value), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var exp))
                value *= Math.Pow(10, exp);
            list.Add(new Quantity(m.Index, m.Length, value * unit.ToSi, unit.Dim, m.Value.Trim()));
        }
        return list;
    }

    private static string Superscripts(string s) => new(s.Select(ch => ch switch
    {
        '⁻' or '−' => '-', '⁰' => '0', '¹' => '1', '²' => '2', '³' => '3', '⁴' => '4', '⁵' => '5', '⁶' => '6', '⁷' => '7', '⁸' => '8', '⁹' => '9', _ => ch
    }).ToArray());
}
