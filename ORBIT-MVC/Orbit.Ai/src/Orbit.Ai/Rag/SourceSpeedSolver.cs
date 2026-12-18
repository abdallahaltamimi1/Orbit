using System.Globalization;
using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Text;

namespace Orbit.Ai.Rag;

public sealed record VerifiedSpeed(decimal DistanceMetres, string TimeInputs, decimal TimeSeconds, decimal Speed,
    RetrievedChunk ProblemSource, int ProblemNumber, RetrievedChunk FormulaSource, int FormulaNumber,
    RetrievedChunk? ConversionSource, int ConversionNumber);

/// <summary>
/// Applies a cited distance/time formula to matching source problem data. It does not
/// ask the model to invent a result or accept an unverified numeric explanation.
/// </summary>
public static class SourceSpeedSolver
{
    // A speed value such as 20 m/s is not a distance. Never consume the m prefix of a compound unit.
    private static readonly Regex Quantity = new(@"(?<!\d)(?<n>\d+(?:[.,]\d+)?)\s*(?<u>km|m|min|s)(?![A-Za-z/⁄])", RegexOptions.Compiled);
    private static readonly Dictionary<string, int> ArabicNumbers = new(StringComparer.Ordinal)
    {
        ["واحد"] = 1, ["واحدة"] = 1, ["اثنان"] = 2, ["اثنتان"] = 2,
        ["ثلاث"] = 3, ["ثلاثة"] = 3, ["اربع"] = 4, ["خمسة"] = 5,
        ["عشر"] = 10, ["عشرة"] = 10, ["عشرون"] = 20, ["ثلاثون"] = 30,
        ["اربعون"] = 40, ["خمسون"] = 50, ["ستون"] = 60, ["سبعون"] = 70,
        ["ثمانون"] = 80, ["تسعون"] = 90
    };

    public static bool IsQuestion(string question)
    {
        var normalized = ArabicText.Normalize(question);
        if (normalized.Contains("تسارع") || question.Contains("acceleration", StringComparison.OrdinalIgnoreCase))
            return false;
        return (normalized.Contains("سرع") || question.Contains("speed", StringComparison.OrdinalIgnoreCase)) &&
            ReadQuantities(normalized).Any(q => q.Unit is "m" or "km");
    }

    public static bool TrySolve(string question, IReadOnlyList<RetrievedChunk> chunks, out VerifiedSpeed? solved)
    {
        solved = null;
        var normalized = ArabicText.Normalize(question);
        if (!IsQuestion(question)) return false;
        var distance = ReadQuantities(normalized).FirstOrDefault(q => q.Unit is "m" or "km");
        if (distance.Value <= 0) return false;
        var times = ReadQuantities(normalized).Where(q => q.Unit is "s" or "min").ToList();
        if (times.Count == 0) times = ReadWrittenTime(normalized);
        if (times.Count == 0 || times.Count > 2) return false;

        var sourceMatch = chunks.Select((chunk, index) => (chunk, index))
            .SelectMany(entry => ClaimSupport.RegionSpans(entry.chunk).Select(span => (entry.chunk, entry.index, span)))
            .FirstOrDefault(entry => HasMatchingProblem(entry.span, distance, times));
        if (sourceMatch.chunk is null) return false;
        var formula = chunks.Select((chunk, index) => (chunk, index))
            .SelectMany(entry => ClaimSupport.RegionSpans(entry.chunk).Select(span => (entry.chunk, entry.index, span)))
            .FirstOrDefault(entry => HasSpeedFormula(entry.span));
        if (formula.chunk is null) return false;

        RetrievedChunk? conversionSource = null;
        var conversionNumber = 0;
        if (times.Any(time => time.Unit == "min") &&
            !SourceConversionSolver.TryFindRelation("min", "s", chunks,
                out conversionSource, out conversionNumber)) return false;

        if (!ScientificCalculator.TryConvert(distance.Value, distance.Unit, "m", out var metres)) return false;
        decimal seconds = 0;
        foreach (var time in times)
        {
            if (!ScientificCalculator.TryConvert(time.Value, time.Unit, "s", out var part)) return false;
            seconds += part.Value;
        }
        if (seconds <= 0 || !ScientificCalculator.TryEvaluate(
            $"{metres.Value.ToString(CultureInfo.InvariantCulture)}/{seconds.ToString(CultureInfo.InvariantCulture)}", out var speed)) return false;
        var timeInputs = string.Join(" + ", times.Select(t =>
            $"{t.Value.ToString(CultureInfo.InvariantCulture)} {t.Unit}"));
        solved = new VerifiedSpeed(metres.Value, timeInputs, seconds, speed, sourceMatch.chunk, sourceMatch.index + 1,
            formula.chunk, formula.index + 1, conversionSource, conversionNumber);
        return true;
    }

    internal static List<(decimal Value, string Unit)> ReadQuantities(string text) => Quantity.Matches(text)
        .Select(match => (decimal.TryParse(match.Groups["n"].Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var number) ? number : 0, match.Groups["u"].Value)).ToList();

    private static List<(decimal Value, string Unit)> ReadWrittenTime(string text)
    {
        var times = new List<(decimal, string)>();
        var words = text.Split([' ', '،', '.', '؛'], StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            var word = words[i].Trim();
            var unit = word.StartsWith("دقيق", StringComparison.Ordinal) ? "min" :
                word.StartsWith("ثاني", StringComparison.Ordinal) ? "s" : "";
            if (unit.Length == 0) continue;
            var previous = i > 0 ? words[i - 1].TrimStart('و') : "";
            var value = ArabicNumbers.TryGetValue(previous, out var written) ? written :
                word.EndsWith("تين", StringComparison.Ordinal) || word.EndsWith("تان", StringComparison.Ordinal) ? 2 : 1;
            times.Add((value, unit));
        }
        return times;
    }

    private static bool HasMatchingProblem(string span, (decimal Value, string Unit) distance,
        List<(decimal Value, string Unit)> times)
    {
        var inSource = ReadQuantities(ArabicText.Normalize(span));
        return inSource.Contains(distance) && times.All(inSource.Contains);
    }

    internal static bool HasSpeedFormula(string span)
    {
        var normalized = ArabicText.Normalize(span);
        return (normalized.Contains("السرعه") || normalized.Contains("speed", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("v =")) &&
            Regex.IsMatch(normalized, @"\bv\s*=\s*\(?[δdDxX][\p{L}0-9]*\)?\s*/\s*\(?[δtT][\p{L}0-9]*\)?");
    }
}
