using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Calculation;
using Orbit.Ai.Text;

namespace Orbit.Ai.Tests;

public class SourceWorkPowerSolverTests
{
    private static RetrievedChunk Source(string text) => new(new Chunk { Text = text },
        new KnowledgeSource { Id = "book", Language = "ar" }, 1, 1, 0);

    [Fact]
    public void Derives_work_power_and_energy_change_from_three_sourced_relations()
    {
        Assert.True(ScientificCalculator.TryConvert(63m, "N.m", "J", out _));
        Assert.True(ScientificCalculator.TryConvert(21m, "J/s", "W", out _));
        var sources = new[]
        {
            Source("الشغل يحسب من WF = F d عندما تؤثر القوة في اتجاه الإزاحة."),
            Source("القدرة تحسب من P = (WF)/(Δt)."),
            Source("في هذه الحالة فإن الشغل المبذول على الجسم يساوي التغير في طاقته الحركية.")
        };
        const string question = "جسم على سطح أفقي أملس تؤثر فيه قوة 7 N مدة 3 s فتحركه مسافة 9 m. احسب الشغل والقدرة والتغير في الطاقة الحركية.";
        Assert.True(SourceWorkPowerSolver.IsQuestion(question), ArabicText.Normalize(question));
        Assert.True(SourceWorkPowerSolver.TrySolve(
            question,
            sources, out var proof));
        Assert.Equal(63m, proof!.Work);
        Assert.Equal(21m, proof.Power);
    }

    [Fact]
    public void Missing_theorem_or_ambiguous_force_fails_closed()
    {
        var sources = new[] { Source("WF = F d"), Source("P = (WF)/(Δt)") };
        Assert.False(SourceWorkPowerSolver.TrySolve(
            "سطح أملس وقوة 7 N تحرك جسما 9 m في 3 s. احسب الشغل والقدرة والتغير في الطاقة الحركية.",
            sources, out _));
        Assert.False(SourceWorkPowerSolver.TrySolve(
            "قوتان 7 N و8 N تحركان جسما 9 m في 3 s. احسب الشغل والقدرة والتغير في الطاقة الحركية.",
            sources, out _));
        Assert.False(SourceWorkPowerSolver.TrySolve(
            "على سطح أملس تؤثر قوة 7 N عمودية على إزاحة 9 m خلال 3 s. احسب الشغل والقدرة والتغير في الطاقة الحركية.",
            sources, out _));
    }
}
