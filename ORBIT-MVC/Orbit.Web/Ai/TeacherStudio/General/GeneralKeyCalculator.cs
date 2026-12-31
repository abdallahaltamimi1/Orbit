using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;
using Orbit.Ai.Lessons;
using Orbit.Web.Ai.StudentLearning;

namespace Orbit.Web.Ai.TeacherStudio.General;

/// <summary>
/// Works out the answer of a calculation question of a general lesson with a relation of three quantities (F = m × a, v = d / t) that the lesson itself gives.
/// It only decides when the question names exactly two of the three, each in the unit the lesson uses, and the answer is the third. Everything else is left to
/// the teacher, because no source and no second model confirms it.
/// </summary>
public static partial class GeneralKeyCalculator
{
    [GeneratedRegex(@"\A\s*(?<result>\p{L}\w{0,3})\s*=\s*(?<first>\p{L}\w{0,3})\s*(?<sign>[×*·⋅/÷])\s*(?<second>\p{L}\w{0,3})\s*\z")] private static partial Regex Relation();

    public static NumericKeyResult Check(LearningQuestion question, IReadOnlyList<GeneratedFormula> formulas)
    {
        var known = SchoolQuantities.Read(question.Prompt);
        if (known.Count != 2 || known.Any(x => x.Unit.Length == 0 || x.Grouped) || known[0].Unit == known[1].Unit) return NumericKeyResult.NotDecided;
        var results = formulas.Select(x => Solve(x, known[0], known[1])).OfType<(decimal Value, string Unit)>().Distinct().ToList();
        // Two relations with different results: which one is meant is not ORBIT's guess.
        if (results is not [var result]) return NumericKeyResult.NotDecided;
        return AnswerValidators.Judge(question, text => SchoolQuantities.Read(text) is not [{ Grouped: false } given] ? null
            : given.Unit == result.Unit && (SchoolQuantities.Close(given.Value, result.Value) || SchoolQuantities.IsRounded(given, result.Value)));
    }

    private static (decimal Value, string Unit)? Solve(GeneratedFormula formula, SchoolQuantity one, SchoolQuantity two)
    {
        var parts = Relation().Match(formula.Expression);
        if (!parts.Success) return null;
        // Every product is written as whole = left × right: "v = d / t" is the same relation as "d = v × t".
        var divides = parts.Groups["sign"].Value is "/" or "÷";
        var (whole, left, right) = divides ? (Unit("first"), Unit("result"), Unit("second")) : (Unit("result"), Unit("first"), Unit("second"));
        if (whole is null || left is null || right is null || whole == left || whole == right || left == right) return null;
        decimal? Of(string unit) => one.Unit == unit ? one.Value : two.Unit == unit ? two.Value : null;
        try
        {
            return (Of(whole), Of(left), Of(right)) switch
            {
                (null, { } a, { } b) => (a * b, whole),
                ({ } all, null, { } b) when b != 0 => (all / b, left),
                ({ } all, { } a, null) when a != 0 => (all / a, right),
                _ => null
            };
        }
        catch (OverflowException) { return null; }

        // The unit as quantities are read, so that "m/s^2" and "m/s²" are one unit.
        string? Unit(string part) => formula.Symbols.FirstOrDefault(x => x.Symbol.Trim() == parts.Groups[part].Value) is { Unit.Length: > 0 } symbol &&
            SchoolQuantities.Read("1 " + symbol.Unit) is [{ Unit.Length: > 0 } read] ? read.Unit : null;
    }
}
