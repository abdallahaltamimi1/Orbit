using System.Text.RegularExpressions;
using Orbit.Web.Reports.Analysis.Smart;

namespace Orbit.Web.Reports.Analysis;

/// <summary>One sentence as a model must send it: the text with {{E1}} in place of figures, the figures it rests on, and the comparison it makes.</summary>
internal sealed record EvidenceSentence(string? Text, List<string>? Evidence, EvidenceClaim? Compare)
{
    /// <summary>The same form for the model, as a part of a larger schema.</summary>
    public const string Schema = """{"type":"object","additionalProperties":false,"required":["text","evidence"],"properties":{"text":{"type":"string"},"evidence":{"type":"array","items":{"type":"string"}},"compare":{"type":"object","additionalProperties":false,"required":["left","relation","right"],"properties":{"left":{"type":"string"},"relation":{"enum":["higher","lower","equal"]},"right":{"type":"string"}}}}}""";
    public const string ListSchema = "{\"type\":\"array\",\"items\":" + Schema + "}";
}

internal sealed record EvidenceClaim(string? Left, string? Relation, string? Right);

/// <summary>
/// Checks one written sentence against the figures of an <see cref="EvidenceBook"/> and then puts the real numbers in. Any feature that lets a model explain
/// figures can use it, so a finding or a recommendation never rests on something the server did not calculate.
/// </summary>
internal static partial class EvidenceSentences
{
    /// <summary>"Submission rate: {{E1}}", the form of a list and not of a sentence.</summary>
    [GeneratedRegex(@":\s*\{\{E\d+\}\}")] private static partial Regex Pairs();

    /// <summary>The sign of a word that was hidden from the model, or the list of evidence written into the sentence.</summary>
    [GeneratedRegex(@"\bX\b|\b[Ee]vidence\s*:")] private static partial Regex Hidden();

    [GeneratedRegex(@"(?<=[.!?؟])\s+(?=\S)")] private static partial Regex Ends();
    [GeneratedRegex(@"[;؛]|\b(?:while|whereas|but|although)\b|(?<!\p{L})(?:بينما|لكن|ولكن|في حين)(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex Halves();

    /// <summary>The sentences of one text, so that each is checked by itself. The comparison goes with the sentence that shows one of its figures.</summary>
    public static IReadOnlyList<EvidenceSentence?> Split(EvidenceSentence? text)
    {
        // A text with the list of evidence in it does not have the asked form, so it is not taken apart but refused as a whole.
        if (text?.Text is not { } own || Hidden().IsMatch(own) || Ends().Split(own.Trim()) is not { Length: > 1 } sentences) return [text];
        return sentences.Select(s => (EvidenceSentence?)(text with { Text = s, Compare = text.Compare is { } c && EvidenceText.Ids(s).Any(id => id == c.Left || id == c.Right) ? c : null })).ToList();
    }

    /// <param name="advice">A step to consider states no fact, so it may stand without a figure. Everything else is checked in the same way.</param>
    /// <returns>The finished sentence, or the reason why it is refused.</returns>
    public static (SmartStatement? Statement, string? Problem) Check(EvidenceSentence? sentence, IReadOnlyDictionary<string, EvidenceItem> known, bool advice = false)
    {
        var text = sentence?.Text is { } own ? SmartSentences.Named(own, sentence.Evidence ?? [], known) : null;
        if ((EvidenceText.Problem(text, known, 500) ?? SmartSentences.Problem(text!, known)) is { } wrong) return (null, wrong);
        if (Hidden().IsMatch(text!)) return (null, "X stands for a hidden word, and the list of evidence has its own field. Write the sentence without them.");
        if (Pairs().Count(text!) > 1) return (null, "it is a list of names and values. Write a whole sentence.");

        // Every figure in the sentence is evidence, also when the model forgot to list it.
        var ids = (sentence!.Evidence ?? []).Concat(EvidenceText.Ids(text!)).Distinct().ToList();
        if (ids.Any(id => !known.ContainsKey(id))) return (null, "evidence names a figure that does not exist.");
        if (ids.Count == 0 && !advice) return (null, "a sentence needs at least one figure in evidence.");

        var compare = sentence.Compare is { Left: { } left, Relation: { } relation, Right: { } right } ? new EvidenceComparison(left, relation, right) : null;
        if (compare is not null) ids = ids.Append(compare.Left).Append(compare.Right).Where(known.ContainsKey).Distinct().ToList();
        var cited = ids.Select(id => known[id]).ToList();
        var problem = EvidenceText.DirectionProblem(text!, compare, cited, known);
        // The model often leaves the comparison out, or lists another one than it writes. The figures of the sentence say what is true, and the words have to agree with them.
        bool True(string words) => EvidenceText.DirectionProblem(words, null, cited, known) is null || SmartSentences.Comparisons(words, known).Any(c => EvidenceText.DirectionProblem(words, c, cited, known) is null);
        // "A rose while B fell" makes two statements, and each half must be true.
        if (problem is not null && (True(text!) || Halves().Split(text!) is { Length: > 1 } halves && halves.All(True))) problem = null;
        return problem is not null ? (null, problem) : (new SmartStatement(EvidenceText.Fill(text!, known), ids.Select(id => $"{known[id].Label}: {known[id].Value}").ToList()), null);
    }
}
