using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Orbit.Ai.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace Orbit.Ai.Ingestion;

public sealed record ExtractedRegion(int Number, double Left, double Bottom, double Right, double Top, string Text,
    string Method = "PdfText", double? Confidence = null, string Kind = "Prose");

public sealed record ExtractedPage(int Number, string Text)
{
    public IReadOnlyList<ExtractedRegion> Regions { get; init; } = [];
}

public sealed record ExtractedDocument(IReadOnlyList<ExtractedPage> Pages, string ContentHash, IReadOnlyList<string> Warnings)
{
    public int PageCount => Pages.Count;
    public IReadOnlyList<OcrReviewCandidate> OcrReviewCandidates { get; init; } = [];
}

public sealed record OcrReviewCandidate(int Page, string Text, double Confidence)
{
    /// <summary>Changes if either the source document or the recognized text changes.</summary>
    public string ReviewToken { get; init; } = "";
}

public interface IPdfPageOcr
{
    IReadOnlyList<OcrReviewCandidate> Recognize(byte[] pdfBytes, IReadOnlySet<int> pages);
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
/// by column. Pages with no usable text are reported for blank-page or OCR review.
/// Diacritics are removed from the stored text: they hurt retrieval and are inconsistently encoded in the source PDFs.
/// </summary>
public sealed partial class PdfTextExtractor : IDocumentTextExtractor
{
    private const string FenceL = "", FenceR = "";

    public bool CanHandle(string fileName) => Path.GetExtension(fileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    /// <summary>Force the order instead of auto-detecting. Null = detect.</summary>
    public bool? ForceVisualOrder { get; init; }
    public IPdfPageOcr? Ocr { get; init; }
    /// <summary>Human-reviewed page and exact OCR tokens; OCR is otherwise diagnostic only.</summary>
    public IReadOnlyDictionary<int, string> ApprovedOcrTokens { get; init; } = new Dictionary<int, string>();

    [GeneratedRegex(@"^\d{16,}$")] private static partial Regex NumberRuler();
    [GeneratedRegex(@"[ \t]{2,}")] private static partial Regex Spaces();
    [GeneratedRegex("(.*?)")] private static partial Regex Fence();
    [GeneratedRegex(@"[ً-ٰٟـ]")] private static partial Regex Marks();
    [GeneratedRegex(@"\p{L}")] private static partial Regex AnyLetter();

    // A page can contain a table above prose columns; each region needs its own reading order.
    private sealed record ColumnLayout(List<List<string>> Lines, double Left, double Bottom, double Right, double Top);
    private sealed record RegionLayout(bool IsTable, List<ColumnLayout> Columns);
    private sealed record PageLayout(int Number, List<RegionLayout> Regions);

    public ExtractedDocument Extract(Stream content, string fileName)
    {
        using var ms = new MemoryStream(); content.CopyTo(ms);
        var bytes = ms.ToArray();
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var warnings = new List<string>();
        using var pdf = PdfDocument.Open(bytes);

        var layouts = new List<PageLayout>();
        foreach (var page in pdf.GetPages()) layouts.Add(new PageLayout(page.Number, ReadRegions(page)));

        var sample = string.Join("\n", layouts.Take(25).SelectMany(p => p.Regions).SelectMany(r => r.Columns).SelectMany(c => c.Lines).SelectMany(l => l));
        var visual = ForceVisualOrder ?? (ArabicText.ContainsArabic(sample) && ArabicText.LooksVisualOrdered(sample));
        if (visual) warnings.Add("Arabic text was stored in visual order and was reordered to logical order.");

        var pages = new List<ExtractedPage>();
        var empty = new List<int>();
        foreach (var layout in layouts)
        {
            var sb = new StringBuilder();
            var sourceRegions = new List<ExtractedRegion>();
            foreach (var region in layout.Regions)
            {
                var columns = visual && !region.IsTable ? Enumerable.Reverse(region.Columns) : region.Columns;
                foreach (var column in columns)
                {
                    var regionText = new StringBuilder();
                    foreach (var segments in column.Lines)
                    {
                        // Formula-only lines are already left-to-right in glyph coordinates, even in a visual-order Arabic PDF.
                        var reverseArabic = visual && segments.Any(ArabicText.ContainsArabic);
                        var ordered = reverseArabic
                            ? segments.AsEnumerable().Reverse().Select(sg => ArabicText.VisualToLogical(ResolveFences(sg, true)))
                            : segments.Select(sg => ResolveFences(sg, false));
                        var line = Spaces().Replace(string.Join(region.IsTable ? " | " : "  ", ordered), " ").Trim();
                        line = NumberRuler().Replace(Marks().Replace(line, ""), "").Trim();
                        if (!IsContentLine(line)) continue; // page numbers and glyph noise
                        sb.AppendLine(line);
                        regionText.AppendLine(line);
                    }
                    var columnText = regionText.ToString().Trim();
                    if (columnText.Length > 0)
                        sourceRegions.Add(new ExtractedRegion(sourceRegions.Count, column.Left, column.Bottom,
                            column.Right, column.Top, columnText, Kind: region.IsTable ? "Table" : "Prose"));
                }
            }
            var text = sb.ToString().Trim();
            if (text.Length < 20) { empty.Add(layout.Number); continue; }
            pages.Add(new ExtractedPage(layout.Number, text) { Regions = sourceRegions });
        }
        var candidates = Ocr is null || empty.Count == 0
            ? [] : Ocr.Recognize(bytes, empty.ToHashSet())
                .Select(candidate => candidate with
                {
                    ReviewToken = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                        $"{hash}:{candidate.Page}:{candidate.Text}")))
                }).ToList();
        foreach (var candidate in candidates)
        {
            if (!ApprovedOcrTokens.TryGetValue(candidate.Page, out var token) || token != candidate.ReviewToken) continue;
            if (candidate.Confidence < 0.90 || candidate.Text.Trim().Length < 20)
            {
                warnings.Add($"OCR page {candidate.Page} was approved but did not meet the confidence/content gate.");
                continue;
            }
            var sourcePage = pdf.GetPage(candidate.Page);
            var text = candidate.Text.Trim();
            pages.Add(new ExtractedPage(candidate.Page, text)
            {
                Regions = [new ExtractedRegion(0, 0, 0, sourcePage.Width, sourcePage.Height,
                    text, "ReviewedOcr", candidate.Confidence)]
            });
        }
        pages.Sort((a, b) => a.Number.CompareTo(b.Number));
        var unresolved = empty.Where(page => pages.All(extracted => extracted.Number != page)).ToList();
        if (unresolved.Count > 0) warnings.Add($"{unresolved.Count} page(s) had no usable text (pages {Summarise(unresolved)}); review whether blank or requiring OCR.");
        return new ExtractedDocument(pages, hash, warnings) { OcrReviewCandidates = candidates };
    }

    private static string ResolveFences(string s, bool visual) =>
        Fence().Replace(s, m => visual ? new string(m.Groups[1].Value.Reverse().ToArray()) : m.Groups[1].Value);

    // Equations can occupy an entire line without words. Keep them for retrieval and citation.
    internal static bool IsContentLine(string line)
    {
        if (line.Length < 2) return false;
        if (AnyLetter().IsMatch(line)) return true;
        return line.Any(char.IsDigit) && line.Any(ch =>
            CharUnicodeInfo.GetUnicodeCategory(ch) is UnicodeCategory.MathSymbol or UnicodeCategory.OtherNumber
            || ch is '/' or '=' or '+' or '-' or '*' or '^');
    }

    private static bool IsMarkOnly(string v) =>
        v.Length > 0 && v.All(ch => ch is (>= 'ً' and <= 'ٟ') or 'ٰ' or 'ـ' || CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark);

    private static double GapLimit(Letter l) => Math.Max(13, l.PointSize * 1.6);

    private static List<RegionLayout> ReadRegions(Page page)
    {
        var letters = page.Letters.Where(l => !string.IsNullOrEmpty(l.Value) && !IsMarkOnly(l.Value)).ToList();
        if (letters.Count == 0) return new();
        var fractionBars = page.Paths.Select(path => path.GetBoundingRectangle()).Where(box => box is not null)
            .Select(box => box!.Value).Where(box => box.Height < 1.5 && box.Width > 3 && box.Width < 100)
            .Select(box => new FractionBar(box.Left, box.Right, (box.Bottom + box.Top) / 2)).ToList();
        // A drawn vertical rule can separate a sidebar from prose even when individual
        // text baselines do not contain enough whitespace gaps to reveal the gutter.
        var verticalRules = page.Paths.Select(path => path.GetBoundingRectangle()).Where(box => box is not null)
            .Select(box => box!.Value).Where(box => box.Width < 2 && box.Height > page.Height * 0.3)
            .Select(box => new { X = box.Left, box.Bottom, box.Top }).ToList();
        var baselines = GroupBaselines(letters);
        var medianSize = letters.Select(l => l.PointSize).OrderBy(x => x).ElementAt(letters.Count / 2);
        var bands = new List<List<Letter>>();
        double? previousY = null;
        foreach (var baseline in baselines)
        {
            var y = baseline.Average(l => l.StartBaseLine.Y);
            if (previousY is null || previousY - y > Math.Max(30, medianSize * 2.5)) bands.Add(new List<Letter>());
            bands[^1].AddRange(baseline);
            previousY = y;
        }
        var regions = new List<RegionLayout>();
        foreach (var band in bands)
        {
            var grid = ReadGrid(page, band);
            var bandFractions = fractionBars.Where(bar => bar.Y >= band.Min(l => l.GlyphRectangle.Bottom) - 15 &&
                bar.Y <= band.Max(l => l.GlyphRectangle.Top) + 15).ToList();
            var rows = ReadLines(band, bandFractions);
            var hasGrid = grid is not null && band.Any(l => l.StartBaseLine.Y >= grid.Bottom && l.StartBaseLine.Y <= grid.Top);
            var isTable = hasGrid || rows.Count >= 4 && rows.Count(row => row.Count >= 4) >= 3;
            var tableRows = hasGrid ? ReadTableRows(band, grid!) : rows;
            var bandBottom = band.Min(l => l.GlyphRectangle.Bottom);
            var bandTop = band.Max(l => l.GlyphRectangle.Top);
            var bandRules = verticalRules.Where(rule => rule.Bottom < bandTop && rule.Top > bandBottom)
                .Select(rule => rule.X).ToList();
            regions.Add(new RegionLayout(isTable, isTable ? [MakeColumn(tableRows, band)] : ReadColumns(band, bandRules, bandFractions)));
        }
        return regions;
    }

    private sealed record FractionBar(double Left, double Right, double Y);
    private sealed record TableGrid(List<double> X, List<double> Y, List<FractionBar> Fractions, double Bottom, double Top);

    private static TableGrid? ReadGrid(Page page, List<Letter> band)
    {
        var bandBottom = band.Min(l => l.GlyphRectangle.Bottom);
        var bandTop = band.Max(l => l.GlyphRectangle.Top);
        var vertical = page.Paths.Select(path => path.GetBoundingRectangle()).Where(box => box is not null)
            .Select(box => box!.Value).Where(box => box.Width < 1 && box.Height > 15 &&
                (box.Top + box.Bottom) / 2 >= bandBottom && (box.Top + box.Bottom) / 2 <= bandTop).ToList();
        var repeated = vertical.GroupBy(box => Math.Round(box.Left, 0)).Where(group => group.Count() >= 3)
            .OrderBy(group => group.Key).ToList();
        if (repeated.Count < 4) return null;
        var x = repeated.Select(group => group.Average(box => box.Left)).ToList();
        var bottom = repeated.Min(group => group.Min(box => box.Bottom));
        var top = repeated.Max(group => group.Max(box => box.Top));
        var horizontal = page.Paths.Select(path => path.GetBoundingRectangle()).Where(box => box is not null)
            .Select(box => box!.Value).Where(box => box.Height < 1 && box.Width > 5 &&
                box.Left >= x[0] - 2 && box.Right <= x[^1] + 2 &&
                box.Bottom >= bottom - 2 && box.Top <= top + 2).ToList();
        var y = horizontal.GroupBy(box => Math.Round(box.Bottom, 1))
            .Where(group => group.Sum(box => box.Width) >= (x[^1] - x[0]) * 0.6)
            .Select(group => group.Average(box => box.Bottom)).OrderByDescending(value => value).ToList();
        var fractions = horizontal.Where(box => y.All(rowY => Math.Abs(rowY - box.Bottom) > 2) &&
            box.Width < (x[^1] - x[0]) * 0.5)
            .Select(box => new FractionBar(box.Left, box.Right, box.Bottom)).ToList();
        return new TableGrid(x, y, fractions, bottom, top);
    }

    private static List<List<string>> ReadTableRows(List<Letter> band, TableGrid grid)
    {
        if (grid.Y.Count >= 2)
        {
            var ordered = new List<List<string>>();
            ordered.AddRange(ReadLines(band.Where(l => l.StartBaseLine.Y > grid.Y[0]).ToList()));
            for (var row = 1; row < grid.Y.Count; row++)
            {
                var top = grid.Y[row - 1];
                var bottom = grid.Y[row];
                var cells = new List<string>();
                for (var col = 1; col < grid.X.Count; col++)
                {
                    var cellLetters = band.Where(l => l.StartBaseLine.Y < top && l.StartBaseLine.Y > bottom &&
                        (l.StartBaseLine.X + l.EndBaseLine.X) / 2 >= grid.X[col - 1] &&
                        (l.StartBaseLine.X + l.EndBaseLine.X) / 2 < grid.X[col]).ToList();
                    var cellBars = grid.Fractions.Where(bar => bar.Y < top && bar.Y > bottom &&
                        bar.Left >= grid.X[col - 1] && bar.Right <= grid.X[col]).ToList();
                    cells.Add(RenderTableCell(cellLetters, cellBars));
                }
                if (cells.Any(cell => cell.Length > 0)) ordered.Add(cells);
            }
            ordered.AddRange(ReadLines(band.Where(l => l.StartBaseLine.Y < grid.Y[^1]).ToList()));
            return ordered;
        }
        var rows = new List<List<string>>();
        foreach (var baseline in GroupBaselines(band))
        {
            var y = baseline.Average(l => l.StartBaseLine.Y);
            if (y < grid.Bottom || y > grid.Top)
            {
                rows.AddRange(ReadLines(baseline));
                continue;
            }
            var cells = new List<string>();
            for (var i = 1; i < grid.X.Count; i++)
            {
                var letters = baseline.Where(l => (l.StartBaseLine.X + l.EndBaseLine.X) / 2 >= grid.X[i - 1] &&
                    (l.StartBaseLine.X + l.EndBaseLine.X) / 2 < grid.X[i]).ToList();
                cells.Add(letters.Count == 0 ? "" : RenderCell(letters));
            }
            if (cells.Any(cell => cell.Length > 0)) rows.Add(cells);
        }
        return rows;
    }

    private static string RenderTableCell(List<Letter> letters, List<FractionBar> bars)
    {
        if (letters.Count == 0) return "";
        if (bars.Count == 0)
        {
            var baselines = GroupBaselines(letters);
            if (baselines.Count == 1) return RenderCell(letters);
            if (baselines.Count == 2)
            {
                var main = baselines.OrderByDescending(line => line.Average(l => l.PointSize)).First();
                var script = baselines.First(line => !ReferenceEquals(line, main));
                var baseText = RenderCell(main);
                var scriptText = string.Concat(script.OrderBy(l => l.StartBaseLine.X).Select(l => l.Value)).Trim();
                if (baseText.Any(char.IsDigit) && scriptText.Length > 0 &&
                    scriptText.All(ch => "0123456789+-".Contains(ch)) &&
                    script.Average(l => l.StartBaseLine.Y) > main.Average(l => l.StartBaseLine.Y))
                {
                    const string digits = "0123456789+-";
                    const string superscript = "⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻";
                    return baseText + string.Concat(scriptText.Select(ch => superscript[digits.IndexOf(ch)]));
                }
            }
        }
        if (bars.Count == 0) return string.Join(" ", ReadLines(letters).Select(parts => string.Join(" ", parts)));
        var remaining = letters.ToList();
        var fractions = new List<string>();
        foreach (var bar in bars.OrderBy(bar => bar.Left))
        {
            var top = remaining.Where(l => (l.StartBaseLine.X + l.EndBaseLine.X) / 2 >= bar.Left - 2 &&
                (l.StartBaseLine.X + l.EndBaseLine.X) / 2 <= bar.Right + 2 && l.StartBaseLine.Y > bar.Y + 1).ToList();
            var bottom = remaining.Where(l => (l.StartBaseLine.X + l.EndBaseLine.X) / 2 >= bar.Left - 2 &&
                (l.StartBaseLine.X + l.EndBaseLine.X) / 2 <= bar.Right + 2 && l.StartBaseLine.Y < bar.Y - 1).ToList();
            if (top.Count == 0 || bottom.Count == 0) continue;
            var numerator = RenderCell(top);
            var denominator = RenderCell(bottom);
            if (!numerator.Any(char.IsLetterOrDigit) || !denominator.Any(char.IsLetterOrDigit)) continue;
            fractions.Add($"({numerator})/({denominator})");
            foreach (var glyph in top.Concat(bottom)) remaining.Remove(glyph);
        }
        var prefix = remaining.Count == 0 ? "" : string.Join(" ", ReadLines(remaining).Select(parts => string.Join(" ", parts)));
        return string.Join(" ", new[] { prefix }.Concat(fractions).Where(part => part.Length > 0));
    }

    private static string RenderCell(List<Letter> letters)
    {
        var sorted = letters.OrderBy(l => l.StartBaseLine.X).ToList();
        var size = sorted.Max(l => l.PointSize);
        var baseY = sorted.Where(l => l.PointSize >= size * 0.7).Average(l => l.StartBaseLine.Y);
        var text = new StringBuilder();
        for (var i = 0; i < sorted.Count; i++)
        {
            if (i > 0 && sorted[i].StartBaseLine.X - sorted[i - 1].EndBaseLine.X > size * 0.5 &&
                text.Length > 0 && text[^1] != ' ') text.Append(' ');
            text.Append(ScriptValue(sorted[i], sorted, i, baseY, size));
        }
        return text.ToString().Trim();
    }

    /// <summary>Detects column boundaries within one vertical region, then reads each column top to bottom.</summary>
    private static ColumnLayout MakeColumn(List<List<string>> lines, List<Letter> letters) =>
        new(lines, letters.Min(l => l.GlyphRectangle.Left), letters.Min(l => l.GlyphRectangle.Bottom),
            letters.Max(l => l.GlyphRectangle.Right), letters.Max(l => l.GlyphRectangle.Top));

    private static List<ColumnLayout> ReadColumns(List<Letter> letters, List<double> verticalRules, List<FractionBar> fractionBars)
    {

        // 1) find vertical gutters
        var baselines = GroupBaselines(letters);
        var gaps = new List<double>();
        foreach (var items in baselines)
        {
            var s = items.OrderBy(l => l.StartBaseLine.X).ToList();
            for (var i = 1; i < s.Count; i++)
                if (s[i].StartBaseLine.X - s[i - 1].EndBaseLine.X > Math.Max(12, s[i].PointSize * 0.75))
                    gaps.Add((s[i].StartBaseLine.X + s[i - 1].EndBaseLine.X) / 2);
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
        foreach (var x in verticalRules)
        {
            var left = letters.Count(l => (l.StartBaseLine.X + l.EndBaseLine.X) / 2 < x - 3);
            var right = letters.Count(l => (l.StartBaseLine.X + l.EndBaseLine.X) / 2 > x + 3);
            if (left >= Math.Max(10, letters.Count * 0.03) && right >= Math.Max(10, letters.Count * 0.03) &&
                boundaries.All(boundary => Math.Abs(boundary - x) > 8)) boundaries.Add(x);
        }
        boundaries.Sort();

        // 2) assign letters to columns and read each
        var result = new List<ColumnLayout>();
        for (var col = 0; col <= boundaries.Count; col++)
        {
            double lo = col == 0 ? double.NegativeInfinity : boundaries[col - 1], hi = col == boundaries.Count ? double.PositiveInfinity : boundaries[col];
            var inCol = letters.Where(l => { var cx = (l.StartBaseLine.X + l.EndBaseLine.X) / 2; return cx >= lo && cx < hi; }).ToList();
            if (inCol.Count == 0) continue;
            result.Add(MakeColumn(ReadLines(inCol, fractionBars.Where(bar => bar.Left >= lo && bar.Right <= hi).ToList()), inCol));
        }
        return result;
    }

    private static List<List<Letter>> GroupBaselines(List<Letter> letters)
    {
        var lines = new List<(double Y, List<Letter> Items)>();
        var sizes = letters.Select(l => l.PointSize).OrderBy(x => x).ToList();
        var smallLimit = sizes[sizes.Count / 2] * 0.75;
        var main = letters.Where(l => l.PointSize >= smallLimit).OrderByDescending(l => l.StartBaseLine.Y);
        foreach (var l in main)
        {
            var hit = lines.FindIndex(x => Math.Abs(x.Y - l.StartBaseLine.Y) <= Math.Max(2.0, l.PointSize * 0.45));
            if (hit < 0) lines.Add((l.StartBaseLine.Y, new List<Letter> { l })); else lines[hit].Items.Add(l);
        }
        foreach (var l in letters.Where(l => l.PointSize < smallLimit))
        {
            var hit = lines.Select((line, index) => new
            {
                Index = index, Line = line,
                Gap = line.Items.Min(item => Math.Abs(item.EndBaseLine.X - l.StartBaseLine.X))
            }).Where(candidate => Math.Abs(candidate.Line.Y - l.StartBaseLine.Y) <=
                candidate.Line.Items.Max(item => item.PointSize) * 0.75 &&
                candidate.Gap <= candidate.Line.Items.Max(item => item.PointSize) * 1.5)
                .OrderBy(candidate => candidate.Gap)
                .ThenBy(candidate => Math.Abs(candidate.Line.Y - l.StartBaseLine.Y))
                .Select(candidate => candidate.Index).DefaultIfEmpty(-1).First();
            if (hit < 0) lines.Add((l.StartBaseLine.Y, new List<Letter> { l })); else lines[hit].Items.Add(l);
        }
        return lines.OrderByDescending(x => x.Y).Select(x => x.Items).ToList();
    }

    private static List<List<string>> ReadLines(List<Letter> letters, List<FractionBar>? drawnBars = null)
    {
        var result = new List<List<string>>();
        if (letters.Count == 0) return result;
        var baselines = GroupBaselines(letters);
        var consumed = new HashSet<Letter>();
        var fractions = FindDrawnFractions(baselines, drawnBars ?? [], consumed);
        fractions.AddRange(FindFractions(baselines, consumed));
        for (var lineIndex = 0; lineIndex < baselines.Count; lineIndex++)
        {
            var sorted = baselines[lineIndex].Where(l => !consumed.Contains(l)).OrderBy(l => l.StartBaseLine.X).ThenBy(l => l.Value).ToList();
            if (sorted.Count == 0)
            {
                var isolatedFractions = fractions.Where(f => f.LineIndex == lineIndex).Select(f => f.Text).ToList();
                if (isolatedFractions.Count > 0) result.Add(isolatedFractions);
                continue;
            }
            // faux-bold titles repeat each glyph a hair apart: keep one
            sorted = sorted.Where((l, i) => !(i > 0 && sorted[i - 1].Value == l.Value && Math.Abs(sorted[i - 1].StartBaseLine.X - l.StartBaseLine.X) < Math.Max(1.2, l.PointSize * 0.12))).ToList();
            var largestSize = sorted.Max(l => l.PointSize);
            var baseY = sorted.Where(l => l.PointSize >= largestSize * 0.7).Average(l => l.StartBaseLine.Y);
            var hasSpaces = sorted.Any(l => l.Value == " ");
            var segments = new List<string>(); var cur = new StringBuilder();
            var emittedFractions = new HashSet<FractionAt>();
            for (var i = 0; i < sorted.Count; i++)
            {
                if (i > 0)
                {
                    var gap = sorted[i].StartBaseLine.X - sorted[i - 1].EndBaseLine.X;
                    var fraction = fractions.FirstOrDefault(f => f.LineIndex == lineIndex &&
                        f.RightX <= sorted[i].StartBaseLine.X && !emittedFractions.Contains(f));
                    if (fraction is not null)
                    {
                        if (cur.Length > 0) { segments.Add(cur.ToString()); cur.Clear(); }
                        segments.Add(fraction.Text);
                        emittedFractions.Add(fraction);
                    }
                    if (gap > GapLimit(sorted[i])) { if (cur.Length > 0) segments.Add(cur.ToString()); cur.Clear(); }
                    else if (!hasSpaces && gap > sorted[i].PointSize * 0.5 && cur.Length > 0 && cur[^1] != ' ' && sorted[i].Value != " ") cur.Append(' ');
                }
                var v = ScriptValue(sorted[i], sorted, i, baseY, largestSize);
                // ligatures (lam-alef) arrive as two characters in logical order; fence them so the visual reversal keeps them intact
                cur.Append(v.Length > 1 && ArabicText.ContainsArabic(v) ? FenceL + v + FenceR : v);
            }
            if (cur.Length > 0) segments.Add(cur.ToString());
            foreach (var fraction in fractions.Where(f => f.LineIndex == lineIndex && !emittedFractions.Contains(f)))
                segments.Add(fraction.Text);
            result.Add(segments);
        }
        return result;
    }

    private sealed record FractionAt(int LineIndex, double RightX, string Text);

    // A PDF may draw a fraction bar as a path while its numerator shares the surrounding
    // equation baseline. Read only glyphs visibly above/below that path; never infer digits.
    private static List<FractionAt> FindDrawnFractions(List<List<Letter>> lines, List<FractionBar> bars, HashSet<Letter> consumed)
    {
        var found = new List<FractionAt>();
        var all = lines.SelectMany(line => line).ToList();
        foreach (var bar in bars.OrderBy(bar => bar.Y))
        {
            var near = all.Where(l => !consumed.Contains(l) &&
                (l.StartBaseLine.X + l.EndBaseLine.X) / 2 >= bar.Left - 2 &&
                (l.StartBaseLine.X + l.EndBaseLine.X) / 2 <= bar.Right + 2 &&
                Math.Abs(l.StartBaseLine.Y - bar.Y) < l.PointSize * 1.5).ToList();
            var top = near.Where(l => l.StartBaseLine.Y > bar.Y + 2).OrderBy(l => l.StartBaseLine.X).ToList();
            var bottom = near.Where(l => l.StartBaseLine.Y < bar.Y - 2).OrderBy(l => l.StartBaseLine.X).ToList();
            if (top.Count == 0 || bottom.Count == 0) continue;
            var numerator = RenderCell(top); var denominator = RenderCell(bottom);
            if (!numerator.Any(char.IsLetterOrDigit) || !denominator.Any(char.IsLetterOrDigit)) continue;
            // The numerator can be its own text baseline. Attach the fraction to the
            // equation baseline nearest the drawn rule, preferably before the bar.
            var lineIndex = lines.Select((line, index) => new { line, index })
                .Where(x => x.line.Any(l => l.EndBaseLine.X <= bar.Left + 1 &&
                    Math.Abs(l.StartBaseLine.Y - bar.Y) < l.PointSize))
                .OrderBy(x => Math.Abs(x.line.Average(l => l.StartBaseLine.Y) - bar.Y))
                .Select(x => x.index).DefaultIfEmpty(lines.FindIndex(line => line.Contains(top[0]))).First();
            if (lineIndex < 0) continue;
            found.Add(new FractionAt(lineIndex, bar.Left, $"({numerator})/({denominator})"));
            foreach (var glyph in top.Concat(bottom)) consumed.Add(glyph);
        }
        return found;
    }

    // A stacked numerator and denominator occupy a gap in the equation's baseline.
    // Insert their literal text as a fraction; do not infer a value from the layout.
    private static List<FractionAt> FindFractions(List<List<Letter>> lines, HashSet<Letter> consumed)
    {
        var found = new List<FractionAt>();
        for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var main = lines[lineIndex].OrderBy(l => l.StartBaseLine.X).ToList();
            if (main.Count < 2) continue;
            var baseY = main.Average(l => l.StartBaseLine.Y);
            var size = main.Max(l => l.PointSize);
            for (var i = 1; i < main.Count; i++)
            {
                var left = main[i - 1].EndBaseLine.X;
                var right = main[i].StartBaseLine.X;
                if (right - left < Math.Max(20, size * 1.8)) continue;
                var nearby = lines.Where((_, other) => other != lineIndex).SelectMany(line => line)
                    .Where(l => !consumed.Contains(l) && l.StartBaseLine.X >= left - 2 && l.EndBaseLine.X <= right + 2)
                    .ToList();
                var numerator = nearby.Where(l => l.StartBaseLine.Y > baseY + 2 && l.StartBaseLine.Y - baseY < size * 1.2)
                    .OrderBy(l => l.StartBaseLine.X).ToList();
                var denominator = nearby.Where(l => l.StartBaseLine.Y < baseY - 2 && baseY - l.StartBaseLine.Y < size * 1.2)
                    .OrderBy(l => l.StartBaseLine.X).ToList();
                if (numerator.Count == 0 || denominator.Count == 0) continue;
                var top = string.Concat(numerator.Select(l => l.Value)).Trim();
                var bottom = string.Concat(denominator.Select(l => l.Value)).Trim();
                if (!top.Any(char.IsLetterOrDigit) || !bottom.Any(char.IsLetterOrDigit)) continue;
                found.Add(new FractionAt(lineIndex, right, $"({top})/({bottom})"));
                foreach (var l in numerator.Concat(denominator)) consumed.Add(l);
            }
            // A formula can end in a stacked fraction after its final operator.
            var last = main.LastOrDefault(l => !string.IsNullOrWhiteSpace(l.Value));
            if (last?.Value.Trim() is "×" or "=" or "/")
            {
                var left = last.EndBaseLine.X;
                var nearby = lines.Where((_, other) => other != lineIndex).SelectMany(line => line)
                    .Where(l => !consumed.Contains(l) && l.StartBaseLine.X > left &&
                        l.EndBaseLine.X < left + size * 8).ToList();
                var numerator = nearby.Where(l => l.StartBaseLine.Y > baseY + 2 && l.StartBaseLine.Y - baseY < size * 1.2)
                    .OrderBy(l => l.StartBaseLine.X).ToList();
                var denominator = nearby.Where(l => l.StartBaseLine.Y < baseY - 2 && baseY - l.StartBaseLine.Y < size * 1.2)
                    .OrderBy(l => l.StartBaseLine.X).ToList();
                if (numerator.Count > 0 && denominator.Count > 0)
                {
                    var top = string.Concat(numerator.Select(l => l.Value)).Trim();
                    var bottom = string.Concat(denominator.Select(l => l.Value)).Trim();
                    if (top.Any(char.IsLetterOrDigit) && bottom.Any(char.IsLetterOrDigit))
                    {
                        found.Add(new FractionAt(lineIndex, double.PositiveInfinity, $"({top})/({bottom})"));
                        foreach (var l in numerator.Concat(denominator)) consumed.Add(l);
                    }
                }
            }
        }
        return found;
    }

    private static string ScriptValue(Letter letter, List<Letter> line, int index, double baseY, double largestSize)
    {
        if (letter.PointSize >= largestSize * 0.7 || index == 0) return letter.Value;
        var previous = line[index - 1];
        if (Math.Abs(previous.EndBaseLine.X - letter.StartBaseLine.X) > largestSize) return letter.Value;
        var delta = letter.StartBaseLine.Y - baseY;
        const string normal = "0123456789+-=";
        const string upper = "⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻⁼";
        const string lower = "₀₁₂₃₄₅₆₇₈₉₊₋₌";
        var symbols = delta > largestSize * 0.25 ? upper : delta < -largestSize * 0.25 ? lower : null;
        if (symbols is null) return letter.Value;
        var converted = new StringBuilder();
        foreach (var ch in letter.Value)
        {
            var at = normal.IndexOf(ch);
            converted.Append(at >= 0 ? symbols[at] : ch);
        }
        return converted.ToString();
    }

    private static string Summarise(List<int> pages) => pages.Count <= 8 ? string.Join(",", pages) : string.Join(",", pages.Take(8)) + ",…";
}
