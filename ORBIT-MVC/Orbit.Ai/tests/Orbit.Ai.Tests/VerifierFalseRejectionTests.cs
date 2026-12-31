using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;

namespace Orbit.Ai.Tests;

/// <summary>
/// Groq run 2026-12-19 (20261219-153915): two verifier false rejections, fixed without loosening what counts as supported.
///   - "(F = m a)" was read as "F = m a)" and refused as an unsupported formula although the passage prints F = m a.
///   - An exact quotation of Newton's first law was refused because one 30-word window cut the sentence before its «ما لم».
/// The passage is the harness's recorded fixture text.
/// </summary>
public class VerifierFalseRejectionTests
{
    private const string Newton =
        "الدرس الثاني: قوانين نيوتن في الحركة. القوة مؤثر يغير الحالة الحركية للجسم أو شكله، وهي كمية متجهة لها مقدار واتجاه، وتقاس بوحدة النيوتن (N). " +
        "تسمى محصلة القوى المؤثرة في جسم القوة المحصلة. ينص القانون الأول لنيوتن على أن الجسم الساكن يبقى ساكنًا، والجسم المتحرك يبقى متحركًا بسرعة ثابتة في خط مستقيم، ما لم تؤثر فيه قوة محصلة. " +
        "وتسمى ممانعة الجسم لتغيير حالته الحركية القصور الذاتي. ينص القانون الثاني لنيوتن على أن تسارع الجسم يتناسب طرديًا مع القوة المحصلة المؤثرة فيه، وعكسيًا مع كتلته، ويعبر عنه بالعلاقة F = m a. " +
        "مثال: عربة كتلتها 2 kg تؤثر فيها قوة محصلة مقدارها 6 N، فيكون تسارعها 3 m/s². ينص القانون الثالث لنيوتن على أن لكل فعل رد فعل مساويًا له في المقدار ومعاكسًا له في الاتجاه.";

    private static RetrievedChunk C(string text) =>
        new(new Chunk { Id = "n", SourceId = "book", Version = 1, Ordinal = -1, PageStart = 1, PageEnd = 1, Text = text },
            new KnowledgeSource { Id = "book", Title = "Physics 9", Language = "ar" }, 1, 1, 0);

    private static async Task<SourceSupport.Score> Score(string statement)
    {
        var support = new SourceSupport(null, null);
        return (await support.ScoreAsync([(statement, (IReadOnlyList<SourceSupport.Passage>)[SourceSupport.Passage.From(C(Newton))])], default))[0];
    }

    // ---- Cause 2: formula brackets ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("F = m a)", "F = m a")]
    [InlineData("F = m a (", "F = m a")]
    [InlineData("F = m a", "F = m a")]
    [InlineData("P = W / (t)", "P = W / (t)")]          // brackets the formula opens and closes are kept
    [InlineData("v = (d / t))", "v = (d / t)")]
    public void A_formula_loses_only_brackets_that_are_not_its_own(string match, string expected) =>
        Assert.Equal(expected, LessonClaimSupport.BalancedFormula(match));

    [Theory]
    [InlineData("Students will explain how force, mass, and acceleration are related (F = m a) [S1].")]
    [InlineData("- طلب من كل مجموعة كتابة معادلة (F = m a) [S1].")]
    public void A_printed_formula_in_parentheses_is_supported(string sentence) =>
        Assert.Null(LessonClaimSupport.CheckSymbols(sentence, "Newton", [C(Newton)]));

    [Theory]
    [InlineData("Students relate the quantities (F = m v) [S1].")]
    [InlineData("Students relate the quantities (F = m a²) [S1].")]
    public void A_wrong_formula_in_parentheses_is_still_refused(string sentence) =>
        Assert.Equal("unsupported formula", LessonClaimSupport.CheckSymbols(sentence, "Newton", [C(Newton)]));

    // ---- Cause 3: exact quotations and their own sentence ---------------------------------------------------------------------

    [Fact] public async Task The_exact_first_law_quotation_no_longer_conflicts_with_a_cut_window()
    {
        var score = await Score("ينص القانون الأول لنيوتن على أن الجسم الساكن يبقى ساكنًا، والجسم المتحرك يبقى متحركًا بسرعة ثابتة في خط مستقيم، ما لم تؤثر فيه قوة محصلة.");
        Assert.Null(score.Conflict);
        Assert.True(new SourceSupport(null, null).Supported(score, sameLanguage: true));
    }

    [Fact] public async Task An_exact_quotation_that_drops_the_unless_clause_is_refused()
    {
        // Word for word from the passage, but without «ما لم تؤثر فيه قوة محصلة»: the law becomes false.
        var score = await Score("الجسم الساكن يبقى ساكنًا، والجسم المتحرك يبقى متحركًا بسرعة ثابتة في خط مستقيم");
        Assert.Equal("condition", score.Conflict);
        Assert.False(new SourceSupport(null, null).Supported(score, sameLanguage: true));
    }

    [Fact] public async Task An_added_negation_is_still_refused()
    {
        var score = await Score("ينص القانون الثالث لنيوتن على أن لكل فعل رد فعل لا يساويه في المقدار ومعاكسًا له في الاتجاه.");
        Assert.NotNull(score.Conflict);
    }

    [Fact] public void Quoted_sentence_is_found_only_for_a_unique_contiguous_quotation()
    {
        var found = QuoteResolver.QuotedSentence("والجسم المتحرك يبقى متحركًا بسرعة ثابتة", Newton);
        Assert.NotNull(found);
        Assert.StartsWith("ينص القانون الأول", found!.Value.Sentence.Trim());
        Assert.Contains("ما لم تؤثر فيه قوة محصلة", found.Value.After);
        Assert.Null(QuoteResolver.QuotedSentence("ينص القانون", Newton));                                   // too short
        Assert.Null(QuoteResolver.QuotedSentence("الجسم الساكن يبقى ساكنًا في خط مستقيم", Newton));         // not one stretch
    }

    [Fact] public async Task The_recorded_groq_preparation_evidence_is_now_accepted_and_its_unless_clause_is_required()
    {
        var verifier = new LessonVerifier(new SourceSupport(null, null), (_, _, _) => Task.FromResult<IReadOnlyList<string>?>(null));
        const string fields = "ElaborationTeacher: - Ask pupils to predict whether a moving trolley keeps moving.\n";
        var full = fields + "Evidence:\n- [S1] ينص القانون الأول لنيوتن على أن الجسم الساكن يبقى ساكنًا، والجسم المتحرك يبقى متحركًا بسرعة ثابتة في خط مستقيم، ما لم تؤثر فيه قوة محصلة.\n" +
                   "- [S1] ينص القانون الثالث لنيوتن على أن لكل فعل رد فعل مساويًا له في المقدار ومعاكسًا له في الاتجاه.";
        var cut = fields + "Evidence:\n- [S1] الجسم الساكن يبقى ساكنًا، والجسم المتحرك يبقى متحركًا بسرعة ثابتة في خط مستقيم\n" +
                  "- [S1] ينص القانون الثالث لنيوتن على أن لكل فعل رد فعل مساويًا له في المقدار ومعاكسًا له في الاتجاه.";
        var accepted = await verifier.VerifyAsync(full, "قوانين نيوتن", [C(Newton)], 2, default);
        var refused = await verifier.VerifyAsync(cut, "قوانين نيوتن", [C(Newton)], 2, default);
        Assert.NotEqual("evidence not supported by its cited passage", accepted.Reason);
        Assert.Equal("evidence not supported by its cited passage", refused.Reason);
    }
}
