using System.Text.RegularExpressions;
using Orbit.Ai.Rag;

namespace Orbit.Web.Ai.StudentLearning.Numeric;

/// <summary>What ORBIT's own comparison of a numerical answer found. Unreadable: not one number, so it is not counted as wrong.</summary>
public enum NumericMark { Unreadable, Correct, WrongUnit, Incorrect }

/// <summary>
/// Marks a numerical answer without a model. "1", "1.0", "١", "1 m/s²", "100 cm/s²" and "a = (6 - 2) / 4 = 1" are the same answer when 1 m/s² is expected.
/// </summary>
public static partial class NumericAnswer
{
    /// <summary>Rounding and g = 9.8 or 10 are accepted; a wrong operation gives a larger difference.</summary>
    private const double Tolerance = 0.02;

    [GeneratedRegex(@"=|(?<!\p{L})(?:[يت]ساوي|هو|هي|equals|is)(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex Says();
    [GeneratedRegex(@"(?<![\d./])(?<top>-?\d+(?:\.\d+)?)\s*/\s*(?<bottom>\d+(?:\.\d+)?)(?![\d./])")] private static partial Regex Fraction();
    [GeneratedRegex(@"\A[\s.،,!()]*(?:(?:تقريبا|فقط|approximately|approx|about|only)[\s.،,!()]*)?\z", RegexOptions.IgnoreCase)] private static partial Regex NothingMore();

    [GeneratedRegex(@"\A\s*(?<number>[-−]?\d+(?:[.,]\d+)?)\s*(?<rest>\p{L}.*?)[\s.]*\z")] private static partial Regex NumberAndRest();

    public static NumericMark Judge(string given, string expected, double tolerance = Tolerance)
    {
        if (NumericText.Read(NumericText.Plain(expected, everyWord: true)) is not [var key]) return NumericMark.Unreadable;
        // With shown working ("a = 4 / 4 = 1") the last part is the answer.
        var text = Says().Split(NumericText.Plain(given, everyWord: true)).LastOrDefault(part => part.Any(char.IsDigit)) ?? "";
        text = Fraction().Replace(text, match => NumericText.Show(Number(match, "top") / Number(match, "bottom")));
        // "1 M/S^2": the expected unit in other capitals.
        if (NumberAndRest().Match(text) is { Success: true } parts && SameSpelling(parts.Groups["rest"].Value, key.Unit)) text = parts.Groups["number"].Value + " " + key.Unit;
        if (NumericText.Read(text) is not [var answer]) return NumericMark.Unreadable;

        var unit = answer.Unit;
        if (unit.Length == 0 && key.Unit.Length > 0)
        {
            // Letters that are no known unit: ORBIT cannot judge what is meant.
            if (!NothingMore().IsMatch(text[answer.End..])) return NumericMark.Unreadable;
        }
        var values = answer.Grouped ? [answer.Value, answer.Value / 1000] : new[] { answer.Value };
        // Without a unit the number is read in the expected unit: the unit is optional.
        if (unit.Length == 0 || key.Unit.Length == 0) return values.Any(value => Close(value, key, tolerance)) ? NumericMark.Correct : NumericMark.Incorrect;
        if (NumericText.Convert(1, unit, key.Unit) is { } factor) return values.Any(value => Close(value * factor, key, tolerance)) ? NumericMark.Correct : NumericMark.Incorrect;
        return values.Any(value => Close(value, key, tolerance)) ? NumericMark.WrongUnit : NumericMark.Incorrect;
    }

    /// <summary>A key is checked more strictly than a student: only rounding may differ, or g written as 9.8, 9.81 or 10.</summary>
    public static bool IsRightKey(string key, NumericSolution solution) => Judge(key, solution.Answer, solution.Relation is "W = m g" or "PE = m g h" ? Tolerance : 0.003) == NumericMark.Correct;

    /// <summary>For marks that are only right or wrong. Everything the engine's comparison accepts stays accepted.</summary>
    public static bool Same(string given, string expected) => Judge(given, expected) == NumericMark.Correct || CalculationCheck.SameQuantity(given, expected);

    private static double Number(Match match, string group) => double.Parse(match.Groups[group].Value, System.Globalization.CultureInfo.InvariantCulture);

    private static bool SameSpelling(string tail, string unit) => string.Equals(string.Concat(tail.Where(c => !char.IsWhiteSpace(c))).Replace("^2", "²").Replace("s2", "s²", StringComparison.OrdinalIgnoreCase), unit, StringComparison.OrdinalIgnoreCase);

    private static bool Close(double value, Amount key, double tolerance)
    {
        // A whole number without a unit is a count or an exact result: 50 is not 49.
        var exact = key.Unit.Length == 0 && key.Value == Math.Floor(key.Value);
        return Math.Abs(value - key.Value) <= (exact ? 1e-9 : tolerance) * Math.Max(Math.Abs(value), Math.Abs(key.Value)) + 1e-12;
    }
}
