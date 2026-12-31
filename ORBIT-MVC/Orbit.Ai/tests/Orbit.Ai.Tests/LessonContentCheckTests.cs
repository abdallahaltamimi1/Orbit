using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;

namespace Orbit.Ai.Tests;

/// <summary>The two recorded wrong statements, English words in Arabic lessons, and where a teacher's lesson may be generated.</summary>
public class LessonContentCheckTests
{
    [Theory]
    [InlineData("الشغل هو القوة التي تحرك جسمًا مسافة في اتجاهها، ويقاس بالجول [S1].", LessonContentCheck.WorkIsForce)]
    [InlineData("Work is the force that moves an object [S1].", LessonContentCheck.WorkIsForce)]
    [InlineData("لا تحدد الكتلة مقدار القوة، بل تحدد مدى تسارع كل جسم.", LessonContentCheck.MassWithoutCondition)]
    [InlineData("Mass does not determine the size of the force.", LessonContentCheck.MassWithoutCondition)]
    [InlineData("الشغل هو القوة مضروبة في المسافة في اتجاهها [S1].", null)]
    [InlineData("الشغل يساوي القوة في المسافة، ويعبر عنه بالعلاقة W = F d.", null)]
    [InlineData("Work is the force times the distance.", null)]
    [InlineData("في زوج الفعل ورد الفعل لا تحدد الكتلة مقدار القوة.", null)]
    [InlineData("خطأ شائع: الظن أن الشغل هو القوة.", null)]
    [InlineData("صح أم خطأ: الشغل هو القوة؟", null)]
    public void Recorded_statements(string text, string? problem) => Assert.Equal(problem, LessonContentCheck.Problem(text));

    // Every word of the refused statements is printed in the sources, but the source says it about something else.
    [Theory]
    [InlineData("القوة المحصلة تؤثر في جسمين مختلفين، والرد فعل معاكس في الاتجاه [S1].", LessonContentCheck.SubjectChanged)]
    [InlineData("تؤثر قوتا الفعل ورد الفعل في جسمين مختلفين [S1].", null)]
    [InlineData("القوة المحصلة هي القوة الواحدة التي لها أثر القوى كلها [S1].", null)]
    [InlineData("جدار الخلية غشاء رقيق ينظم مرور المواد [S1].", null)]
    [InlineData("خطأ شائع: القوة المحصلة تؤثر في جسمين مختلفين.", null)]
    [InlineData("وجدنا أن المسافة تساوي ضعف الزمن.", LessonContentCheck.InventedResult)]
    public void A_property_of_something_else_is_refused(string text, string? problem) => Assert.Equal(problem, LessonContentCheck.Problem(text,
        ["القوة المحصلة هي القوة الواحدة التي لها أثر القوى المؤثرة كلها معًا.\nتنشأ القوى دائمًا في أزواج، وتؤثر قوتا الفعل ورد الفعل في جسمين مختلفين."]));

    [Theory]
    [InlineData("The cell wall controls which substances enter and leave [S1].", LessonContentCheck.SubjectChanged)]
    [InlineData("The cell membrane controls which substances enter and leave [S1].", null)]
    public void The_same_rule_holds_for_other_subjects(string text, string? problem) => Assert.Equal(problem, LessonContentCheck.Problem(text,
        ["The cell wall is stiff and supports the plant. The cell membrane controls which substances enter and leave the cell."]));

    [Fact] public void A_refused_step_removes_its_whole_worked_example_but_not_the_practical_activity()
    {
        const string text = "Given: a\nFind: b?\nStep: wrong\nAnswer: c\nLife: d\nQuestion: q?\nStep: also wrong\nStep: fine";
        RefusedSentence Of(string line) => new(text.IndexOf(line, StringComparison.Ordinal), line.Length, "x");
        Assert.Equal("Life: d\nQuestion: q?\nStep: fine", RagService.WithoutRefusedLines(text, [Of("Step: wrong"), Of("Step: also wrong")]));
    }

    [Theory]
    [InlineData("TeacherA: يعرض المعلم صندوقًا ويسأل عن القوة.", null)]
    [InlineData("- Resources: الكتاب المدرسي؛ ميزان نابضي", null)]
    [InlineData("StudentsB: يناقش الطلبة المثال in groups.", "in")]
    [InlineData("- Idea: القوة تغير حركة الجسم.", null)]
    [InlineData("Step 2: قس التسارع.", null)]
    [InlineData("Independent: القوة المحصلة (N)", null)]
    public void Requested_labels_are_not_english_words(string text, string? word) => Assert.Equal(word, LessonContentCheck.EnglishWord(text));

    [Theory]
    [InlineData("تؤثر القوة المحتلة في الجسم.", "القانون الثاني لنيوتن", "تؤثر القوة المحصلة في الجسم.")]
    [InlineData("يتناسب التسارع مع القوة المحتلة.", "", "يتناسب التسارع مع القوة المحصلة.")]
    [InlineData("انسحبت القوة المحتلة من المدينة.", "تاريخ الأردن", "انسحبت القوة المحتلة من المدينة.")]
    [InlineData("القوة المحصلة تساوي 12 N.", "فيزياء", "القوة المحصلة تساوي 12 N.")]
    public void The_wrong_net_force_term_is_corrected_only_in_mechanics(string text, string context, string expected) =>
        Assert.Equal(expected, LessonContentCheck.CorrectTerms(text, context));

    [Fact] public async Task A_teacher_lesson_is_written_by_the_hosted_model_or_refused_and_never_by_the_local_one()
    {
        var (_, retriever, _) = await T.SeedAsync(text: "ينص القانون الثاني لنيوتن على أن تسارع الجسم يتناسب طرديًا مع القوة المحصلة المؤثرة فيه.");
        async Task<(int Hosted, int Local, string Code)> Ask(Action<AiOptions> configure, EducationalTask task = EducationalTask.TeacherLessonPlan, AiErrorKind? fails = null, AiPrincipal? who = null)
        {
            var hosted = new FakeChat { IsLocal = false, Reply = _ => fails is { } kind ? throw new AiProviderException(kind, "hosted", "simulated") : PromptBuilder.NoAnswerToken };
            var local = new FakeChat { Reply = _ => PromptBuilder.NoAnswerToken };
            var options = T.Opts(configure);
            var routed = new Orbit.Ai.Providers.RoutingChatProvider(local, new Dictionary<string, IChatModelProvider> { ["TeacherLessonPlan"] = hosted, ["PracticeQuestions"] = hosted, ["AnswerQuestion"] = hosted });
            var answer = await new RagService(retriever, routed, options, NullLogger<RagService>.Instance, null, new RagService(retriever, local, options, NullLogger<RagService>.Instance))
                .AskAsync(new AiRequest(who ?? T.Teacher, task, "CREATE lesson", "Physics", "9", "ar", RetrievalQuery: "القانون الثاني لنيوتن"));
            return (hosted.Requests.Count, local.Requests.Count, answer.Code);
        }
        void Role(AiOptions o) => o.Providers.HostedAccess["Teacher"] = ["TeacherLessonPlan", "PracticeQuestions", "AnswerQuestion"];
        void Both(AiOptions o) { Role(o); o.Providers.HostedApprovedSourceIds.Add("phys"); }
        Assert.Equal((0, 0, AnswerProblem.ExternalNotAllowed), await Ask(_ => { }));
        Assert.Equal((0, 0, AnswerProblem.TextbookNotApproved), await Ask(Role));
        var sent = await Ask(Both);
        Assert.True(sent is { Hosted: > 0, Local: 0 });
        foreach (var (kind, code) in new[] { (AiErrorKind.Timeout, "Timeout"), (AiErrorKind.Unavailable, "ProviderUnavailable"), (AiErrorKind.Unauthorized, AnswerProblem.ProviderKey), (AiErrorKind.RateLimited, AnswerProblem.ProviderBusy) })
        {
            var failed = await Ask(Both, fails: kind);
            Assert.Equal((0, code), (failed.Local, failed.Code));
        }
        // Tasks that stay local by configuration are answered by the local model completely: the chat, and a student's own practice.
        Assert.True(await Ask(Both, EducationalTask.Chat) is { Hosted: 0, Local: > 0 });
        Assert.True(await Ask(Both, EducationalTask.PracticeQuestions, who: T.Student) is { Hosted: 0, Local: > 0 });
        Assert.True(await Ask(Both, EducationalTask.PracticeQuestions) is { Hosted: > 0, Local: 0 });
    }
}
