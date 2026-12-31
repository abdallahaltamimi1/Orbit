using System.Text.RegularExpressions;
using Orbit.Ai.Rag;

namespace Orbit.Web.Ai.TeacherStudio;

/// <summary>
/// Stable citation identifiers for a saved lesson, and clean text for exported documents.
///
/// The engine numbers its sources per request ([S1] is simply the first passage it retrieved THIS time), and a draft only keeps the
/// sources that were actually cited. Saved as-is, "[S3]" in the text would point at the wrong entry of the draft's numbered source list
/// whenever S2 was not cited, and a regenerated section would restart at [S1]. So every answer is renumbered into the draft's own list:
///   - the draft's source list is numbered S1, S2, ... in its stored order (the order the page and print view already show);
///   - a newly cited passage that is already in the list (same source, version and pages) reuses its number;
///   - a new passage gets the next number; markers the engine did not verify are removed.
/// Example: the engine cites its [S3] and [S1] in that order -> they become [S1] and [S2]; a regenerated section citing the same pages
/// as today's [S2] also writes [S2].
/// </summary>
public static partial class LessonCitations
{
    /// <summary>A draft never lists more sources than this (the same limit as before).</summary>
    public const int MaxSources = 20;

    [GeneratedRegex(@"\[S(\d+)\]")] private static partial Regex Marker();
    [GeneratedRegex(@"(\[S\d+\])(?:\s*\1)+")] private static partial Regex RepeatedMarker();

    /// <summary>The draft's sources with their stable markers. Drafts saved before markers were stored get their list position (what the page shows).</summary>
    public static IReadOnlyList<TeacherStudioSource> WithMarkers(IReadOnlyList<TeacherStudioSource> stored) =>
        stored.Select((source, i) => source with { Marker = $"S{i + 1}" }).ToList();

    /// <summary>
    /// Adds the passages one answer actually cited to the draft's list (reusing numbers for passages already listed) and returns the
    /// marker translation for that answer: engine number -> draft number.
    /// </summary>
    public static (IReadOnlyList<TeacherStudioSource> Sources, IReadOnlyDictionary<int, int> Map) Merge(
        IReadOnlyList<TeacherStudioSource> existing, IReadOnlyList<Citation> citations, string answerText)
    {
        var sources = WithMarkers(existing).ToList();
        var map = new Dictionary<int, int>();
        var cited = new Dictionary<int, Citation>();
        foreach (var citation in citations.Where(c => c.Cited))
            if (int.TryParse(citation.Marker.TrimStart('S'), out var number)) cited.TryAdd(number, citation);
        // First-cited passage first, so a new lesson reads [S1], [S2], ... from the top.
        foreach (var number in Marker().Matches(answerText).Select(m => int.Parse(m.Groups[1].Value)).Distinct())
        {
            if (!cited.TryGetValue(number, out var citation)) continue;
            var index = sources.FindIndex(s => s.SourceId == citation.SourceId && s.Version == citation.Version &&
                                               s.PageStart == citation.PageStart && s.PageEnd == citation.PageEnd);
            if (index < 0)
            {
                sources.Add(new TeacherStudioSource(citation.SourceId, citation.Version, citation.SourceTitle,
                    citation.PageStart, citation.PageEnd, $"S{sources.Count + 1}"));
                index = sources.Count - 1;
            }
            map[number] = index + 1;
        }
        return (sources, map);
    }

    /// <summary>Rewrites the engine's markers in one text to the draft's numbers; a marker with no verified source is dropped.</summary>
    public static string Renumber(string text, IReadOnlyDictionary<int, int> map)
    {
        var renumbered = Marker().Replace(text, m =>
            map.TryGetValue(int.Parse(m.Groups[1].Value), out var stable) ? $"[S{stable}]" : "");
        return RepeatedMarker().Replace(renumbered, "$1");
    }

    /// <summary>At most this many evidence facts are kept per draft, each at most <see cref="MaxEvidenceText"/> characters (the draft's
    /// source column has a fixed size; the oldest facts are dropped first when a draft is regenerated many times).</summary>
    public const int MaxEvidence = 30, MaxEvidenceText = 200;

    /// <summary>
    /// Stores the engine's verified evidence with the draft source each fact cites (engine number -> draft number through
    /// <paramref name="map"/>). A fact already stored for that source is not repeated.
    /// </summary>
    public static IReadOnlyList<TeacherStudioSource> AttachEvidence(IReadOnlyList<TeacherStudioSource> sources, IReadOnlyDictionary<int, int> map,
        IReadOnlyList<LessonEvidence>? evidence)
    {
        if (evidence is not { Count: > 0 }) return sources;
        static string Short(string text) => text.Length <= MaxEvidenceText ? text.Trim() : text[..MaxEvidenceText].TrimEnd() + "…";
        var list = sources.ToList();
        foreach (var item in evidence)
        {
            if (!map.TryGetValue(item.Source, out var stable)) continue;
            var existing = list[stable - 1].Evidence ?? [];
            var fact = new TeacherStudioEvidence(Short(item.Fact), Short(item.Passage));
            if (existing.Any(e => e.Fact == fact.Fact)) continue;
            list[stable - 1] = list[stable - 1] with { Evidence = [.. existing, fact] };
        }
        // Keep the newest facts when there are too many: drop from the front of each source's list, oldest source first.
        var total = list.Sum(s => s.Evidence?.Count ?? 0);
        for (var i = 0; i < list.Count && total > MaxEvidence; i++)
        {
            var facts = list[i].Evidence;
            if (facts is not { Count: > 0 }) continue;
            var drop = Math.Min(facts.Count, total - MaxEvidence);
            list[i] = list[i] with { Evidence = facts.Skip(drop).ToList() };
            total -= drop;
        }
        return list;
    }

    [GeneratedRegex(@"(?m)^[ \t>*#_\-•]*\**[ \t]*Evidence[ \t]*\**[ \t]*[:：]")] private static partial Regex EvidenceStart();

    /// <summary>The text before a model's "Evidence:" list (the whole text when there is none).</summary>
    public static string WithoutEvidence(string text) => EvidenceStart().Match(text) is { Success: true } m ? text[..m.Index] : text;

    // An unbracketed list such as "(S1, S2, S3)" that a model sometimes writes in running text.
    [GeneratedRegex(@"\s*\(\s*S\d+(?:\s*[,،;]\s*S?\d+)*\s*\)")] private static partial Regex LooseMarkerList();
    [GeneratedRegex(@"\s*\[S\d+(?:\s*[,،;]\s*S?\d+)*\]")] private static partial Regex AnyMarker();
    [GeneratedRegex(@"[ \t]+([.,;:!?،؛؟)])")] private static partial Regex SpaceBeforePunctuation();
    [GeneratedRegex(@"(?m)^([ \t]*)(?:[*•]+|-)[ \t]+")] private static partial Regex ListMark();
    [GeneratedRegex(@"\*\*|__")] private static partial Regex BoldMark();

    /// <summary>
    /// Text for an exported document (the official Word template, the Word file and the slides): ORBIT's internal citation markers are
    /// removed (provenance stays in the saved draft), markdown bold marks are dropped and every list line starts with "- " like the
    /// official template's own example. Line breaks and wording are otherwise unchanged.
    /// </summary>
    public static string ForExport(string text) => Clean(text, null);

    /// <summary>
    /// True when every stored source of a draft carries its stable marker (drafts saved from AI core integration step 2 on). Only then can a
    /// marker in the text be matched to an entry of the printed source list with certainty.
    /// </summary>
    public static bool HasStableMarkers(IReadOnlyList<TeacherStudioSource> sources) =>
        sources.Count > 0 && sources.Select((source, i) => source.Marker == $"S{i + 1}").All(ok => ok);

    /// <summary>
    /// Text for an export that ALSO prints the draft's numbered source list (the Create Lesson Word file). A marker is kept only when it
    /// names a source that is in that list, so every printed marker points at the right entry; any other marker is removed, never invented.
    /// A draft saved before stable markers existed (<see cref=HasStableMarkers/> false) kept the engine's per-request numbers, which do
    /// not reliably match its list positions: its markers are all removed (the list itself is still printed), never re-pointed by guess.
    /// Otherwise the text is cleaned exactly like <see cref="ForExport"/>.
    /// </summary>
    public static string ForCitedExport(string text, IReadOnlyList<TeacherStudioSource> sources)
    {
        if (!HasStableMarkers(sources)) return ForExport(text);
        var known = sources.Select(source => source.Marker!).ToHashSet();
        return Clean(text, known);
    }

    /// <summary>One printed source line; with stable markers it starts with its marker ("[S2] Physics 9 · v1 · pp. 12–13").</summary>
    public static string SourceLine(TeacherStudioSource source, bool withMarker) =>
        (withMarker && source.Marker is { } marker ? $"[{marker}] " : "") + $"{source.Title} · v{source.Version} · pp. {source.PageStart}–{source.PageEnd}";

    [GeneratedRegex(@"S?(\d+)")] private static partial Regex MarkerNumber();
    [GeneratedRegex(@"\][ \t]+\[S")] private static partial Regex AdjacentMarkers();

    private static string Clean(string text, IReadOnlySet<string>? keep)
    {
        if (string.IsNullOrEmpty(text)) return text;
        // A marker list ("[S1, S3]" or "(S1, S3)") becomes the markers that are kept, written one by one ("[S1][S3]"), or nothing.
        string Kept(Match match)
        {
            if (keep is null) return "";
            var markers = MarkerNumber().Matches(match.Value).Select(m => "S" + m.Groups[1].Value).Distinct().Where(keep.Contains).ToList();
            // The marker pattern takes the space before it; a kept marker gets exactly one back.
            return markers.Count == 0 ? "" : " " + string.Concat(markers.Select(m => $"[{m}]"));
        }
        var clean = AnyMarker().Replace(text, Kept);
        clean = LooseMarkerList().Replace(clean, Kept);
        clean = BoldMark().Replace(clean, "");
        clean = ListMark().Replace(clean, "$1- ");
        clean = SpaceBeforePunctuation().Replace(clean, "$1");
        // Adjacent kept markers are written together ("[S1][S2]"), as the engine writes them.
        if (keep is not null) clean = AdjacentMarkers().Replace(clean, "][S");
        return string.Join("\n", clean.Replace("\r", "").Split('\n').Select(line => line.TrimEnd()));
    }
}
