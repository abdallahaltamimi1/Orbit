namespace Orbit.Web.Ai.StudentLearning;

/// <summary>
/// What the student says they already know about a lesson. It only decides where the first explanation starts. The depth comes from the grade, and
/// the difficulty of the questions from the student's own answers.
/// </summary>
public static class PriorKnowledge
{
    public const string First = "First", Basics = "Basics", Challenge = "Challenge";
    public static readonly string[] All = [First, Basics, Challenge];

    /// <summary>The sentence for a request to the model, or "" for a session that was made without this choice.</summary>
    public static string Request(string? prior) => prior switch
    {
        First => "The student meets this lesson for the first time: begin with something familiar and define each new term when it first appears. ",
        Basics => "The student already knows the basics: recall them in half a sentence, then explain how and why. ",
        Challenge => "The student wants a challenge: go to the reasons, the conditions and the cases that are easy to get wrong. ",
        _ => ""
    };

    /// <summary>Simple words are a matter of language, never of science.</summary>
    public const string Depth = "Keep the full scientific depth of this grade: the exact terms, the law with its condition, and the formula with its units where there is one. Simple words never mean less science. ";
}
