using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Text;

namespace Orbit.Ai.Rag;

public sealed record VerifiedSignificantFigures(string Measurement, int Count,
    RetrievedChunk Source, int SourceNumber, string Evidence);

/// <summary>
/// Counts leading-zero decimal measurements only when an authorized source states
/// the significant-figure rule. Other formats remain with normal grounded generation.
/// </summary>
public static class SourceSignificantFiguresSolver
{
    private static readonly Regex DecimalMeasurement = new(@"(?<!\d)(?<value>0[.,٫]0*\d*[1-9]\d*)(?!\d)", RegexOptions.Compiled);

    public static bool IsQuestion(string question) =>
        DecimalMeasurement.IsMatch(ArabicText.Normalize(question)) &&
        (ArabicText.Normalize(question).Contains("معنوي") ||
         question.Contains("significant figure", StringComparison.OrdinalIgnoreCase));

    public static string RuleQuery(string language) => language == "ar"
        ? "الأصفار يسار أول عدد غير صفري الفاصلة العشرية الأرقام المعنوية"
        : "leading zeros left of first nonzero digit after decimal point significant figures";

    public static bool TrySolve(string question, IReadOnlyList<RetrievedChunk> chunks, out VerifiedSignificantFigures? solved)
    {
        solved = null;
        if (!IsQuestion(question)) return false;
        var measurement = DecimalMeasurement.Match(ArabicText.Normalize(question));
        if (!measurement.Success) return false;
        var value = measurement.Groups["value"].Value.Replace('٫', '.').Replace(',', '.');
        var count = ScientificCalculator.CountSignificantFigures(value);
        if (count == 0) return false;
        for (var index = 0; index < chunks.Count; index++)
        foreach (var span in ClaimSupport.RegionSpans(chunks[index]))
        {
            var source = ArabicText.Normalize(span).ToLowerInvariant();
            var hasRule = (source.Contains("اصفار") || source.Contains("الصفر") || source.Contains("zeros")) &&
                (source.Contains("معنوي") || source.Contains("significant")) &&
                (source.Contains("يسار") || source.Contains("left") || source.Contains("موقع الفاصله")) &&
                (source.Contains("لا تعد") || source.Contains("ليست") || source.Contains("not significant"));
            if (!hasRule) continue;
            solved = new VerifiedSignificantFigures(value, count, chunks[index], index + 1, span);
            return true;
        }
        return false;
    }
}
