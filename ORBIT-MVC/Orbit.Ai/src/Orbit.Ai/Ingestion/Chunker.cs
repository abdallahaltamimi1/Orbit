using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Knowledge;

namespace Orbit.Ai.Ingestion;

/// <summary>
/// Splits pages into overlapping chunks along paragraph/sentence boundaries, remembering page range and the most recent
/// heading so citations can say "Lesson X, page N" without trusting the model.
/// </summary>
public sealed partial class Chunker
{
    private readonly int _target, _overlap;
    public Chunker(RagOptions options) { _target = Math.Max(200, options.ChunkTargetChars); _overlap = Math.Clamp(options.ChunkOverlapChars, 0, _target / 2); }

    [GeneratedRegex(@"^\s*((الدرس|الوحدة|الفصل)\s+\S+.{0,60}|(Lesson|Unit|Chapter|Section)\s+\d+.{0,60})$", RegexOptions.IgnoreCase)] private static partial Regex HeadingRx();
    [GeneratedRegex(@"(?<=[\.\!\?؟؛:])\s+")] private static partial Regex SentenceSplit();

    /// <summary>
    /// A short line without any sentence punctuation ("Ohm's law"). Joined with a space it becomes the beginning of the next sentence, and that sentence is
    /// then neither printed word for word nor a clean piece of evidence.
    /// </summary>
    private static bool IsTitle(string unit) => unit.Length is > 1 and <= 60 && unit.Count(x => x == ' ') < 8 && unit.Any(char.IsLetter) && !unit.Any(x => ".!?؟:؛;،,=|".Contains(x));

    public List<Chunk> Chunk(string sourceId, int version, IReadOnlyList<ExtractedPage> pages)
    {
        // 1) flatten into sentence-level units carrying page + heading
        var units = new List<(string Text, int Page, string? Heading, ExtractedRegion? Region)>();
        string? heading = null;
        foreach (var page in pages)
        {
            var regions = page.Regions.Count > 0 ? page.Regions : [new ExtractedRegion(0, 0, 0, 0, 0, page.Text)];
            foreach (var region in regions)
            {
                if (region.Kind == "Table")
                {
                    // Preserve each table and its caption as one unit so row/cell relationships survive retrieval.
                    units.Add((region.Text, page.Number, heading, region));
                    continue;
                }
                foreach (var rawLine in region.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var line = rawLine.Trim();
                    if (HeadingRx().IsMatch(line)) heading = line;
                    foreach (var s in SentenceSplit().Split(line)) if (s.Trim().Length > 0)
                        units.Add((s.Trim(), page.Number, heading, page.Regions.Count > 0 ? region : null));
                }
            }
        }

        // 2) pack units into chunks of ~_target chars, carrying an overlap tail into the next chunk
        var chunks = new List<Chunk>();
        var buf = new List<(string Text, int Page, string? Heading, ExtractedRegion? Region)>();
        var len = 0;
        void Emit()
        {
            if (buf.Count == 0) return;
            // One character between two units, always, so the offsets below stay right. A title ends its line; everything else is running text.
            var text = string.Concat(buf.Select((b, i) => i == buf.Count - 1 ? b.Text : b.Text + (IsTitle(b.Text) ? "\n" : " ")));
            if (text.Length >= 40)
            {
                var references = new List<object>();
                var offset = 0;
                foreach (var b in buf)
                {
                    if (b.Region is not null)
                        references.Add(new { b.Page, b.Region.Number, b.Region.Left, b.Region.Bottom,
                            b.Region.Right, b.Region.Top, b.Region.Method, b.Region.Confidence, b.Region.Kind,
                            TextStart = offset, TextLength = b.Text.Length });
                    offset += b.Text.Length + 1;
                }
                chunks.Add(new Chunk { Id = $"{sourceId}:{version}:{chunks.Count}", SourceId = sourceId, Version = version,
                    Ordinal = chunks.Count, PageStart = buf.Min(b => b.Page), PageEnd = buf.Max(b => b.Page),
                    Heading = buf[0].Heading, Text = text,
                    RegionMetadata = references.Count == 0 ? null : JsonSerializer.Serialize(references) });
            }
            // overlap tail
            var tail = new List<(string, int, string?, ExtractedRegion?)>(); var tl = 0;
            for (var i = buf.Count - 1; i > 0 && tl < _overlap; i--) { tail.Insert(0, buf[i]); tl += buf[i].Text.Length + 1; }
            buf.Clear(); buf.AddRange(tail); len = tail.Sum(t => t.Item1.Length + 1);
        }
        foreach (var u in units)
        {
            if (len + u.Text.Length > _target && buf.Count > 0) Emit();
            buf.Add(u); len += u.Text.Length + 1;
        }
        if (buf.Count > 0 && (chunks.Count == 0 || buf.Any(b => !chunks[^1].Text.Contains(b.Text)))) Emit();
        return chunks;
    }
}
