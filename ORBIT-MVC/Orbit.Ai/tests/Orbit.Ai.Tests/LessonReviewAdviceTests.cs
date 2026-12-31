using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;
using Orbit.Ai.Retrieval;

namespace Orbit.Ai.Tests;

/// <summary>
/// The AI review of a Create lesson only advises: it never removes a line that passed the source checks, never lets a refused line in, and every
/// doubt that is not settled reaches the teacher. No model is called: the replies are fixed texts.
/// </summary>
public class LessonReviewAdviceTests
{
    private const string Book = "Leaves make sugar in sunlight. Roots take in water from the soil. The stem carries water to the leaves. Plants release oxygen in daylight.";
    private const string Lesson = "3. Concepts\n- Leaves of plants make their sugar in sunlight [S1].\n- Roots of plants take in water from the soil [S1].\n- Plants also release oxygen in daylight [S1].";

    private static bool IsReview(ChatRequest request) => request.Messages[0].Content.StartsWith(RagService.ReviewRequest, StringComparison.Ordinal);
    private static bool IsCorrection(ChatRequest request) => request.Messages[^1].Content.Contains("failed source verification");

    private static async Task<(AiAnswer Answer, FakeChat Chat)> Ask(string lesson, Func<int, string> review, string correction = "", EducationalTask task = EducationalTask.TeacherLessonPlan)
    {
        var store = new SqliteKnowledgeStore(":memory:");
        var opts = T.Opts();
        await new IngestionService([new PlainTextExtractor()], store, opts, NullLogger<IngestionService>.Instance)
            .IngestAsync(T.Admin, T.Source("book", lang: "en"), T.Text(Book), "book.txt");
        var reviews = 0;
        var chat = new FakeChat { Reply = r => IsReview(r) ? review(++reviews) : IsCorrection(r) ? correction : lesson };
        var answer = await new RagService(new HybridRetriever(store, opts), chat, opts, NullLogger<RagService>.Instance)
            .AskAsync(new AiRequest(T.Teacher, task, "CREATE lesson: plants.", "Physics", "9", "en", RetrievalQuery: "leaves roots water oxygen sunlight plants"));
        return (answer, chat);
    }

    [Fact] public async Task A_review_that_doubts_every_line_does_not_refuse_the_lesson()
    {
        var (answer, _) = await Ask(Lesson, _ => "LINE 1: changed meaning\nLINE 2: changed meaning\nLINE 3: changed meaning");
        Assert.True(answer.IsSuccess, string.Join(" ", answer.Warnings));
        Assert.Equal(Lesson, answer.Text);
        // Every doubt is still there for the teacher.
        Assert.Equal(3, answer.Findings.Count(x => x is { Rule: ContentFinding.Statement, Reason: "changed meaning" }));
        Assert.Contains(answer.Findings, x => x.Text.StartsWith("Roots of plants take in water"));
    }

    [Fact] public async Task A_review_without_doubts_leaves_no_finding()
    {
        var (answer, chat) = await Ask(Lesson, _ => "NONE");
        Assert.Empty(answer.Findings);
        Assert.Single(chat.Requests, IsReview);
        Assert.DoesNotContain(chat.Requests, IsCorrection);
    }

    [Fact] public async Task A_correction_that_passes_every_check_settles_the_doubt()
    {
        var (answer, _) = await Ask(Lesson, n => n == 1 ? "LINE 2: changed meaning" : "NONE", "1. Roots take in water from the soil [S1].");
        Assert.Contains("- Roots take in water from the soil [S1].", answer.Text);
        Assert.Empty(answer.Findings);
    }

    [Fact] public async Task A_correction_that_fails_the_source_check_is_not_used_and_the_doubt_stays()
    {
        var (answer, _) = await Ask(Lesson, _ => "LINE 2: changed meaning", "1. Roots never take in water from the soil [S1].");
        Assert.Equal(Lesson, answer.Text);
        Assert.Single(answer.Findings, x => x.Rule == ContentFinding.Statement);
    }

    [Fact] public async Task An_unchanged_correction_is_not_reviewed_again()
    {
        var (_, chat) = await Ask(Lesson, _ => "LINE 2: changed meaning", "1. Roots of plants take in water from the soil [S1].");
        Assert.Equal(1, chat.Requests.Count(IsReview));
        Assert.Equal(1, chat.Requests.Count(IsCorrection));
    }

    [Fact] public async Task The_review_cannot_let_in_a_line_the_source_check_refused()
    {
        var (answer, chat) = await Ask(Lesson.Replace("take in water", "never take in water"), _ => "NONE", "1. Roots of plants never take in water from the soil [S1].");
        Assert.DoesNotContain("never", answer.Text);
        // The teacher is told which line is missing. The model repeated the line, so it was asked only once.
        Assert.Contains(answer.Findings, x => x.Rule == ContentFinding.LeftOut && x.Text.Contains("never take in water"));
        Assert.Equal(1, chat.Requests.Count(IsCorrection));
    }

    [Fact] public async Task A_line_its_cited_source_does_not_say_is_reported_even_when_the_review_is_silent()
    {
        var (answer, _) = await Ask(Lesson + "\n- Flowers of many plants attract colourful insects [S1].", _ => "NONE");
        Assert.Contains("attract colourful insects.", answer.Text);
        Assert.Single(answer.Findings, x => x.Rule == ContentFinding.Statement && x.Text.StartsWith("Flowers of many plants"));
    }

    [Fact] public async Task A_common_mistake_and_an_action_are_not_reported()
    {
        var (answer, _) = await Ask(Lesson + "\nMistake: Roots of plants never take in water from the soil [S1]\nCorrection: Roots of plants take in water from the soil [S1]\n5. Activities\nStudentsA: Students draw a plant on the board [S1]", _ => "NONE");
        Assert.True(answer.IsSuccess, string.Join(" ", answer.Warnings));
        Assert.Contains("never take in water", answer.Text);
        Assert.Empty(answer.Findings);
    }

    [Theory]
    [InlineData("I am not sure.")]
    [InlineData("")]
    public async Task A_review_that_cannot_be_read_is_reported(string reply)
    {
        var (answer, _) = await Ask(Lesson, _ => reply);
        Assert.Equal(AnswerStatus.Grounded, answer.Status);
        Assert.Single(answer.Findings, x => x.Rule == ContentFinding.ReviewIncomplete);
    }

    [Theory]
    [InlineData("Measurement is the comparison of a quantity with an agreed unit.", "Measurement is a comparison of a quantity with an agreed unit.", true)]
    [InlineData("القياس هو مقارنة كمية بوحدة متفق عليها", "القياس مقارنة كمية بوحدة متفق عليها.", true)]
    [InlineData("Heat causes expansion of metal", "Expansion of metal causes heat.", false)]            // the same words in another order
    [InlineData("Pressure rises with temperature", "Pressure rises with temperature in a closed rigid container.", false)]   // the condition is left out
    [InlineData("Zeros on the left are significant", "Zeros on the left are not significant.", false)]
    public void Only_the_same_words_in_the_same_order_overrule_the_review(string line, string source, bool said) =>
        Assert.Equal(said, ContentFinding.SaidBySource(line, [source]));

    [Theory]
    [InlineData("- أن يقارن الطالب بين وحدات قياس الطول والكتلة", true)]
    [InlineData("- Students compare the units of length and mass", true)]
    [InlineData("- The students are heavier than the unit of mass is", false)]
    [InlineData("- تساوي كتلة الطالب مقدار المادة في جسمه", false)]
    [InlineData("- يساوي الطالب 500 نيوتن في وحدة الوزن", false)]
    public void An_action_states_nothing_but_a_fact_about_a_person_does(string line, bool action) =>
        Assert.Equal(action, ClassroomLine.Claim(line) is null);
}
