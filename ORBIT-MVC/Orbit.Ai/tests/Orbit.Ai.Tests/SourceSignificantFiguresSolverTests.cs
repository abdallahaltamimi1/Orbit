using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;

namespace Orbit.Ai.Tests;

public class SourceSignificantFiguresSolverTests
{
    [Theory]
    [InlineData("How many significant figures does 0.0035 have?", 2)]
    [InlineData("كم عدد الأرقام المعنوية في 0.00350؟", 3)]
    public void Arabic_rule_supports_english_or_arabic_question(string question, int expected)
    {
        var source = new RetrievedChunk(new Chunk { Text =
            "الأصفار التي تكتب إلى يسار أول عدد غير صفري بعد الفاصلة العشرية ليست أرقاما معنوية." },
            new KnowledgeSource { Id = "book", Language = "ar" }, 1, 1, 0);
        Assert.True(SourceSignificantFiguresSolver.TrySolve(question, [source], out var result));
        Assert.Equal(expected, result!.Count);
    }

    [Fact]
    public void Unrelated_source_cannot_authorize_count()
    {
        var source = new RetrievedChunk(new Chunk { Text = "The object moves at constant speed." },
            new KnowledgeSource { Id = "book", Language = "en" }, 1, 1, 0);
        Assert.False(SourceSignificantFiguresSolver.TrySolve(
            "How many significant figures does 0.0035 have?", [source], out _));
    }
}
