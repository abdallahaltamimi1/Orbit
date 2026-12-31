using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Lessons;
using Orbit.Ai.Rag;
using Orbit.Ai.Retrieval;

namespace Orbit.Ai.Tests;

/// <summary>
/// A lesson as typed parts, from the answer to the finished lesson, without a network. The answer is the real one of the request of 2026-12-23
/// (tests/fixtures), changed where a test needs a mistake; the sources were written for that request.
/// </summary>
public class StructuredLessonTests
{
    private static readonly JsonNode Fixture = JsonNode.Parse(new StreamReader(typeof(StructuredLessonTests).Assembly.GetManifestResourceStream("structured-lesson-20261223")!).ReadToEnd())!;
    private static string[] Sources => Fixture["sources"]!.AsArray().Select(x => x!.ToString()).ToArray();
    private static JsonNode Reply() => JsonNode.Parse(Fixture["reply"]!.ToString())!;

    private static readonly LessonDesign Design = new("الكثافة والطفو", 45, ["Inquiry"], [new("Engage", 5), new("Investigate", 18), new("Explain", 12), new("Apply", 6), new("Close", 4)],
        InvestigatesFirst: true, Predicts: true, ExplainsFirst: false, CustomTitle: false, Unit: null, AvailableResources: null, Diagrams: true, Homework: true, Wish: null);

    private static bool IsReview(ChatRequest x) => x.Messages[0].Content.StartsWith(RagService.ReviewRequest, StringComparison.Ordinal);
    private static bool IsCorrection(ChatRequest x) => x.Messages[^1].Content.Contains("failed ORBIT's checks");

    /// <summary>A provider that writes nested JSON, as the tested hosted model does.</summary>
    private sealed class JsonChat(Func<ChatRequest, ChatResponse> reply, bool nested = true, bool local = true) : IChatModelProvider
    {
        public string Name => "json";
        public bool IsLocal => local;
        public ProviderCapabilities Capabilities => new(local, StructuredOutputSupport.JsonSchema, true, true, true, NestedJson: nested);
        public List<ChatRequest> Requests { get; } = [];
        public Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken ct = default) { Requests.Add(request); return Task.FromResult(reply(request)); }
        public async IAsyncEnumerable<string> StreamAsync(ChatRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default) { await Task.Yield(); yield break; }
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken ct = default) => Task.FromResult(new ProviderHealth(true, "json", [], null));
    }

    private static ChatResponse Said(string text, bool cut = false) => new(text, "fake-model", "json", TimeSpan.FromMilliseconds(5), 10, 10, cut);

    /// <summary>The search decides the numbers of the sources, so the numbers of the recorded answer are moved to the same texts here.</summary>
    private static string Numbered(string json, ChatRequest request)
    {
        var prompt = string.Join('\n', request.Messages.Select(x => x.Content));
        var order = Sources.Select((x, i) => (Number: i + 1, At: prompt.IndexOf(x[..40], StringComparison.Ordinal))).OrderBy(x => x.At).Select(x => x.Number).ToList();
        return Regex.Replace(json, @"(""source"":\s*)([1-3])\b", x => x.Groups[1].Value + (order.IndexOf(int.Parse(x.Groups[2].Value)) + 1));
    }

    private static string Text(JsonNode node) => node.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private static async Task<(AiAnswer Answer, JsonChat Chat)> Ask(JsonNode lesson, Func<int, string>? review = null, Func<ChatRequest, string>? correction = null, ILessonRules? rules = null,
        bool cut = false, bool nested = true, string? raw = null, bool local = true, Action<AiOptions>? settings = null)
    {
        var store = new SqliteKnowledgeStore(":memory:");
        var opts = T.Opts();
        settings?.Invoke(opts.Value);
        for (var i = 0; i < Sources.Length; i++)
            await new IngestionService([new PlainTextExtractor()], store, opts, NullLogger<IngestionService>.Instance).IngestAsync(T.Admin, T.Source("s" + (i + 1)), T.Text(Sources[i]), $"s{i}.txt");
        var reviews = 0;
        var chat = new JsonChat(r => IsReview(r) ? Said(review?.Invoke(++reviews) ?? "NONE") : IsCorrection(r) ? Said(Numbered(correction?.Invoke(r) ?? "{}", r)) : Said(raw ?? Numbered(Text(lesson), r), cut), nested, local);
        var answer = await new RagService(new HybridRetriever(store, opts), chat, opts, NullLogger<RagService>.Instance)
            .AskAsync(new AiRequest(T.Teacher, EducationalTask.TeacherLessonPlan, "CREATE lesson: density.", "Physics", "9", "ar",
                RetrievalQuery: "الكثافة والطفو كتلة الجسم وحجمه", Design: Design with { Rules = rules }));
        return (answer, chat);
    }

    private static GeneratedLesson Lesson(AiAnswer answer) { Assert.True(answer.IsSuccess, string.Join(" ", answer.Warnings)); return answer.Lesson!.Lesson; }

    private const string Exact = "كثافة المادة النقية لا تتغير بتغير حجم القطعة عند ثبات درجة الحرارة.";

    /// <summary>The recorded lesson without the parts that the checks refuse, so a test sees only its own mistake.</summary>
    private static JsonNode Clean()
    {
        var lesson = Reply();
        lesson["definitions"]!.AsArray().RemoveAt(2);
        lesson["definitions"]!.AsArray().RemoveAt(1);
        lesson["summary"]!.AsArray().RemoveAt(2);
        lesson["objectives"]![0]!["text"] = "يذكر الطالب تعريف الكثافة.";
        return lesson;
    }

    private static string Corrected(string list, string id, JsonNode part) { var copy = part.DeepClone(); copy["id"] = id; return Text(new JsonObject { [list] = new JsonArray(copy) }); }

    // ---- The recorded answer --------------------------------------------------------------------------------------------------------------

    [Fact] public async Task The_recorded_answer_becomes_typed_parts_with_ORBITs_own_verdicts()
    {
        var (answer, chat) = await Ask(Reply());
        var lesson = Lesson(answer);
        var verdicts = answer.Lesson!.Verdicts;
        Assert.Equal(lesson.Items().Select(x => x.Id), verdicts.Keys);
        // A definition that is the source's own sentence is verified with exactly that sentence.
        Assert.True(verdicts["def-1"].Verified);
        Assert.Equal("الكثافة هي كتلة وحدة الحجم من المادة", verdicts["def-1"].Evidence!.Sentence.TrimEnd('.'));
        // "the amount of matter in a body" is in no source, although the sentence the model quotes is real.
        Assert.False(verdicts["def-2"].Verified);
        Assert.Null(verdicts["def-2"].Evidence);
        Assert.Contains(answer.Findings, x => x.Rule == ContentFinding.Statement && x.Text.Contains("كمية المادة"));
        // "the space of a body": refused, and the teacher is told.
        Assert.DoesNotContain(lesson.Definitions, x => x.Term == "الحجم");
        Assert.Contains(answer.Findings, x => x.Rule == ContentFinding.LeftOut && x.Text.Contains("حيز الجسم"));
        // The separators that stood in front of the analysis questions are gone.
        Assert.All(lesson.Activities[0].Analysis, x => Assert.StartsWith("م", x.Replace("كيف", "م")));
        Assert.Equal(answer.Lesson.Requests, chat.Requests.Count);
        Assert.NotNull(chat.Requests[0].Schema);
        Assert.Equal(TimeSpan.FromSeconds(240), chat.Requests[0].Timeout);
    }

    [Fact] public async Task A_task_or_an_objective_is_never_called_verified()
    {
        var (answer, _) = await Ask(Clean());
        var verdicts = answer.Lesson!.Verdicts;
        Assert.All(Lesson(answer).Items().Where(x => x is GeneratedObjective or GeneratedPhase or GeneratedSupport or GeneratedDiagram or GeneratedQuestion), x => Assert.False(verdicts[x.Id].Verified));
        // One step of the example is worked out and names no source, so the whole example is not called verified.
        Assert.False(verdicts["example-1"].Verified);
    }

    // ---- What a model may not decide ---------------------------------------------------------------------------------------------------------

    [Fact] public async Task A_status_the_model_writes_has_no_effect()
    {
        var lesson = Clean();
        lesson["verified"] = true;
        lesson["explanations"]!.AsArray().Add(JsonNode.Parse("""{"text":"تتكون السحب من قطرات صغيرة من الماء.","objectives":["O1"],"source":{"source":1,"quote":"تتكون السحب من قطرات صغيرة من الماء."},"verified":true,"status":"Verified","approved":true}"""));
        var (answer, _) = await Ask(lesson);
        var claimed = Lesson(answer).Explanations.SingleOrDefault(x => x.Text.Contains("السحب"));
        if (claimed is not null) { Assert.False(answer.Lesson!.Verdicts[claimed.Id].Verified); Assert.Null(answer.Lesson.Verdicts[claimed.Id].Evidence); }
        Assert.Contains(answer.Findings, x => x.Text.Contains("السحب"));
    }

    [Theory]
    [InlineData("هذا ليس JSON")]
    [InlineData("{\"sourcesCoverTopic\": true, \"objectives\": [")]
    [InlineData("[]")]
    [InlineData("{\"sourcesCoverTopic\": \"yes\"}")]
    [InlineData("{\"sourcesCoverTopic\": true}")]
    public async Task An_answer_that_is_not_the_asked_structure_gives_no_lesson(string raw)
    {
        var (answer, chat) = await Ask(Reply(), raw: raw);
        Assert.Equal(AnswerStatus.Error, answer.Status);
        Assert.Null(answer.Lesson);
        Assert.Contains(RagService.UnreadableLesson, answer.Warnings);
        // It is not repaired, and nothing more is asked.
        Assert.Single(chat.Requests);
    }

    [Fact] public async Task An_answer_cut_off_at_the_limit_gives_no_lesson_even_when_it_can_be_read()
    {
        var (answer, _) = await Ask(Reply(), cut: true);
        Assert.Contains(RagService.UnreadableLesson, answer.Warnings);
    }

    [Fact] public async Task Sources_about_something_else_give_no_lesson()
    {
        var lesson = Reply();
        lesson["sourcesCoverTopic"] = false;
        Assert.Equal(AnswerStatus.NoRelevantSources, (await Ask(lesson)).Answer.Status);
    }

    [Fact] public async Task A_provider_without_nested_JSON_is_asked_for_text_as_before()
    {
        var (answer, chat) = await Ask(Reply(), nested: false, raw: "لا شيء");
        Assert.Null(answer.Lesson);
        Assert.Null(chat.Requests[0].Schema);
        Assert.Contains(chat.Requests[0].Messages, x => x.Content.Contains("CREATE lesson: density."));
    }

    // ---- How long a lesson may take ------------------------------------------------------------------------------------------------------------

    private static void Hosted(AiOptions x) => (x.Providers.HostedAllowed, x.Providers.HostedTextbookTransmissionApproved, x.Providers.HostedUserTextApproved) = (true, true, true);

    [Fact] public async Task The_time_limits_of_a_lesson_come_from_the_settings_and_are_240_seconds_by_default()
    {
        Assert.Equal((TimeSpan.FromSeconds(240), TimeSpan.FromSeconds(240)), (new LessonGenerationOptions().GenerationTimeout, new LessonGenerationOptions().TextTimeout));
        var right = Clean()["rules"]![0]!;
        var (_, typed) = await Ask(WithWrongRule(), correction: _ => Corrected("rules", "rule-1", right), local: false, settings: x => { Hosted(x); x.Lessons.GenerationTimeout = TimeSpan.FromSeconds(200); });
        Assert.Equal(TimeSpan.FromSeconds(200), typed.Requests[0].Timeout);
        Assert.Equal(TimeSpan.FromSeconds(200), Assert.Single(typed.Requests, IsCorrection).Timeout);
        // A short review keeps the short limit of its provider.
        Assert.All(typed.Requests.Where(IsReview), x => Assert.Null(x.Timeout));
        var (_, text) = await Ask(Reply(), nested: false, raw: "لا شيء", local: false, settings: x => { Hosted(x); x.Lessons.TextTimeout = TimeSpan.FromSeconds(210); });
        Assert.Equal(TimeSpan.FromSeconds(210), text.Requests[0].Timeout);
    }

    [Fact] public async Task The_local_model_keeps_its_own_time_limit()
    {
        var (_, chat) = await Ask(Reply(), nested: false, raw: "لا شيء");
        Assert.Null(chat.Requests[0].Timeout);
    }

    // ---- Reading ----------------------------------------------------------------------------------------------------------------------------

    private static LessonReading Read(Action<JsonNode> change) { var lesson = Reply(); change(lesson); return GeneratedLessonReader.Read(Text(lesson), 3); }

    [Fact] public void Structure_problems_belong_to_one_part()
    {
        var reading = Read(x =>
        {
            x["rules"]![0]!["source"]!["source"] = 9;
            x["questions"]![0]!["objective"] = "O9";
            x["questions"]![2]!["answer"] = "إجابة أخرى";
            x["definitions"]![1]!.AsObject().Remove("meaning");
            x["explanations"]![0]!["objectives"] = new JsonArray("O1", "O8");
        });
        Assert.Contains(reading.Problems, x => x is { ItemId: "rule-1", Rule: LessonRule.UnknownSource });
        Assert.Contains(reading.Problems, x => x is { ItemId: "q-1", Rule: LessonRule.UnknownObjective });
        Assert.Contains(reading.Problems, x => x is { ItemId: "q-3", Rule: LessonRule.BadKey });
        Assert.Contains(reading.Problems, x => x is { ItemId: "def-2", Rule: LessonRule.Malformed });
        Assert.Equal(4, reading.Problems.Count);
        // The others keep their ids: nothing moves up.
        Assert.Equal(["def-1", "def-3"], reading.Lesson!.Definitions.Select(x => x.Id));
        Assert.Equal(["O1"], reading.Lesson.Explanations[0].Objectives);
    }

    [Fact] public void Two_objectives_with_one_key_are_a_problem_and_a_repeated_part_is_kept_once()
    {
        var reading = Read(x => { x["objectives"]![1]!["key"] = "O1"; x["summary"]!.AsArray().Add(x["summary"]![0]!.DeepClone()); });
        Assert.Contains(reading.Problems, x => x is { ItemId: "obj-2", Rule: LessonRule.Duplicate });
        Assert.Equal(3, reading.Lesson!.Summary.Count);
    }

    [Fact] public void A_hint_that_says_the_answer_is_removed()
    {
        var reading = Read(x => x["questions"]![1]!["hint"] = "تذكر أن ρ = m / V في المصدر");
        Assert.Equal("", reading.Lesson!.Questions[1].Hint);
    }

    [Fact] public void A_choice_is_kept_in_the_words_of_its_option()
    {
        var at = Reply()["questions"]!.AsArray().ToList().FindIndex(x => x!["kind"]!.ToString() == "MC");
        var reading = Read(x => x["questions"]![at]!["answer"] = x["questions"]![at]!["answer"] + ".");
        var question = reading.Lesson!.Questions[at];
        Assert.Contains(question.Answer, question.Options);
    }

    [Fact] public void The_schema_leaves_no_field_open_and_a_correction_names_only_the_failed_parts()
    {
        static void Strict(JsonNode? node)
        {
            if (node is JsonArray list) { foreach (var x in list) Strict(x); return; }
            if (node is not JsonObject x1) return;
            if (x1["type"]?.ToString() == "object" && x1["properties"] is JsonObject fields)
            {
                Assert.False(x1["additionalProperties"]!.GetValue<bool>());
                Assert.Equal(fields.Select(x => x.Key).Order(), x1["required"]!.AsArray().Select(x => x!.ToString()).Order());
            }
            foreach (var x in x1) Strict(x.Value);
        }
        Strict(JsonNode.Parse(LessonSchema.Lesson(Design).Json));
        Assert.DoesNotContain("verified", LessonSchema.Lesson(Design).Json, StringComparison.OrdinalIgnoreCase);
        var correction = JsonNode.Parse(LessonSchema.Correction(Design, new Dictionary<string, IReadOnlyList<string>> { ["rules"] = ["rule-2"] }).Json)!;
        Strict(correction);
        Assert.Equal(["rules"], correction["properties"]!.AsObject().Select(x => x.Key));
        Assert.Contains("rule-2", correction.ToJsonString());
    }

    // ---- Evidence -----------------------------------------------------------------------------------------------------------------------------

    private static List<RetrievedChunk> Passages(params string[] texts) => texts.Select((x, i) => new RetrievedChunk(new Chunk { Id = "c" + i, SourceId = "s", Version = 1, PageStart = 1, PageEnd = 1, Ordinal = i, Text = x }, T.Source("s"), 1, 1, 1)).ToList();

    [Fact] public void From_a_quotation_of_several_sentences_the_one_that_says_it_is_named()
    {
        var passages = Passages(Sources[0] + " " + Sources[1]);
        var found = EvidenceLocator.Find(Exact, 1, new(1, "تقاس الكتلة بوحدة الغرام (g)، ويقاس الحجم بوحدة السنتيمتر المكعب (cm³)، فتكون وحدة الكثافة غرامًا لكل سنتيمتر مكعب (g/cm³). " + Exact), passages);
        Assert.Equal(Exact.TrimEnd('.'), found!.Sentence.TrimEnd('.'));
    }

    [Fact] public void An_invented_or_changed_quotation_is_no_evidence()
    {
        var passages = Passages(Sources[0]);
        Assert.False(EvidenceLocator.Find(Exact, 1, new(1, "كثافة المادة النقية تتغير بتغير حجم القطعة."), passages)?.Quoted ?? false);
        Assert.Null(EvidenceLocator.Find("تتكون السحب من قطرات صغيرة من الماء.", 1, new(1, "تتكون السحب من قطرات صغيرة من الماء."), passages));
        Assert.Null(EvidenceLocator.Find(Exact, 4, new(4, Exact), passages));
        // The opposite of the sentence is not supported by it.
        Assert.Null(EvidenceLocator.Find("كثافة المادة النقية تتغير بتغير حجم القطعة عند ثبات درجة الحرارة.", 1, new(1, Exact), passages));
    }

    [Fact] public void Evidence_works_the_same_in_English()
    {
        var passages = Passages("Roots take in water from the soil. Leaves make food with sunlight. A plant without light does not grow.");
        Assert.Equal("Leaves make food with sunlight", EvidenceLocator.Find("Leaves make food with sunlight.", 1, null, passages)!.Sentence.TrimEnd('.'));
        Assert.True(EvidenceLocator.IsPrinted("take in water from the soil", 1, Passages("Roots are take in water from the soil."), "Roots"));
        Assert.False(EvidenceLocator.IsPrinted("Plants grow in the dark.", 1, Passages("It is wrong that plants grow in the dark.")));
        Assert.False(EvidenceLocator.IsPrinted("A plant grows quickly.", 1, Passages("A plant grows quickly unless it is dry.")));
    }

    // ---- Correction ---------------------------------------------------------------------------------------------------------------------------

    private static JsonNode WithWrongRule() { var lesson = Clean(); lesson["rules"]![0]!["text"] = Exact.Replace("لا تتغير", "تتغير"); return lesson; }

    [Fact] public async Task Only_the_failed_part_is_corrected_and_every_other_part_stays_the_same()
    {
        var right = Clean()["rules"]![0]!;
        var (before, _) = await Ask(Clean());
        var (answer, chat) = await Ask(WithWrongRule(), correction: _ => Corrected("rules", "rule-1", right));
        var request = Assert.Single(chat.Requests, IsCorrection);
        Assert.Contains("rule-1", request.Messages[^1].Content);
        Assert.DoesNotContain("rule-2", request.Messages[^1].Content);
        Assert.Equal(["rules"], JsonNode.Parse(request.Schema!.Json)!["properties"]!.AsObject().Select(x => x.Key));
        Assert.Equal(["rule-1"], answer.Lesson!.Corrected);
        Assert.True(answer.Lesson.Verdicts["rule-1"].Verified);
        Assert.Equal(before.Lesson!.Lesson.Items().Select(x => (x.Id, string.Join('|', x.Lines()))), Lesson(answer).Items().Select(x => (x.Id, string.Join('|', x.Lines()))));
    }

    [Fact] public async Task A_correction_cannot_touch_a_part_that_was_not_asked_for()
    {
        var both = new JsonObject { ["rules"] = new JsonArray(), ["explanations"] = new JsonArray() };
        var (rule, other) = (Clean()["rules"]![0]!.DeepClone(), Clean()["explanations"]![0]!.DeepClone());
        (rule["id"], other["id"], other["text"]) = ("rule-1", "exp-1", "نص بديل");
        both["rules"]!.AsArray().Add(rule); both["explanations"]!.AsArray().Add(other);
        var (answer, _) = await Ask(WithWrongRule(), correction: _ => Text(both));
        Assert.DoesNotContain(Lesson(answer).Explanations, x => x.Text == "نص بديل");
    }

    [Fact] public async Task A_part_that_stays_wrong_is_left_out_after_two_corrections_and_the_teacher_is_told()
    {
        var wrong = WithWrongRule()["rules"]![0]!;
        var (answer, chat) = await Ask(WithWrongRule(), correction: _ => Corrected("rules", "rule-1", wrong));
        Assert.Equal(2, chat.Requests.Count(IsCorrection));
        Assert.DoesNotContain(Lesson(answer).Rules, x => x.Id == "rule-1");
        Assert.Contains(answer.Findings, x => x.Rule == ContentFinding.LeftOut && x.Text.Contains("تتغير بتغير حجم القطعة"));
        // The verified parts are still there, and the number of requests has a limit.
        Assert.True(answer.Lesson!.Verdicts["exp-1"].Verified);
        Assert.InRange(chat.Requests.Count, 1, 6);
    }

    [Fact] public async Task A_correction_that_makes_a_doubted_part_worse_is_not_used()
    {
        var worse = WithWrongRule()["rules"]![0]!;
        // The review doubts the first line it reads that is this rule; the "correction" then says the opposite of the source.
        var (answer, _) = await Ask(Clean(), review: n => "LINE 1: changed meaning", correction: r => r.Messages[^1].Content.Contains("rule-1") ? Corrected("rules", "rule-1", worse) : "{}");
        Assert.Contains(Lesson(answer).Rules, x => x.Text.Contains("لا تتغير"));
        Assert.Contains(answer.Findings, x => x.Rule == ContentFinding.Statement);
    }

    /// <summary>A classroom rule that is never content with one part, so that part is always sent back.</summary>
    private sealed class NeverContent(string id, bool blocks) : ILessonRules
    {
        public GeneratedLesson Complete(GeneratedLesson lesson, bool arabic) => lesson;
        public IReadOnlyList<ItemProblem> Check(GeneratedLesson lesson, bool arabic) =>
            lesson.Items().Where(x => x.Id == id).Select(x => new ItemProblem(id, LessonRule.UnclearExample, "make it clearer", Blocks: blocks, Text: "this part")).ToList();
    }

    [Fact] public async Task A_correction_is_asked_for_with_the_rules_of_its_fields_only()
    {
        var (_, chat) = await Ask(Clean(), rules: new NeverContent("example-1", false));
        var first = chat.Requests.First(x => !IsReview(x) && !IsCorrection(x)).Messages[^1].Content.ReplaceLineEndings("\n").Split('\n');
        var sent = chat.Requests.First(IsCorrection).Messages[^1].Content.ReplaceLineEndings("\n").Split('\n');
        Assert.Contains(first.Single(x => x.StartsWith("examples: ", StringComparison.Ordinal)), sent);
        Assert.DoesNotContain(sent, x => x.StartsWith("activities: ", StringComparison.Ordinal) || x.StartsWith("questions: ", StringComparison.Ordinal));
        var (_, other) = await Ask(Clean(), rules: new NeverContent("experiment-1", false));
        Assert.Contains(first.Single(x => x.StartsWith("activities: ", StringComparison.Ordinal)), other.Requests.First(IsCorrection).Messages[^1].Content.ReplaceLineEndings("\n").Split('\n'));
    }

    [Theory]
    [InlineData("steps")]
    [InlineData("materials")]
    [InlineData("dependent")]
    [InlineData("resultsColumns")]
    public async Task A_correction_that_loses_a_part_of_the_activity_is_not_used_and_the_kept_one_is_not_verified(string field)
    {
        var poorer = Clean()["activities"]![0]!.DeepClone();
        var list = poorer[field]!.AsArray();
        // The same step twice is one step.
        if (field == "steps") { list.RemoveAt(2); list[1] = list[0]!.DeepClone(); } else list.Clear();
        var (answer, _) = await Ask(Clean(), correction: _ => Corrected("activities", "experiment-1", poorer), rules: new NeverContent("experiment-1", false));
        var kept = Assert.Single(Lesson(answer).Activities);
        Assert.Equal((3, 3, 1, 3), (kept.Steps.Count, kept.Materials.Count, kept.Dependent.Count, kept.ResultsColumns.Count));
        Assert.DoesNotContain("experiment-1", answer.Lesson!.Corrected);
        Assert.False(answer.Lesson.Verdicts["experiment-1"].Verified);
        Assert.Contains(answer.Findings, x => x.ItemId == "experiment-1");
    }

    [Fact] public async Task A_correction_that_copies_the_source_into_the_example_is_not_used()
    {
        var copied = Clean()["examples"]![0]!.DeepClone();
        var step = copied["steps"]![1]!.DeepClone(); step["text"] = "مثال: قطعة معدنية كتلتها 54 g وحجمها 20 cm³، فتكون كثافتها 2.7 g/cm³.";
        copied["steps"] = new JsonArray(step);
        var (answer, _) = await Ask(Clean(), correction: _ => Corrected("examples", "example-1", copied), rules: new NeverContent("example-1", false));
        Assert.Equal(3, Assert.Single(Lesson(answer).Examples).Steps.Count);
        Assert.False(answer.Lesson!.Verdicts["example-1"].Verified);
        Assert.Contains(answer.Findings, x => x.ItemId == "example-1");
        // When the original may not be kept either, nothing is.
        (answer, _) = await Ask(Clean(), correction: _ => Corrected("examples", "example-1", copied), rules: new NeverContent("example-1", true));
        Assert.Empty(Lesson(answer).Examples);
        Assert.Contains(answer.Findings, x => x.Rule == ContentFinding.LeftOut);
    }

    [Fact] public async Task A_correction_may_still_leave_out_one_wrong_step()
    {
        var shorter = Clean()["activities"]![0]!.DeepClone(); shorter["steps"]!.AsArray().RemoveAt(2);
        var (answer, _) = await Ask(Clean(), correction: _ => Corrected("activities", "experiment-1", shorter), rules: new NeverContent("experiment-1", false));
        Assert.Equal(2, Assert.Single(Lesson(answer).Activities).Steps.Count);
        Assert.False(answer.Lesson!.Verdicts["experiment-1"].Verified);
    }

    [Fact] public async Task A_doubt_that_did_not_fit_in_the_first_correction_gets_its_own_in_the_second()
    {
        var lesson = Clean();
        // Ten paraphrases, so the review's doubts are not answered by the source's own words.
        for (var i = 0; i < 10; i++)
            lesson["explanations"]!.AsArray().Add(JsonNode.Parse($$$"""{"text":"نقيس الكتلة بميزان قبل غمر الجسم في الماء حتى لا يؤثر الماء العالق في قراءة المجموعة {{{"أبجدهوزحطي"[i]}}}{{{"أبجدهوزحطي"[i]}}}{{{"أبجدهوزحطي"[i]}}}.","objectives":["O1"],"source":{"source":2,"quote":""}}"""));
        var (answer, chat) = await Ask(lesson, review: n => n == 1 ? string.Join('\n', Enumerable.Range(1, 40).Select(x => $"LINE {x}: changed meaning")) : "NONE",
            correction: r => { var id = Regex.Match(r.Messages[^1].Content, @"exp-\d+").Value; return Corrected("explanations", id, JsonNode.Parse("""{"text":"الكثافة هي كتلة وحدة الحجم من المادة.","objectives":["O1"],"source":{"source":1,"quote":""}}""")!); });
        var rounds = chat.Requests.Where(IsCorrection).Select(x => Regex.Matches(x.Schema!.Json, @"[a-z]+-\d+").Select(y => y.Value).ToHashSet()).ToList();
        Assert.Equal(2, rounds.Count);
        Assert.Equal(8, rounds[0].Count);
        Assert.NotEmpty(rounds[1]);
        Assert.Empty(rounds[1].Intersect(rounds[0]));
        // What is still open names the part it is about.
        Assert.All(answer.Findings.Where(x => x.Rule == ContentFinding.Statement), x => Assert.Contains(x.ItemId!, answer.Lesson!.Verdicts.Keys));
    }

    [Fact] public async Task A_lesson_with_too_many_wrong_parts_is_refused_as_a_whole()
    {
        var lesson = Clean();
        for (var i = 0; i < 7; i++)
            lesson[i < 4 ? "explanations" : "summary"]!.AsArray().Add(JsonNode.Parse($$$"""{"text":"كثافة المادة رقم {{{i + 2}}} تساوي {{{i + 31}}} g/cm³.","objectives":[],"source":{"source":1,"quote":""}}"""));
        var (answer, chat) = await Ask(lesson);
        Assert.Equal(AnswerStatus.NoRelevantSources, answer.Status);
        Assert.Contains(answer.Warnings, x => x.Contains("discarded"));
        Assert.InRange(chat.Requests.Count, 1, 6);
    }

    [Fact] public async Task A_conclusion_no_source_states_is_taken_out_and_the_activity_stays()
    {
        var lesson = Clean();
        lesson["activities"]![0]!["conclusion"] = "تزداد كثافة الماء كلما زاد عدد الأجسام فيه.";
        lesson["activities"]![0]!["source"] = JsonNode.Parse("""{"source":0,"quote":""}""");
        var (answer, _) = await Ask(lesson);
        var activity = Assert.Single(Lesson(answer).Activities);
        Assert.Equal("", activity.Conclusion);
        Assert.Equal(3, activity.Steps.Count);
        Assert.Contains(answer.Findings, x => x.Rule == ContentFinding.LeftOut && x.Text.Contains("تزداد كثافة الماء"));
    }

    [Fact] public async Task An_objective_that_is_left_out_takes_its_question_and_links_with_it()
    {
        var (answer, _) = await Ask(Reply());
        var lesson = Lesson(answer);
        var keys = lesson.Objectives.Select(x => x.Key).ToHashSet();
        Assert.All(lesson.Questions, x => Assert.Contains(x.Objective, keys));
        Assert.All(lesson.Explanations.SelectMany(x => x.Objectives), x => Assert.Contains(x, keys));
    }

    // ---- Answers that are given away ------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("نتيجة القياس 4.07 m وفيها ثلاثة أرقام معنوية.", "كم عدد الأرقام المعنوية في القياس؟", "الصفر بين رقمين معنوي.", "في القياس 3 أرقام معنوية.", true)]
    [InlineData("The reading 4.07 m has three significant figures.", "How many significant figures does it have?", "A zero between digits counts.", "It has three significant figures.", true)]
    [InlineData("كتلة القطعة 54 g وحجمها 20 cm³ وكثافتها 2.7 g/cm³.", "ما كثافة القطعة؟", "54 ÷ 20 = 2.7 g/cm³", "الكثافة 2.7 g/cm³", true)]
    [InlineData("كتلة القطعة 54 g وحجمها 20 cm³.", "ما كثافة القطعة؟", "54 ÷ 20 = 2.7 g/cm³", "الكثافة 2.7 g/cm³", false)]
    [InlineData("A skater pushes a wall with a force of 50 N.", "How large is the force of the wall on the skater?", "The two forces are equal.", "The wall pushes back with 50 N.", false)]
    [InlineData("نتيجة القياس 4.07 m.", "كم عدد الأرقام المعنوية في القياس؟", "الصفر بين رقمين معنوي.", "ثلاثة أرقام معنوية.", false)]
    public void An_answer_in_the_situation_is_found_by_its_value(string given, string question, string step, string answer, bool leak) =>
        Assert.Equal(leak, AnswerLeak.InSituation(given, question, [step], answer));
}
