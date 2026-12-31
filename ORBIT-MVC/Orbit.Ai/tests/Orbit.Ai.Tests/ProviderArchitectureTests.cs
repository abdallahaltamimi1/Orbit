using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Providers;
using Orbit.Ai.Providers.Ollama;
using Orbit.Ai.Rag;
using Orbit.Ai.Retrieval;
using Orbit.Ai.Security;

namespace Orbit.Ai.Tests;

/// <summary>
/// Step 5: provider-independent architecture. Configuration-driven selection and routing, capabilities, structured output with a text
/// fallback, normalized finish reasons and errors, and the privacy guards for hosted providers. Simulated providers only: no model, no network.
/// </summary>
public class ProviderArchitectureTests
{
    /// <summary>A configurable stand-in for any provider (local or hosted, text-only or schema-enforcing).</summary>
    private sealed class SimulatedProvider(string name, bool isLocal, StructuredOutputSupport structured = StructuredOutputSupport.None) : IChatModelProvider
    {
        public Func<ChatRequest, string> Reply { get; init; } = _ => "text [S1]";
        public Exception? Throw { get; init; }
        public bool Truncate { get; init; }
        public List<ChatRequest> Requests { get; } = [];
        public string Name => name;
        public bool IsLocal => isLocal;
        public ProviderCapabilities Capabilities => new(isLocal, structured, ReportsTruncation: true);
        public Task<ChatResponse> ChatAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            if (Throw is not null) throw Throw;
            return Task.FromResult(new ChatResponse(Reply(request), name + "-model", name, TimeSpan.FromMilliseconds(1), 10, 10, Truncate)
                { Structured = request.Schema is not null && structured == StructuredOutputSupport.JsonSchema, Finish = Truncate ? FinishReason.Length : FinishReason.Stop });
        }
        public async IAsyncEnumerable<string> StreamAsync(ChatRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        { yield return (await ChatAsync(request, cancellationToken)).Text; }
        public Task<ProviderHealth> CheckHealthAsync(CancellationToken cancellationToken = default) => Task.FromResult(new ProviderHealth(true, null, [], null));
    }

    private static ServiceProvider Services(Action<AiOptions> configure, params (string Key, IChatModelProvider Provider)[] keyed)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddOrbitAi(configure);
        foreach (var (key, provider) in keyed) services.AddKeyedSingleton(key, provider);
        return services.BuildServiceProvider();
    }

    // ---- Selection and routing -----------------------------------------------------------------------------------------

    [Fact] public void The_default_configuration_is_exactly_the_local_ollama_provider()
    {
        using var sp = Services(_ => { });
        var chat = sp.GetRequiredService<IChatModelProvider>();
        Assert.IsType<OllamaProvider>(chat);
        Assert.True(chat.IsLocal);
        Assert.Equal(StructuredOutputSupport.JsonSchema, chat.Capabilities.StructuredOutput);
    }

    [Fact] public void An_unknown_provider_name_stops_the_application()
    {
        using var sp = Services(o => o.Providers.Chat = "nobody");
        var ex = Assert.Throws<InvalidOperationException>(() => sp.GetRequiredService<IChatModelProvider>());
        Assert.Contains("nobody", ex.Message);
    }

    [Fact] public void A_hosted_provider_needs_the_explicit_switch()
    {
        var hosted = new SimulatedProvider("hosted", isLocal: false);
        using (var blocked = Services(o => o.Providers.Chat = "hosted", ("hosted", hosted)))
            Assert.Contains("HostedAllowed", Assert.Throws<InvalidOperationException>(() => blocked.GetRequiredService<IChatModelProvider>()).Message);
        using (var blockedRoute = Services(o => o.Providers.Routes["TeacherLessonPlan"] = "hosted", ("hosted", hosted)))
            Assert.Throws<InvalidOperationException>(() => blockedRoute.GetRequiredService<IChatModelProvider>());
        using var allowed = Services(o => { o.Providers.Chat = "hosted"; o.Providers.HostedAllowed = true; }, ("hosted", hosted));
        Assert.Same(hosted, allowed.GetRequiredService<IChatModelProvider>());
    }

    [Fact] public async Task Requests_are_routed_by_task_and_the_privacy_view_is_per_task()
    {
        var hosted = new SimulatedProvider("hosted", isLocal: false, StructuredOutputSupport.JsonSchema);
        var local = new SimulatedProvider("local", isLocal: true);
        using var sp = Services(o => { o.Providers.Chat = "local"; o.Providers.Routes["TeacherLessonPlan"] = "hosted"; o.Providers.HostedAllowed = true; },
            ("hosted", hosted), ("local", local));
        var chat = Assert.IsType<RoutingChatProvider>(sp.GetRequiredService<IChatModelProvider>());
        Assert.False(chat.IsLocal);                       // conservative overall answer
        Assert.False(chat.IsLocalFor("TeacherLessonPlan"));
        Assert.True(chat.IsLocalFor("Chat"));
        Assert.True(chat.IsLocalFor(null));
        Assert.Equal(StructuredOutputSupport.JsonSchema, chat.CapabilitiesFor("TeacherLessonPlan").StructuredOutput);
        Assert.Equal(StructuredOutputSupport.None, chat.CapabilitiesFor("Chat").StructuredOutput);
        await chat.ChatAsync(new ChatRequest([new ChatMessage(ChatRole.User, "x")], Purpose: "TeacherLessonPlan"));
        await chat.ChatAsync(new ChatRequest([new ChatMessage(ChatRole.User, "x")], Purpose: "Chat"));
        await chat.ChatAsync(new ChatRequest([new ChatMessage(ChatRole.User, "x")]));
        Assert.Single(hosted.Requests);
        Assert.Equal(2, local.Requests.Count);
    }

    // ---- Ollama: schema, finish reasons -------------------------------------------------------------------------------

    private static OllamaProvider Ollama(FakeHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://localhost:11434/") }, T.Opts(), NullLogger<OllamaProvider>.Instance);

    [Fact] public async Task Ollama_sends_the_schema_as_format_and_normalizes_the_finish_reason()
    {
        string? body = null;
        var handler = new FakeHandler(async (request, ct) =>
        {
            body = await request.Content!.ReadAsStringAsync(ct);
            return FakeHandler.Json("{\"message\":{\"content\":\"{}\"},\"done\":true,\"done_reason\":\"length\",\"prompt_eval_count\":5,\"eval_count\":7}");
        });
        var schema = KeyedDocument.Schema(["Outcomes"]);
        var response = await Ollama(handler).ChatAsync(new ChatRequest([new ChatMessage(ChatRole.User, "x")], Schema: schema));
        using var sent = JsonDocument.Parse(body!);
        Assert.Equal(JsonValueKind.Object, sent.RootElement.GetProperty("format").ValueKind);
        Assert.True(sent.RootElement.GetProperty("format").GetProperty("properties").TryGetProperty("evidence", out _));
        Assert.True(response.Truncated);
        Assert.Equal(FinishReason.Length, response.Finish);
        Assert.True(response.Structured);

        var plain = new FakeHandler(async (request, ct) =>
        {
            body = await request.Content!.ReadAsStringAsync(ct);
            return FakeHandler.Json("{\"message\":{\"content\":\"hi\"},\"done\":true,\"done_reason\":\"stop\"}");
        });
        var text = await Ollama(plain).ChatAsync(new ChatRequest([new ChatMessage(ChatRole.User, "x")]));
        Assert.DoesNotContain("\"format\"", body);   // no schema, no format: the text request is unchanged
        Assert.Equal(FinishReason.Stop, text.Finish);
        Assert.False(text.Structured);
    }

    [Fact] public async Task An_invalid_schema_is_refused_before_anything_is_sent()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json("{}")));
        var ex = await Assert.ThrowsAsync<AiProviderException>(() =>
            Ollama(handler).ChatAsync(new ChatRequest([new ChatMessage(ChatRole.User, "x")], Schema: new ResponseSchema("bad", "{not json"))));
        Assert.Equal(AiErrorKind.Rejected, ex.Kind);
        Assert.Equal(0, handler.Calls);
    }

    [Fact] public void A_response_marked_truncated_later_reports_the_length_finish_reason()
    {
        var response = new ChatResponse("x", "m", "p", TimeSpan.Zero, null, null, false) with { Truncated = true };
        Assert.Equal(FinishReason.Length, response.Finish);
        Assert.Equal(FinishReason.Unknown, new ChatResponse("x", "m", "p", TimeSpan.Zero, null, null, false).Finish);
    }

    // ---- Structured keyed documents ----------------------------------------------------------------------------------

    private static readonly string[] Fields = ["Outcomes", "PriorKnowledge"];

    [Fact] public void The_schema_requires_every_field_and_the_evidence_and_allows_nothing_else()
    {
        using var schema = JsonDocument.Parse(KeyedDocument.Schema(Fields).Json);
        var root = schema.RootElement;
        Assert.False(root.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(["Outcomes", "PriorKnowledge", "evidence"], root.GetProperty("required").EnumerateArray().Select(x => x.GetString()!).ToArray());
        Assert.Equal(3, root.GetProperty("properties").GetProperty("Outcomes").GetProperty("maxItems").GetInt32());
    }

    [Fact] public void Json_becomes_exactly_the_keyed_text_format()
    {
        const string json = """{"Outcomes":["Calculate force.","- Explain mass."],"PriorKnowledge":"Units of length.","evidence":[{"source":2,"fact":"Force is measured in newtons [S9]."}]}""";
        Assert.Equal("Outcomes: - Calculate force.\n- Explain mass.\nPriorKnowledge: - Units of length.\nEvidence:\n- [S2] Force is measured in newtons.",
            KeyedDocument.ToText(json, Fields));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"Outcomes":["a"],"evidence":[{"source":1,"fact":"f"}]}""")]                                        // missing field
    [InlineData("""{"Outcomes":[],"PriorKnowledge":["p"],"evidence":[{"source":1,"fact":"f"}]}""")]                     // empty field
    [InlineData("""{"Outcomes":["a","b","c","d"],"PriorKnowledge":["p"],"evidence":[{"source":1,"fact":"f"}]}""")]      // too many points
    [InlineData("""{"Outcomes":["a"],"PriorKnowledge":["p"],"evidence":[]}""")]                                         // no evidence
    [InlineData("""{"Outcomes":["a"],"PriorKnowledge":["p"],"evidence":[{"source":0,"fact":"f"}]}""")]                  // invalid source number
    [InlineData("""{"Outcomes":["a"],"PriorKnowledge":["p"],"evidence":[{"source":1,"fact":"[S1]"}]}""")]               // fact is only a marker
    [InlineData("""{"Outcomes":["Evidence: x"],"PriorKnowledge":["p"],"evidence":[{"source":1,"fact":"f"}]}""")]        // label injection
    [InlineData("""{"Outcomes":[3],"PriorKnowledge":["p"],"evidence":[{"source":1,"fact":"f"}]}""")]                    // not a string
    [InlineData("""{"Outcomes":["a"],"PriorKnowledge":["p"],"evidence":[{"source":1,"fact":"f"}""")]                    // cut off
    public void Malformed_structured_answers_are_unreadable(string json) => Assert.Null(KeyedDocument.ToText(json, Fields));

    // ---- Through the engine: structured output never bypasses validation; hosted privacy guards --------------------------

    private const string Book = "Newton's second law: force equals mass times acceleration, F = m a. Force is measured in newtons (N). Mass is measured in kilograms.";
    private const string GoodJson = """{"Outcomes":["Calculate force from mass and acceleration."],"evidence":[{"source":1,"fact":"Force is measured in newtons (N)."},{"source":1,"fact":"Force equals mass times acceleration, F = m a."}]}""";
    private const string GoodText = "Outcomes: - Calculate force from mass and acceleration.\nEvidence:\n- [S1] Force is measured in newtons (N).\n- [S1] Force equals mass times acceleration, F = m a.";

    private static async Task<(RagService Rag, SimulatedProvider Chat)> EngineAsync(SimulatedProvider chat, Action<AiOptions> configure,
        SourceScope scope = SourceScope.Curriculum)
    {
        var store = new SqliteKnowledgeStore(":memory:");
        var opts = T.Opts(configure);
        var ingest = new Orbit.Ai.Ingestion.IngestionService([new Orbit.Ai.Ingestion.PlainTextExtractor()], store, opts, NullLogger<Orbit.Ai.Ingestion.IngestionService>.Instance);
        await ingest.IngestAsync(scope == SourceScope.Curriculum ? T.Admin : T.SchoolAdminA,
            T.Source("book", lang: "en", scope: scope, school: scope == SourceScope.Curriculum ? null : "schoolA"), T.Text(Book), "book.txt");
        return (new RagService(new HybridRetriever(store, opts), chat, opts, NullLogger<RagService>.Instance), chat);
    }

    private static AiRequest Prepare(bool structured, Orbit.Ai.Security.AiPrincipal? who = null) =>
        new(who ?? T.Teacher, EducationalTask.TeacherLessonPlan, "PREPARE lesson: force.", "Physics", "9", "en", RetrievalQuery: "force mass acceleration newtons",
            RequestOwnsStructure: true, StructuredFields: structured ? ["Outcomes"] : null);

    [Fact] public async Task A_structured_answer_is_verified_exactly_like_the_same_text_answer()
    {
        var (textRag, _) = await EngineAsync(new SimulatedProvider("text", true) { Reply = _ => GoodText }, _ => { });
        var (jsonRag, json) = await EngineAsync(new SimulatedProvider("json", true, StructuredOutputSupport.JsonSchema) { Reply = r => r.Schema is null ? GoodText : GoodJson },
            o => o.Providers.StructuredOutput = true);
        var fromText = await textRag.AskAsync(Prepare(false));
        var fromJson = await jsonRag.AskAsync(Prepare(true));
        Assert.Equal(AnswerStatus.Grounded, fromText.Status);
        Assert.Equal(AnswerStatus.Grounded, fromJson.Status);
        Assert.Equal(fromText.Text, fromJson.Text);
        Assert.Equal(fromText.Evidence?.Count, fromJson.Evidence?.Count);
        Assert.NotNull(json.Requests.Single().Schema);
        Assert.Equal("TeacherLessonPlan", json.Requests.Single().Purpose);
    }

    [Fact] public async Task A_structured_request_ends_its_last_user_message_with_the_json_format_note_and_a_text_request_does_not()
    {
        var (jsonRag, json) = await EngineAsync(new SimulatedProvider("json", true, StructuredOutputSupport.JsonSchema) { Reply = r => r.Schema is null ? GoodText : GoodJson },
            o => o.Providers.StructuredOutput = true);
        var (textRag, text) = await EngineAsync(new SimulatedProvider("text", true) { Reply = _ => GoodText }, _ => { });
        Assert.Equal(AnswerStatus.Grounded, (await jsonRag.AskAsync(Prepare(true))).Status);
        Assert.Equal(AnswerStatus.Grounded, (await textRag.AskAsync(Prepare(true))).Status);   // no schema support: text, no note
        // The note ends the request's own last user message: no extra turn, and the instruction is still in that message.
        var sent = json.Requests.Single().Messages;
        var plain = text.Requests.Single().Messages;
        Assert.Equal(plain.Count, sent.Count);
        Assert.EndsWith(KeyedDocument.FormatNote("en"), sent[^1].Content);
        Assert.StartsWith(plain[^1].Content.TrimEnd(), sent[^1].Content);
        Assert.DoesNotContain(plain, m => m.Content.Contains(KeyedDocument.FormatNote("en")));
    }

    [Fact] public async Task Structured_output_cannot_carry_an_unsupported_fact_past_the_verifier()
    {
        const string invented = """{"Outcomes":["Calculate force."],"evidence":[{"source":1,"fact":"Force is measured in newtons (N)."},{"source":1,"fact":"The speed of light is 300 m/s."}]}""";
        var (rag, _) = await EngineAsync(new SimulatedProvider("json", true, StructuredOutputSupport.JsonSchema) { Reply = _ => invented }, o => o.Providers.StructuredOutput = true);
        var answer = await rag.AskAsync(Prepare(true));
        Assert.Equal(AnswerStatus.NoRelevantSources, answer.Status);
    }

    [Fact] public async Task Malformed_or_cut_off_structured_output_is_refused_and_never_passed_on()
    {
        var (bad, _) = await EngineAsync(new SimulatedProvider("json", true, StructuredOutputSupport.JsonSchema) { Reply = _ => "{\"Outcomes\":[\"x\"]" }, o => o.Providers.StructuredOutput = true);
        var answer = await bad.AskAsync(Prepare(true));
        Assert.Equal(AnswerStatus.Error, answer.Status);
        Assert.Contains(answer.Warnings, w => w.Contains("structured", StringComparison.OrdinalIgnoreCase));
        var (cut, _) = await EngineAsync(new SimulatedProvider("json", true, StructuredOutputSupport.JsonSchema) { Reply = _ => GoodJson[..60], Truncate = true },
            o => o.Providers.StructuredOutput = true);
        Assert.Equal(AnswerStatus.Error, (await cut.AskAsync(Prepare(true))).Status);
    }

    [Fact] public async Task Without_the_switch_or_without_schema_support_the_request_stays_text()
    {
        var (off, offChat) = await EngineAsync(new SimulatedProvider("json", true, StructuredOutputSupport.JsonSchema) { Reply = _ => GoodText }, _ => { });
        Assert.Equal(AnswerStatus.Grounded, (await off.AskAsync(Prepare(true))).Status);
        Assert.Null(offChat.Requests.Single().Schema);
        var (textOnly, textChat) = await EngineAsync(new SimulatedProvider("text", true) { Reply = _ => GoodText }, o => o.Providers.StructuredOutput = true);
        Assert.Equal(AnswerStatus.Grounded, (await textOnly.AskAsync(Prepare(true))).Status);
        Assert.Null(textChat.Requests.Single().Schema);
    }

    [Fact] public async Task Textbook_passages_never_reach_a_hosted_provider_without_approval()
    {
        var (blocked, hosted) = await EngineAsync(new SimulatedProvider("hosted", false) { Reply = _ => GoodText }, _ => { });
        var refused = await blocked.AskAsync(Prepare(false));
        Assert.Equal(AnswerStatus.Rejected, refused.Status);
        Assert.Empty(hosted.Requests);
        var (approved, approvedChat) = await EngineAsync(new SimulatedProvider("hosted", false) { Reply = _ => GoodText }, o => { o.Providers.HostedTextbookTransmissionApproved = true; o.Providers.HostedUserTextApproved = true; });
        Assert.Equal(AnswerStatus.Grounded, (await approved.AskAsync(Prepare(false))).Status);
        Assert.Single(approvedChat.Requests);
    }

    [Fact] public async Task Typed_text_never_reaches_a_hosted_provider_without_its_own_approval()
    {
        var (rag, hosted) = await EngineAsync(new SimulatedProvider("hosted", false) { Reply = _ => GoodText }, o => o.Providers.HostedTextbookTransmissionApproved = true);
        Assert.Equal(AnswerStatus.Rejected, (await rag.AskAsync(Prepare(false))).Status);
        Assert.Empty(hosted.Requests);
    }

    [Fact] public async Task Private_school_material_never_reaches_a_hosted_provider_even_with_textbook_approval()
    {
        var (rag, hosted) = await EngineAsync(new SimulatedProvider("hosted", false) { Reply = _ => GoodText },
            o => { o.Providers.HostedTextbookTransmissionApproved = true; o.Providers.HostedUserTextApproved = true; }, SourceScope.School);
        var answer = await rag.AskAsync(new AiRequest(T.SchoolAdminA, EducationalTask.Explain, "force mass acceleration newtons", ResponseLanguage: "en"));
        Assert.Equal(AnswerStatus.Rejected, answer.Status);
        Assert.Empty(hosted.Requests);
    }

    [Theory]
    [InlineData(AiErrorKind.RateLimited, AnswerStatus.ProviderUnavailable)]
    [InlineData(AiErrorKind.Timeout, AnswerStatus.Timeout)]
    [InlineData(AiErrorKind.Cancelled, AnswerStatus.Cancelled)]
    [InlineData(AiErrorKind.Unavailable, AnswerStatus.ProviderUnavailable)]
    [InlineData(AiErrorKind.Unauthorized, AnswerStatus.Error)]
    [InlineData(AiErrorKind.BadResponse, AnswerStatus.Error)]
    public async Task Provider_errors_are_normalized(AiErrorKind kind, AnswerStatus expected)
    {
        var (rag, _) = await EngineAsync(new SimulatedProvider("p", true) { Throw = new AiProviderException(kind, "p", "simulated") }, _ => { });
        Assert.Equal(expected, (await rag.AskAsync(Prepare(false))).Status);
    }
}
