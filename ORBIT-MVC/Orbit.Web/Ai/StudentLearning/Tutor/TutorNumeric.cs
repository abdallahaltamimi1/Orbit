using Orbit.Web.Ai.StudentLearning.Numeric;

namespace Orbit.Web.Ai.StudentLearning.Tutor;

/// <summary>
/// Turns a calculation that the model wrote as a "question in words" into a numerical question with ORBIT's own result. The model's text is only the question:
/// it once gave the definition of acceleration as the answer of a calculation, and the right number was then marked wrong.
/// </summary>
public static class TutorNumeric
{
    /// <summary>
    /// The question itself when it is not a calculation, the same question as "num" with a verified result when ORBIT can solve it, and null for a calculation
    /// without a verified result: such a question must not be asked.
    /// </summary>
    public static TutorQuestion? Verified(TutorQuestion question, bool arabic)
    {
        // Choices and ORBIT's reviewed situations have a fixed answer already.
        if (question.Kind != "short" || question.Options.Count > 0 || question.Point is not null || !NumericProblem.IsNumeric(question.Prompt, question.Expected)) return question;
        if (NumericProblem.Solve(question.Prompt, question.Expected) is not { } solution) return null;

        question.Kind = "num";
        question.Expected = solution.Answer;
        question.Working = solution.Working;
        question.Relation = solution.Relation;
        question.Unknown = solution.Unknown.Length > 0 ? solution.Unknown : null;
        // The model's reason and hint belong to its own answer. A hint that already prints a number may give the result away.
        question.Why = null;
        if (question.Hint?.Any(char.IsDigit) == true) question.Hint = null;
        var relation = solution.Relation;
        question.Hint ??= !relation.Contains('=') ? null : arabic ? $"استخدم العلاقة {relation}، واكتب الكميات المعطاة بوحداتها قبل التعويض."
            : $"Use the relation {relation} and write the given quantities with their units before you calculate.";
        if (solution.Slip is { } slip && NumericText.Show(slip) != NumericText.Show(solution.Value))
        {
            question.SlipValue = NumericText.Show(slip, solution.Unit);
            question.SlipText = SlipText(solution, arabic);
        }
        return question;
    }

    /// <summary>The calculation a student got wrong, once more with other numbers that no example has shown. Null when ORBIT cannot make one.</summary>
    public static TutorQuestion? Again(TutorQuestion failed, IReadOnlyCollection<string> asked, TutorSeen seen, bool arabic) => NumericProblem.WithOtherNumbers(failed.Prompt)
        .Where(prompt => !asked.Contains(prompt))
        .Select(prompt => Verified(new TutorQuestion { Prompt = prompt, Level = failed.Level }, arabic))
        .OfType<TutorQuestion>().FirstOrDefault(x => x.Kind == "num" && !TutorLeak.Reveals(x.Prompt, x.Expected, seen.Examples));

    private static string? SlipText(NumericSolution solution, bool arabic)
    {
        if (solution.ForgotStart) return arabic ? "قُسمت السرعة النهائية على الزمن. المطلوب هو التغير في السرعة: السرعة النهائية ناقص السرعة الابتدائية." : "The final speed was divided by the time. The change in speed is needed: final speed minus initial speed.";
        if (solution.Relation is "ΣF") return arabic ? "انتبه إلى اتجاه القوتين: تُجمع القوتان في الاتجاه نفسه، وتُطرحان في اتجاهين متعاكسين." : "Look at the directions: forces in the same direction are added, opposite forces are subtracted.";
        if (solution.Relation is not ("F = m a" or "W = F d" or "v = d / t" or "P = W / t" or "a = Δv / t")) return null;
        return solution.Multiplies ? arabic ? "استُخدمت القسمة، والعلاقة هنا تحتاج إلى الضرب." : "The numbers were divided; this relation needs multiplication."
            : arabic ? "ضُربت الكميتان، والمطلوب هنا يحتاج إلى القسمة." : "The numbers were multiplied; this question needs division.";
    }
}
