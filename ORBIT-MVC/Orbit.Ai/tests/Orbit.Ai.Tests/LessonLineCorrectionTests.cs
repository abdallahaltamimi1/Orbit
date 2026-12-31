using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Retrieval;

namespace Orbit.Ai.Tests;

/// <summary>
/// One unsupported line used to discard a whole sound Create lesson. The refused lines are now rewritten by the model and the WHOLE lesson is
/// verified again by the same rules; a lesson whose lines stay unsupported is still refused.
/// </summary>
public class LessonLineCorrectionTests
{
    private const string Book = "Speed is the distance travelled divided by the time taken. Force is measured in newtons (N). Mass is measured in kilograms.";
    private const string Lesson =
        "1. Objectives\n- Speed is the distance travelled divided by the time taken [S1].\n" +
        "3. Concepts\n- Force is measured in newtons (N) [S1].\n" +
        "5. Activities\n- Speed is found from v = d / t [S1].\n7. Summary\n- Mass is measured in kilograms [S1].";

    private static bool IsReview(ChatRequest request) => request.Messages[0].Content.StartsWith(RagService.ReviewRequest, StringComparison.Ordinal);
    /// <summary>The generation and its corrections, without the reviews of the statements.</summary>
    private static List<ChatRequest> Written(FakeChat chat) => chat.Requests.Where(r => !IsReview(r)).ToList();

    private static async Task<(AiAnswer Answer, FakeChat Chat)> Ask(string lesson, Func<string, string> correct)
    {
        var store = new SqliteKnowledgeStore(":memory:");
        var opts = T.Opts();
        await new IngestionService([new PlainTextExtractor()], store, opts, NullLogger<IngestionService>.Instance)
            .IngestAsync(T.Admin, T.Source("book", lang: "en"), T.Text(Book), "book.txt");
        var chat = new FakeChat { Reply = r => IsReview(r) ? "NONE" : r.Messages[^1].Content.Contains("failed source verification") ? correct(r.Messages[^1].Content) : lesson };
        var rag = new RagService(new HybridRetriever(store, opts), chat, opts, NullLogger<RagService>.Instance);
        return (await rag.AskAsync(new AiRequest(T.Teacher, EducationalTask.TeacherLessonPlan, "CREATE lesson: speed.", "Physics", "9", "en",
            RetrievalQuery: "speed distance time force mass")), chat);
    }

    [Fact] public async Task A_refused_line_is_rewritten_and_every_other_line_is_kept()
    {
        var (answer, chat) = await Ask(Lesson, _ => "1. Speed is the distance travelled divided by the time taken [S1].");
        Assert.Equal(AnswerStatus.Grounded, answer.Status);
        Assert.Equal(Lesson.Replace("Speed is found from v = d / t [S1].", "Speed is the distance travelled divided by the time taken [S1]."), answer.Text);
        Assert.Equal(2, Written(chat).Count);
        Assert.EndsWith("1. Speed is found from v = d / t [S1].", Written(chat)[1].Messages[^1].Content);   // only the refused line is sent back
    }

    [Fact] public async Task A_line_that_stays_unsupported_is_left_out_of_the_lesson()
    {
        var (answer, chat) = await Ask(Lesson, _ => "1. Speed is found from v = t / d [S1].");
        Assert.Equal(AnswerStatus.Grounded, answer.Status);
        Assert.DoesNotContain("t / d", answer.Text);
        Assert.Contains("Mass is measured in kilograms", answer.Text);
        Assert.Contains(answer.Findings, x => x.Rule == ContentFinding.LeftOut);
        Assert.Equal(3, Written(chat).Count);   // two corrections at most
    }

    [Theory]
    [InlineData("")]
    [InlineData("I cannot do that.")]
    [InlineData("1. [S1]")]
    [InlineData("NO_ANSWER_IN_SOURCES")]
    public async Task An_unusable_correction_never_keeps_the_refused_line(string reply) =>
        Assert.DoesNotContain("v = d / t", (await Ask(Lesson, _ => reply)).Answer.Text);

    [Fact] public async Task A_lesson_with_many_refused_lines_is_refused_without_a_correction()
    {
        var bad = "5. Activities\n" + string.Join("\n", Enumerable.Range(1, 7).Select(i => $"- Speed is found from v{i} = d / t [S1]."));
        var (answer, chat) = await Ask(bad, _ => "1. x");
        Assert.Equal(AnswerStatus.NoRelevantSources, answer.Status);
        Assert.Single(Written(chat));
    }

    private const string ArabicBook = "القوة دفع أو سحب يؤثر في الجسم. الكتلة هي مقدار المادة في الجسم. تقاس القوة بوحدة النيوتن. تقاس الكتلة بوحدة الكيلوغرام. الوزن هو قوة جذب الأرض للجسم.";

    private static async Task<(AiAnswer Answer, FakeChat Chat)> AskArabic(string lesson, string review)
    {
        var store = new SqliteKnowledgeStore(":memory:");
        var opts = T.Opts();
        await new IngestionService([new PlainTextExtractor()], store, opts, NullLogger<IngestionService>.Instance)
            .IngestAsync(T.Admin, T.Source("book", lang: "ar"), T.Text(ArabicBook), "book.txt");
        var chat = new FakeChat { Reply = r => IsReview(r) ? review : r.Messages[^1].Content.Contains("لم تجتز الأسطر") ? "" : lesson };
        var rag = new RagService(new HybridRetriever(store, opts), chat, opts, NullLogger<RagService>.Instance);
        return (await rag.AskAsync(new AiRequest(T.Teacher, EducationalTask.TeacherLessonPlan, "CREATE lesson: القوة", "Physics", "9", "ar", RetrievalQuery: "القوة الكتلة الوزن")), chat);
    }

    private const string ArabicLesson = "1. الأهداف\n- يحدد الطالب وحدة القياس المناسبة [S1]\n3. المفاهيم\n- القوة هي دفع أو سحب للجسم [S1]\n- الكتلة هي مقدار مادة الجسم [S1]\n" +
        "- وحدة قياس القوة هي النيوتن [S1]\n- وحدة قياس الكتلة هي الكيلوغرام [S1]\n- الوزن هو جذب الأرض للجسم [S1]\n- القوة هي سحب أو دفع في الجسم [S1]\n" +
        "5. الأنشطة\nTeacherA: يوزع المعلم البطاقات على المجموعات [S1]\nStudentsA: يناقش الطلاب regardless بطاقاتهم";

    [Fact] public async Task A_review_that_doubts_many_lines_does_not_stop_the_correction_of_an_english_word()
    {
        // Doubts of the review once took the whole limit of one correction, so nothing was corrected and the lesson was lost.
        var (_, chat) = await AskArabic(ArabicLesson, string.Join("\n", Enumerable.Range(1, 9).Select(i => $"LINE {i}: changed meaning")));
        Assert.Contains(Written(chat), r => r.Messages[^1].Content.Contains("لم تجتز الأسطر") && r.Messages[^1].Content.Contains("regardless"));
    }

    [Fact] public async Task Objectives_and_roles_with_a_marker_are_not_compared_with_the_source_but_statements_are()
    {
        var (_, chat) = await AskArabic(ArabicLesson, "NONE");
        var reviewed = chat.Requests.First(IsReview).Messages[^1].Content.Split("LINES:")[1];
        Assert.DoesNotContain("يوزع المعلم", reviewed);
        Assert.DoesNotContain("يحدد الطالب", reviewed);
        Assert.Contains("الكتلة هي مقدار مادة الجسم", reviewed);
    }

    [Theory]
    [InlineData("LINE 1: correct\nLINE 2: right.", false)]
    [InlineData("NONE", false)]
    [InlineData("LINE 1: correct\nLINE 2: the subject was exchanged", true)]
    public async Task Only_a_line_that_is_called_wrong_is_corrected(string review, bool corrected)
    {
        var store = new SqliteKnowledgeStore(":memory:");
        var opts = T.Opts();
        await new IngestionService([new PlainTextExtractor()], store, opts, NullLogger<IngestionService>.Instance).IngestAsync(T.Admin, T.Source("book", lang: "en"), T.Text(Book), "book.txt");
        const string lesson = "3. Concepts\n- In kilograms mass is measured [S1].\n- In newtons force is measured [S1].";
        var reviews = 0;
        var chat = new FakeChat { Reply = r => IsReview(r) ? reviews++ == 0 ? review : "NONE" : r.Messages[^1].Content.Contains("failed source verification") ? "1. Force is measured in newtons (N) [S1]." : lesson };
        var answer = await new RagService(new HybridRetriever(store, opts), chat, opts, NullLogger<RagService>.Instance)
            .AskAsync(new AiRequest(T.Teacher, EducationalTask.TeacherLessonPlan, "CREATE lesson: speed.", "Physics", "9", "en", RetrievalQuery: "speed distance time force mass"));
        Assert.True(answer.IsSuccess, "the lesson must pass the fixed checks first: " + answer.Text);
        Assert.Equal(corrected, Written(chat).Any(r => r.Messages[^1].Content.EndsWith("1. In newtons force is measured [S1].")));
    }

    [Theory]
    [InlineData("TeacherA: راجع مع الطلاب أن القياس مقارنة كمية بوحدة متفق عليها [S1]", "القياس مقارنة كمية بوحدة متفق عليها")]
    [InlineData("TeacherA: Explain to the students that a force is a push or a pull [S1].", "a force is a push or a pull")]
    [InlineData("- يقارن الطالب بين دقة القياسات باستخدام الأرقام المعنوية [S1]", null)]
    [InlineData("TeacherB: يطلب من كل مجموعة أن تقيس طول الطاولة [S1]", null)]
    [InlineData("- أن يحدد الطالب وحدة القياس المناسبة", null)]
    [InlineData("TeacherA: القياس مقارنة كمية بوحدة متفق عليها [S1]", "القياس مقارنة كمية بوحدة متفق عليها")]
    public void Only_the_statement_of_a_classroom_line_is_compared(string line, string? claim) =>
        Assert.Equal(claim, ClassroomLine.Claim(line)?.TrimEnd('.', ' '));

    [Theory]
    [InlineData("V = πrh", true)]          // the exponent lost in text extraction, really printed so in the stored passage
    [InlineData("V = πr²h", false)]
    [InlineData("V = 4/3 πr³", false)]
    [InlineData("A = 2πrh", false)]
    [InlineData("A = πr^2", false)]
    [InlineData("A = πr", true)]
    public void A_volume_or_area_with_the_wrong_dimensions_is_refused_even_when_the_passage_prints_it(string formula, bool refused)
    {
        var passage = new RetrievedChunk(new() { Id = "c", SourceId = "b", Text = "The relation is " + formula + " for the cylinder.", PageStart = 1, PageEnd = 1, Version = 1 },
            new() { Id = "b", Title = "Physics", Language = "en" }, 1, 1, 0);
        var problem = LessonClaimSupport.CheckSymbols($"- The relation is {formula} [S1].", "volume", [passage]);
        if (refused) Assert.Equal("incorrect formula", problem); else Assert.NotEqual("incorrect formula", problem);
    }
}
