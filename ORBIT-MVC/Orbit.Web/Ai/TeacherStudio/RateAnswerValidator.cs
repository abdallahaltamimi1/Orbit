using System.Globalization;
using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;
using Orbit.Ai.Rag;
using Orbit.Ai.Text;
using Orbit.Web.Ai.StudentLearning;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// The same case as one the source works out, with another value: a source prints "about 10% passes on" and "if the grass stores 10000 kJ, about 1000 kJ
/// passes to the grasshoppers", and the question gives 20000 kJ. ORBIT uses the source's own ratio, and only when a printed percentage explains it.
/// The question must speak about the same things: a word that neither sentence has ("how much is lost?") leaves the question undecided.
/// </summary>
public sealed partial class RateAnswerValidator : IAnswerValidator
{
    private const int MaxLevels = 4;
    [GeneratedRegex(@"(\d+(?:[.,]\d+)?)\s*[%٪]")] private static partial Regex Percent();
    [GeneratedRegex(@"[،؛,;:]\s+|\s+and\s+|\s+و(?=\p{L})", RegexOptions.IgnoreCase)] private static partial Regex FactEnd();
    [GeneratedRegex(@"(?<!\p{L})(?:ليس|ليست|لا|غير|not)(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex Denied();

    public AnswerJudgement Check(LearningQuestion question, IReadOnlyList<string> passages, bool arabic)
    {
        if (Denied().IsMatch(question.Prompt) || Percent().IsMatch(question.Prompt) || SchoolQuantities.Read(question.Prompt) is not [{ Unit.Length: > 0 } given]) return AnswerJudgement.NotDecided;
        var asked = Words(question.Prompt);
        var sentences = AnswerValidators.Sentences(passages).ToList();
        foreach (var rate in sentences.Where(x => Percent().IsMatch(x)))
            foreach (var example in sentences)
            {
                if (Ratio(example, given, asked) is not { } ratio || Levels(rate, ratio) is not { } used) continue;
                var known = Words(rate).Concat(Words(example)).ToHashSet();
                if (!asked.All(known.Contains)) continue;
                var expected = given with { Value = given.Value * (decimal)ratio };
                var result = AnswerValidators.Judge(question, text => SchoolQuantities.Read(text) is [{ Unit.Length: > 0 } one] ? SchoolQuantities.Same(one, expected) : null);
                return new(result, rate, result != NumericKeyResult.Proven ? null
                    : string.Create(CultureInfo.InvariantCulture, $"{given.Value:0.######} {given.Unit} × {used} = {expected.Value:0.######} {given.Unit}"));
            }
        return AnswerJudgement.NotDecided;
    }

    /// <summary>The result of the example divided by its given value, for the thing the question asks about.</summary>
    private static double? Ratio(string example, SchoolQuantity given, HashSet<string> asked)
    {
        var facts = FactEnd().Split(example).Select(x => (Quantities: SchoolQuantities.Read(x), Words: Words(x))).Where(x => x.Quantities.Count > 0).ToList();
        if (facts.Count < 2 || facts.Any(x => x.Quantities.Count != 1 || x.Quantities[0].Unit != given.Unit) || facts[0].Quantities[0].Value <= 0) return null;
        // What only this fact speaks about: "grass stores", "grasshoppers", "frogs".
        List<string> Own(int i) => facts[i].Words.Where(x => facts.Where((_, j) => j != i).All(y => !y.Words.Contains(x))).ToList();
        if (Own(0) is not { Count: > 0 } start || !start.All(asked.Contains)) return null;
        var results = Enumerable.Range(1, facts.Count - 1).ToList();
        var meant = results.Where(i => Own(i) is { Count: > 0 } own && own.All(asked.Contains)).ToList();
        if (meant is not [var one] || results.Any(i => i != one && Own(i).Any(asked.Contains))) return null;
        return (double)facts[one].Quantities[0].Value / (double)facts[0].Quantities[0].Value;
    }

    /// <summary>"10%" or "10% × 10%" when the printed percentage, used once for each level, gives the ratio; otherwise null.</summary>
    private static string? Levels(string rate, double ratio)
    {
        if (Percent().Matches(SchoolQuantities.AsciiDigits(rate)) is not [var only] || !double.TryParse(only.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var percent)) return null;
        for (var n = 1; n <= MaxLevels; n++)
            if (Math.Abs(Math.Pow(percent / 100, n) - ratio) <= 1e-9 * ratio) return string.Join(" × ", Enumerable.Repeat(only.Groups[1].Value + "%", n));
        return null;
    }

    // "How much", «كم»: the question itself.
    private static readonly HashSet<string> Asking = new(StringComparer.Ordinal) { "much", "many", "amount", "كم", "مقدار", "كميه" };
    // Whole words, so "grass" is not "grasshopper". Only a plural ending is taken off.
    private static HashSet<string> Words(string text) =>
        SourceSupport.ContentTerms(ArabicText.Normalize(text)).Where(x => !char.IsDigit(x[0]) && SchoolQuantities.Unit(x) is null).Select(x => char.IsAsciiLetter(x[0]) ? x.TrimEnd('s') : x).Where(x => !Asking.Contains(x)).ToHashSet(StringComparer.Ordinal);
}
