namespace Orbit.Web.Ai.Classroom;

/// <summary>How near a written answer is to the teacher's model answer. Level is "close", "related" or "far".</summary>
public sealed record AnswerHint(string Id, string Level);

/// <summary>
/// The levels for written answers. They say how near the topic is, not whether the answer is right: the embedding model gives a statement and its opposite
/// almost the same meaning. For this reason a level never becomes a mark by itself. The teacher reads the answer and gives the mark.
/// </summary>
public static class AnswerHints
{
    // Measured with bge-m3 on Arabic and English pairs: the same answer in other words 0.66 to 0.72, a wrong one on the topic 0.55 to 0.57, an unrelated one up to 0.41.
    private const double Close = 0.63, Related = 0.48;
    public static string LevelOf(double similarity) => similarity >= Close ? "close" : similarity >= Related ? "related" : "far";
}
