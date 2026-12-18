using System.Globalization;
using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Text;

namespace Orbit.Ai.Rag;

public sealed record VerifiedWorkPower(decimal Force, decimal Distance, decimal Time,
    decimal Work, decimal Power, RetrievedChunk WorkSource, int WorkNumber,
    RetrievedChunk PowerSource, int PowerNumber, RetrievedChunk EnergySource, int EnergyNumber);

/// <summary>
/// Uses three independent source relationships for work, power and kinetic-energy
/// change. The input values come from the student's question; no model key is used.
/// </summary>
public static class SourceWorkPowerSolver
{
    private static readonly Regex Quantity = new(@"(?<!\d)(?<n>\d+(?:[.,]\d+)?)\s*(?<u>[Nn]|m|s)(?![A-Za-z])", RegexOptions.Compiled);

    public static bool IsQuestion(string question)
    {
        var text = ArabicText.Normalize(question).ToLowerInvariant();
        return (text.Contains("شغل") || text.Contains("work")) &&
            (text.Contains("قدر") || text.Contains("power")) &&
            ((text.Contains("طاقه") && text.Contains("حركي")) || text.Contains("kinetic energy")) &&
            (text.Contains("املس") || text.Contains("frictionless") || text.Contains("smooth")) &&
            !text.Contains("عمود") && !text.Contains("زاويه") &&
            !text.Contains("perpendicular") && !text.Contains("angle");
    }

    public static bool TrySolve(string question, IReadOnlyList<RetrievedChunk> chunks, out VerifiedWorkPower? solved)
    {
        solved = null;
        if (!IsQuestion(question)) return false;
        var quantities = Quantity.Matches(ArabicText.Normalize(question)).Select(match =>
            (Value: decimal.TryParse(match.Groups["n"].Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var number) ? number : 0,
                Unit: match.Groups["u"].Value == "n" ? "N" : match.Groups["u"].Value)).ToList();
        var forces = quantities.Where(q => q.Unit == "N").ToList();
        var distances = quantities.Where(q => q.Unit == "m").ToList();
        var times = quantities.Where(q => q.Unit == "s").ToList();
        if (forces.Count != 1 || distances.Count != 1 || times.Count != 1 ||
            forces[0].Value <= 0 || distances[0].Value <= 0 || times[0].Value <= 0) return false;

        var workSource = Find(chunks, text => Regex.IsMatch(ArabicText.Normalize(text),
            @"\bwf\s*=\s*f\s*\.?\s*d\b", RegexOptions.IgnoreCase));
        var powerSource = Find(chunks, text => Regex.IsMatch(ArabicText.Normalize(text),
            @"\bp\d*\s*=\s*\(?wf\)?\s*/\s*\(?δt\)?", RegexOptions.IgnoreCase));
        var energySource = Find(chunks, text =>
        {
            var normalized = ArabicText.Normalize(text).ToLowerInvariant();
            return (normalized.Contains("الشغل المبذول") && normalized.Contains("يساوي التغير في طاقته الحركيه")) ||
                (normalized.Contains("work done") && normalized.Contains("change in kinetic energy"));
        });
        if (workSource.Chunk is null || powerSource.Chunk is null || energySource.Chunk is null) return false;

        if (!ScientificCalculator.TryConvert(forces[0].Value * distances[0].Value, "N.m", "J", out var work)) return false;
        if (!ScientificCalculator.TryConvert(work.Value / times[0].Value, "J/s", "W", out var power)) return false;
        solved = new VerifiedWorkPower(forces[0].Value, distances[0].Value, times[0].Value,
            work.Value, power.Value, workSource.Chunk, workSource.Number,
            powerSource.Chunk, powerSource.Number, energySource.Chunk, energySource.Number);
        return true;
    }

    private static (RetrievedChunk? Chunk, int Number) Find(IReadOnlyList<RetrievedChunk> chunks,
        Func<string, bool> hasRelationship)
    {
        for (var index = 0; index < chunks.Count; index++)
        {
            // Formula or theorem words can wrap across adjacent extracted lines in a chunk.
            var passage = string.Join(" ", ClaimSupport.RegionSpans(chunks[index]));
            if (hasRelationship(passage)) return (chunks[index], index + 1);
        }
        return (null, 0);
    }
}
