using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;

namespace Orbit.Ai.Tests;

public class SourceSpeedSolverTests
{
    private static RetrievedChunk Chunk(string text, int page) => new(new Chunk
    {
        Text = text, PageStart = page, PageEnd = page
    }, new KnowledgeSource { Id = "book", Language = "ar" }, 1, 1, 0);

    [Fact]
    public void Derives_speed_from_matching_problem_and_cited_formula()
    {
        Assert.True(SourceSpeedSolver.HasSpeedFormula("تحسب السرعة بالعلاقة v = (Δx)/(Δt)."));
        Assert.Contains((300m, "m"), SourceSpeedSolver.ReadQuantities("تقطع (300 m) في (1 min) و(15 s)."));
        Assert.Equal(new[] { (300m, "m"), (1m, "min"), (15m, "s") },
            SourceSpeedSolver.ReadQuantities("تقطع (300 m) في (1 min) و(15 s)."));
        var chunks = new[]
        {
            Chunk("تركض فتاة بسرعة ثابتة فتقطع (300 m) في (1 min) و(15 s).", 8),
            Chunk("تحسب السرعة بالعلاقة v = (Δx)/(Δt).", 7),
            Chunk("1 min = 60 s", 2)
        };
        Assert.True(SourceSpeedSolver.TrySolve(
            "فتاة تقطع 300 m في 1 min و15 s. احسب سرعتها.", chunks, out var result));
        Assert.Equal(4m, result!.Speed);
        Assert.Equal("1 min + 15 s", result.TimeInputs);
    }

    [Fact]
    public void Rejects_source_with_different_inputs_or_no_formula()
    {
        var source = Chunk("A runner travels 300 m in 1 min and 15 s.", 8);
        var formula = Chunk("Speed is calculated as v = (Δx)/(Δt).", 7);
        var relation = Chunk("1 min = 60 s", 2);
        Assert.False(SourceSpeedSolver.TrySolve("Calculate speed over 400 m in 1 min and 15 s.",
            [source, formula, relation], out _));
        Assert.False(SourceSpeedSolver.TrySolve("Calculate speed over 300 m in 1 min and 15 s.",
            [source], out _));
    }

    [Fact]
    public void Arabic_written_minutes_and_seconds_are_parsed_without_question_specific_values()
    {
        var chunks = new[]
        {
            Chunk("يسير جسم (600 m) في زمن (2 min) و(30 s).", 4),
            Chunk("تحسب السرعة من v = (Δx)/(Δt).", 3),
            Chunk("1 min = 60 s", 2)
        };
        Assert.True(SourceSpeedSolver.TrySolve(
            "يسير جسم 600 m في دقيقتين وثلاثون ثانية. احسب سرعته.", chunks, out var answer));
        Assert.Equal(4m, answer!.Speed);
    }

    [Fact]
    public void Velocity_is_never_misread_as_distance_or_acceleration_as_speed()
    {
        Assert.DoesNotContain(SourceSpeedSolver.ReadQuantities("20 m/s after 16 s"), q => q.Unit == "m");
        Assert.DoesNotContain(SourceSpeedSolver.ReadQuantities("54 km/h after 3 h"), q => q.Unit == "km");
        var question = "يبدأ قطار من السكون فتصبح سرعته 20 m/s بعد 16 s. احسب تسارع القطار.";
        Assert.False(SourceSpeedSolver.IsQuestion(question));
        Assert.False(SourceSpeedSolver.TrySolve(question,
            [Chunk("قطار سرعته 20 m/s بعد 16 s", 2), Chunk("v = Δx/Δt", 1)], out _));
    }
}
