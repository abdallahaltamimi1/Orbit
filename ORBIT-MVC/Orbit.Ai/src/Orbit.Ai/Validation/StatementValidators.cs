using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;
using Orbit.Ai.Text;

namespace Orbit.Ai.Validation;

/// <summary>
/// One kind of statement that ORBIT can judge without an AI. A validator looks at what a sentence contains, never at the subject or title of the lesson, so
/// an equation in a physics lesson is checked like one in a mathematics lesson. It may only refuse: that it finds no problem proves nothing.
/// </summary>
public interface IStatementValidator
{
    /// <summary>What is wrong with the sentence, in a few words for the correction request, or null.</summary>
    string? Problem(string sentence, IReadOnlyList<string> sources);
}

/// <summary>All validators. A new kind of check is one new class and one entry here; the lesson model and the services stay as they are.</summary>
public static class StatementValidators
{
    public static IReadOnlyList<IStatementValidator> All { get; } = [new EquationValidator(), new ChemistryValidator(), new PercentValidator()];

    public static string? Problem(string sentence, IReadOnlyList<string> sources) => All.Select(x => x.Problem(sentence, sources)).FirstOrDefault(x => x is not null);
}

/// <summary>Calculations with plain numbers, and solutions of equations: "2 × 4 + 3 = 14" and "the solution of 2x + 3 = 11 is x = 8" are wrong.</summary>
public sealed class EquationValidator : IStatementValidator
{
    public string? Problem(string sentence, IReadOnlyList<string> sources)
    {
        var equations = AlgebraicEquation.Find(sentence);
        if (equations.FirstOrDefault(x => x.IsRight == false) is { } wrong) return $"incorrect calculation ({wrong.Text})";
        var open = equations.Where(x => x.Unknown is not null && x.Solved is null).ToList();
        foreach (var stated in equations.Where(x => x.Solved is not null))
        {
            var about = open.Where(x => x.Unknown == stated.Unknown).Select(x => (x.Text, Solutions: x.Solutions())).Where(x => x.Solutions is not null).ToList();
            if (about.Count > 0 && !about.Any(x => x.Solutions!.Contains(stated.Solved!.Value))) return $"{stated.Text} does not solve {about[0].Text}";
        }
        return null;
    }

    /// <summary>
    /// The line of a worked example whose equation has another solution than the equation the example starts with. Every correct step of a solution keeps it.
    /// </summary>
    public static (int Line, string Problem)? BrokenStep(IReadOnlyList<string> lines)
    {
        var known = new List<(char Unknown, IReadOnlyList<Rational> Solutions, string Text)>();
        for (var i = 0; i < lines.Count; i++)
            foreach (var equation in AlgebraicEquation.Find(lines[i]))
            {
                if (equation.Unknown is not { } unknown || equation.Solutions() is not { } solutions) continue;
                if (known.FirstOrDefault(x => x.Unknown == unknown) is { Text: not null } first)
                {
                    if (solutions.Count != first.Solutions.Count || solutions.Except(first.Solutions).Any())
                        // One of two solutions may be named alone ("x = 2 or x = -2").
                        if (equation.Solved is not { } one || !first.Solutions.Contains(one)) return (i, $"{equation.Text} does not follow from {first.Text}");
                }
                else known.Add((unknown, solutions, equation.Text));
            }
        return null;
    }
}

/// <summary>"10% of 10000 kJ is 100 kJ" is wrong. Rounded results are left alone when the sentence says "about".</summary>
public sealed partial class PercentValidator : IStatementValidator
{
    [GeneratedRegex(@"(?<percent>\d+(?:\.\d+)?)\s*%\s*(?:of|من)\s*(?<whole>\d+(?:[.,]\d+)*)\s*(?<unit>\p{L}{0,12})\s*(?:is|equals|=|هو|هي|يساوي|تساوي)\s*(?<about>about|approximately|نحو|حوالي)?\s*(?<part>\d+(?:[.,]\d+)*)\s*(?<other>\p{L}{0,12})", RegexOptions.IgnoreCase)]
    private static partial Regex PartOf();

    public string? Problem(string sentence, IReadOnlyList<string> sources)
    {
        foreach (Match x in PartOf().Matches(ArabicText.Normalize(SchoolQuantities.AsciiDigits(sentence))))
        {
            static decimal? Read(string text) => decimal.TryParse(text.Replace(",", ""), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : null;
            // Another unit after the result would need a conversion first.
            if (Read(x.Groups["percent"].Value) is not { } percent || Read(x.Groups["whole"].Value) is not { } whole || Read(x.Groups["part"].Value) is not { } part ||
                !string.Equals(x.Groups["unit"].Value, x.Groups["other"].Value, StringComparison.OrdinalIgnoreCase)) continue;
            var right = whole * percent / 100;
            if (right != part && !(x.Groups["about"].Success && Math.Abs(right - part) <= 0.05m * right)) return $"incorrect calculation ({x.Value.Trim()})";
        }
        return null;
    }
}

/// <summary>Chemical equations: balanced where the text does not ask to balance them, and only reactions that a source prints.</summary>
public sealed partial class ChemistryValidator : IStatementValidator
{
    // Against ArabicText.Normalize. "Balance the equation ..." and "is not balanced yet" show an unbalanced equation on purpose.
    [GeneratedRegex(@"غير\s+(?:ال)?موزون|ليست\s+موزون|قبل\s+(?:ال)?موازن|(?<!\p{L})(?:و|ف)?(?:وازن|نوازن|يوازن|توازن|لموازن\p{L}*|موازن\p{L}*)(?!\p{L})|\bunbalanced\b|\bnot\s+(?:yet\s+)?balanced\b|\bbalanc(?:e|es|ing)\b")] private static partial Regex StillToBalance();

    public string? Problem(string sentence, IReadOnlyList<string> sources)
    {
        var equations = ChemicalEquation.Find(sentence);
        if (equations.Count == 0) return null;
        var printed = sources.SelectMany(ChemicalEquation.Find).ToList();
        if (equations.FirstOrDefault(x => !printed.Any(x.SameReaction)) is { } invented) return $"no source prints the reaction {invented.Text}";
        return StillToBalance().IsMatch(ArabicText.Normalize(sentence)) && !equations.Any(x => x.IsBalanced) ? null
            : equations.FirstOrDefault(x => !x.IsBalanced) is { } wrong && !StillToBalance().IsMatch(ArabicText.Normalize(sentence)) ? $"the chemical equation is not balanced ({wrong.Text})" : null;
    }
}
