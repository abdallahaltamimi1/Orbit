using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;
using Orbit.Ai.Rag;
using Orbit.Ai.Text;

namespace Orbit.Ai.Lessons;

/// <summary>
/// Whether the situation of a worked example already holds what the example asks for. Compared by value, not by wording: "4.07 m has three significant
/// figures. How many significant figures ...?" gives its answer away in any words.
/// </summary>
public static partial class AnswerLeak
{
    // "54 ÷ 20 = 2.7 g/cm³": what was calculated with, and the result.
    [GeneratedRegex(@"(?<left>[^=]*[÷×/*+\-−]\s*\(?\s*\d[^=]*)=\s*(?<result>[^=]+)$")] private static partial Regex Calculation();
    [GeneratedRegex(@"(?<![\p{L}\p{N}.,٫/^])\d{1,3}(?![\p{N}]|[.,٫]\d)")] private static partial Regex Whole();

    // What a text already concludes: «فيكون تسارعه 3 m/s²», "so its acceleration is 3 m/s²". Against ArabicText.Normalize.
    [GeneratedRegex(@"(?<!\p{L})(?:ف(?:[يت]كون|كان|كانت|[يت]ساوي|[يت]صبح|[يت]نتج|نجد)|اذن|لذلك|وبذلك|ومنه|وبالتالي)(?!\p{L})|\b(?:so|therefore|thus|hence|giving|which\s+gives|as\s+a\s+result)\b", RegexOptions.IgnoreCase)] private static partial Regex Concludes();
    [GeneratedRegex(@"(?<=[.!?؟،,؛;])\s+")] private static partial Regex ClauseEnd();

    /// <summary>
    /// Whether the result, a quantity with its unit, already stands in the situation. The same value may be known and asked for again (action and reaction are
    /// both 5 N), so it only counts when the situation presents it as a result, when it follows from two other values there, or when the question asks for
    /// exactly what the clause with the value says.
    /// </summary>
    private static bool HoldsResult(string given, string question, string answer)
    {
        if (SchoolQuantities.Read(answer).Where(x => x.Unit.Length > 0).ToList() is not { Count: > 0 } results || SchoolQuantities.Read(question).Any(x => results.Any(y => SchoolQuantities.Same(x, y)))) return false;
        var known = SchoolQuantities.Read(given).Where(x => x.Unit.Length > 0).ToList();
        // The last value is the result; the ones before it may be the values it was calculated with.
        var result = results[^1];
        if (!known.Any(x => SchoolQuantities.Same(x, result))) return false;
        var others = known.Where(x => !SchoolQuantities.Same(x, result)).ToList();
        if (others.SelectMany(_ => others, (a, b) => (a, b)).Any(x => !ReferenceEquals(x.a, x.b) && (Gives(x.a, '/', x.b, result) || Gives(x.a, '*', x.b, result)))) return true;
        var clause = ClauseEnd().Split(given).First(x => SchoolQuantities.Read(x).Any(y => SchoolQuantities.Same(y, result)));
        if (Concludes().IsMatch(ArabicText.Normalize(clause))) return true;
        // "The box accelerates at 3 m/s². What is the acceleration of the box?" In "the table pushes the book" against "the book pushes the table" the order differs.
        if (SchoolQuantities.Read(question).Count > 0) return false;
        List<string> asked = [.. SourceSupport.ContentTerms(question)], said = [.. SourceSupport.ContentTerms(clause)];
        if (asked.Count < 2 || !said.Any(x => SourceSupport.StemsMatch(x, asked[0]))) return false;
        var next = 1;
        foreach (var word in said) if (next < asked.Count && SourceSupport.StemsMatch(word, asked[next])) next++;
        return next == asked.Count;
    }

    private static bool Gives(SchoolQuantity a, char sign, SchoolQuantity b, SchoolQuantity result) => (sign == '*' || b.Value != 0) && !b.Unit.Contains('/') &&
        ScientificCalculator.TryConvert(sign == '/' ? a.Value / b.Value : a.Value * b.Value, a.Unit + sign + b.Unit, result.Unit, out var value) && SchoolQuantities.IsRounded(result, value.Value);

    public static bool InSituation(string given, string question, IReadOnlyList<string> steps, string answer)
    {
        // The case of a unit counts (N, n), so only the digits are made the same.
        (given, question, answer) = (Digits(given), Digits(question), Digits(answer));
        if (HoldsResult(given, question, answer)) return true;
        // A calculated result that already stands in the situation and was not one of the values the calculation started from.
        var known = SchoolQuantities.Read(given).Where(x => x.Unit.Length > 0).Select(x => (x.Value, x.Unit)).ToHashSet();
        foreach (var line in steps.Select(Digits).Append(answer))
            if (Calculation().Match(line) is { Success: true } sum && SchoolQuantities.Read(sum.Groups["result"].Value).FirstOrDefault() is { Unit.Length: > 0 } result &&
                known.Contains((result.Value, result.Unit)) && SchoolQuantities.Read(sum.Groups["left"].Value).All(x => x.Value != result.Value)) return true;
        // A count ("three", "3") that the question asks for. A quantity with a unit is no count: two equal forces may be given and asked for.
        var asked = Counts(question);
        var found = Counts(answer).Except(asked).ToList();
        return found.Count > 0 && found.All(Counts(given).Contains) && SharesNoun(given, answer);
    }

    private static string Digits(string text) => new(text.Select(x => x is >= '\u0660' and <= '\u0669' ? (char)('0' + (x - '\u0660')) : x).ToArray());

    /// <summary>The whole numbers from 2 up that count something: written as a word, or as digits without a unit.</summary>
    private static HashSet<int> Counts(string text)
    {
        var quantities = SchoolQuantities.Read(text).Where(x => x.Unit.Length > 0).ToList();
        return [.. QuizKeyRules.NumberWords(text).Where(x => x > 1),
            .. Whole().Matches(text).Where(x => quantities.All(q => x.Index < q.Index || x.Index >= q.Index + q.Length)).Select(x => int.Parse(x.Value)).Where(x => x > 1)];
    }

    /// <summary>The situation counts the same thing as the answer ("three FIGURES"), not only with the same number.</summary>
    private static bool SharesNoun(string given, string answer)
    {
        var nouns = SourceSupport.ContentTerms(answer).Where(x => !char.IsDigit(x[0]) && QuizKeyRules.NumberWords(x).Count == 0).ToList();
        return nouns.Count == 0 || SourceSupport.LexicalCoverage(nouns, given) > 0;
    }
}
