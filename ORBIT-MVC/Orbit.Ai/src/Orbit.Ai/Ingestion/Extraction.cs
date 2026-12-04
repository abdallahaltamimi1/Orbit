using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Orbit.Ai.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace Orbit.Ai.Ingestion;

public sealed record ExtractedPage(int Number, string Text);

public sealed record ExtractedDocument(IReadOnlyList<ExtractedPage> Pages, string ContentHash, IReadOnlyList<string> Warnings)
{
    public int PageCount => Pages.Count;
}

public interface IDocumentTextExtractor
{
    bool CanHandle(string fileName);
    ExtractedDocument Extract(Stream content, string fileName);
}

/// <summary>Plain text and Markdown. Pages are split on form-feed characters; otherwise the file is one page.</summary>
public sealed class PlainTextExtractor : IDocumentTextExtractor
{
    public bool CanHandle(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() is ".txt" or ".md";
    public ExtractedDocument Extract(Stream content, string fileName)
    {
        using var ms = new MemoryStream(); content.CopyTo(ms);
        var bytes = ms.ToArray();
        var text = Encoding.UTF8.GetString(bytes);
        var pages = text.Split('\f').Select((t, i) => new ExtractedPage(i + 1, t.Trim())).Where(p => p.Text.Length > 0).ToList();
        return new ExtractedDocument(pages, Convert.ToHexString(SHA256.HashData(bytes)), Array.Empty<string>());
    }
}

/// <summary>
/// PDF text extraction with Arabic support. Many Arabic textbooks store glyphs in *visual* order, so extracted text comes out
/// reversed; the extractor detects that per document and restores logical order line by line. Two-column pages are read column
/// by column. Pages with no text layer are reported as warnings (OCR is a documented follow-up, never silently attempted).
/// Diacritics are removed from the stored text: they hurt retrieval and are inconsistently encoded in the source PDFs.
/// </summary>
public sealed partial class PdfTextExtractor : IDocumentTextExtractor
{
    private const string FenceL = "", FenceR = "";

    public bool CanHandle(string fileName) => Path.GetExtension(fileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    /// <summary>Force the order instead of auto-detecting. Null = detect.</summary>
    public bool? ForceVisualOrder { get; init; }

    [GeneratedRegex(@"\d{16,}")] private static partial Regex NumberRuler();
    [GeneratedRegex(@"[ \t]{2,}")] private static partial Regex Spaces();
    [GeneratedRegex("(.*?)")] private static partial Regex Fence();
    [GeneratedRegex(@"[ً-ٰٟـ]")] private static partial Regex Marks();
    [GeneratedRegex(@"\p{L}")] private static partial Regex AnyLetter();

    // columns (left to right) -> lines (top to bottom) -> segments (left to right)
    private sealed record PageLayout(int Number, List<List<List<string>>> Columns);

    public ExtractedDocument Extract(Stream content, string fileName)
    {
        using var ms = new MemoryStream(); content.CopyTo(ms);
        var bytes = ms.ToArray();
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var warnings = new List<string>();
        using var pdf = PdfDocument.Open(bytes);

        var layouts = new List<PageLayout>();
        foreach (var page in pdf.GetPages()) layouts.Add(new PageLayout(page.Number, ReadColumns(page)));

        var sample = string.Join("\n", layouts.Take(25).SelectMany(p => p.Columns).SelectMany(c => c).SelectMany(l => l));
        var visual = ForceVisualOrder ?? (ArabicText.ContainsArabic(sample) && ArabicText.LooksVisualOrdered(sample));
        if (visual) warnings.Add("Arabic text was stored in visual order and was reordered to logical order.");

        var pages = new List<ExtractedPage>();
        var empty = new List<int>();
        foreach (var layout in layouts)
        {
            var sb = new StringBuilder();
            var columns = visual ? Enumerable.Reverse(layout.Columns) : layout.Columns; // RTL: rightmost column first
            foreach (var column in columns)
                foreach (var segments in column)
                {
                    var ordered = visual
                        ? segments.AsEnumerable().Reverse().Select(sg => ArabicText.VisualToLogical(ResolveFences(sg, true)))
                        : segments.Select(sg => ResolveFences(sg, false));
                    var line = Spaces().Replace(string.Join("  ", ordered), " ").Trim();
                    line = NumberRuler().Replace(Marks().Replace(line, ""), "").Trim();
                    if (!AnyLetter().IsMatch(line) || line.Length < 2) continue; // rulers, page numbers, glyph noise
                    sb.AppendLine(line);
                }
            var text = sb.ToString().Trim();
            if (text.Length < 20) { empty.Add(layout.Number); continue; }
            pages.Add(new ExtractedPage(layout.Number, text));
        }
        if (empty.Count > 0) warnings.Add($"{empty.Count} page(s) had no usable text layer (pages {Summarise(empty)}); they need OCR.");
        return new ExtractedDocument(pages, hash, warnings);
    }

    private static string ResolveFences(string s, bool visual) =>
        Fence().Replace(s, m => visual ? new string(m.Groups[1].Value.Reverse().ToArray()) : m.Groups[1].Value);

    private static bool IsMarkOnly(string v) =>
        v.Length > 0 && v.All(ch => ch is (>= 'ً' and <= 'ٟ') or 'ٰ' or 'ـ' || CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark);

    private static double GapLimit(Letter l) => Math.Max(13, l.PointSize * 1.6);

    /// <summary>Detects column boundaries from large gaps that repeat at the same x across many baselines, then reads each column top to bottom.</summary>
    private static List<List<List<string>>> ReadColumns(Page page)
    {
        var letters = page.Letters.Where(l => !string.IsNullOrEmpty(l.Value) && !IsMarkOnly(l.Value)).ToList();
        if (letters.Count == 0) return new();

        // 1) find vertical gutters
        var baselines = GroupBaselines(letters);
        var gaps = new List<double>();
        foreach (var items in baselines)
        {
            var s = items.OrderBy(l => l.StartBaseLine.X).ToList();
            for (var i = 1; i < s.Count; i++)
                if (s[i].StartBaseLine.X - s[i - 1].EndBaseLine.X > GapLimit(s[i])) gaps.Add((s[i].StartBaseLine.X + s[i - 1].EndBaseLine.X) / 2);
        }
        var boundaries = new List<double>();
        if (baselines.Count >= 8)
        {
            var cluster = new List<double>();
            void Close() { if (cluster.Count >= Math.Max(5, baselines.Count * 0.15)) boundaries.Add(cluster.Average()); cluster.Clear(); }
            foreach (var g in gaps.OrderBy(g => g)) { if (cluster.Count > 0 && g - cluster[^1] > 8) Close(); cluster.Add(g); }
            Close();
        }
        boundaries.Sort();

        // 2) assign letters to columns and read each
        var result = new List<List<List<string>>>();
        for (var col = 0; col <= boundaries.Count; col++)
        {
            double lo = col == 0 ? double.NegativeInfinity : boundaries[col - 1], hi = col == boundaries.Count ? double.PositiveInfinity : boundaries[col];
            var inCol = letters.Where(l => { var cx = (l.StartBaseLine.X + l.EndBaseLine.X) / 2; return cx >= lo && cx < hi; }).ToList();
            if (inCol.Count == 0) continue;
            result.Add(ReadLines(inCol));
        }
        return result;
    }

    private static List<List<Letter>> GroupBaselines(List<Letter> letters)
    {
        var lines = new List<(double Y, List<Letter> Items)>();
        foreach (var l in letters.OrderByDescending(l => l.StartBaseLine.Y))
        {
            var tol = Math.Max(2.0, l.PointSize * 0.45);
            var hit = lines.FindIndex(x => Math.Abs(x.Y - l.StartBaseLine.Y) <= tol);
            if (hit < 0) lines.Add((l.StartBaseLine.Y, new List<Letter> { l })); else lines[hit].Items.Add(l);
        }
        return lines.OrderByDescending(x => x.Y).Select(x => x.Items).ToList();
    }

    private static List<List<string>> ReadLines(List<Letter> letters)
    {
        var result = new List<List<string>>();
        foreach (var items in GroupBaselines(letters))
        {
            var sorted = items.OrderBy(l => l.StartBaseLine.X).ThenBy(l => l.Value).ToList();
            // faux-bold titles repeat each glyph a hair apart: keep one
            sorted = sorted.Where((l, i) => !(i > 0 && sorted[i - 1].Value == l.Value && Math.Abs(sorted[i - 1].StartBaseLine.X - l.StartBaseLine.X) < Math.Max(1.2, l.PointSize * 0.12))).ToList();
            var hasSpaces = sorted.Any(l => l.Value == " ");
            var segments = new List<string>(); var cur = new StringBuilder();
            for (var i = 0; i < sorted.Count; i++)
            {
                if (i > 0)
                {
                    var gap = sorted[i].StartBaseLine.X - sorted[i - 1].EndBaseLine.X;
                    if (gap > GapLimit(sorted[i])) { segments.Add(cur.ToString()); cur.Clear(); }
                    else if (!hasSpaces && gap > sorted[i].PointSize * 0.5 && cur.Length > 0 && cur[^1] != ' ' && sorted[i].Value != " ") cur.Append(' ');
                }
                var v = sorted[i].Value;
                // ligatures (lam-alef) arrive as two characters in logical order; fence them so the visual reversal keeps them intact
                cur.Append(v.Length > 1 && ArabicText.ContainsArabic(v) ? FenceL + v + FenceR : v);
            }
            if (cur.Length > 0) segments.Add(cur.ToString());
            result.Add(segments);
        }
        return result;
    }

    private static string Summarise(List<int> pages) => pages.Count <= 8 ? string.Join(",", pages) : string.Join(",", pages.Take(8)) + ",…";
}
