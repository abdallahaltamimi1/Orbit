using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;

namespace Orbit.Ai.Tests;

/// <summary>
/// Phase 1 baseline (2026-12-19): correct formulas were accepted 0% of the time, because a formula had to be printed in the
/// source as exactly the same text. A rearrangement of a printed formula is now accepted; a wrong formula is still refused.
/// </summary>
public class FormulaEquivalenceTests
{
    [Theory]
    [InlineData("a = F / m", "F = m a")]
    [InlineData("a = F / m", "F = ma")]
    [InlineData("m = F / a", "F = m × a")]
    [InlineData("F = m·a", "F = ma")]
    [InlineData("g = Fg / m", "Fg = mg")]
    [InlineData("Fg = m g", "Fg = mg")]
    [InlineData("P = W / t", "P = W / t")]
    [InlineData("W = P t", "P = W / t")]
    [InlineData("t = W / P", "P = W ÷ t")]
    [InlineData("d = WF / F", "WF = F d")]
    [InlineData("Δt = Δv / a", "a = Δv / Δt")]
    [InlineData("KE = ½ m v²", "KE = 0.5 m v^2")]
    [InlineData("v = d / t", "d = v t")]
    public void Rearranged_formula_is_equivalent(string candidate, string reference) =>
        Assert.True(FormulaEquivalence.Equivalent(candidate, reference));

    [Theory]
    [InlineData("F = m / a", "F = m a")]
    [InlineData("P = W × t", "P = W / t")]
    [InlineData("a = Δv × Δt", "a = Δv / Δt")]
    [InlineData("KE = m v²", "KE = ½ m v²")]
    [InlineData("KE = ½ m v", "KE = ½ m v²")]
    [InlineData("F = M a", "F = m a")]      // symbols are case-sensitive: M is not m
    [InlineData("Fg = m a", "Fg = mg")]
    public void Different_formula_is_not_equivalent(string candidate, string reference) =>
        Assert.False(FormulaEquivalence.Equivalent(candidate, reference));

    [Theory]
    [InlineData("v = u + a t", "v - u = a t")]   // sums are not read: exact text decides
    [InlineData("x = a / b c", "x b c = a")]    // ambiguous without brackets
    [InlineData("W = F d cos θ", "W = F d cos θ")]
    [InlineData("P = W / (t)", "P = W / t")]
    public void Unreadable_formula_is_left_to_the_exact_rule(string candidate, string reference) =>
        Assert.Null(FormulaEquivalence.Equivalent(candidate, reference));

    // The textbook's own extracted text (garbled by PDF extraction): its formulas are still found.
    private const string Book =
        "ويعبر عن القانون الثاني بالعلاقة الآتية: F = ma حيث: F القوة المحصلة. العلاقة.(Fg = mg) أقيس ارتفاع الدرجة. " +
        "الشغل المبذول WF = F d في وحدة الزمن. القدرة P = W / t حيث W الشغل.";

    private static readonly RetrievedChunk[] Sources =
        [new(new Chunk { Id = "b", SourceId = "book", Version = 1, Ordinal = 1, PageStart = 50, PageEnd = 50, Text = Book },
            new KnowledgeSource { Id = "book", Title = "Physics 9", Language = "ar" }, 1, 1, 0)];

    [Theory]
    [InlineData("a = F / m [S1]")]
    [InlineData("m = F / a [S1]")]
    [InlineData("g = Fg / m [S1]")]
    [InlineData("d = WF / F [S1]")]
    [InlineData("t = W / P [S1]")]
    public void Rearranged_formula_is_supported_by_the_book(string sentence) =>
        Assert.True(ClaimSupport.HasSupportedClaims(sentence, "newton", Sources));

    [Theory]
    [InlineData("F = m / a [S1]")]
    [InlineData("P = W × t [S1]")]
    [InlineData("WF = F / d [S1]")]
    [InlineData("v = d / t [S1]")]   // a true formula, but not printed in this passage: still refused here
    public void Wrong_or_unprinted_formula_is_still_refused(string sentence) =>
        Assert.False(ClaimSupport.HasSupportedClaims(sentence, "newton", Sources));

    [Fact]
    public void Lesson_check_accepts_a_rearranged_formula_and_refuses_a_wrong_one()
    {
        Assert.Null(LessonClaimSupport.CheckSymbols("يُحسب التسارع من العلاقة a = F / m [S1]", "newton", Sources));
        Assert.Equal("unsupported formula", LessonClaimSupport.CheckSymbols("تُحسب القوة من العلاقة F = m / a [S1]", "newton", Sources));
    }

    [Fact]
    public void Source_formulas_are_read_from_garbled_text()
    {
        var formulas = ClaimSupport.EvidenceFormulas(Book).ToList();
        Assert.Contains("F = ma", formulas);
        Assert.Contains("Fg = mg", formulas);
        Assert.Contains("WF = F d", formulas);
        Assert.Contains("P = W / t", formulas);
    }
}
