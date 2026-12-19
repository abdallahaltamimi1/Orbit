using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Retrieval;

namespace Orbit.Ai.Tests;

/// <summary>P2: deterministic merging of overlapping retrieved passages. Positive, negative, ambiguity and provenance cases.</summary>
public class PassageMergerTests
{
    private const string Tail = "ينص القانون الثاني لنيوتن على أن تسارع الجسم يتناسب طرديًا مع القوة المحصلة، F = m a، وتقاس القوة بوحدة N.";
    private const string Head = "القوة مؤثر يغير الحالة الحركية للجسم أو شكله، وهي كمية متجهة لها مقدار واتجاه. ";
    private const string Next = " مثال: عربة كتلتها 2 kg تؤثر فيها قوة 6 N فيكون تسارعها 3 m/s².";

    private static RetrievedChunk C(string text, int ordinal, int from = 46, int to = 46, string source = "book", int version = 1, double score = 1, string? regions = null) =>
        new(new Chunk { Id = $"{source}:{version}:{ordinal}", SourceId = source, Version = version, Ordinal = ordinal, PageStart = from, PageEnd = to, Text = text, RegionMetadata = regions },
            new KnowledgeSource { Id = source, Title = "Physics 9", Language = "ar" }, score, score, 0);

    [Fact] public void Consecutive_chunks_with_the_chunker_overlap_become_one_passage_without_repeated_text()
    {
        var first = C(Head + Tail, 3, 46, 46, score: 0.4);
        var second = C(Tail + Next, 4, 46, 47, score: 0.9);
        var result = PassageMerger.Merge([second, first]);
        var merged = Assert.Single(result.Chunks);
        Assert.Equal(Head + Tail + Next, merged.Chunk.Text);                       // exact text, overlap once, notation unchanged
        Assert.Equal((46, 47), (merged.Chunk.PageStart, merged.Chunk.PageEnd));
        Assert.Equal("book:1:3+book:1:4", merged.Chunk.Id);
        Assert.Equal(0.9, merged.Score);
        Assert.Equal(1, result.NewNumber(1));
        Assert.Equal(1, result.NewNumber(2));
        Assert.Contains("F = m a", merged.Chunk.Text);
        Assert.Contains("3 m/s²", merged.Chunk.Text);
    }

    [Fact] public void A_merged_group_takes_the_place_of_its_best_ranked_member_and_numbering_follows()
    {
        var other = C("نص آخر من الكتاب عن الشغل والقدرة لا علاقة له بالقوة وهو طويل بما يكفي للمقارنة.", 20, 66, 66);
        var result = PassageMerger.Merge([other, C(Head + Tail, 3), C(Tail + Next, 4)]);
        Assert.Equal(2, result.Chunks.Count);
        Assert.Equal((1, 2, 2), (result.NewNumber(1), result.NewNumber(2), result.NewNumber(3)));
    }

    [Theory]
    [InlineData("other-book", 1, 4, 46)]   // another book with identical text
    [InlineData("book", 2, 4, 46)]         // another edition
    [InlineData("book", 1, 7, 46)]         // not neighbouring chunks
    [InlineData("book", 1, 4, 60)]         // pages far apart
    public void Unrelated_passages_are_never_merged(string source, int version, int ordinal, int page)
    {
        var result = PassageMerger.Merge([C(Head + Tail, 3), C(Tail + Next, ordinal, page, page, source, version)]);
        Assert.Equal(2, result.Chunks.Count);
        Assert.Equal((1, 2), (result.NewNumber(1), result.NewNumber(2)));
    }

    [Fact] public void A_short_accidental_overlap_is_not_enough()
    {
        const string shared = "وتقاس القوة بوحدة N.";   // under the minimum
        var result = PassageMerger.Merge([C("نص أول طويل عن الحركة والسكون في الكتاب المدرسي. " + shared, 3), C(shared + " نص ثان مختلف تماما عن موضوع آخر في الصفحة نفسها.", 4)]);
        Assert.Equal(2, result.Chunks.Count);
    }

    [Fact] public void Consecutive_ordinals_without_text_overlap_are_not_merged()
    {
        var result = PassageMerger.Merge([C(Head + Tail, 3), C("نص لا يبدأ بنهاية الجزء السابق ويتحدث عن موضوع آخر تماما من الكتاب المدرسي.", 4)]);
        Assert.Equal(2, result.Chunks.Count);
    }

    [Fact] public void A_passage_contained_in_another_is_absorbed()
    {
        var result = PassageMerger.Merge([C(Tail, 4), C(Head + Tail, 3)]);
        var merged = Assert.Single(result.Chunks);
        Assert.Equal(Head + Tail, merged.Chunk.Text);
    }

    [Fact] public void Without_ordinals_an_ambiguous_order_is_left_unmerged()
    {
        // Replays have no ordinals (-1). Two different passages both continue the same tail: the order cannot be proven.
        var result = PassageMerger.Merge([C(Head + Tail, -1), C(Tail + Next, -1), C(Tail + " نهاية أخرى مختلفة للنص تتحدث عن الاحتكاك والقصور الذاتي في الكتاب.", -1)]);
        Assert.Equal(3, result.Chunks.Count);
        var chain = PassageMerger.Merge([C(Tail + Next, -1), C(Head + Tail, -1)]);
        Assert.Equal(Head + Tail + Next, Assert.Single(chain.Chunks).Chunk.Text);
    }

    [Fact] public void Region_provenance_is_kept_with_shifted_offsets()
    {
        var firstRegions = JsonSerializer.Serialize(new[] { new { Page = 46, Number = 1, TextStart = 0, TextLength = Head.Length }, new { Page = 46, Number = 2, TextStart = Head.Length, TextLength = Tail.Length } });
        var secondRegions = JsonSerializer.Serialize(new[] { new { Page = 46, Number = 2, TextStart = 0, TextLength = Tail.Length }, new { Page = 47, Number = 1, TextStart = Tail.Length, TextLength = Next.Length } });
        var merged = Assert.Single(PassageMerger.Merge([C(Head + Tail, 3, regions: firstRegions), C(Tail + Next, 4, 46, 47, regions: secondRegions)]).Chunks);
        var regions = JsonDocument.Parse(merged.Chunk.RegionMetadata!).RootElement.EnumerateArray().ToList();
        Assert.Equal(3, regions.Count);   // the repeated overlap region is not duplicated
        Assert.Equal(Head.Length + Tail.Length, regions[2].GetProperty("TextStart").GetInt32());
        Assert.Equal(47, regions[2].GetProperty("Page").GetInt32());
    }

    [Fact] public async Task The_engine_shows_overlapping_textbook_pieces_once()
    {
        var opts = T.Opts(o => { o.Rag.ChunkTargetChars = 220; o.Rag.ChunkOverlapChars = 100; });
        var (store, retriever, _) = await T.SeedAsync(cfg: o => { o.Rag.ChunkTargetChars = 220; o.Rag.ChunkOverlapChars = 100; });
        var chat = new FakeChat { Reply = _ => "الكميات الأساسية في النظام الدولي هي الطول ووحدته المتر [S1]." };
        var rag = new RagService(retriever, chat, opts, NullLogger<RagService>.Instance);
        await rag.AskAsync(new AiRequest(T.Student, EducationalTask.Explain, "اشرح الكميات الأساسية في النظام الدولي للوحدات ووحداتها والبادئات", "Physics", "9", "ar"));
        var system = chat.Requests.Single().Messages[0].Content;
        var passages = System.Text.RegularExpressions.Regex.Matches(system, "<source id=\"S\\d+\"[^>]*>\\r?\\n(.*?)\\r?\\n</source>", System.Text.RegularExpressions.RegexOptions.Singleline)
            .Select(m => m.Groups[1].Value).ToList();
        Assert.NotEmpty(passages);
        // No sentence of at least 40 characters appears in two different passages.
        var sentences = passages.Select(p => System.Text.RegularExpressions.Regex.Split(p, @"(?<=[.؟!])\s+").Where(s => s.Length >= 40).ToHashSet()).ToList();
        for (var a = 0; a < sentences.Count; a++)
            for (var b = a + 1; b < sentences.Count; b++)
                Assert.Empty(sentences[a].Intersect(sentences[b]));
    }
}
