using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;

namespace Orbit.Ai.Tests;

/// <summary>
/// P5: deterministic calculation, formula and unit checks. Correct worked examples (the Grade 9 textbook's own, short) pass; the same examples
/// with a wrong result, a wrong conversion or mixed units are refused; sentences that are not one unambiguous calculation are not judged.
/// </summary>
public class CalculationCheckTests
{
    [Theory]
    // Textbook-style correct statements.
    [InlineData("عربة كتلتها 2 kg تؤثر فيها قوة محصلة مقدارها 6 N، فيكون تسارعها 3 m/s².")]
    [InlineData("A 2 kg trolley pulled with a net force of 6 N accelerates at 3 m/s2.")]
    [InlineData("يرفع الثقل بقوة (1200 N) إلى ارتفاع (2 m)، فيبذل شغلا مقداره (2400 J).")]
    [InlineData("تبذل الرافعة شغلا مقداره 18000 J خلال 30 s، فتكون قدرتها 600 W.")]
    [InlineData("قطع العداء 100 m في 20 s، فسرعته المتوسطة 5 m/s.")]
    [InlineData("المسافة 2.5 km تساوي 2500 m.")]
    [InlineData("72 km/h = 20 m/s")]
    [InlineData("350 mg = 0.35 g")]
    [InlineData("1 min = 60 s")]
    [InlineData("A weight-lifter exerts approximately 1200 N on a 120 kg mass.")]   // no complete relation: not judged
    [InlineData("كتلة الصخرة 3 kg وكتلة الحجر 5 kg وتؤثر قوة 6 N.")]              // two masses: ambiguous, not judged
    [InlineData("يمكن جمع (5 m + 6 m = 11 m) ولا يمكن جمع (5 m + 6 kg).")]      // an expression, not a conversion
    [InlineData("Spend 20 minutes on a 2 kg trolley activity.")]                    // lesson timing is not a quantity
    public void Correct_or_unjudgeable_statements_pass(string sentence) => Assert.Null(CalculationCheck.Problem(sentence));

    [Theory]
    [InlineData("عربة كتلتها 2 kg تؤثر فيها قوة محصلة مقدارها 6 N، فيكون تسارعها 12 m/s².", "incorrect calculation (F = m a")]
    [InlineData("A 2 kg trolley pulled with 6 N accelerates at 4 m/s².", "incorrect calculation (F = m a")]
    [InlineData("يرفع الثقل بقوة 1200 N إلى ارتفاع 2 m، فيبذل شغلا مقداره 600 J.", "incorrect calculation (W = F d")]
    [InlineData("تبذل الرافعة شغلا مقداره 18000 J خلال 30 s، فتكون قدرتها 540000 W.", "incorrect calculation (P = W / t")]
    [InlineData("قطع العداء 100 m في 20 s، فسرعته المتوسطة 2000 m/s.", "incorrect calculation (v = d / t")]
    [InlineData("المسافة 2.5 km تساوي 250 m.", "incorrect conversion")]
    [InlineData("72 km/h = 72 m/s", "incorrect conversion")]
    [InlineData("1 fm = 10⁻¹² m", null)]                                         // femto is not in the unit table: not judged (never guessed)
    [InlineData("5 kg = 5 m", "inconsistent units")]
    [InlineData("قوة مقدارها 20 N تساوي 20 J", "inconsistent units")]
    public void Wrong_calculations_conversions_and_units_are_refused(string sentence, string? expected)
    {
        var problem = CalculationCheck.Problem(sentence);
        if (expected is null) Assert.Null(problem);
        else Assert.StartsWith(expected, problem);
    }

    [Fact] public void Scientific_notation_and_arabic_indic_digits_are_read()
    {
        Assert.Null(CalculationCheck.Problem("3.6854 × 10^7 m = 36854 km"));
        Assert.StartsWith("incorrect conversion", CalculationCheck.Problem("3.6854 × 10^7 m = 3685 km"));
        Assert.Null(CalculationCheck.Problem("كتلة ٢ kg وقوة ٦ N فالتسارع ٣ m/s²"));
    }

    private const string Book = "Newton's second law: force equals mass times acceleration, F = m a. Example: a 2 kg trolley pulled with a force of 6 N accelerates at 3 m/s2. " +
                                "A 4 kg trolley pulled with 12 N also accelerates at 3 m/s2.";

    private static RetrievedChunk C(string text) =>
        new(new Chunk { Id = "b", SourceId = "book", Version = 1, Ordinal = -1, PageStart = 50, PageEnd = 51, Text = text },
            new KnowledgeSource { Id = "book", Title = "Physics 9", Language = "en" }, 1, 1, 0);

    private static LessonVerifier Verifier() => new(new SourceSupport(null, null), (_, _, _) => Task.FromResult<IReadOnlyList<string>?>(null));

    [Fact] public async Task A_plan_that_recombines_book_numbers_into_a_wrong_result_is_refused()
    {
        // Every number (2 kg, 12 N, 3 m/s2) is printed in the source, so the symbol check alone accepts it; the calculation is wrong.
        const string evidence = "\nEvidence:\n- [S1] Force equals mass times acceleration, F = m a.\n- [S1] a 2 kg trolley pulled with a force of 6 N accelerates at 3 m/s2.";
        var wrong = await Verifier().VerifyAsync("ElaborationTeacher: - Show that a 2 kg trolley pulled with 12 N accelerates at 3 m/s2." + evidence, "force", [C(Book)], 2, default);
        Assert.False(wrong.Supported);
        Assert.StartsWith("field: incorrect calculation", wrong.Reason);
        var right = await Verifier().VerifyAsync("ElaborationTeacher: - Show that a 2 kg trolley pulled with 6 N accelerates at 3 m/s2." + evidence, "force", [C(Book)], 2, default);
        Assert.True(right.Supported, right.Reason);
    }

    [Fact] public async Task A_create_lesson_sentence_with_a_wrong_result_is_refused()
    {
        var verdict = await Verifier().VerifyAsync("4. Examples\nA 4 kg trolley pulled with 12 N accelerates at 2 m/s2 [S1].\nNewton's second law: force equals mass times acceleration [S1].",
            "force", [C(Book + " A trolley accelerates at 2 m/s2 when pulled gently.")], 2, default);
        Assert.False(verdict.Supported);
        Assert.StartsWith("incorrect calculation", verdict.Reason);
    }
}
