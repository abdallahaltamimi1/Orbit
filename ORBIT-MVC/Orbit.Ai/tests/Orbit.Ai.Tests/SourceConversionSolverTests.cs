using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;

namespace Orbit.Ai.Tests;

public class SourceConversionSolverTests
{
    private static RetrievedChunk Source(string text) => new(new Chunk { Text = text, PageStart = 1, PageEnd = 1 },
        new KnowledgeSource { Id = "book", Title = "book", Language = "en" }, 1, 1, 0);

    [Fact]
    public void Derives_composite_conversion_from_two_verified_source_factors()
    {
        Assert.True(SourceConversionSolver.TrySolve("Convert 72 km/h to m/s", [Source("1000 m = 1 km. 1 h = 3600 s.")], out var solved));
        Assert.Equal(20, solved!.Result.Value);
        Assert.Contains("1000 m", solved.Evidence);
        Assert.Contains("3600 s", solved.Evidence);
    }

    [Fact]
    public void Derives_arabic_and_english_direct_conversions()
    {
        Assert.True(SourceConversionSolver.TrySolve("حوّل 2.4 g إلى kg", [Source("1 kg يكافئ 1000 g")], out var grams));
        Assert.Equal(0.0024m, grams!.Result.Value);
        Assert.True(SourceConversionSolver.TrySolve("محاضرة مدتها ساعتان. كم ثانية؟", [Source("1 h = 3600 s")], out var hours));
        Assert.Equal(7200, hours!.Result.Value);
    }

    [Fact]
    public void Does_not_invent_a_missing_unit_factor()
    {
        Assert.False(SourceConversionSolver.TrySolve("How many seconds are in two hours?",
            [Source("1 h = 60 min")], out _));
    }
}
