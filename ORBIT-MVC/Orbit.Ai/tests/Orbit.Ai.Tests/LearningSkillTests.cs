using Orbit.Ai.Lessons;
using Xunit;

namespace Orbit.Ai.Tests;

/// <summary>What an objective asks for and what a question really makes the student do. The two are compared by ORBIT; no label of a model is read.</summary>
public class LearningSkillTests
{
    [Theory]
    // Physics, chemistry, mathematics
    [InlineData("يستخدم الطالب قانون هوك F = k x لحساب القوة أو ثابت النابض أو الاستطالة.", LearningSkill.Calculate)]
    [InlineData("يحسب الطالب الكثافة باستخدام العلاقة ρ = m / V.", LearningSkill.Calculate)]
    [InlineData("يعرف الطالب الكسر ويحسب مجموع كسرين.", LearningSkill.Calculate)]
    [InlineData("يحل الطالب معادلة خطية بمتغير واحد.", LearningSkill.Calculate)]
    [InlineData("Students will be able to calculate the area of a rectangle.", LearningSkill.Calculate)]
    [InlineData("Name the unit of force.", LearningSkill.Remember)]
    // Biology, earth science
    [InlineData("أن يذكر الطالب وظيفة الجدار الخلوي.", LearningSkill.Remember)]
    [InlineData("أن يقارن الطالب بين الخلية النباتية والخلية الحيوانية.", LearningSkill.Analyze)]
    [InlineData("Explain how plants make food.", LearningSkill.Understand)]
    [InlineData("Classify rocks by comparing their texture.", LearningSkill.Analyze)]
    [InlineData("Explain what is meant by erosion.", LearningSkill.Remember)]
    [InlineData("Explain that force is measured in newtons.", LearningSkill.Remember)]
    [InlineData("يوضح الطالب أن الهواء خليط من الغازات.", LearningSkill.Remember)]
    // Languages, history
    [InlineData("يعرب الطالب الجملة الاسمية.", LearningSkill.Apply)]
    [InlineData("Convert active sentences to the passive voice.", LearningSkill.Apply)]
    [InlineData("يقيّم الطالب أثر الثورة الصناعية في المدن.", LearningSkill.Evaluate)]
    [InlineData("Compare the causes of the two wars.", LearningSkill.Analyze)]
    // Work that a question with a fixed answer cannot show
    [InlineData("يصمم الطالب تجربة لقياس السرعة.", LearningSkill.Create)]
    [InlineData("يقيس الطالب طول الطاولة بالمسطرة.", LearningSkill.Perform)]
    [InlineData("Design a poster about recycling.", LearningSkill.Create)]
    // A verb that says nothing measurable
    [InlineData("Understand density.", LearningSkill.Unknown)]
    [InlineData("", LearningSkill.Unknown)]
    public void The_verb_of_an_objective_says_the_skill(string objective, LearningSkill skill) => Assert.Equal(skill, SkillRequirement.Of(objective).Skill);

    [Theory]
    [InlineData("ما العلاقة التي يعبر بها عن قانون هوك؟", "F = k x", LearningSkill.Remember)]
    [InlineData("ما العلاقة المستخدمة لحساب الكثافة؟", "ρ = m / V", LearningSkill.Remember)]
    [InlineData("ما الاستطالة؟", "الزيادة في طول النابض عن طوله الأصلي", LearningSkill.Remember)]
    [InlineData("What is the unit of force?", "newton", LearningSkill.Remember)]
    [InlineData("What is the atomic number of carbon-12?", "6", LearningSkill.Remember)]
    [InlineData("في أي عام استقل الأردن؟", "1946", LearningSkill.Remember)]
    [InlineData("In 1969, how many people walked on the Moon?", "2", LearningSkill.Remember)]
    [InlineData("What does force equal?", "mass times acceleration", LearningSkill.Remember)]
    [InlineData("What does the cell wall do?", "it supports the cell", LearningSkill.Understand)]
    [InlineData("When did the canal open?", "in the spring of 1869", LearningSkill.Remember)]
    [InlineData("ما ثابت النابض إذا استطال 0.05 m بتأثير قوة مقدارها 10 N؟", "200 N/m", LearningSkill.Calculate)]
    [InlineData("A rectangle is 4 m long and 3 m wide. What is its area?", "12 m²", LearningSkill.Calculate)]
    [InlineData("إذا كان x + 3 = 8، فما قيمة x؟", "5", LearningSkill.Calculate)]
    [InlineData("لماذا يطفو الخشب على الماء؟", "لأن كثافته أقل من كثافة الماء", LearningSkill.Understand)]
    [InlineData("Why do plants need light?", "to make food", LearningSkill.Understand)]
    [InlineData("ما العلاقة بين القوة والاستطالة؟", "تناسب طردي", LearningSkill.Analyze)]
    [InlineData("What is the difference between weather and climate?", "the time scale", LearningSkill.Analyze)]
    [InlineData("Which is the strongest evidence that the letter is genuine?", "its paper dates from the period", LearningSkill.Evaluate)]
    public void The_question_itself_says_what_it_shows(string prompt, string answer, LearningSkill shown) => Assert.Equal(shown, QuestionSkill.Of(prompt, answer, []));

    [Fact] public void A_calculation_that_the_source_already_prints_is_only_recalled()
    {
        const string source = "أثرت قوة مقدارها 6 N في نابض فاستطال 0.03 m. ثابت النابض يساوي 6 N ÷ 0.03 m = 200 N/m.";
        Assert.Equal(LearningSkill.Remember, QuestionSkill.Of("ما ثابت النابض إذا استطال 0.03 m بتأثير قوة مقدارها 6 N؟", "200 N/m", [source]));
        // The same relation with other values has to be calculated.
        Assert.Equal(LearningSkill.Calculate, QuestionSkill.Of("ما ثابت النابض إذا استطال 0.02 m بتأثير قوة مقدارها 8 N؟", "400 N/m", [source]));
    }

    [Fact] public void A_situation_that_the_source_does_not_have_is_an_application()
    {
        const string source = "Erosion is the wearing away of rock and soil by water or wind.";
        Assert.Equal(LearningSkill.Apply, QuestionSkill.Of("A farmer in a dry valley sees that rain has carried away the soil below a bare hill. Which process is this?", "erosion", [source]));
        Assert.Equal(LearningSkill.Remember, QuestionSkill.Of("What wears away rock and soil?", "water or wind", [source]));
    }

    [Theory]
    [InlineData(LearningSkill.Calculate, new[] { LearningSkill.Calculate })]
    [InlineData(LearningSkill.Apply, new[] { LearningSkill.Apply, LearningSkill.Calculate, LearningSkill.Analyze, LearningSkill.Evaluate })]
    [InlineData(LearningSkill.Analyze, new[] { LearningSkill.Analyze, LearningSkill.Evaluate })]
    [InlineData(LearningSkill.Evaluate, new[] { LearningSkill.Evaluate })]
    [InlineData(LearningSkill.Create, new LearningSkill[0])]
    [InlineData(LearningSkill.Perform, new LearningSkill[0])]
    public void Recall_never_covers_a_higher_objective(LearningSkill needed, LearningSkill[] enough)
    {
        LearningSkill[] questions = [LearningSkill.Remember, LearningSkill.Understand, LearningSkill.Apply, LearningSkill.Calculate, LearningSkill.Analyze, LearningSkill.Evaluate];
        Assert.Equal(enough, questions.Where(new SkillRequirement(needed).MetBy));
    }

    [Fact] public void Any_question_covers_an_objective_that_only_asks_to_know_or_has_no_clear_verb()
    {
        Assert.All(new[] { LearningSkill.Remember, LearningSkill.Unknown }, x => Assert.True(new SkillRequirement(x).MetBy(LearningSkill.Remember)));
    }
}
