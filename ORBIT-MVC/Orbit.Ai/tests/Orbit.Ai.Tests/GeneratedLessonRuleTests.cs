using Orbit.Ai.Abstractions;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Lessons;
using Orbit.Ai.Rag;
using Orbit.Ai.Validation;

namespace Orbit.Ai.Tests;

/// <summary>General rules that came out of the first six hosted lessons. The examples are new ones: no rule knows a subject or a lesson.</summary>
public class GeneratedLessonRuleTests
{
    private static RetrievedChunk Passage(string text) => new(new Chunk { Text = text }, new KnowledgeSource { Id = "book", Language = "en" }, 1, 1, 0);

    [Fact]
    public void Pieces_of_json_in_a_list_of_texts_are_not_steps()
    {
        const string empty = "\"priorKnowledge\":[],\"definitions\":[],\"rules\":[],\"formulas\":[],\"examples\":[],\"misconceptions\":[],\"applications\":[],\"diagrams\":[],\"phases\":[],\"support\":[],\"summary\":[],\"questions\":[]";
        string Lesson(string steps) => "{\"sourcesCoverTopic\":true,\"objectives\":[{\"key\":\"O1\",\"text\":\"Describe rust.\"}],\"explanations\":[{\"text\":\"Iron rusts in wet air.\",\"objectives\":[\"O1\"],\"source\":{\"source\":1,\"quote\":\"\"}}]," + empty +
            ",\"activities\":[{\"question\":\"Where does a nail rust?\",\"prediction\":\"\",\"materials\":[\"nail\"],\"steps\":" + steps + ",\"measures\":false,\"independent\":[],\"dependent\":[],\"controlled\":[],\"resultsColumns\":[],\"analysis\":[],\"conclusion\":\"\",\"outcome\":\"\",\"source\":{\"source\":0,\"quote\":\"\"}}]}";

        var read = GeneratedLessonReader.Read(Lesson("[\".text\",\". Put a nail in water.\",\"source\",\"}, {\",\"Look at it after a week.\"]"), 1);
        Assert.Equal(["Put a nail in water.", "Look at it after a week."], read.Lesson!.Activities[0].Steps);
        Assert.Empty(read.Problems);
        // One step that is left over is no activity, and it is not accepted as one.
        Assert.Contains(GeneratedLessonReader.Read(Lesson("[\".text\",\"Put a nail in water.\",\"source\"]"), 1).Problems, x => x.Rule == LessonRule.Empty);
        // A value that begins with a point stays a value.
        Assert.StartsWith(".5 g", GeneratedLessonReader.Read(Lesson("[\".5 g of salt goes into the glass.\",\"Stir it.\"]"), 1).Lesson!.Activities[0].Steps[0]);
    }

    [Theory]
    [InlineData("acid", "a substance with a pH below 7, and a base is a substance with a pH above 7", "a substance with a pH below 7")]
    [InlineData("base", "a substance with a pH below 7, and a base is a substance with a pH above 7", "a substance with a pH above 7")]
    [InlineData("acid", "a substance that turns litmus red, and it tastes sour", "a substance that turns litmus red, and it tastes sour")]
    [InlineData("الجذر", "الجزء الذي ينمو تحت التربة، والساق هي الجزء الذي ينمو فوقها.", "الجزء الذي ينمو تحت التربة")]
    [InlineData("الساق", "الجزء الذي ينمو تحت التربة، والساق هي الجزء الذي ينمو فوقها.", "الجزء الذي ينمو فوقها.")]
    public void A_definition_keeps_only_its_own_half_of_a_sentence(string term, string meaning, string own) =>
        Assert.Equal(own, new GeneratedDefinition(term, meaning, new(1, "")).Own(["acid", "base", "الجذر", "الساق"]).Meaning);

    [Fact]
    public void A_title_keeps_its_own_line_and_positions_stay_right()
    {
        var chunks = new Chunker(new RagOptions()).Chunk("s", 1, [new ExtractedPage(1, "Newton's first law\nAn object at rest stays at rest. It moves only when a force acts on it.\nUnits\nForce is measured in newtons and mass in kilograms.")]);
        Assert.Equal("Newton's first law\nAn object at rest stays at rest. It moves only when a force acts on it. Units\nForce is measured in newtons and mass in kilograms.", chunks[0].Text);
        Assert.True(EvidenceLocator.IsPrinted("An object at rest stays at rest.", 1, [Passage(chunks[0].Text)]));
    }

    [Theory]
    [InlineData("We were late.", "Use were with we. For example: We were late.", true)]
    [InlineData("We was late.", "Use were with we. For example: We were late.", false)]
    [InlineData("The Sun moves around the Earth.", "A common mistake: The Sun moves around the Earth.", false)]
    public void An_example_of_the_source_is_printed_but_a_mistake_is_not(string statement, string source, bool printed) =>
        Assert.Equal(printed, EvidenceLocator.IsPrinted(statement, 1, [Passage(source)]));

    [Theory]
    [InlineData("A cyclist rides 60 m in 12 s.|What is the speed?|The speed is 60 m ÷ 12 s = 5 m/s.", "The speed is 5 m/s.", true)]
    [InlineData("A cyclist rides 60 m in 12 s.|What is the speed?|The speed is 60 m ÷ 12 s = 5 m/s.", "The speed is 6 m/s.", false)]
    [InlineData("A cyclist rides 60 m in 12 s.|What is the speed?|The speed is 60 m ÷ 12 s = 6 m/s.", "The speed is 6 m/s.", false)]
    [InlineData("A cyclist rides 60 m in 12 s.|What is the speed?|The speed is 60 m ÷ 12 s = 5 m/s.", "The acceleration is 5 m/s.", false)]
    [InlineData("حل المعادلة 5x - 2 = 13.|ما قيمة x؟|نجمع 2 فنحصل على 5x = 15.", "قيمة x هي 3.", true)]
    [InlineData("حل المعادلة 5x - 2 = 13.|ما قيمة x؟|نجمع 2 فنحصل على 5x = 15.", "قيمة x هي 5.", false)]
    public void The_answer_of_an_example_is_proven_by_its_own_steps(string lines, string answer, bool proven) => Assert.Equal(proven, WorkedAnswer.Follows(lines.Split('|'), answer));

    [Fact]
    public void A_word_for_equal_adds_nothing_to_an_answer() => Assert.True(WorkedAnswer.Follows(["حل المعادلة 5x - 2 = 13.", "ما قيمة x؟", "نقسم فنحصل على x = 3."], "قيمة x تساوي 3."));

    [Theory]
    [InlineData("الفعل هو قرأَ والفاعل هو الولدُ.", true)]
    [InlineData("الفعل هو الولدُ والفاعل هو قرأَ.", false)]
    public void Two_facts_about_the_quoted_text_prove_a_joined_answer(string answer, bool proven) => Assert.Equal(proven, WorkedAnswer.IsStated("ما الفعل والفاعل في جملة «قرأَ الولدُ»؟", answer,
        ["في جملة «قرأَ الولدُ» الفعل هو قرأَ. في جملة «قرأَ الولدُ» الفاعل هو الولدُ. في جملة «نامَ الطفلُ» الفاعل هو الطفلُ."]));

    [Theory]
    [InlineData("الفاعل هو الولدَ.", true)]
    [InlineData("الفاعل هو الولدُ.", false)]
    [InlineData("الفاعل هو الولد.", false)]
    public void Another_case_ending_than_in_the_source_is_a_doubt(string statement, bool doubt) => Assert.Equal(doubt, ChangedFact.Find(statement, ["في جملة «قرأَ الولدُ» الفاعل هو الولدُ."]) is not null);

    [Theory]
    [InlineData("put the seeds in the pot", true, true)]
    [InlineData("نضع البذور في pot صغير", true, false)]
    [InlineData("F = m a", true, false)]
    [InlineData("ضع البذور الصغيرة في الوعاء", false, true)]
    [InlineData("Put the seeds in the pot.", false, false)]
    public void A_whole_line_in_the_other_language_is_found(string line, bool arabic, bool other) => Assert.Equal(other, EducationalContentCheck.OtherLanguage(line, arabic));

    [Theory]
    [InlineData("Solve 3x + 2 = 14, what is x?", "4", LearningSkill.Calculate)]
    [InlineData("حل المعادلة 3x + 2 = 14، ما x؟", "x = 4", LearningSkill.Calculate)]
    [InlineData("Is x = 4 right for 3x + 2 = 14?", "Yes", LearningSkill.Calculate)]
    [InlineData("Solve 2x + 1 = 9.", "4", LearningSkill.Remember)]                     // printed with its solution
    [InlineData("What is the coefficient in 4x + 12 = 28?", "4", LearningSkill.Remember)]
    public void Solving_a_new_equation_is_calculating(string prompt, string answer, LearningSkill skill) =>
        Assert.Equal(skill, QuestionSkill.Of(prompt, answer, ["The coefficient is the number in front of x. The solution of 2x + 1 = 9 is 4."]));

    [Theory]
    [InlineData("Balance Na + Cl2 → NaCl.", "2Na + Cl2 → 2NaCl", LearningSkill.Apply)]
    [InlineData("What does the arrow in 2Na + Cl2 → 2NaCl mean?", "gives", LearningSkill.Remember)]
    public void Balancing_an_equation_is_applying(string prompt, string answer, LearningSkill skill) => Assert.Equal(skill, QuestionSkill.Of(prompt, answer, ["The equation 2Na + Cl2 → 2NaCl is balanced. The arrow means gives."]));
}
