using Orbit.Ai.Abstractions;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Text;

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
