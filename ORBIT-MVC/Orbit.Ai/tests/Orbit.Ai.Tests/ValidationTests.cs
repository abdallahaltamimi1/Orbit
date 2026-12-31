using Orbit.Ai.Calculation;
using Orbit.Ai.Rag;
using Orbit.Ai.Validation;

namespace Orbit.Ai.Tests;

/// <summary>Exact mathematics and chemistry, and changed facts, in both languages. Every right example has a wrong one beside it.</summary>
public class ValidationTests
{
    [Theory]
    [InlineData("2x + 3 = 11", "4")]
    [InlineData("5x - 4 = 2x + 8", "4")]
    [InlineData("2(y + 3) = 16", "5")]
    [InlineData("5x + 1 = 3", "2/5")]
    [InlineData("x / 3 = 7", "21")]
    [InlineData("س + ٣ = ٧", "4")]
    [InlineData("x² = 16", "-4,4")]
    [InlineData("x² - 5x + 6 = 0", "2,3")]
    [InlineData("-3x = 12", "-4")]
    [InlineData("0.5x = 2", "4")]
    public void An_equation_is_solved_exactly(string equation, string solutions) =>
        Assert.Equal(solutions, string.Join(",", AlgebraicEquation.Read(equation)!.Solutions()!.Order()));

    [Theory]
    [InlineData("x = x")]              // every number
    [InlineData("x² = 2")]             // no fraction
    public void What_has_no_exact_answer_is_not_guessed(string equation) => Assert.Null(AlgebraicEquation.Read(equation)!.Solutions());

    [Theory]
    [InlineData("F = m a")]
    [InlineData("1 / 2x = 4")]
    [InlineData("x + y = 5")]
    [InlineData("sin x = 1")]
    [InlineData("x = 4 / 0")]
    [InlineData("2 3 = 6")]
    public void What_cannot_be_read_whole_is_not_read(string equation) => Assert.Null(AlgebraicEquation.Read(equation));

    [Theory]
    [InlineData("The resistance is 12 V ÷ 2 A = 6 Ω.")]
    [InlineData("The force is 5 N - 3 N = 2 N.")]
    [InlineData("القوة F = 6 N")]
    [InlineData("About 10% = 0.1 of it")]
    public void Quantities_with_units_are_no_plain_equations(string text) => Assert.Empty(AlgebraicEquation.Find(text));

    [Theory]
    [InlineData("للتحقق نعوض: 2 × 4 + 3 = 11.", true)]
    [InlineData("للتحقق نعوض 2 × 4 + 3 = 14.", false)]
    [InlineData("Then 3² + 4² = 25.", true)]
    [InlineData("Then 3² + 4² = 49.", false)]
    [InlineData("So 10 ÷ 3 = 3.33.", true)]
    [InlineData("So 10 ÷ 3 = 3.43.", false)]
    [InlineData("The solution of 2x + 3 = 11 is x = 4.", true)]
    [InlineData("The solution of 2x + 3 = 11 is x = 8.", false)]
    [InlineData("The solutions of x² = 9 are x = 3 and x = -3.", true)]
    public void A_calculation_in_a_sentence_is_checked(string sentence, bool right) => Assert.Equal(right, StatementValidators.Problem(sentence, []) is null);

    [Fact] public void Every_step_of_a_solution_keeps_the_solution()
    {
        Assert.Null(EquationValidator.BrokenStep(["Solve 5x - 4 = 2x + 8.", "Subtract 2x: 3x - 4 = 8.", "Add 4: 3x = 12.", "Divide by 3: x = 12 / 3 = 4.", "Check: 5 × 4 - 4 = 16."]));
        Assert.Equal(1, EquationValidator.BrokenStep(["Solve 5x - 4 = 2x + 8.", "Subtract 2x: 7x - 4 = 8.", "x = 4"])!.Value.Line);
        Assert.Null(EquationValidator.BrokenStep(["Solve x² = 9.", "x = 3", "x = -3"]));
    }

    [Theory]
    [InlineData("H2O", "H2 O1")]
    [InlineData("Ca(OH)2", "Ca1 O2 H2")]
    [InlineData("CO₂(g)", "C1 O2")]
    [InlineData("Al2(SO4)3", "Al2 S3 O12")]
    public void Atoms_are_counted(string formula, string atoms) => Assert.Equal(atoms, string.Join(" ", ChemicalFormula.Read(formula)!.Atoms.Select(x => x.Key + x.Value)));

    [Theory]
    [InlineData("Xy2")]
    [InlineData("H2(O")]
    [InlineData("Hello")]
    [InlineData("0H2")]
    public void What_is_no_formula_is_not_read(string text) => Assert.Null(ChemicalFormula.Read(text));

    [Theory]
    [InlineData("2H2 + O2 → 2H2O", true)]
    [InlineData("H2 + O2 → H2O", false)]
    [InlineData("CH₄ + 2O₂ → CO₂ + 2H₂O", true)]
    [InlineData("CaCO3(s) → CaO(s) + CO2(g)", true)]
    [InlineData("4Fe + 3O2 -> 2Fe2O3", true)]
    [InlineData("4Fe + 3O2 -> 3Fe2O3", false)]
    [InlineData("Ag⁺ + Cl⁻ → AgCl", true)]
    [InlineData("Zn + Ag⁺ → Zn²⁺ + Ag", false)]
    public void Atoms_and_charge_must_balance(string text, bool balanced) => Assert.Equal(balanced, Assert.Single(ChemicalEquation.Find(text)).IsBalanced);

    [Theory]
    [InlineData("grass → grasshopper → frog → snake")]
    [InlineData("V = I R")]
    [InlineData("The path A → B is short.")]
    [InlineData("KE = 1/2 m v²")]
    public void Other_arrows_and_relations_are_no_reactions(string text) => Assert.Empty(ChemicalEquation.Find(text));

    [Theory]
    [InlineData("The balanced equation is 2H2 + O2 → 2H2O.", true)]
    [InlineData("The balanced equation is H2 + O2 → H2O.", false)]
    [InlineData("The equation H2 + O2 → H2O is not balanced.", true)]
    [InlineData("Balance the equation H2 + O2 → H2O.", true)]
    [InlineData("المعادلة الموزونة هي H2 + O2 → H2O.", false)]
    [InlineData("The balanced equation is 2Na + Cl2 → 2NaCl.", false)]   // balanced, but the source prints no such reaction
    public void A_reaction_must_be_balanced_and_printed(string sentence, bool right) =>
        Assert.Equal(right, StatementValidators.Problem(sentence, ["Hydrogen burns: 2H2 + O2 → 2H2O."]) is null);

    private const string Source = "A voltmeter is connected in parallel with the component. An ammeter is connected in series with the component. " +
        "When its resistance is increased, the current in the circuit decreases. If the frogs disappear, the number of grasshoppers increases because fewer of them are eaten. " +
        "علامة رفع المثنى هي الألف، وعلامة رفع جمع المذكر السالم هي الواو. تزداد سرعة التفاعل عندما ترتفع درجة الحرارة.";

    // Whole facts, in subjects of no evaluated lesson: who does what, which thing is what, the reason, and what is printed about a quoted sentence.
    private const string Facts = "A bee is an insect that collects nectar. A spider is an animal that catches insects in a web. In this team Sami is the captain, Omar is the keeper. " +
        "We use much with water. We use many with apples. The road is closed because the bridge is broken. The mass of the full box equals the mass of the two halves. " +
        "في جملة «البابُ مفتوحٌ» المبتدأ هو البابُ. الفعل الماضي يدل على حدث مضى. الفعل المضارع يدل على حدث يجري الآن.";

    [Theory]
    [InlineData("A bee is an insect that collects nectar.", true)]
    [InlineData("A bee is an animal that catches insects in a web.", false)]
    [InlineData("In this team Omar is the captain.", false)]
    [InlineData("In this team Omar is the keeper.", true)]
    [InlineData("The road is closed because the bridge is broken.", true)]
    [InlineData("The road is closed because the snow is deep.", false)]
    [InlineData("The mass of the full box is greater than the mass of the two halves.", false)]
    [InlineData("في جملة «البابُ مفتوحٌ» المبتدأ هو البابُ.", true)]
    [InlineData("في جملة «البابُ مفتوحٌ» المبتدأ هو مفتوحٌ.", false)]
    [InlineData("الفعل الماضي يدل على حدث يجري الآن.", false)]
    [InlineData("The library lends films.", true)]   // about something else: other checks decide
    public void One_fact_is_compared_with_one_fact(string statement, bool agrees) => Assert.Equal(agrees, ChangedFact.Find(statement, [Facts]) is null);

    [Theory]
    [InlineData("25% of 80 kg is 20 kg.", true)]
    [InlineData("25% of 80 kg is 40 kg.", false)]
    [InlineData("25% of 81 kg is about 20 kg.", true)]
    [InlineData("25% من 80 kg تساوي 2 kg.", false)]
    public void A_percentage_is_calculated(string sentence, bool right) => Assert.Equal(right, StatementValidators.Problem(sentence, []) is null);

    [Theory]
    [InlineData("A voltmeter is connected in parallel with the component.", true)]
    [InlineData("A voltmeter is connected in series with the component.", false)]
    [InlineData("The current in the circuit increases when the resistance is decreased.", true)]
    [InlineData("When the resistance is increased, the current in the circuit increases.", false)]
    [InlineData("If the frogs disappear, the number of grasshoppers decreases because fewer of them are eaten.", false)]
    [InlineData("علامة رفع المثنى هي الألف.", true)]
    [InlineData("علامة رفع المثنى هي الواو.", false)]
    [InlineData("تزداد سرعة التفاعل بارتفاع درجة الحرارة.", true)]
    [InlineData("تقل سرعة التفاعل عندما ترتفع درجة الحرارة.", false)]
    [InlineData("The museum opens on Sundays.", true)]   // about something else: other checks decide
    public void An_exchanged_word_or_direction_is_seen(string statement, bool agrees) => Assert.Equal(agrees, ChangedFact.Find(statement, [Source]) is null);

    [Fact] public void Units_of_electricity_are_calculated()
    {
        Assert.True(ScientificCalculator.TryConvert(12, "V/A", "Ω", out var ohms) && ohms.Value == 12);
        Assert.True(ScientificCalculator.TryConvert(2, "kΩ", "Ω", out var kilo) && kilo.Value == 2000);
        Assert.False(ScientificCalculator.TryConvert(12, "V*A", "Ω", out _));
        Assert.True(DerivedCalculation.Arithmetic("I = V / R = 12 V / 4 Ω = 3 A") == true && DerivedCalculation.Arithmetic("R = V × I = 18 V × 3 A = 54 Ω") == false);
    }
}
