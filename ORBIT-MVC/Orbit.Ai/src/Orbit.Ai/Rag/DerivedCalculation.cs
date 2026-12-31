using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;
using Orbit.Ai.Knowledge;

namespace Orbit.Ai.Rag;

/// <summary>
/// Confirms a calculated result that no source prints, from its written solution "relation = substitution = result" ("v = d / t = 60 m / 12 s = 5 m/s").
/// Every part must hold: a source prints the relation (or an exact rearrangement), the substitution has the form of the relation, each of its
/// values is given in the question, the arithmetic is right, and the units agree. A solution that cannot be read whole is not confirmed.
/// </summary>
public static partial class DerivedCalculation
{
    [GeneratedRegex(@"\[S\d+\]")] private static partial Regex Marker();
    [GeneratedRegex(@"[\p{L}Δ][\p{L}\p{N}]{0,7}\s*$")] private static partial Regex Symbol();
    [GeneratedRegex(@"\G\s*(?:(?<atom>Δ?[A-Za-z][A-Za-z0-9]{0,4})|(?<operator>[×*·/÷]))\s*")] private static partial Regex RelationPart();
    // "2 x 3" is a product. In "k = F / x" and "F = k x" the letter is a quantity: it stands beside a sign or at the end.
    [GeneratedRegex(@"(?<=[\p{L}\p{N})²³])\s[xX]\s(?=[\p{L}\p{N}(])")] private static partial Regex TimesLetter();

    /// <summary>The result and the printed relation it was calculated with, or null when the solution does not prove itself.</summary>
    public static (SchoolQuantity Result, string Relation)? Verify(string question, string solution, IReadOnlyList<string> passages)
    {
        var parts = new List<string>();
        // One equation may continue on the next line, and a model may repeat the left side there.
        foreach (var line in TimesLetter().Replace(Marker().Replace(SchoolQuantities.AsciiDigits(solution), " "), " × ").Split(['\n', '؛', ';'], StringSplitOptions.RemoveEmptyEntries))
            if (line.Contains('=')) parts.AddRange(line.Split('=', StringSplitOptions.TrimEntries));
        if (parts.Count is < 4 or > 12) return null;
        var printed = passages.SelectMany(ClaimSupport.EvidenceFormulas).Distinct().ToList();
        List<char>? form = null;
        var relation = "";
        for (var i = 0; i + 1 < parts.Count && form is null; i++)
        {
            var left = Symbol().Match(parts[i]).Value.Trim();
            if (left.Length == 0 || Operators(parts[i + 1]) is not { } operators) continue;
            // After a division everything would have to stand in one bracket, so only one divisor at the end is read.
            if (operators.IndexOf('/') is >= 0 and var divisor && divisor < operators.Count - 1) continue;
            relation = $"{left} = {Spaced(parts[i + 1])}";
            if (FormulaEquivalence.EquivalentToAny(relation, printed)) form = operators;
        }
        if (form is null) return null;
        var given = SchoolQuantities.Read(question);
        for (var i = 0; i + 1 < parts.Count; i++)
        {
            var values = SchoolQuantities.Read(parts[i]);
            if (values.Count != form.Count + 1 || SchoolQuantities.Read(parts[i + 1]) is not [var result]) continue;
            var between = Enumerable.Range(0, form.Count).Select(k => parts[i][(values[k].Index + values[k].Length)..values[k + 1].Index].Trim(' ', '(', ')')).ToList();
            if (!between.Select(x => x is "/" or "÷" ? '/' : x is "×" or "*" or "·" ? '*' : '?').SequenceEqual(form)) continue;
            // The values, with their units, come from the question. The model may leave the units out.
            var used = values.Select(x => given.Where(y => x.Unit.Length == 0 ? y.Value == x.Value : SchoolQuantities.Same(x, y)).ToList()).ToList();
            if (used.Any(x => x.Count != 1)) return null;
            var quantities = used.Select((x, k) => values[k].Unit.Length == 0 ? x[0] : values[k]).ToList();
            return Proves(quantities, form, result) ? (result, relation) : null;
        }
        return null;
    }

    /// <summary>
    /// Whether the arithmetic of a solution is right, without asking whether the relation is the right one: false for "18 V × 3 A = 54 Ω" (the units do not
    /// agree) and for a wrong number, null when no step can be read. It can only show that an answer is wrong.
    /// </summary>
    public static bool? Arithmetic(string solution)
    {
        bool? right = null;
        foreach (var line in TimesLetter().Replace(Marker().Replace(SchoolQuantities.AsciiDigits(solution), " "), " × ").Split('\n'))
        {
            var parts = line.Split('=', StringSplitOptions.TrimEntries);
            for (var i = 0; i + 1 < parts.Length; i++)
            {
                var values = SchoolQuantities.Read(parts[i]);
                if (values.Count < 2 || SchoolQuantities.Read(parts[i + 1]) is not [var result]) continue;
                var signs = Enumerable.Range(0, values.Count - 1).Select(k => parts[i][(values[k].Index + values[k].Length)..values[k + 1].Index].Trim(' ', '(', ')')).ToList();
                if (!signs.All(x => x is "/" or "÷" or "×" or "*" or "·")) continue;
                if (!Proves(values, signs.Select(x => x is "/" or "÷" ? '/' : '*').ToList(), result) && values.All(x => x.Unit.Length > 0) && result.Unit.Length > 0) return false;
                right = true;
            }
        }
        return right;
    }

    /// <summary>Whether a sentence of a source prints this relation or an exact rearrangement of it.</summary>
    public static bool States(string sentence, string relation) => FormulaEquivalence.EquivalentToAny(relation, ClaimSupport.EvidenceFormulas(sentence));

    /// <summary>The arithmetic and the units together: the result must be the calculated amount itself, or that amount correctly rounded.</summary>
    private static bool Proves(IReadOnlyList<SchoolQuantity> quantities, List<char> form, SchoolQuantity result)
    {
        var (value, unit) = (quantities[0].Value, quantities[0].Unit);
        for (var k = 0; k < form.Count; k++)
        {
            var next = quantities[k + 1];
            // One quantity with a unit beside one without is not a calculation ORBIT can judge; neither is a divisor such as "m/s".
            if ((next.Unit.Length == 0) != (quantities[0].Unit.Length == 0) || form[k] == '/' && (next.Value == 0 || next.Unit.Contains('/'))) return false;
            value = form[k] == '/' ? value / next.Value : value * next.Value;
            if (unit.Length > 0) unit += form[k] + next.Unit;
        }
        // Without units nothing shows which value belongs above the line, so only a product is judged.
        if (unit.Length == 0) return result.Unit.Length == 0 && !form.Contains('/') && SchoolQuantities.IsRounded(result, value);
        return result.Unit.Length > 0 && ScientificCalculator.TryConvert(value, unit, result.Unit, out var converted) && SchoolQuantities.IsRounded(result, converted.Value);
    }

    /// <summary>"ma" is written for "m a" in many books.</summary>
    private static string Spaced(string side) => side.Trim() is { Length: 2 or 3 } joined && joined.All(char.IsAsciiLetter) ? string.Join(' ', joined.ToCharArray()) : side;

    /// <summary>The operators of a plain product or quotient of symbols ("d / t", "m a"), or null for any other expression.</summary>
    private static List<char>? Operators(string side)
    {
        side = Spaced(side);
        var operators = new List<char>();
        var (at, atoms, open) = (0, 0, false);
        while (at < side.Length)
        {
            if (RelationPart().Match(side, at) is not { Success: true, Length: > 0 } part) return null;
            at = part.Index + part.Length;
            if (part.Groups["operator"].Success)
            {
                if (atoms == 0 || open) return null;
                operators.Add(part.Groups["operator"].Value is "/" or "÷" ? '/' : '*');
                open = true;
                continue;
            }
            // Two symbols side by side are multiplied.
            if (atoms > 0 && !open) operators.Add('*');
            atoms++;
            open = false;
        }
        return atoms >= 2 && !open ? operators : null;
    }
}
