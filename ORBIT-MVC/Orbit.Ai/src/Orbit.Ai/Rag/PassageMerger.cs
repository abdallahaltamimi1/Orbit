using System.Text.Json;
using System.Text.Json.Nodes;
using Orbit.Ai.Knowledge;

namespace Orbit.Ai.Rag;

/// <summary>
/// P2: merges retrieved passages that are pieces of the SAME textbook text before they are numbered S1..Sn for the model.
///
/// The chunker cuts a book into consecutive chunks that repeat the end of one chunk at the start of the next (the overlap tail). When two such
/// neighbours are both retrieved, the model sees the same sentences under two passage numbers: that wastes prompt space and makes the
/// passage number of a quotation ambiguous (a recorded cause of "evidence cites the wrong passage").
///
/// Two passages are merged ONLY when ALL hold:
///   - same source, same version (never across books or editions);
///   - page ranges touch or overlap;
///   - consecutive chunk ordinals when both are known (an ordinal below 0 means "unknown", used only by offline replays);
///   - the text proves it: the end of one is exactly the start of the other (at least <see cref="MinOverlapChars"/> characters), or one passage
///     is contained word for word in the other.
/// A group whose order cannot be established unambiguously is left as it was (never guessed). Merging only concatenates exact text: no character
/// of either passage is changed, so notation, numbers and units are preserved. The merged passage takes the place of its best-ranked member,
/// keeps both chunk identities in its id, the union of the page ranges, and the region provenance of both (offsets shifted).
/// </summary>
public static class PassageMerger
{
    public const int MinOverlapChars = 40;

    public sealed record Result(IReadOnlyList<RetrievedChunk> Chunks, IReadOnlyDictionary<int, int> Map)
    {
        /// <summary>Passage number (1-based) before merging -> passage number after merging.</summary>
        public int NewNumber(int oldNumber) => Map.TryGetValue(oldNumber, out var n) ? n : oldNumber;
    }

    public static Result Merge(IReadOnlyList<RetrievedChunk> chunks)
    {
        var parent = Enumerable.Range(0, chunks.Count).ToArray();
        int Find(int i) => parent[i] == i ? i : parent[i] = Find(parent[i]);
        for (var a = 0; a < chunks.Count; a++)
            for (var b = a + 1; b < chunks.Count; b++)
                if (Related(chunks[a], chunks[b])) parent[Find(b)] = Find(a);

        var groups = Enumerable.Range(0, chunks.Count).GroupBy(Find).Select(g => g.ToList()).ToList();
        var built = new Dictionary<int, RetrievedChunk>();   // group's first (best-ranked) index -> passage
        var membersOf = new Dictionary<int, List<int>>();
        foreach (var group in groups)
        {
            var first = group.Min();
            if (group.Count > 1 && Chain(group.Select(i => chunks[i]).ToList()) is { } merged)
            {
                built[first] = merged;
                membersOf[first] = group;
            }
            else foreach (var i in group) { built[i] = chunks[i]; membersOf[i] = [i]; }
        }
        var order = built.Keys.Order().ToList();
        var map = new Dictionary<int, int>();
        for (var n = 0; n < order.Count; n++)
            foreach (var member in membersOf[order[n]]) map[member + 1] = n + 1;
        return new Result(order.Select(k => built[k]).ToList(), map);
    }

    private static bool SameText(RetrievedChunk a, RetrievedChunk b) =>
        a.Source.Id == b.Source.Id && a.Chunk.SourceId == b.Chunk.SourceId && a.Chunk.Version == b.Chunk.Version;

    private static bool Related(RetrievedChunk a, RetrievedChunk b)
    {
        if (!SameText(a, b)) return false;
        if (a.Chunk.PageEnd < b.Chunk.PageStart - 1 || b.Chunk.PageEnd < a.Chunk.PageStart - 1) return false;
        if (a.Chunk.Ordinal >= 0 && b.Chunk.Ordinal >= 0 && Math.Abs(a.Chunk.Ordinal - b.Chunk.Ordinal) != 1) return false;
        var (x, y) = (a.Chunk.Text, b.Chunk.Text);
        return Contains(x, y) || Contains(y, x) || Overlap(x, y) > 0 || Overlap(y, x) > 0;
    }

    private static bool Contains(string outer, string inner) => inner.Length >= MinOverlapChars && outer.Contains(inner, StringComparison.Ordinal);

    /// <summary>The length of the longest suffix of <paramref name="first"/> that is a prefix of <paramref name="second"/> (0 when below the minimum).</summary>
    public static int Overlap(string first, string second)
    {
        for (var k = Math.Min(first.Length, second.Length); k >= MinOverlapChars; k--)
            if (string.CompareOrdinal(first, first.Length - k, second, 0, k) == 0) return k;
        return 0;
    }

    /// <summary>Joins a group into one passage, or null when the order is not provable (then nothing is merged).</summary>
    private static RetrievedChunk? Chain(List<RetrievedChunk> group)
    {
        // Passages contained in another member add nothing: drop them (their pages are covered by the container's provenance below).
        var kept = group.Where(c => !group.Any(o => !ReferenceEquals(o, c) && o.Chunk.Text.Length > c.Chunk.Text.Length && Contains(o.Chunk.Text, c.Chunk.Text))).ToList();
        if (kept.Count == 0) return null;
        List<RetrievedChunk> ordered;
        if (kept.All(c => c.Chunk.Ordinal >= 0)) ordered = kept.OrderBy(c => c.Chunk.Ordinal).ToList();
        else
        {
            // Without ordinals: a unique start (no other member's end overlaps into it) and a unique next step at every link.
            var starts = kept.Where(c => !kept.Any(o => !ReferenceEquals(o, c) && Overlap(o.Chunk.Text, c.Chunk.Text) > 0)).ToList();
            if (starts.Count != 1) return kept.Count == 1 ? Combine(group, kept, [kept[0]]) : null;
            ordered = [starts[0]];
            while (ordered.Count < kept.Count)
            {
                var next = kept.Where(c => !ordered.Contains(c) && Overlap(ordered[^1].Chunk.Text, c.Chunk.Text) > 0).ToList();
                if (next.Count != 1) return null;
                ordered.Add(next[0]);
            }
        }
        for (var i = 1; i < ordered.Count; i++)
            if (Overlap(ordered[i - 1].Chunk.Text, ordered[i].Chunk.Text) == 0) return null;   // consecutive ordinals must also overlap in text
        return Combine(group, kept, ordered);
    }

    private static RetrievedChunk Combine(List<RetrievedChunk> group, List<RetrievedChunk> kept, List<RetrievedChunk> ordered)
    {
        var text = ordered[0].Chunk.Text;
        var regions = new JsonArray();
        AddRegions(regions, ordered[0].Chunk.RegionMetadata, 0, 0);
        for (var i = 1; i < ordered.Count; i++)
        {
            var overlap = Overlap(ordered[i - 1].Chunk.Text, ordered[i].Chunk.Text);
            var offset = text.Length - overlap;   // where the next passage starts inside the merged text
            AddRegions(regions, ordered[i].Chunk.RegionMetadata, offset, overlap);
            text += ordered[i].Chunk.Text[overlap..];
        }
        var best = group[0];
        var chunk = new Chunk
        {
            Id = string.Join("+", ordered.Select(c => c.Chunk.Id)),
            SourceId = best.Chunk.SourceId, Version = best.Chunk.Version, Ordinal = ordered[0].Chunk.Ordinal,
            PageStart = group.Min(c => c.Chunk.PageStart), PageEnd = group.Max(c => c.Chunk.PageEnd),
            Heading = ordered[0].Chunk.Heading, Text = text,
            RegionMetadata = regions.Count == 0 ? null : regions.ToJsonString()
        };
        return new RetrievedChunk(chunk, best.Source, group.Max(c => c.Score), group.Max(c => c.LexicalScore), group.Max(c => c.VectorScore));
    }

    /// <summary>Copies region provenance, shifting text offsets; regions that lie entirely in the repeated overlap are not duplicated.</summary>
    private static void AddRegions(JsonArray target, string? json, int offset, int skipBelow)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        JsonNode? parsed;
        try { parsed = JsonNode.Parse(json); }
        catch (JsonException) { return; }
        if (parsed is not JsonArray items) return;
        foreach (var item in items)
        {
            if (item is not JsonObject region) continue;
            var start = region["TextStart"]?.GetValue<int>() ?? 0;
            var length = region["TextLength"]?.GetValue<int>() ?? 0;
            if (offset > 0 && start + length <= skipBelow) continue;
            var copy = (JsonObject)region.DeepClone();
            copy["TextStart"] = start + offset;
            target.Add(copy);
        }
    }
}
