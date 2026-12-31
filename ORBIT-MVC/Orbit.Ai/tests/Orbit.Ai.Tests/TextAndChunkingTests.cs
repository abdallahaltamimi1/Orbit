using Orbit.Ai.Abstractions;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Text;
using SkiaSharp;

namespace Orbit.Ai.Tests;

public class TextAndChunkingTests
{
    [Fact] public void Normalize_removes_diacritics_and_tatweel()
        => Assert.Equal("الفكره", ArabicText.Normalize("الفِكْرَةُ"));

    [Fact] public void Normalize_maps_alef_variants_digits_and_marbuta()
    {
        Assert.Equal("اول 12", ArabicText.Normalize("أول ١٢"));
        Assert.Equal("مدرسه", ArabicText.Normalize("مدرسة"));
    }

    [Fact] public void Tokenize_drops_stop_words_and_stems_prefix_and_plural()
    {
        var t = ArabicText.Tokenize("ما هي الكميات الأساسية في النظام الدولي؟");
        Assert.DoesNotContain("في", t); Assert.DoesNotContain("ما", t);
        Assert.Contains(ArabicText.Stem("كميات"), t);
        Assert.Equal(ArabicText.Stem("الكميات"), ArabicText.Stem("كميات")); // "ال" prefix removed => same stem
    }

    [Fact] public void Tokenize_english_removes_stop_words()
        => Assert.Equal(new[] { "measurement", "error" }, ArabicText.Tokenize("What is the measurement errors?").Select(x => x == "errors" ? "error" : x));

    [Fact] public void VisualToLogical_reverses_arabic_and_keeps_latin_runs()
    {
        var logical = "الفكرة الرئيسة: النظام الدولي International System of Units (SI) 25 m";
        // simulate how a visually ordered PDF stores it: whole line reversed, Latin/digit runs left intact
        var visual = VisualOf(logical);
        Assert.Equal(logical, ArabicText.VisualToLogical(visual));
    }

    [Fact] public void LooksVisualOrdered_detects_reversed_function_words()
    {
        Assert.True(ArabicText.LooksVisualOrdered(" يف ةيمويلا انتايح نم ىلع ىلإ يتلا "));
        Assert.False(ArabicText.LooksVisualOrdered(" في حياتنا اليومية من على إلى التي "));
    }

    [Fact] public void VisualToLogical_preserves_scientific_notation_and_subscripts()
    {
        Assert.Equal("الكتلة = 5 × 10⁻³ kg", ArabicText.VisualToLogical("5 × 10⁻³ kg = ةلتكلا"));
        Assert.Equal("السرعة v₀ = 2 m/s²", ArabicText.VisualToLogical("v₀ = 2 m/s² ةعرسلا"));
    }

    // A real school circular (2026-12-26) was stored with "30:7" for half past seven.
    [Theory]
    [InlineData("حضور الطلبة 7:30 صباحا", "احابص 7:30 ةبلطلا روضح")]
    [InlineData("الاستراحة 10:15 – 10:35 صباحا", "احابص 10:35 – 10:15 ةحارتسالا")]
    [InlineData("النسبة 1:2:3", "1:2:3 ةبسنلا")]
    [InlineData("الوقت: 25 دقيقة", "ةقيقد 25 :تقولا")]
    public void VisualToLogical_keeps_times_and_ratios(string logical, string visual)
        => Assert.Equal(logical, ArabicText.VisualToLogical(visual));

    [Theory]
    [InlineData("F = ma")]
    [InlineData("5 × 10⁻³ kg")]
    [InlineData("v₀² / 2")]
    public void Equation_only_lines_are_content(string line)
        => Assert.True(PdfTextExtractor.IsContentLine(line));

    [Fact] public void Chunker_carries_exact_page_region_reference_when_available()
    {
        var region = new ExtractedRegion(2, 45, 120, 320, 450,
            "Energy is conserved in a closed system. The total energy remains constant.");
        var page = new ExtractedPage(7, region.Text) { Regions = [region] };
        var chunk = Assert.Single(new Chunker(new RagOptions()).Chunk("book", 1, [page]));
        Assert.Contains("\"Page\":7", chunk.RegionMetadata);
        Assert.Contains("\"Number\":2", chunk.RegionMetadata);
        Assert.Contains("\"Left\":45", chunk.RegionMetadata);
        Assert.Contains("\"Top\":450", chunk.RegionMetadata);
    }

    [Fact] public void Chunker_keeps_table_rows_together_with_their_caption()
    {
        var table = "Unit prefixes\nPrefix | Symbol | Power\nGiga | G | 10⁹\nNano | n | 10⁻⁹";
        var page = new ExtractedPage(4, table)
        {
            Regions = [new ExtractedRegion(0, 10, 20, 400, 500, table, Kind: "Table")]
        };
        var chunk = Assert.Single(new Chunker(new RagOptions { ChunkTargetChars = 200 }).Chunk("book", 1, [page]));
        Assert.Contains("Unit prefixes\nPrefix | Symbol | Power\nGiga | G | 10⁹\nNano | n | 10⁻⁹", chunk.Text);
        Assert.Contains("\"Kind\":\"Table\"", chunk.RegionMetadata);
    }

    [Fact] public void Ocr_requires_review_and_confidence_before_ingestion()
    {
        using var pdf = new MemoryStream();
        using (var document = SKDocument.CreatePdf(pdf))
        {
            using var canvas = document.BeginPage(500, 700);
            canvas.Clear(SKColors.White);
            document.EndPage();
            document.Close();
        }
        var bytes = pdf.ToArray();
        const string recognized = "The force equals mass times acceleration in this example.";
        var high = new FakeOcr(new OcrReviewCandidate(1, recognized, 0.98));
        var pending = new PdfTextExtractor { Ocr = high }.Extract(new MemoryStream(bytes), "scan.pdf");
        Assert.Empty(pending.Pages);
        Assert.Single(pending.OcrReviewCandidates);

        var approved = new PdfTextExtractor { Ocr = high,
            ApprovedOcrTokens = new Dictionary<int, string> { [1] = pending.OcrReviewCandidates[0].ReviewToken } }
            .Extract(new MemoryStream(bytes), "scan.pdf");
        Assert.Equal("ReviewedOcr", Assert.Single(Assert.Single(approved.Pages).Regions).Method);

        var lowOcr = new FakeOcr(new OcrReviewCandidate(1, recognized, 0.65));
        var lowPending = new PdfTextExtractor { Ocr = lowOcr }.Extract(new MemoryStream(bytes), "scan.pdf");
        var low = new PdfTextExtractor
        {
            Ocr = lowOcr,
            ApprovedOcrTokens = new Dictionary<int, string> { [1] = lowPending.OcrReviewCandidates[0].ReviewToken }
        }.Extract(new MemoryStream(bytes), "scan.pdf");
        Assert.Empty(low.Pages);

        var changed = new PdfTextExtractor { Ocr = new FakeOcr(new OcrReviewCandidate(1, recognized + " changed", 0.99)),
            ApprovedOcrTokens = new Dictionary<int, string> { [1] = pending.OcrReviewCandidates[0].ReviewToken } }
            .Extract(new MemoryStream(bytes), "scan.pdf");
        Assert.Empty(changed.Pages);
    }

    [Fact] public void Pdf_extraction_keeps_drawn_fraction_with_its_equation_and_region()
    {
        using var pdf = new MemoryStream();
        using (var document = SKDocument.CreatePdf(pdf))
        {
            using var canvas = document.BeginPage(500, 700);
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            using var font = new SKFont(SKTypeface.Default, 14);
            void Draw(string text, float x, float y)
            {
                using var blob = SKTextBlob.Create(text, font);
                canvas.DrawText(blob, x, y, paint);
            }
            Draw("a =", 50, 100);
            Draw("0 - 45", 90, 92);
            canvas.DrawLine(88, 100, 135, 100, paint);
            Draw("3", 108, 115);
            Draw("= -15 m/s2", 145, 100);
            document.EndPage();
            document.Close();
        }
        var page = Assert.Single(new PdfTextExtractor().Extract(new MemoryStream(pdf.ToArray()), "math.pdf").Pages);
        Assert.Contains("(0 - 45)/(3)", page.Text);
        Assert.Contains(page.Regions, region => region.Text.Contains("(0 - 45)/(3)"));
    }

    private sealed class FakeOcr(OcrReviewCandidate candidate) : IPdfPageOcr
    {
        public IReadOnlyList<OcrReviewCandidate> Recognize(byte[] pdfBytes, IReadOnlySet<int> pages) => [candidate];
    }

    [Fact] public void Chunker_keeps_page_range_heading_and_overlap()
    {
        var pages = new List<ExtractedPage>
        {
            new(1, "الدرس الأول: القياس\n" + string.Join(" ", Enumerable.Range(0, 30).Select(i => $"جملة رقم {i} عن الطول والكتلة والزمن."))),
            new(2, string.Join(" ", Enumerable.Range(30, 30).Select(i => $"جملة رقم {i} عن الطول والكتلة والزمن.")))
        };
        var chunks = new Chunker(new RagOptions { ChunkTargetChars = 400, ChunkOverlapChars = 80 }).Chunk("s", 1, pages);
        Assert.True(chunks.Count > 4);
        Assert.All(chunks, c => Assert.InRange(c.Text.Length, 40, 600));
        Assert.Equal("الدرس الأول: القياس", chunks[0].Heading);
        Assert.Contains(chunks, c => c.PageStart == 1 && c.PageEnd == 2);
        Assert.Equal(chunks.Select(c => c.Ordinal), Enumerable.Range(0, chunks.Count));
        // overlap: consecutive chunks share a sentence
        Assert.Contains(chunks[1].Text.Split('.').First().Trim(), chunks[0].Text);
    }

    [Fact] public void Chunker_does_not_treat_unit_prefixes_as_heading()
    {
        var chunks = new Chunker(new RagOptions()).Chunk("s", 1, new[] { new ExtractedPage(1, "Unit Prefixes مرآة\n" + new string('س', 100)) });
        Assert.All(chunks, c => Assert.Null(c.Heading));
    }

    private static string VisualOf(string logical)
    {
        // reverse everything, then un-reverse Latin/digit/space-between-latin runs — mirrors PDF visual storage
        var chars = logical.ToCharArray(); Array.Reverse(chars);
        var s = new string(chars);
        return System.Text.RegularExpressions.Regex.Replace(s, @"[A-Za-z0-9()]+( [A-Za-z0-9()]+)*", m => new string(m.Value.Reverse().ToArray()));
    }
}
