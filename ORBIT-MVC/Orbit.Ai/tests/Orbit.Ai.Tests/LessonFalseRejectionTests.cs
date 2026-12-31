using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;

namespace Orbit.Ai.Tests;

/// <summary>
/// Correct lesson lines that were refused in the hosted lesson of 2026-12-23, by cause, and for each cause the wrong lines that must stay refused.
/// The recorded lines come from tests/fixtures; the others are written for other subjects.
/// </summary>
public class LessonFalseRejectionTests
{
    private static readonly JsonNode Recorded = JsonNode.Parse(new StreamReader(typeof(LessonFalseRejectionTests).Assembly.GetManifestResourceStream("hosted-lesson-20261223")!).ReadToEnd())!;
    private static string Spring => Recorded["source"]!.ToString();

    private static async Task<bool> Supported(string statement, string source, bool lesson = true)
    {
        var support = new SourceSupport(null, null) { WholeSentences = lesson };
        return support.Supported((await support.ScoreAsync([(statement, [SourceSupport.Passage.FromText(source)])], default))[0], sameLanguage: true);
    }

    // ---- Cause 1: the "not" of the next sentence ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("حد المرونة: أكبر قوة يعود النابض بعد زوالها إلى طوله الأصلي.")]
    [InlineData("حد المرونة أكبر قوة يعود النابض بعد زوالها إلى طوله الأصلي.")]
    [InlineData("قانون هوك ينص على أن استطالة النابض تتناسب طرديًا مع القوة المؤثرة فيه ما لم يتجاوز حد المرونة.")]
    public async Task A_recorded_line_that_one_source_sentence_says_is_supported(string line)
    {
        Assert.True(await Supported(line, Spring));
        // The answers for students are compared as before.
        Assert.False(await Supported(line, Spring, lesson: false));
    }

    private const string Biology = "النباتات كائنات حية ذاتية التغذية. الخلية النباتية لها جدار خلوي يدعمها ويحميها. الخلية الحيوانية ليس لها جدار خلوي يدعمها. تصنع النباتات غذاءها في البلاستيدات الخضراء بوجود الضوء. لا تصنع الفطريات غذاءها بنفسها.";
    private const string History = "The city was the capital of the kingdom for two centuries. The northern port was never the capital of the kingdom. Traders reached the city by the river, unless the river was frozen. The council elected a governor every year.";

    [Theory]
    [InlineData(Biology, "الخلية النباتية لها جدار خلوي يدعمها ويحميها.")]
    [InlineData(Biology, "النباتات تصنع غذاءها في البلاستيدات الخضراء بوجود الضوء.")]
    [InlineData(History, "The city was the capital of the kingdom for two centuries.")]
    public async Task A_true_line_of_another_subject_is_supported(string source, string line) => Assert.True(await Supported(line, source));

    [Theory]
    [InlineData(Biology, "الخلية الحيوانية لها جدار خلوي يدعمها.")]
    [InlineData(Biology, "الخلية النباتية ليس لها جدار خلوي يدعمها ويحميها.")]
    [InlineData(History, "The northern port was the capital of the kingdom.")]
    [InlineData(History, "Traders reached the city by the river.")]
    [InlineData(History, "Traders always reached the city by the river, unless the river was frozen.")]
    public async Task A_dropped_or_added_negation_or_condition_stays_refused(string source, string line) => Assert.False(await Supported(line, source));

    // Found while these tests were written: the windows accept an added word when a sentence nearby has one of its own. Closed for lessons only.
    [Fact] public async Task An_added_word_next_to_another_negation_was_accepted_and_is_now_refused_in_lessons()
    {
        const string wrong = "الخلية النباتية ليس لها جدار خلوي يدعمها ويحميها.";
        Assert.True(await Supported(wrong, Biology, lesson: false));
        Assert.False(await Supported(wrong, Biology));
    }

    // Release blocker RB-1 (docs/AI-RELEASE-BLOCKERS.md): the same gap in everything a student reads. More cases in SourcePolarityTests.
    [Theory]
    [InlineData(EducationalTask.Tutor)]
    [InlineData(EducationalTask.Explain)]
    public async Task A_student_never_receives_a_sentence_with_an_added_negation(EducationalTask task)
    {
        const string wrong = "الخلية النباتية ليس لها جدار خلوي يدعمها ويحميها.";
        var (_, retriever, _) = await T.SeedAsync(text: Biology);
        var chat = new FakeChat { Reply = request => task == EducationalTask.Tutor ? "EXPLANATION: " + wrong + " [S1]" : wrong + " [S1]" };
        var answer = await new RagService(retriever, chat, T.Opts(), NullLogger<RagService>.Instance).AskAsync(new AiRequest(T.Student, task, "هل للخلية النباتية جدار خلوي؟", "Physics", "9", "ar"));
        Assert.DoesNotContain("ليس لها جدار خلوي يدعمها ويحميها", answer.Text);
    }

    [Fact] public async Task The_recorded_law_without_its_condition_stays_refused() =>
        Assert.False(await Supported("ينص قانون هوك على أن استطالة النابض تتناسب طرديًا مع القوة المؤثرة فيه.", Spring));

    // ---- Cause 2: doubts of the AI review that the source answers ------------------------------------------------------------------------------

    [Theory]
    [InlineData("ثابت النابض يساوي 200 N/m.")]
    [InlineData("المرونة قدرة الجسم على العودة إلى شكله وطوله الأصليين بعد زوال القوة.")]
    [InlineData("قانون هوك ينص على أن استطالة النابض تتناسب طرديًا مع القوة المؤثرة فيه ما لم يتجاوز حد المرونة.")]
    public void A_recorded_doubt_about_a_printed_line_is_not_followed(string line)
    {
        Assert.Contains(line, Recorded["reviewedLines"]!.AsArray().Select(x => x!.ToString()));
        Assert.True(ContentFinding.SaidBySource(line, [Spring]));
    }

    [Theory]
    // The recorded doubt that was right: the source does not say it.
    [InlineData("القوة تؤثر في الأجسام وتغير شكلها أو حالتها الحركية.")]
    // Another result, and a value of the calculation as its result.
    [InlineData("ثابت النابض يساوي 300 N/m.")]
    [InlineData("ثابت النابض يساوي 0.03 m.")]
    public void A_doubt_about_something_the_source_does_not_say_stands(string line) => Assert.False(ContentFinding.SaidBySource(line, [Spring]));

    [Theory]
    [InlineData("The speed of the train is 25 m/s.", true)]
    [InlineData("The speed of the train is 100 m.", false)]
    [InlineData("The train of the speed is 25 m/s.", false)]
    public void Only_the_last_value_of_a_printed_calculation_is_its_result(string line, bool said) =>
        Assert.Equal(said, ContentFinding.SaidBySource(line, ["The speed of the train is 100 m / 4 s = 25 m/s."]));

    // ---- Cause 3: an aim is not a statement ------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Name the unit of force.", true)]
    [InlineData("State the capital of the kingdom.", true)]
    [InlineData("Explain that density is measured in newtons.", false)]
    [InlineData("State that the unit of force is the joule.", false)]
    [InlineData("Identify the joule as the unit of force.", false)]
    [InlineData("Recall the relation F = m v.", false)]
    public void Only_an_aim_that_says_nothing_needs_no_source(string objective, bool aim) => Assert.Equal(aim, LessonClaimSupport.OnlyNamesAnAim(objective));

    // ---- A quantity whose symbol is the letter x ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("أثرت قوة مقدارها 8 N في نابض فاستطال 0.02 m. ما ثابت النابض؟", "k = F / x = 8 N / 0.02 m = 400 N/m [S1]", "نستخدم العلاقة k = F / x لحساب ثابت النابض.", true)]
    [InlineData("ثابت نابض 200 N/m واستطالته 0.05 m. ما القوة؟", "F = k x = 200 N/m × 0.05 m = 10 N", "يعبر عن قانون هوك بالعلاقة F = k x، حيث F القوة.", true)]
    [InlineData("A force of 4 N acts on an area of 2 m². What is the pressure?", "p = F / x = 4 N / 2 m² = 2 Pa", "The pressure is p = F / x, where x is the area.", true)]
    [InlineData("A trolley of 2 kg accelerates at 3 m/s². What is the force?", "F = m x a = 2 kg x 3 m/s² = 6 N", "F = m a", true)]
    // Wrong arithmetic, a wrong form of the relation, a value the question does not give, a wrong unit.
    [InlineData("أثرت قوة مقدارها 8 N في نابض فاستطال 0.02 m. ما ثابت النابض؟", "k = F / x = 8 N / 0.02 m = 40 N/m", "نستخدم العلاقة k = F / x لحساب ثابت النابض.", false)]
    [InlineData("أثرت قوة مقدارها 8 N في نابض فاستطال 0.02 m. ما ثابت النابض؟", "k = x / F = 0.02 m / 8 N = 0.0025 m/N", "نستخدم العلاقة k = F / x لحساب ثابت النابض.", false)]
    [InlineData("أثرت قوة مقدارها 8 N في نابض فاستطال 0.02 m. ما ثابت النابض؟", "k = F / x = 6 N / 0.02 m = 300 N/m", "نستخدم العلاقة k = F / x لحساب ثابت النابض.", false)]
    [InlineData("أثرت قوة مقدارها 8 N في نابض فاستطال 0.02 m. ما ثابت النابض؟", "k = F / x = 8 N / 0.02 m = 400 N", "نستخدم العلاقة k = F / x لحساب ثابت النابض.", false)]
    public void A_symbol_x_is_not_a_multiplication_sign(string question, string solution, string source, bool proven) =>
        Assert.Equal(proven, DerivedCalculation.Verify(question, solution, [source]) is not null);
}
