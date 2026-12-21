using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Rag;

namespace Orbit.Ai.Tests;

/// <summary>
/// RagService.CheckQuizAsync end to end against the Arabic test book: anchors, sentence-level proof, wrong options, controlled false
/// statements, numerical keys, the independent solver, and English questions checked against the ORIGINAL Arabic text (translation linked
/// back by embeddings; without embeddings or with an unfaithful translation the question is left out, never accepted).
/// </summary>
public class QuizCheckTests
{
    private const string RandomError = "الخطأ العشوائي يحدث بسبب ظروف غير متحكم بها ويقل بتكرار القياس وأخذ المتوسط";
    private const string Significant = "الأرقام المعنوية هي الأرقام التي تنتج من عملية القياس وتشمل رقما مقدرا واحدا";

    // "الضرب" (multiplication) is printed elsewhere in the book, so the wrong option must be ruled out sentence by sentence.
    private static QuizCandidate Mc(string key = "1", string quote = Significant, string language = "ar") =>
        language == "ar"
            ? new("mc", QuizKind.MultipleChoice, "ar", "الأرقام المعنوية هي الأرقام التي تنتج من عملية", ["القياس", "الضرب", "التحويل"], key, quote)
            : new("mc", QuizKind.MultipleChoice, "en", "Significant figures are the figures that result from the process of", ["measurement", "multiplication", "conversion"], key, quote);

    /// <summary>The independent solver answers as told; the translator maps known English lines to Arabic.</summary>
    private static FakeChat Chat(string answer, string quote, Dictionary<string, string>? translations = null) => new()
    {
        Reply = r =>
        {
            var system = r.Messages[0].Content;
            if (system.StartsWith("Translate the user's numbered lines", StringComparison.Ordinal))
                return string.Join("\n", Regex.Matches(r.Messages[^1].Content, @"(?m)^(\d+)\.\s*(.+)$")
                    .Select(m => $"{m.Groups[1].Value}. {(translations ?? []).GetValueOrDefault(m.Groups[2].Value.Trim(), m.Groups[2].Value.Trim())}"));
            if (system.StartsWith("Translate the user", StringComparison.Ordinal)) return r.Messages[^1].Content;
            return $"ANSWER: {answer}\nQUOTE: [S1] {quote}";
        }
    };

    /// <summary>Bag-of-tokens vectors, except that a known English line gets the vector of its Arabic translation (a faithful translation).</summary>
    private sealed class PairEmbedder(Dictionary<string, string> pairs) : IEmbeddingProvider
    {
        private readonly FakeEmbedder inner = new();
        public string Name => "pair"; public bool IsLocal => true; public string DefaultModel => "fake";
        public Task<EmbeddingResult> EmbedAsync(IReadOnlyList<string> inputs, string? model = null, CancellationToken ct = default) =>
            inner.EmbedAsync(inputs.Select(t => pairs.GetValueOrDefault(t.Trim(), t)).ToList(), model, ct);
    }

    private static async Task<QuizCheck> CheckAsync(QuizCandidate candidate, FakeChat chat, IEmbeddingProvider? embedder = null, string language = "ar",
        string? book = null, string? query = null)
    {
        var (_, retriever, _) = await T.SeedAsync(emb: embedder, text: book);
        var rag = new RagService(retriever, chat, T.Opts(), NullLogger<RagService>.Instance, embedder);
        var request = new AiRequest(T.Student, EducationalTask.AnswerQuestion, query ?? "الخطأ العشوائي والأرقام المعنوية", ResponseLanguage: language,
            RetrievalQuery: query ?? "الخطأ العشوائي تكرار القياس الأرقام المعنوية");
        return (await rag.CheckQuizAsync(request, [candidate]))[0];
    }

    [Fact]
    public async Task An_Arabic_multiple_choice_question_with_a_confirmed_key_is_kept_with_its_evidence()
    {
        var check = await CheckAsync(Mc(), Chat("1", Significant));
        Assert.True(check.Confirmed, check.Reason);
        Assert.Equal(Significant, check.Evidence!.Quote);
        Assert.Contains(Significant, check.Evidence.Passage);
    }

    [Fact]
    public async Task A_wrong_key_an_invented_quote_or_a_disagreeing_solver_leaves_the_question_out()
    {
        Assert.False((await CheckAsync(Mc(key: "2"), Chat("2", Significant))).Confirmed);                       // key is a wrong option
        Assert.False((await CheckAsync(Mc(quote: "الأرقام المعنوية تنتج دائما من عملية القياس الدقيق"), Chat("1", Significant))).Confirmed);   // not in the book
        Assert.False((await CheckAsync(Mc(), Chat("3", Significant))).Confirmed);                                // the independent solver disagrees
        Assert.False((await CheckAsync(Mc(), Chat("1", "جملة ليست في الكتاب إطلاقا عن موضوع آخر"))).Confirmed);   // the solver's quote is invented
        // A quote whose clause carries a negation the statement drops ("غير متحكم بها") is a conflict: conservative, left out.
        var negated = new QuizCandidate("neg", QuizKind.MultipleChoice, "ar", "الخطأ العشوائي يقل", ["بتكرار القياس وأخذ المتوسط", "بزيادة الكتلة"], "1", RandomError);
        Assert.False((await CheckAsync(negated, Chat("1", RandomError))).Confirmed);
    }

    [Fact]
    public async Task True_false_statements_are_proven_both_ways_and_a_swapped_word_is_not_true()
    {
        var trueStatement = new QuizCandidate("t", QuizKind.TrueFalse, "ar", "الأرقام المعنوية هي الأرقام التي تنتج من عملية القياس", [], "true", Significant);
        Assert.True((await CheckAsync(trueStatement, Chat("true", Significant))).Confirmed);

        // One swapped word ("الضرب" for "القياس"): not fully restated by the quote, so it is not accepted as TRUE.
        var swapped = trueStatement with { Prompt = "الأرقام المعنوية هي الأرقام التي تنتج من عملية الضرب" };
        Assert.False((await CheckAsync(swapped, Chat("true", Significant))).Confirmed);

        // A false statement: its corrected version is proven, and the word that makes it false ("يزداد") is not in the book.
        var falseStatement = new QuizCandidate("f", QuizKind.TrueFalse, "ar", "الأرقام المعنوية هي الأرقام التي تنتج من عملية الطباعة", [], "false", Significant,
            Corrected: "الأرقام المعنوية هي الأرقام التي تنتج من عملية القياس");
        var proven = await CheckAsync(falseStatement, Chat("false", Significant));
        Assert.True(proven.Confirmed, proven.Reason);
        // A swapped defining term ("الضرب", printed elsewhere in the book) still makes a proven definition false: no sentence states it.
        Assert.True((await CheckAsync(falseStatement with { Prompt = "الأرقام المعنوية هي الأرقام التي تنتج من عملية الضرب" }, Chat("false", Significant))).Confirmed);
        // A statement labelled "false" that the book actually states word for word is refused, whatever the solver says.
        Assert.False((await CheckAsync(falseStatement with { Prompt = Significant }, Chat("false", Significant))).Confirmed);

        // "False" without a controlled change of a proven statement is refused: unrelated, or unproven, is not "false".
        Assert.False((await CheckAsync(falseStatement with { Corrected = "تستخدم البادئات مثل كيلو وميلي" }, Chat("false", Significant))).Confirmed);
        Assert.False((await CheckAsync(falseStatement with { Corrected = null }, Chat("false", Significant))).Confirmed);
    }

    [Fact]
    public async Task Numerical_keys_are_computed_by_ORBIT_not_believed()
    {
        var question = new QuizCandidate("n", QuizKind.Numerical, "ar", "تؤثر قوة محصلة مقدارها 6 N في جسم كتلته 2 kg. ما تسارعه؟", [], "3 m/s²", RandomError);
        var right = await CheckAsync(question, Chat("1", RandomError));
        Assert.True(right.Confirmed, right.Reason);
        Assert.Equal("calculation F = m a", right.Reason);
        Assert.False((await CheckAsync(question with { Key = "4 m/s²" }, Chat("1", RandomError))).Confirmed);
        Assert.False((await CheckAsync(question with { Prompt = "ما وحدة القوة؟" , Key = "1 N" }, Chat("1", RandomError))).Confirmed);   // nothing to compute
        Assert.False((await CheckAsync(question with { Quote = "قوة محصلة مقدارها ستة نيوتن" }, Chat("1", RandomError))).Confirmed);     // no anchor in the book
    }

    private static readonly Dictionary<string, string> English = new()
    {
        ["Significant figures are the figures that result from the process of"] = "الأرقام المعنوية هي الأرقام التي تنتج من عملية",
        ["measurement"] = "القياس",
        ["multiplication"] = "الضرب",
        ["conversion"] = "التحويل"
    };

    [Fact]
    public async Task An_English_question_is_checked_against_the_original_Arabic_text()
    {
        var check = await CheckAsync(Mc(language: "en"), Chat("1", Significant, English), new PairEmbedder(English), language: "en");
        Assert.True(check.Confirmed, check.Reason);
        Assert.Equal(Significant, check.Evidence!.Quote);   // the evidence shown is the Arabic book's own sentence
    }

    [Fact]
    public async Task Without_embeddings_or_with_an_unfaithful_translation_a_cross_language_question_is_left_out()
    {
        var noEmbeddings = await CheckAsync(Mc(language: "en"), Chat("1", Significant, English), embedder: null, language: "en");
        Assert.False(noEmbeddings.Confirmed);
        Assert.Equal("translation cannot be linked without embeddings", noEmbeddings.Reason);

        // The translator "translates" the wrong option into the right Arabic answer: the link to the English original fails.
        var unfaithful = new Dictionary<string, string>(English) { ["multiplication"] = "القياس" };
        var swapped = Mc(language: "en", key: "2");
        var check = await CheckAsync(swapped, Chat("2", Significant, unfaithful), new PairEmbedder(English), language: "en");
        Assert.False(check.Confirmed);
    }

    // ---- F1 (2026-12-21 diagnostic): question words ask, the answer must be printed, the stem's claim words must be in the passage ----

    [Fact]
    public async Task F1_question_and_framing_words_are_not_required_in_the_book()
    {
        var question = new QuizCandidate("q", QuizKind.MultipleChoice, "ar", "أي مما يلي يعتبر من الأرقام التي تنتج من عملية القياس؟",
            ["الأرقام المعنوية", "الأخطاء العشوائية", "البادئات"], "1", Significant);
        var check = await CheckAsync(question, Chat("1", Significant));
        Assert.True(check.Confirmed, check.Reason);
    }

    [Fact]
    public async Task F1_a_stem_word_the_book_does_not_print_is_refused_whatever_the_meaning()
    {
        var question = new QuizCandidate("q", QuizKind.MultipleChoice, "ar", "أي مما يلي يعتبر من الأرقام التي تنتج من عملية الطباعة؟",
            ["الأرقام المعنوية", "الأخطاء العشوائية", "البادئات"], "1", Significant);
        Assert.Equal("question word not in the quote's passage", (await CheckAsync(question, Chat("1", Significant))).Reason);
    }

    [Fact]
    public async Task F1_the_correct_option_itself_must_be_printed_in_the_quote()
    {
        // Correct in physics, but the quote does not print it: an answer is never taken from the stem's neighbourhood or from meaning.
        var question = new QuizCandidate("q", QuizKind.MultipleChoice, "ar", "الأرقام المعنوية هي الأرقام التي تنتج من عملية",
            ["المعايرة", "الضرب", "التحويل"], "1", Significant);
        Assert.Equal("correct option not printed in the quote", (await CheckAsync(question, Chat("1", Significant))).Reason);
    }

    [Fact]
    public async Task F1_leading_context_from_the_neighbouring_sentence_is_accepted_but_nothing_added_after_it()
    {
        // "الدرس الثاني" stands in the sentence before the quote; "ينص على أن" is framing.
        var withContext = new QuizCandidate("t", QuizKind.TrueFalse, "ar", "ينص الدرس الثاني على أن الأرقام المعنوية هي الأرقام التي تنتج من عملية القياس", [], "true", Significant);
        var ok = await CheckAsync(withContext, Chat("true", Significant));
        Assert.True(ok.Confirmed, ok.Reason);
        // Context the neighbourhood does not print is refused.
        var foreign = withContext with { Prompt = "ينص قانون نيوتن على أن الأرقام المعنوية هي الأرقام التي تنتج من عملية القياس" };
        Assert.Equal("true statement: statement context not in the quote's neighbouring sentences", (await CheckAsync(foreign, Chat("true", Significant))).Reason);
        // A detail added AFTER the supported words (here a swapped final word that the next sentence prints) is refused.
        var swapped = withContext with { Prompt = "الأرقام المعنوية هي الأرقام التي تنتج من عملية الضرب" };
        Assert.Equal("true statement: statement adds or changes a detail the quote does not state", (await CheckAsync(swapped, Chat("true", Significant))).Reason);
    }

    [Fact]
    public async Task F1_negation_is_still_a_conflict_after_framing_words_are_removed()
    {
        var negated = new QuizCandidate("t", QuizKind.TrueFalse, "ar", "الأرقام المعنوية لا تنتج من عملية القياس", [], "true", Significant);
        Assert.False((await CheckAsync(negated, Chat("true", Significant))).Confirmed);
    }

    private const string UnitsBook = "الدرس الأول: الوحدات. في النظام المتري اعتمدت وحدات قياس هي المتر (m) للمسافة، والكيلو غرام (kg) للكتلة، والثانية (s) للزمن. " +
                                     "ويوجد نظام آخر يعتمد الغرام للكتلة.";
    private const string UnitsQuote = "المتر (m) للمسافة، والكيلو غرام (kg) للكتلة، والثانية (s) للزمن";

    [Fact]
    public async Task F1_words_from_different_clauses_of_a_list_are_not_paired()
    {
        var paired = new QuizCandidate("t", QuizKind.TrueFalse, "ar", "الكيلوغرام للزمن", [], "true", UnitsQuote);
        var check = await CheckAsync(paired, Chat("true", UnitsQuote), book: UnitsBook, query: "وحدات قياس الكتلة والزمن");
        Assert.Equal("true statement: statement joins words from different clauses of the quote", check.Reason);
    }

    [Fact]
    public async Task F1_spelling_variants_of_a_unit_are_the_same_word_on_both_sides()
    {
        // The book writes «الكيلو غرام»; the corrected statement «الكيلوجرام»: same unit. The false statement pairs it with time.
        var falseStatement = new QuizCandidate("f", QuizKind.TrueFalse, "ar", "الكيلوجرام وحدة قياس الزمن", [], "false", UnitsQuote, Corrected: "الكيلوجرام وحدة قياس الكتلة");
        var check = await CheckAsync(falseStatement, Chat("false", UnitsQuote), book: UnitsBook, query: "وحدات قياس الكتلة والزمن");
        Assert.True(check.Confirmed, check.Reason);
    }

    // ---- F2: a wrong option is "also correct" only when the book prints its own words with the question's words ------------------

    [Fact]
    public async Task F2_a_distractor_sharing_only_a_short_stem_with_the_book_is_not_taken_as_printed()
    {
        // «الوحدوي» shares only the short stem «وحد» with «الوحدات»: it is a different word.
        var question = new QuizCandidate("q", QuizKind.MultipleChoice, "ar", "ما الكميات الأساسية في النظام الدولي؟",
            ["الطول والكتلة والزمن", "الوحدوي", "البادئات"], "1",
            "الكميات الأساسية في النظام الدولي هي الطول ووحدته المتر والكتلة ووحدتها الكيلوغرام والزمن ووحدته الثانية");
        var check = await CheckAsync(question, Chat("1", "الكميات الأساسية في النظام الدولي هي الطول ووحدته المتر"), query: "الكميات الأساسية في النظام الدولي");
        Assert.True(check.Confirmed, check.Reason);
    }

    [Fact]
    public async Task F2_a_second_answer_the_book_prints_with_the_question_is_refused()
    {
        // Both «المتر» and «الكيلوغرام» are printed with «وحده» in the same sentence of the book: two defensible answers.
        var question = new QuizCandidate("q", QuizKind.MultipleChoice, "ar", "ما وحدة الكتلة في النظام الدولي؟",
            ["الكيلوغرام", "المتر", "الأمبير"], "1",
            "الكميات الأساسية في النظام الدولي هي الطول ووحدته المتر والكتلة ووحدتها الكيلوغرام والزمن ووحدته الثانية");
        var check = await CheckAsync(question, Chat("1", "الكميات الأساسية في النظام الدولي هي الطول ووحدته المتر"), query: "وحدة الكتلة في النظام الدولي");
        Assert.Equal("a wrong option is also printed with the question's words", check.Reason);
    }

    [Fact]
    public async Task F2_a_distractor_in_another_spelling_is_still_found()
    {
        // The book prints «بالجرام» (gram) as a metric mass unit too; the distractor is written «الغرام»: the same unit, a second correct answer.
        const string book = "الدرس الأول: الكتلة. في النظام المتري تقاس الكتلة بالكيلو غرام وبالجرام، ويقاس الطول بالمتر. وتقاس المسافات الكبيرة بالكيلومتر.";
        const string quote = "في النظام المتري تقاس الكتلة بالكيلو غرام وبالجرام";
        var question = new QuizCandidate("q", QuizKind.MultipleChoice, "ar", "بأي مما يلي تقاس الكتلة في النظام المتري؟", ["الكيلوغرام", "الغرام", "الثانية"], "1", quote);
        var check = await CheckAsync(question, Chat("1", quote), book: book, query: "وحدة الكتلة في النظام المتري");
        Assert.Equal("a wrong option is also printed with the question's words", check.Reason);
    }

    [Fact]
    public void F2_exact_word_matching_rules()
    {
        Assert.True(QuizKeyRules.Match("كيلوغرام", "كيلوغرام"));
        Assert.False(QuizKeyRules.Match("وحدو", "وحد"));                  // short stems are never stretched
        Assert.False(QuizKeyRules.Match("اول", "اولي"));
        Assert.True(QuizKeyRules.Covered("كيلوغرام", "والكيلو غرام (kg) للكتلة"));   // spelling unified on the book side
        Assert.True(QuizKeyRules.Restates("الجرام", ["كتل"], "يعتمد الغرام (g) للكتلة"));
        Assert.False(QuizKeyRules.Restates("المتر", ["كتل"], "المتر للمسافة"));        // the option without the question's word
    }

    [Fact]
    public void F2_number_words_are_compared_by_value()
    {
        Assert.False(QuizKeyRules.Restates("عشرة", QuizKeyRules.KeyTerms("الوحدات"), "في القرن التاسع عشر اعتمدت وحدات القياس"));   // 19 is not 10
        Assert.True(QuizKeyRules.Restates("تسعة عشر", QuizKeyRules.KeyTerms("الوحدات"), "في القرن التاسع عشر اعتمدت وحدات القياس"));
        Assert.True(QuizKeyRules.AnswerInQuote("سبعة", "وهي سبع وحدات تستخدم في قياس الكميات"));
        Assert.True(QuizKeyRules.AnswerInQuote("7", "وهي سبع وحدات"));
        Assert.False(QuizKeyRules.AnswerInQuote("خمسة", "وهي سبع وحدات"));
        Assert.Contains(19, QuizKeyRules.NumberWords("القرن التاسع عشر"));
        Assert.DoesNotContain(10, QuizKeyRules.NumberWords("القرن التاسع عشر"));
    }
}