using Orbit.Ai.Rag;

namespace Orbit.Ai.Tests;

/// <summary>The answer of a model about what a student means. Anything that is not clearly in the agreed form must not count as a yes.</summary>
public class TopicReadingTests
{
    private const string Good = "VERDICT: TOPIC\nCONCEPT_AR: القانون الثاني لنيوتن\nCONCEPT_EN: Newton's second law | Second law of motion\nWORDS: قانون نيوتن الثاني\nRELATED_AR: القوة | التسارع\nRELATED_EN: Force | Acceleration";

    [Fact] public void A_complete_answer_is_read_and_names_are_paired_by_order()
    {
        var read = RagService.Read(Good);
        Assert.Equal(TopicVerdict.Topic, read.Verdict);
        Assert.Equal(new TopicName("القانون الثاني لنيوتن", "Newton's second law"), read.Concept[0]);
        Assert.Equal(new TopicName(null, "Second law of motion"), read.Concept[1]);
        Assert.Equal(new TopicName("التسارع", "Acceleration"), read.Related[1]);
        Assert.Equal("قانون نيوتن الثاني", read.Words);
    }

    [Theory]
    [InlineData("")]
    [InlineData("I will write a lesson about mass now.")]
    [InlineData("VERDICT: MAYBE\nCONCEPT_AR: الكتلة")]
    [InlineData("VERDICT: TOPIC\nCONCEPT_AR: NONE\nCONCEPT_EN: NONE\nWORDS: x")]
    [InlineData("VERDICT: TOPIC, UNCLEAR or UNRELATED\nCONCEPT_AR: الكتلة")]
    public void An_unclear_answer_is_unreadable_and_never_a_topic(string answer) => Assert.Equal(TopicVerdict.Unreadable, RagService.Read(answer).Verdict);

    [Theory]
    [InlineData("VERDICT: UNCLEAR\nCONCEPT_AR: NONE\nCONCEPT_EN: NONE\nWORDS: NONE\nRELATED_AR: NONE\nRELATED_EN: NONE", TopicVerdict.Unclear)]
    [InlineData("**VERDICT:** unrelated\n**CONCEPT_AR:** NONE", TopicVerdict.Unrelated)]
    public void Refusals_are_read_also_with_formatting(string answer, TopicVerdict verdict)
    {
        var read = RagService.Read(answer);
        Assert.Equal(verdict, read.Verdict);
        Assert.Empty(read.Concept);
        Assert.Empty(read.Related);
    }

    [Theory]
    [InlineData("VERDICT: UNCLEAR\nKIND: IDEA\nCONCEPT_AR: الطاقة", TopicVerdict.Unclear, TopicKind.Idea)]
    [InlineData("VERDICT: TOPIC\nKIND: THING\nCONCEPT_AR: الكتلة", TopicVerdict.Topic, TopicKind.Thing)]
    [InlineData("VERDICT: IDEA\nKIND: الطاقة\nCONCEPT_AR: الطاقة", TopicVerdict.Topic, TopicKind.Idea)]
    [InlineData("VERDICT: THING\nKIND: THING\nCONCEPT_AR: وزن", TopicVerdict.Unclear, TopicKind.Thing)]
    [InlineData("VERDICT: TOPIC\nCONCEPT_AR: الكتلة", TopicVerdict.Topic, TopicKind.Unknown)]
    public void What_the_words_name_is_a_second_answer(string answer, TopicVerdict verdict, TopicKind kind)
    {
        var read = RagService.Read(answer);
        Assert.Equal((verdict, kind), (read.Verdict, read.Kind));
    }

    [Theory]
    [InlineData("VERDICT: TOPIC\nFIELD: Biology\nCONCEPT_AR: الخلية", "Biology")]
    [InlineData("VERDICT: TOPIC\n**FIELD:** Biology.\nCONCEPT_AR: الخلية", "Biology")]
    [InlineData("VERDICT: TOPIC\nFIELD: NONE\nCONCEPT_AR: الكتلة", "")]
    [InlineData("VERDICT: TOPIC\nCONCEPT_AR: الكتلة", "")]
    public void The_subject_of_the_concept_is_read_when_it_is_named(string answer, string field) => Assert.Equal(field, RagService.Read(answer).Field);

    [Fact] public void The_other_names_of_a_concept_are_kept()
    {
        var read = RagService.Read("VERDICT: TOPIC\nCONCEPT_AR: الزخم | كمية الحركة | كمية التحرك\nCONCEPT_EN: Momentum | Linear momentum | Quantity of motion");
        Assert.Equal(["الزخم", "كمية الحركة", "كمية التحرك"], read.Concept.Select(x => x.Ar!));
    }

    [Fact] public void A_name_in_the_wrong_language_is_dropped() =>
        Assert.Equal(new TopicName(null, "Weight"), Assert.Single(RagService.Read("VERDICT: TOPIC\nCONCEPT_AR: Weight\nCONCEPT_EN: Weight\nWORDS: x").Concept));
}
