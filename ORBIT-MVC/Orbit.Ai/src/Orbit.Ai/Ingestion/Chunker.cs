using System.Text;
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

    public List<Chunk> Chunk(string sourceId, int version, IReadOnlyList<ExtractedPage> pages)
    {
        // 1) flatten into sentence-level units carrying page + heading
        var units = new List<(string Text, int Page, string? Heading)>();
        string? heading = null;
        foreach (var page in pages)
            foreach (var rawLine in page.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var line = rawLine.Trim();
                if (HeadingRx().IsMatch(line)) heading = line;
                foreach (var s in SentenceSplit().Split(line)) if (s.Trim().Length > 0) units.Add((s.Trim(), page.Number, heading));
            }

        // 2) pack units into chunks of ~_target chars, carrying an overlap tail into the next chunk
        var chunks = new List<Chunk>();
        var buf = new List<(string Text, int Page, string? Heading)>();
        var len = 0;
        void Emit()
        {
            if (buf.Count == 0) return;
            var text = string.Join(" ", buf.Select(b => b.Text));
            if (text.Length >= 40)
                chunks.Add(new Chunk { Id = $"{sourceId}:{version}:{chunks.Count}", SourceId = sourceId, Version = version, Ordinal = chunks.Count, PageStart = buf.Min(b => b.Page), PageEnd = buf.Max(b => b.Page), Heading = buf[0].Heading, Text = text });
            // overlap tail
            var tail = new List<(string, int, string?)>(); var tl = 0;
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
