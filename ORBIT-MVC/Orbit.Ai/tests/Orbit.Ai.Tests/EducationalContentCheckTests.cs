using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Ai.Retrieval;

namespace Orbit.Ai.Tests;

/// <summary>
/// Regression cases recorded in the hosted-model evaluation of 2026-12-22 (nemotron-3.5-lightning, invented source text): sentences the
/// verifier accepted although they give a unit to the wrong quantity or contain Chinese words, and correct sentences that must stay accepted.
/// </summary>
public class EducationalContentCheckTests
{
    private const string Source =
        "ينص القانون الثاني لنيوتن على أن تسارع الجسم يتناسب طرديًا مع القوة المحصلة المؤثرة فيه، وعكسيًا مع كتلته، ويعبر عنه بالعلاقة F = m a. " +
        "تقاس القوة بوحدة النيوتن (N)، والكتلة بوحدة الكيلوغرام (kg)، والتسارع بوحدة المتر لكل ثانية تربيع (m/s²). " +
        "مثال: عربة كتلتها 2 kg تؤثر فيها قوة محصلة مقدارها 6 N، فيكون تسارعها 3 m/s². " +
        "عندما تبقى القوة المحصلة ثابتة يقل التسارع كلما زادت الكتلة.";

    [Theory]
    // Recorded word for word.
    [InlineData("- استعراض الوحدات: النيوتن (N) للكتلة، والمتر/ثانية² للتسارع [S1].")]
    [InlineData("- مثال من المصدر: عربة كتلتها 2 kg تؤثر فيها قوة 6 N، فتكون سرعتها 3 m/s² [S1].")]
    [InlineData("إذا كان لدينا جسم كتلته 50 kg ونريد أن نسرع سرعته بمقدار 2 m/s²، فإن القوة المطلوبة تساوي 50 × 2 = 100 N.")]
    // The same mistakes in other forms.
    [InlineData("النيوتن هو وحدة قياس الكتلة.")]
    [InlineData("تقاس الكتلة بوحدة النيوتن.")]
    [InlineData("وحدة قياس القوة هي الكيلوغرام.")]
    [InlineData("يكون تسارعها 3 m/s.")]
    [InlineData("The newton is the unit of mass.")]
    [InlineData("Mass is measured in newtons (N) [S1].")]
    [InlineData("The cart moves with an acceleration of 3 m/s [S1].")]
    [InlineData("Its speed is 3 m/s² [S1].")]
    [InlineData("A force of 6 kg acts on the cart.")]
    public void A_unit_of_the_wrong_quantity_is_refused(string sentence) =>
        Assert.StartsWith("wrong unit", EducationalContentCheck.Problem(sentence));

    [Theory]
    [InlineData("-回顾 (مراجعة) القانون الأول لنيوتن (القصور الذاتي) [S1].")]
    [InlineData("سُلّمت في الشعبة أ 63 واجباً، في حين سُلّمت في الشعبة ب 28 واجباً، مما يدل على差异 في حجم التسليم.")]
    [InlineData("القوة تساوي масса في التسارع.")]
    public void Letters_of_another_script_are_refused(string sentence) =>
        Assert.Equal(EducationalContentCheck.ForeignScript, EducationalContentCheck.Problem(sentence));

    [Theory]
    [InlineData(Source)]
    [InlineData("Force is measured in newtons (N), mass in kilograms (kg) and acceleration in metres per second squared (m/s²).")]
    [InlineData("Example: a cart with a mass of 2 kg has a net force of 6 N acting on it, so its acceleration is 3 m/s².")]
    [InlineData("وتقاس القوة بالنيوتن والكتلة بالكيلوغرام والتسارع بالمتر لكل ثانية تربيع [S1].")]
    [InlineData("النيوتن هو القوة التي تكسب جسمًا كتلته 1 kg تسارعًا مقداره 1 m/s².")]
    [InlineData("يربط قانون نيوتن الثاني بين القوة والكتلة والتسارع.")]
    [InlineData("تزداد سرعته 3 m/s كل ثانية.")]
    [InlineData("معدل تغير السرعة 3 m/s².")]
    [InlineData("التسارع = 6 N ÷ 2 kg = 3 m/s²")]
    [InlineData("تسارع قدره 3 m/s².")]
    [InlineData("The newton is not a unit of mass.")]
    [InlineData("هل النيوتن وحدة للكتلة؟")]
    [InlineData("In F = m a, m is the symbol for mass and a for acceleration.")]
    [InlineData("The length of the lesson is 45 min.")]
    [InlineData("The change ΔE is given by the symbols α, β and μ.")]
    public void Correct_sentences_stay_accepted(string text) => Assert.Null(EducationalContentCheck.FirstProblem(text));

    [Fact] public async Task The_recorded_lightning_lines_never_stay_in_the_lesson()
    {
        const string lesson = "1. الأهداف\n- ينص القانون الثاني لنيوتن على أن تسارع الجسم يتناسب طرديًا مع القوة المحصلة المؤثرة فيه [S1].\n" +
                              "2. المقدمة\n- استعراض الوحدات: النيوتن (N) للكتلة، والمتر/ثانية² للتسارع [S1].";
        // A line that no correction could save is left out and reported; the verified line stays.
        var shorter = await Ask(lesson, "1. النيوتن (N) للكتلة [S1].");
        Assert.DoesNotContain("للكتلة", shorter.Text);
        Assert.Contains("القانون الثاني", shorter.Text);
        Assert.Contains(shorter.Findings, x => x.Rule == ContentFinding.LeftOut && x.Text.Contains("للكتلة"));
        var corrected = await Ask(lesson, "1. تقاس القوة بوحدة النيوتن (N)، والكتلة بوحدة الكيلوغرام (kg) [S1].");
        Assert.Equal(AnswerStatus.Grounded, corrected.Status);
        Assert.DoesNotContain("للكتلة", corrected.Text);
    }

    [Fact] public void English_section_names_of_an_arabic_lesson_become_arabic_and_nothing_else_changes()
    {
        var text = "1. Objectives: ينص القانون على العلاقة F = m a [S1].\n\n2. Introduction and prior knowledge:\nنص\n6. Formative assessment\nسؤال\n1. Objectives of the course";
        Assert.Equal("1. الأهداف: ينص القانون على العلاقة F = m a [S1].\n\n2. التمهيد والتعلم القبلي:\nنص\n6. التقويم\nسؤال\n1. Objectives of the course",
            EducationalContentCheck.WithArabicHeadings(text));
    }

    [Fact] public async Task A_tutor_step_that_may_not_be_sent_is_refused_with_its_reason_and_never_answered_by_the_local_model()
    {
        var (_, retriever, _) = await T.SeedAsync(text: Source);
        var hosted = new FakeChat { IsLocal = false, Reply = _ => "hosted" };
        var local = new FakeChat { Reply = _ => PromptBuilder.NoAnswerToken };
        async Task<(int Calls, string? Problem)> Ask(Action<AiOptions> configure, bool agreed = true, string text = "القانون الثاني لنيوتن", AiPrincipal? who = null)
        {
            var before = hosted.Requests.Count;
            var options = T.Opts(configure);
            var routed = new Orbit.Ai.Providers.RoutingChatProvider(local, new Dictionary<string, IChatModelProvider> { ["Tutor"] = hosted });
            var answer = await new RagService(retriever, routed, options, NullLogger<RagService>.Instance, null, new RagService(retriever, local, options, NullLogger<RagService>.Instance))
                .AskAsync(new AiRequest(who ?? T.Student, EducationalTask.Tutor, text, "Physics", "9", "ar", HostedSessionApproved: agreed));
            return (hosted.Requests.Count - before, answer.Problem);
        }
        void Role(AiOptions o) => o.Providers.HostedAccess["Student"] = ["Tutor"];
        void Both(AiOptions o) { Role(o); o.Providers.HostedApprovedSourceIds.Add("phys"); }
        Assert.Equal((0, AnswerProblem.ExternalNotAllowed), await Ask(o => o.Providers.HostedApprovedSourceIds.Add("phys")));
        Assert.Equal((0, AnswerProblem.TextbookNotApproved), await Ask(Role));
        Assert.Equal((0, AnswerProblem.ConsentNeeded), await Ask(Both, agreed: false));
        Assert.Equal((0, AnswerProblem.PersonalDetails), await Ask(Both, text: "القانون الثاني لنيوتن، رقمي ٠٧٩١٢٣٤٥٦٧"));
        Assert.Equal((0, AnswerProblem.ExternalNotAllowed), await Ask(Both, who: T.Teacher));
        // Any student account, without a list of names.
        Assert.True((await Ask(Both)).Calls > 0);
        Assert.True((await Ask(Both, who: T.Student with { UserId = "another-student" })).Calls > 0);
        Assert.Empty(local.Requests);
    }

    [Theory]
    [InlineData("راسلني على someone@example.test", true)]
    [InlineData("رقمي 0791234567", true)]
    [InlineData("Call +962 79 123 4567", true)]
    [InlineData("الرقم الوطني: 9901234567", true)]
    [InlineData("My name is Sam", true)]
    [InlineData("أنا اسمي سامي", true)]
    [InlineData("الجهد اسمي ومقداره 220 V", false)]
    [InlineData("سرعة الضوء 300000000 m/s", false)]
    [InlineData("The charge is 0.000123456789 C and 2000000000 electrons moved.", false)]
    [InlineData("10 + 20 + 30 = 60 N", false)]
    public void Personal_details_are_found_and_the_numbers_of_a_lesson_are_not(string text, bool found) => Assert.Equal(found, PersonalDetails.Found(text));

    [Theory]
    [InlineData("القوتان متساويتان في المقدار regardless of الكتلة.", "regardless")]
    [InlineData("تقاس القوة بوحدة Newton.", "Newton")]
    [InlineData("EXAMPLE: تدفع قوة 12 N صندوقًا كتلته 4 kg فيكون تسارعه 3 m/s² [S1].", null)]
    [InlineData("يعبر عن القانون بالعلاقة F = ma، حيث F القوة و m الكتلة.", null)]
    [InlineData("يتكون الماء من جزيئات H2O.", null)]
    [InlineData("The two forces are equal in size.", null)]
    public void EnglishWordsInArabicAreFound(string text, string? word) => Assert.Equal(word, EducationalContentCheck.EnglishWord(text));

    private static async Task<AiAnswer> Ask(string lesson, string correction)
    {
        var (_, retriever, _) = await T.SeedAsync(text: Source);
        var chat = new FakeChat { Reply = r => r.Messages[^1].Content.Contains("لم تجتز الأسطر") ? correction : lesson };
        return await new RagService(retriever, chat, T.Opts(), NullLogger<RagService>.Instance).AskAsync(new AiRequest(T.Teacher,
            EducationalTask.TeacherLessonPlan, "CREATE lesson", "Physics", "9", "ar", RetrievalQuery: "القانون الثاني لنيوتن القوة الكتلة التسارع"));
    }
}
