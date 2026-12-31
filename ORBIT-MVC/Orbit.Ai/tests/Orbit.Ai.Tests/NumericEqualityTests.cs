using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;

namespace Orbit.Ai.Tests;

/// <summary>
/// Groq run 20261219-172629: correct worked arithmetic with units ("6 N ÷ 2 kg = 3 m/s²", "72 km/h = 20 m/s") was refused as an
/// "unsupported formula". Such equalities are now evaluated (P5) instead; their quantities must still be printed in the sources.
/// </summary>
public class NumericEqualityTests
{
    private const string Book =
        "فالمسافة 2.5 km تساوي 2500 m. مثال: لتحويل 72 km/h إلى m/s نضرب في 1000 ونقسم على 3600، فتكون النتيجة 20 m/s. " +
        "ينص القانون الثاني لنيوتن على أن تسارع الجسم يتناسب طرديًا مع القوة المحصلة المؤثرة فيه، وعكسيًا مع كتلته، ويعبر عنه بالعلاقة F = m a. " +
        "مثال: عربة كتلتها 2 kg تؤثر فيها قوة محصلة مقدارها 6 N، فيكون تسارعها 3 m/s². ووحدة القوة هي النيوتن (N)، والنيوتن الواحد يساوي kg·m/s².";

    private static readonly RetrievedChunk[] Sources =
        [new(new Chunk { Id = "b", SourceId = "book", Version = 1, Ordinal = -1, PageStart = 1, PageEnd = 1, Text = Book },
            new KnowledgeSource { Id = "book", Title = "Physics 9", Language = "ar" }, 1, 1, 0)];

    [Theory]
    [InlineData("6 N ÷ 2 kg = 3 m/s²")]
    [InlineData("6 N = 2 kg × 3 m/s²")]
    [InlineData("72 km/h = 20 m/s")]
    [InlineData("2.5 km = 2500 m")]
    [InlineData("5 m + 6 m = 11 m")]
    [InlineData("1200 N × 2 m = 2400 J")]
    [InlineData("٦ N ÷ ٢ kg = ٣ m/s²")]
    public void Correct_arithmetic_is_verified(string expression)
    {
        var equality = Assert.Single(CalculationCheck.NumericEqualities(expression));
        Assert.Null(equality.Problem);
    }

    [Theory]
    [InlineData("6 N ÷ 2 kg = 4 m/s²", "incorrect calculation")]
    [InlineData("6 N = 2 kg × 4 m/s²", "incorrect calculation")]
    [InlineData("72 km/h = 72 m/s", "incorrect calculation")]
    [InlineData("6 N ÷ 2 kg = 3 m/s", "inconsistent units")]
    [InlineData("6 N = 2 kg + 3 m/s²", "inconsistent units")]
    [InlineData("6 N = 3 J", "inconsistent units")]
    public void Wrong_arithmetic_or_units_are_refused(string expression, string expected) =>
        Assert.StartsWith(expected, Assert.Single(CalculationCheck.NumericEqualities(expression)).Problem);

    [Theory]
    [InlineData("1 N = 1 kg·m/s²")]      // a unit identity, not arithmetic: stays with the formula check
    [InlineData("F = m a")]
    [InlineData("a = F/m")]
    [InlineData("6 N = 2 kg × 3 m/s² × x")]
    public void Symbolic_formulas_and_unit_identities_are_not_numeric_equalities(string text) =>
        Assert.Empty(CalculationCheck.NumericEqualities(text));

    [Theory]   // the recorded Groq sentences that were refused
    [InlineData("- A 2 kg cart acted on by a net force of 6 N accelerates at 3 m/s² (6 N ÷ 2 kg = 3 m/s²) [S1].")]
    [InlineData("- A 2 kg cart acted on by a net force of 6 N accelerates at 3 m/s² (6 N = 2 kg × 3 m/s²) [S1].")]
    [InlineData("- تحويل وحدة السرعة من km/h إلى m/s لتوضيح العلاقة بين المسافة والزمن (72 km/h = 20 m/s) [S1].")]
    public void Recorded_correct_worked_examples_now_pass(string sentence) =>
        Assert.Null(LessonClaimSupport.CheckSymbols(sentence, "Newton", Sources));

    [Theory]
    [InlineData("- The cart accelerates (6 N ÷ 2 kg = 4 m/s²) [S1].", "incorrect calculation")]
    [InlineData("- Exit ticket: (9 N ÷ 3 kg = 3 m/s²) [S1].", "unsupported quantity")]          // right arithmetic, values not in the book
    [InlineData("- They calculate a = m/F for each trial [S1].", "unsupported formula")]        // not the book's F = m a rearranged (a = F/m is accepted)
    [InlineData("- Recall that 1 N = 1 kg·m/s² [S1].", "unsupported formula")]                 // printed only in words
    public void Wrong_or_unsupported_arithmetic_is_still_refused(string sentence, string expected) =>
        Assert.Equal(expected, LessonClaimSupport.CheckSymbols(sentence, "Newton", Sources)?.Split(" (")[0]);
}

public class NarrowSpaceCalculationTests
{
    [Fact] public void Narrow_no_break_spaces_do_not_turn_an_expression_into_a_conversion()
    {
        // Recorded Groq sentence (U+202F between every token).
        const string sentence = "- A 2\u202Fkg cart acted on by 6\u202FN accelerates at 3\u202Fm/s² (6\u202FN\u202F=\u202F2\u202Fkg\u202F×\u202F3\u202Fm/s²) [S1].";
        Assert.Null(CalculationCheck.Problem(sentence));
        Assert.Null(Assert.Single(CalculationCheck.NumericEqualities(sentence)).Problem);
        Assert.StartsWith("incorrect calculation", Assert.Single(CalculationCheck.NumericEqualities("6\u202FN\u202F=\u202F2\u202Fkg\u202F×\u202F4\u202Fm/s²")).Problem);
    }
}
