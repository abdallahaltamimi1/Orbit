using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;

namespace Orbit.Ai.Tests;

/// <summary>Release blocker RB-1: "not", "always", "only" and "unless" must stand in the source sentence about the same thing. Several subjects, Arabic and English, no model.</summary>
public class SourcePolarityTests
{
    private const string Biology = "النباتات كائنات حية ذاتية التغذية. الخلية النباتية لها جدار خلوي يدعمها ويحميها. الخلية الحيوانية ليس لها جدار خلوي يدعمها. تصنع النباتات غذاءها في البلاستيدات الخضراء بوجود الضوء. لا تصنع الفطريات غذاءها بنفسها.";
    private const string Physics = "يبقى الجسم الساكن ساكنًا إذا لم تؤثر فيه قوة محصلة. يتسارع الجسم عندما تؤثر فيه قوة محصلة. القوة المحصلة تساوي حاصل ضرب الكتلة في التسارع. قوتا الفعل ورد الفعل لا تلغي إحداهما الأخرى لأنهما تؤثران في جسمين مختلفين.";
    private const string History = "The city was the capital of the kingdom for two centuries. The northern port was never the capital of the kingdom. Traders reached the city by the river, unless the river was frozen. The council elected a governor every year.";
    private const string Chemistry = "Noble gases do not react easily with other elements. Metals conduct electricity well. Plastic doesn't conduct electricity. Water boils at a lower temperature on a high mountain. Only the electrons take part in the reaction.";
    private const string Mistakes = "الجسم المتحرك يبقى متحركًا بسرعة ثابتة ما لم تؤثر فيه قوة محصلة. خطأ شائع: الظن أن الجسم المتحرك يحتاج دائمًا إلى قوة محصلة كي يستمر. يقل الخطأ العشوائي عند تكرار القياس. Common mistake: believing that power means work. خطأ شائع: ضرب القوة في الكتلة لحساب التسارع.";
    private const string Grammar = "الفعل الماضي مبني دائمًا. الفعل المضارع معرب إلا إذا اتصلت به نون النسوة. الفاعل مرفوع. الحال منصوبة ولا تكون معرفة.";

    [Theory]
    // Added.
    [InlineData(Biology, "الخلية النباتية ليس لها جدار خلوي يدعمها ويحميها.")]
    [InlineData(Biology, "النباتات لا تصنع غذاءها بنفسها.")]
    [InlineData(Biology, "تتميز الخلية النباتية بوجود النواة، وليس لها جدار خلوي يحميها.")]
    [InlineData(Physics, "لا يتسارع الجسم عندما تؤثر فيه قوة محصلة.")]
    [InlineData(Physics, "القوة المحصلة لا تساوي حاصل ضرب الكتلة في التسارع.")]
    [InlineData(History, "The city was never the capital of the kingdom.")]
    [InlineData(History, "The council didn't elect a governor every year.")]
    [InlineData(Chemistry, "Metals do not conduct electricity.")]
    [InlineData(Chemistry, "Metals can’t conduct electricity well.")]
    [InlineData(Chemistry, "Water always boils at a lower temperature on a high mountain.")]
    [InlineData(Chemistry, "Only metals conduct electricity well.")]
    [InlineData(History, "The council elected a governor every year, unless the river was frozen.")]
    [InlineData(Grammar, "الفاعل مرفوع دائمًا في الجملة.")]
    // Left out.
    [InlineData(Biology, "الخلية الحيوانية لها جدار خلوي يدعمها.")]
    [InlineData(Biology, "تصنع الفطريات غذاءها بنفسها.")]
    [InlineData(Physics, "قوتا الفعل ورد الفعل تلغي إحداهما الأخرى.")]
    [InlineData(History, "The northern port was the capital of the kingdom.")]
    [InlineData(Chemistry, "Noble gases react easily with other elements.")]
    [InlineData(Chemistry, "Plastic conducts electricity.")]
    [InlineData(Grammar, "الفعل المضارع معرب إذا اتصلت به نون النسوة.")]
    // The source names it as a mistake.
    [InlineData(Mistakes, "يحتاج الجسم المتحرك إلى قوة محصلة كي يستمر.")]
    [InlineData(Mistakes, "Power means work.")]
    [InlineData(Mistakes, "ضرب القوة في الكتلة لحساب التسارع.")]
    [InlineData(Mistakes, "لا يقل الخطأ العشوائي عند تكرار القياس.")]
    [InlineData(Chemistry, "It is wrong that metals conduct electricity.")]
    // The same "not" in another place, and two statements with their "not" exchanged.
    [InlineData(Physics, "لا يبقى الجسم الساكن ساكنًا إذا أثرت فيه قوة محصلة.")]
    [InlineData(Biology, "الخلية النباتية ليس لها جدار خلوي، بينما الخلية الحيوانية لها جدار خلوي.")]
    public void A_changed_statement_is_refused(string source, string statement) => Assert.NotNull(SourcePolarity.Conflict(statement, [source], cited: true));

    [Theory]
    [InlineData(Biology, "الخلية النباتية لها جدار خلوي يدعمها ويحميها.")]
    [InlineData(Biology, "الخلية الحيوانية ليس لها جدار خلوي.")]
    [InlineData(Biology, "الخلية النباتية لها جدار خلوي، بينما الخلية الحيوانية ليس لها جدار خلوي.")]
    [InlineData(Biology, "الفطريات لا تصنع غذاءها بنفسها.")]
    [InlineData(Biology, "تصنع النباتات غذاءها بوجود الضوء.")]
    [InlineData(Physics, "إذا لم تؤثر قوة محصلة، يبقى الجسم الساكن ساكنًا.")]
    [InlineData(Physics, "يتسارع الجسم عندما تؤثر فيه قوة محصلة.")]
    [InlineData(Physics, "لا، قوتا الفعل ورد الفعل لا تلغي إحداهما الأخرى.")]
    [InlineData(History, "The northern port was never the capital of the kingdom.")]
    [InlineData(History, "Traders reached the city by the river unless the river was frozen.")]
    [InlineData(History, "The council elected a governor every year.")]
    [InlineData(Chemistry, "Noble gases don't react easily with other elements.")]
    [InlineData(Chemistry, "Metals conduct electricity, but plastic does not conduct electricity.")]
    [InlineData(Chemistry, "Only the electrons take part in the reaction.")]
    [InlineData(Grammar, "الفعل الماضي مبني دائمًا.")]
    // Without "always" or "only" the statement says less than the source and is still true.
    [InlineData(Grammar, "الفعل الماضي مبني في الجملة.")]
    [InlineData(Chemistry, "The electrons take part in the reaction.")]
    [InlineData(Grammar, "الحال لا تكون معرفة.")]
    [InlineData(Mistakes, "الجسم المتحرك لا يحتاج إلى قوة محصلة كي يستمر.")]
    [InlineData(Mistakes, "من الخطأ أن الجسم المتحرك يحتاج إلى قوة محصلة كي يستمر.")]
    [InlineData(Mistakes, "ليس صحيحًا أن الجسم المتحرك يحتاج إلى قوة محصلة كي يستمر.")]
    [InlineData(Mistakes, "Power does not mean work.")]
    [InlineData(Mistakes, "Some students think that power means work.")]
    [InlineData(Mistakes, "يعتقد بعض الطلبة أن الجسم المتحرك يحتاج إلى قوة محصلة كي يستمر.")]
    [InlineData(Mistakes, "يقل الخطأ العشوائي عند تكرار القياس.")]
    [InlineData(Chemistry, "It is wrong that plastic conducts electricity.")]
    [InlineData(Biology, "هل للخلية النباتية جدار خلوي أم ليس لها جدار؟")]
    public void A_true_statement_is_accepted(string source, string statement) => Assert.Null(SourcePolarity.Conflict(statement, [source], cited: true));

    [Theory]
    [InlineData(Biology)]
    [InlineData(Physics)]
    [InlineData(History)]
    [InlineData(Chemistry)]
    [InlineData(Grammar)]
    [InlineData(Mistakes)]
    [InlineData("كل رقم غير الصفر رقم معنوي. الصفر بين رقمين معنويين رقم معنوي.")]
    public void Every_sentence_of_a_source_agrees_with_its_source(string source) =>
        Assert.All(LessonClaimSupport.Sentences(source), x => Assert.Null(SourcePolarity.Conflict(x, [source], cited: true)));

    [Fact] public void A_not_that_no_source_says_is_refused_only_in_a_cited_statement()
    {
        const string line = "السيارة الواقفة أمام البيت لم تتحرك طوال الليل.";
        Assert.Equal("negation", SourcePolarity.Conflict(line, [Physics], cited: true));
        Assert.Null(SourcePolarity.Conflict(line, [Physics], cited: false));
    }

    private const string Right = "الخلية النباتية لها جدار خلوي يدعمها ويحميها", Wrong = "الخلية النباتية ليس لها جدار خلوي يدعمها ويحميها";

    /// <summary>The whole engine with a scripted model. The wrong sentence stands between correct ones, with and without a source marker.</summary>
    [Theory]
    [InlineData(EducationalTask.Tutor, "[S1]")]
    [InlineData(EducationalTask.Tutor, "")]
    [InlineData(EducationalTask.Explain, "[S1]")]
    [InlineData(EducationalTask.Explain, "")]
    [InlineData(EducationalTask.Summarize, "[S1]")]
    [InlineData(EducationalTask.Hint, "[S1]")]
    [InlineData(EducationalTask.AnswerQuestion, "[S1]")]
    public async Task A_false_negation_between_true_sentences_never_reaches_a_student(EducationalTask task, string marker)
    {
        var text = $"{Right} [S1]. {Wrong} {marker}. الفطريات لا تصنع غذاءها بنفسها [S1].";
        var answer = await AskAsync(task, text);
        Assert.DoesNotContain("ليس لها جدار", answer.Text);
        if (task is EducationalTask.Explain or EducationalTask.Summarize or EducationalTask.Hint)
        {
            Assert.Equal(AnswerStatus.Grounded, answer.Status);
            Assert.Contains(Right, answer.Text);
        }
    }

    [Theory]
    [InlineData(EducationalTask.Tutor)]
    [InlineData(EducationalTask.Explain)]
    [InlineData(EducationalTask.AnswerQuestion)]
    public async Task A_true_negation_still_reaches_the_student(EducationalTask task)
    {
        var answer = await AskAsync(task, $"{Right} [S1]. الخلية الحيوانية ليس لها جدار خلوي يدعمها [S1].");
        Assert.Equal(AnswerStatus.Grounded, answer.Status);
        Assert.Contains("الحيوانية ليس لها جدار", answer.Text);
    }

    private static async Task<AiAnswer> AskAsync(EducationalTask task, string text)
    {
        var (_, retriever, _) = await T.SeedAsync(text: Biology);
        var chat = new FakeChat { Reply = _ => task == EducationalTask.Tutor ? "EXPLANATION: " + text : text };
        return await new RagService(retriever, chat, T.Opts(), NullLogger<RagService>.Instance).AskAsync(new AiRequest(T.Student, task, "هل للخلية النباتية جدار خلوي؟", "Physics", "9", "ar"));
    }
}
