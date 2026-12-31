using Orbit.Ai.Rag;

namespace Orbit.Ai.Tests;

/// <summary>
/// Quizzes (2026-12-21): the deterministic parts of answer-key verification. Numerical keys are accepted only when ORBIT actually evaluated
/// the relation; student answers are graded with the same tolerance and units; a "false" statement must be a controlled change of a true one.
/// </summary>
public class QuizVerificationTests
{
    [Theory]
    [InlineData("A net force of 6 N acts on a 2 kg trolley. What is its acceleration? 3 m/s²", "F = m a")]
    [InlineData("تؤثر قوة محصلة مقدارها 6 N في جسم كتلته 2 kg. ما تسارعه؟ 3 m/s²", "F = m a")]
    [InlineData("A crane does 18000 J of work in 30 s. What is its power? 600 W", "P = W / t")]
    [InlineData("قطع عداء 100 m في 20 s. ما سرعته المتوسطة؟ 5 m/s", "v = d / t")]
    [InlineData("Convert 2.5 km into metres. 2.5 km = 2500 m", "conversion")]
    public void Numerical_keys_that_ORBIT_evaluates_are_consistent(string sentence, string relation)
    {
        var (verdict, detail) = CalculationCheck.Verify(sentence);
        Assert.Equal(CalculationCheck.Verdict.Consistent, verdict);
        Assert.Equal(relation, detail);
    }

    [Theory]
    [InlineData("A net force of 6 N acts on a 2 kg trolley. What is its acceleration? 4 m/s²")]   // wrong result
    [InlineData("A crane does 18000 J of work in 30 s. What is its power? 6000 W")]
    [InlineData("Convert 2.5 km into metres. 2.5 km = 250 m")]
    public void Wrong_numerical_keys_are_inconsistent(string sentence) =>
        Assert.Equal(CalculationCheck.Verdict.Inconsistent, CalculationCheck.Verify(sentence).Verdict);

    [Theory]
    [InlineData("What is the SI unit of force? 1 N")]                                     // one quantity: nothing evaluated
    [InlineData("Two masses of 2 kg and 3 kg feel a force of 6 N. Acceleration? 3 m/s²")]  // ambiguous: two masses
    [InlineData("A car moves. What is its speed? 20 m/s")]
    public void Questions_ORBIT_cannot_evaluate_are_not_checked(string sentence) =>
        Assert.Equal(CalculationCheck.Verdict.NotChecked, CalculationCheck.Verify(sentence).Verdict);

    [Theory]
    [InlineData("3 m/s²", "3 m/s²", true)]
    [InlineData("3", "3 m/s²", true)]            // a bare number is read in the key's unit
    [InlineData("3.05", "3 m/s²", true)]         // within 2%
    [InlineData("3.2", "3 m/s²", false)]
    [InlineData("2500 m", "2.5 km", true)]       // converted to SI
    [InlineData("3 kg", "3 m/s²", false)]        // another dimension
    [InlineData("٣ m/s²", "3 m/s²", true)]       // Arabic-Indic digits
    [InlineData("three", "3 m/s²", false)]
    public void Numerical_answers_are_graded_with_units_and_tolerance(string given, string key, bool expected) =>
        Assert.Equal(expected, CalculationCheck.SameQuantity(given, key));

    [Theory]
    [InlineData("وحدة قياس الكتلة في النظام الدولي هي المتر", "وحدة قياس الكتلة في النظام الدولي هي الكيلوغرام", true)]   // one term swapped
    [InlineData("The SI unit of mass is the metre", "The SI unit of mass is the kilogram", true)]
    [InlineData("There are 5 basic units in the SI system", "There are 7 basic units in the SI system", true)]                 // a number changed
    [InlineData("Mass is not measured in kilograms in the SI system", "Mass is measured in kilograms in the SI system", true)] // negation added
    [InlineData("Light travels faster than sound in air", "The SI unit of mass is the kilogram", false)]                      // unrelated
    [InlineData("The SI unit of mass is the kilogram", "The SI unit of mass is the kilogram", false)]                         // no change
    public void A_false_statement_must_be_a_controlled_change_of_the_true_one(string falseStatement, string corrected, bool expected) =>
        Assert.Equal(expected, RagService.ControlledChange(falseStatement, corrected));

    private const string Passage = "The International System of Units has seven base units. The kilogram is the base unit of mass and the metre is the base unit of length.";

    [Theory]
    [InlineData("kilogram", true)]
    [InlineData("seven", true)]
    [InlineData("7", false)]                 // a number that is not printed
    [InlineData("the newton", false)]        // a word that is not in the passage
    [InlineData("the", false)]               // no content to check
    public void An_option_counts_only_when_its_own_words_are_printed(string option, bool expected) =>
        Assert.Equal(expected, RagService.OptionInPassage(option, Passage));

    [Theory]
    [InlineData("The newton is the base unit of mass", "The kilogram is the base unit of mass", true)]     // "newton" is not printed
    [InlineData("The metre is the base unit of mass", "The kilogram is the base unit of mass", false)]     // "metre" IS printed: not proof
    [InlineData("The system has five base units", "The system has seven base units", true)]
    [InlineData("The kilogram is the base unit of mass", "The kilogram is the base unit of mass", false)]
    public void A_false_statement_is_proven_false_only_by_words_the_passage_lacks(string falseStatement, string corrected, bool expected) =>
        Assert.Equal(expected, RagService.FalsePartAbsent(falseStatement, corrected, Passage));
}
