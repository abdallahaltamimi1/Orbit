using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;
using Orbit.Ai.Rag;
using Orbit.Ai.Text;

namespace Orbit.Ai.Validation;

/// <summary>
/// Whether the answer of a worked example is proven without a sentence that says all of it: by its own steps, or fact by fact. "The resistance is 6 Ω." is printed in no source when the source ends with
/// "12 V ÷ 2 A = 6 Ω", and a comparison of words refuses it. The calculation proves it. The steps themselves are checked as before.
/// </summary>
public static partial class WorkedAnswer
{
    [GeneratedRegex(@"[،؛,;]\s+(?:و|and\s+)?|\s+and\s+|\s+و(?=\p{L})", RegexOptions.IgnoreCase)] private static partial Regex FactEnd();
    [GeneratedRegex(@"(?<=[.!?؟])\s+|\r?\n+")] private static partial Regex SentenceEnd();
    [GeneratedRegex(@"«([^»]{3,})»|""([^""]{3,})""|“([^”]{3,})”")] private static partial Regex Quoted();
    private static readonly HashSet<string> Equal = ArabicText.Tokenize("equal equals يساوي تساوي يكون تكون", dropStopWords: false).ToHashSet(StringComparer.Ordinal);
    private static string Plain(string text) => string.Join(' ', ArabicText.Tokenize(text, dropStopWords: false));

    /// <summary>
    /// "The subject is A and the predicate is B." when the source says each half, word for word, about the very text that the example quotes. Without such a
    /// quoted text a half sentence could be taken out of its condition, so then nothing is proven.
    /// </summary>
    public static bool IsStated(string example, string answer, IReadOnlyList<string> passages)
    {
        var quoted = Quoted().Matches(example).Select(x => Plain(x.Groups.Values.Skip(1).First(y => y.Success).Value)).Where(x => x.Length > 0).ToList();
        if (quoted.Count == 0) return false;
        var about = passages.SelectMany(x => SentenceEnd().Split(x)).Where(x => Quoted().Matches(x).Any(y => quoted.Contains(Plain(y.Value)))).ToList();
        var facts = FactEnd().Split(answer).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        return facts.Count > 0 && facts.All(x => Plain(x) is var fact && fact.Split(' ').Length >= 3 && about.Any(y => (" " + Plain(Quoted().Replace(y, " ")) + " ").Contains(" " + fact + " ", StringComparison.Ordinal) &&
            SourceSupport.Conflicts(x, SourceSupport.ContentTerms(x), y) is null));
    }

    // "12 N ÷ 4 kg", "12 / 4", "(6 + 4) × 2": a sign of calculation right before a number. The line in "m/s²" is none.
    [GeneratedRegex(@"\p{Nd}[^\p{Nd}=]*?[÷/×*+−\-xX]\s*\(?\s*\p{Nd}")] private static partial Regex Operation();
    [GeneratedRegex(@"(?<!\p{L})(?:و|ف)?(?:ن?قسم\p{L}*|بقسمه|قسمه|ن?ضرب\p{L}*|بضرب|ن?جمع\p{L}*|بجمع|ن?طرح\p{L}*|بطرح|divid\p{L}*|multipl\p{L}*|subtract\p{L}*|add(?:ing|ed)?|times)(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex OperationWord();

    /// <summary>Whether a step calculates with two values, in signs or in words, and is not wrong. A sentence that only names the values and the result is no calculation.</summary>
    public static bool IsCalculation(string step) =>
        (Operation().IsMatch(step) || OperationWord().IsMatch(ArabicText.Normalize(step)) && SchoolQuantities.Read(step).Count >= 2) && DerivedCalculation.Arithmetic(step) != false;

    /// <summary>
    /// False when the answer is a quantity that had to be calculated from the values of the example and no step calculates it, or when the calculated result
    /// is another one than the answer. An answer in words, a count, a rounded or a repeated value needs no calculation.
    /// </summary>
    public static bool ShowsCalculation(string given, string question, IReadOnlyList<string> steps, string answer)
    {
        var known = SchoolQuantities.Read(given + " \n " + question).Where(x => x.Unit.Length > 0).ToList();
        if (known.Count < 2 || SchoolQuantities.Read(answer).LastOrDefault() is not { Unit.Length: > 0 } result || known.Any(x => SchoolQuantities.Same(x, result))) return true;
        var calculated = steps.Append(answer).Where(IsCalculation).ToList();
        if (calculated.Count == 0) return false;
        var results = calculated.Where(x => x.Contains('=')).SelectMany(x => SchoolQuantities.Read(x[(x.LastIndexOf('=') + 1)..]).Take(1)).Where(x => x.Unit == result.Unit).ToList();
        return results.Count == 0 || results.Any(x => SchoolQuantities.Same(x, result) || SchoolQuantities.IsRounded(result, x.Value));
    }

    /// <param name="lines">What is given, the question and the steps.</param>
    public static bool Follows(IReadOnlyList<string> lines, string answer)
    {
        // Only words the example already uses, so the result cannot be given to another quantity.
        var terms = SourceSupport.ContentTerms(answer).Where(x => !char.IsDigit(x[0]) && !Equal.Contains(x)).ToList();   // the number itself is proven below
        if (SourceSupport.LexicalCoverage(terms, string.Join('\n', lines)) < 1) return false;

        // An equation: the answer names every solution of the equation the example starts with.
        if (lines.SelectMany(AlgebraicEquation.Find).FirstOrDefault(x => x.Unknown is not null && x.Solved is null) is { } equation)
        {
            if (equation.Solutions() is not { Count: > 0 } solutions) return false;
            var stated = AlgebraicEquation.Find(answer).Select(x => x.Solved).Where(x => x is not null).Select(x => x!.Value).ToList();
            if (stated.Count == 0 && SchoolQuantities.Read(answer) is [{ Unit.Length: 0 } one] && AlgebraicEquation.Value(answer.Substring(one.Index, one.Length)) is { } value) stated.Add(value.Value);
            return stated.Distinct().Count() == solutions.Count && !stated.Except(solutions).Any();
        }
        // A quantity: the last result of a step whose arithmetic and units are right.
        return SchoolQuantities.Read(answer) is [var result] && lines.Any(x => x.LastIndexOf('=') is > 0 and var at && DerivedCalculation.Arithmetic(x) == true &&
            SchoolQuantities.Read(x[(at + 1)..]) is [var last] && SchoolQuantities.Same(last, result));
    }
}
