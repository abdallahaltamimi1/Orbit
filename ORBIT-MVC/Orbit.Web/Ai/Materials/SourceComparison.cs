using System.Text.RegularExpressions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Retrieval;
using Orbit.Ai.Security;
using Orbit.Ai.Text;
using Orbit.Ai.Validation;

namespace Orbit.Web.Ai.Materials;

/// <summary>Two sentences about the same thing that do not agree, each with its own source.</summary>
public sealed record SourceDifference(string School, string SchoolSource, string Orbit, string OrbitSource, string OrbitSourceId, int OrbitVersion);

/// <summary>How a text names one of its sources: the marker in the text, and the title with its page.</summary>
public sealed record NamedSource(string Marker, string Name)
{
    public static IReadOnlyList<NamedSource> Of(IEnumerable<Citation> citations) =>
        [.. citations.Where(x => x.Cited).Select(x => new NamedSource(x.Marker, $"{x.SourceTitle}, {x.PageStart}"))];
}

/// <summary>
/// Compares a text written from a school's material with ORBIT's curriculum, sentence by sentence, without a model. It looks for the disagreements that can be
/// seen for certain: one says "not" and the other does not, they give different numbers, or one says "increases" where the other says "decreases". It does not
/// understand meaning, and it cannot compare two languages, so finding nothing does not prove that both sources agree.
/// </summary>
public sealed partial class SourceComparison(HybridRetriever retriever)
{
    private const int MaxDifferences = 3, MinWords = 3;
    /// <summary>Both sentences must consist mostly of the same words, otherwise they speak about different things.</summary>
    private const double SameThing = 0.65;

    [GeneratedRegex(@"\d+(?:[.,]\d+)?")] private static partial Regex Number();

    /// <param name="orbit">Which of ORBIT's sources count: the same subject, grade and edition.</param>
    public async Task<IReadOnlyList<SourceDifference>> FindAsync(string text, IReadOnlyList<NamedSource> named, string topic, RetrievalFilter orbit, CancellationToken ct)
    {
        var found = await retriever.RetrieveAsync(topic, orbit with { GlobalOnly = true }, 6, ct);
        return Differences(text, named, found.Chunks);
    }

    public static IReadOnlyList<SourceDifference> Differences(string text, IReadOnlyList<NamedSource> named, IReadOnlyList<RetrievedChunk> orbit)
    {
        var other = orbit.SelectMany(chunk => LessonClaimSupport.Sentences(chunk.Chunk.Text).Select(sentence => (Text: sentence.Trim(), chunk.Source, chunk.Chunk))).ToList();
        List<SourceDifference> differences = [];
        foreach (var marked in LessonClaimSupport.Sentences(text))
        {
            var said = LessonClaimSupport.WithoutMarkers(marked).Trim();
            if (Words(said) is not { Count: >= MinWords } words || said.EndsWith('?') || said.EndsWith('؟')) continue;
            var alike = other.Select(x => (x.Text, x.Source, x.Chunk, Share: Alike(words, x.Text))).Where(x => x.Share >= SameThing).OrderByDescending(x => x.Share).ToList();
            // Another sentence of the curriculum that says the same settles it.
            if (alike.Count == 0 || alike.Any(x => !Disagree(said, x.Text))) continue;
            var school = named.FirstOrDefault(c => marked.Contains($"[{c.Marker}]", StringComparison.Ordinal)) ?? named.FirstOrDefault();
            var closest = alike[0];
            differences.Add(new(Short(said), school?.Name ?? "", Short(closest.Text), $"{closest.Source.Title}, {closest.Chunk.PageStart}", closest.Source.Id, closest.Chunk.Version));
            if (differences.Count == MaxDifferences) break;
        }
        return differences;
    }

    private static bool Disagree(string a, string b)
    {
        if (SourcePolarity.Conflict(a, [b], cited: false) == "negation") return true;
        var (first, second) = (Numbers(a), Numbers(b));
        if (first.Count > 0 && second.Count > 0 && !first.Overlaps(second)) return true;
        var (one, two) = (ChangedFact.Directions(a), ChangedFact.Directions(b));
        // "The more A, the less B" and "the less A, the more B" are the same, so the directions of a sentence count together.
        return one.Count > 0 && one.Count == two.Count && one.Aggregate(1, (x, y) => x * y) != two.Aggregate(1, (x, y) => x * y);
    }

    /// <summary>The words that say what a sentence is about: without its numbers and without "increases" and "decreases".</summary>
    private static List<string> Words(string sentence) => SourceSupport.ContentTerms(ChangedFact.WithoutDirections(sentence)).Where(word => !char.IsDigit(word[0])).ToList();

    /// <summary>The smaller of both shares, so a short sentence does not match a long one that only mentions it.</summary>
    private static double Alike(List<string> words, string sentence) => Words(sentence) is { Count: >= MinWords } others
        ? Math.Min(SourceSupport.LexicalCoverage(words, sentence), SourceSupport.LexicalCoverage(others, string.Join(' ', words))) : 0;

    private static HashSet<string> Numbers(string text) => [.. Number().Matches(ArabicText.Normalize(text)).Select(x => x.Value.Replace(',', '.'))];
    private static string Short(string text) => text.Length <= 300 ? text : text[..300] + "…";
}
