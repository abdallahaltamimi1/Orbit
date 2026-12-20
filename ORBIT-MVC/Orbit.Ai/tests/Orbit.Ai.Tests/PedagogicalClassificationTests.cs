using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;

namespace Orbit.Ai.Tests;

/// <summary>
/// Step 2: a sentence is a scientific claim because of what it asserts, not because it names a law. Teaching actions, objectives and
/// assessment activities that only NAME a law are not claims; a law's content, or an assertion reported inside an instruction, is.
/// </summary>
public class PedagogicalClassificationTests
{
    [Theory]
    // Recorded false rejections (Groq run 20261219-172629, Prepare Newton ar).
    [InlineData("- يربط الطالب بين قانون نيوتن الثاني وتطبيقه في حالات مختلفة.")]
    [InlineData("- يجيب الطالب على السؤال النهائي ويشرح باختصار كل قانون")]
    [InlineData("- يحدد الطالب قانون نيوتن الأول ويصف مفهوم القصور الذاتي")]
    // Same kind, other wording and English.
    [InlineData("- يذكر الطالب نص القانون الأول بلغته الخاصة.")]
    [InlineData("- اختبار قصير على قوانين الحركة الثلاثة.")]
    [InlineData("- Students explain each of the three laws in their own words.")]
    [InlineData("- Link the third law to everyday examples.")]
    [InlineData("- Assessment: students state the second law and give one example.")]
    [InlineData("- Quick quiz on the law of conservation of energy.")]
    public void Teaching_actions_that_only_name_a_law_are_not_claims(string sentence) =>
        Assert.False(LessonClaimSupport.IsScientificStatement(sentence));

    [Theory]
    [InlineData("- ينص القانون الأول لنيوتن على أن الجسم الساكن يبقى ساكنًا.")]
    [InlineData("- القانون ينص على أن لكل فعل رد فعل.")]
    [InlineData("- يوضح المعلم أن الجسم الساكن يبقى ساكنًا ما لم تؤثر فيه قوة.")]       // embedded assertion
    [InlineData("- يستنتج الطلبة بأن الأجسام الثقيلة تسقط أسرع.")]
    [InlineData("- القانون الثاني: التسارع يتناسب طرديًا مع القوة.")]
    [InlineData("- تقاس القوة بوحدة النيوتن.")]
    [InlineData("- The second law states that acceleration depends on the net force.")]
    [InlineData("- Students explain that heavier objects fall faster.")]               // embedded assertion
    [InlineData("- The teacher shows the class that every action has an equal reaction.")]
    [InlineData("- Force is measured in newtons.")]
    public void Law_content_and_assertions_inside_instructions_are_claims(string sentence) =>
        Assert.True(LessonClaimSupport.IsScientificStatement(sentence));

    private const string Newton =
        "ينص القانون الأول لنيوتن على أن الجسم الساكن يبقى ساكنًا، والجسم المتحرك يبقى متحركًا بسرعة ثابتة في خط مستقيم، ما لم تؤثر فيه قوة محصلة. " +
        "ينص القانون الثاني لنيوتن على أن تسارع الجسم يتناسب طرديًا مع القوة المحصلة المؤثرة فيه، وعكسيًا مع كتلته، ويعبر عنه بالعلاقة F = m a. " +
        "ينص القانون الثالث لنيوتن على أن لكل فعل رد فعل مساويًا له في المقدار ومعاكسًا له في الاتجاه.";
    private static readonly RetrievedChunk[] Sources =
        [new(new Chunk { Id = "n", SourceId = "book", Version = 1, Ordinal = -1, PageStart = 1, PageEnd = 1, Text = Newton },
            new KnowledgeSource { Id = "book", Title = "Physics 9", Language = "ar" }, 1, 1, 0)];
    private const string Evidence = "\nEvidence:\n- [S1] ينص القانون الثاني لنيوتن على أن تسارع الجسم يتناسب طرديًا مع القوة المحصلة المؤثرة فيه، وعكسيًا مع كتلته، ويعبر عنه بالعلاقة F = m a.\n" +
                                    "- [S1] ينص القانون الثالث لنيوتن على أن لكل فعل رد فعل مساويًا له في المقدار ومعاكسًا له في الاتجاه.";

    private static Task<LessonVerdict> Verify(string field) =>
        new LessonVerifier(new SourceSupport(null, null), (_, _, _) => Task.FromResult<IReadOnlyList<string>?>(null))
            .VerifyAsync("ElaborationLearner: " + field + Evidence, "قوانين نيوتن", Sources, 2, default);

    [Fact] public async Task The_recorded_teaching_action_is_no_longer_refused_as_a_claim() =>
        Assert.NotEqual("unsupported scientific statement in a field", (await Verify("- يربط الطالب بين قانون نيوتن الثاني وتطبيقه في حالات مختلفة.")).Reason);

    [Theory]
    [InlineData("- يوضح المعلم أن الأجسام الثقيلة تسقط أسرع من الخفيفة.")]                  // false assertion inside an instruction
    [InlineData("- يستنتج الطلبة بأن القانون الثالث ينطبق فقط على الأجسام الساكنة.")]
    [InlineData("- ينص القانون الأول على أن الجسم المتحرك يتوقف تدريجيًا من تلقاء نفسه.")]   // law content, wrong
    public async Task Unsupported_assertions_embedded_in_instructions_are_still_refused(string field) =>
        Assert.Equal("unsupported scientific statement in a field", (await Verify(field)).Reason);

    [Fact] public async Task Formula_and_number_protections_still_apply_inside_teaching_actions()
    {
        // a = m / F is not the book's F = m a rearranged (a = F / m is, and is accepted since 2026-12-20: see FormulaEquivalenceTests).
        Assert.Equal("field: unsupported formula", (await Verify("- يربط الطالب قانون نيوتن الثاني بالعلاقة a = m / F.")).Reason);
        Assert.Equal("field: invented number", (await Verify("- يربط الطالب قانون نيوتن الثاني بتجربة من 47 محاولة.")).Reason);
    }
}
