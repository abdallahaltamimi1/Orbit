using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Providers.Hosted;
using Orbit.Ai.Rag;

namespace Orbit.Ai.Tests;

/// <summary>
/// Groq json_validate_failed (run 20261219-153915, 3 of 5 structured preparations): the Prepare schema as sent is strict-mode compatible,
/// one failed generation is generated again within MaxRetries, and nothing invalid is ever accepted. Fake HTTP only: no network, no key.
/// </summary>
public class StructuredSchemaCompatibilityTests
{
    private static readonly string[] Fields = ["Outcomes", "PriorKnowledge", "EngagementTeacher", "EngagementLearner", "ExplanationTeacher",
        "ExplanationLearner", "ElaborationTeacher", "ElaborationLearner", "ClosingTeacher", "ClosingLearner"];
    private const string Ok = """{"choices":[{"message":{"content":"{\"Outcomes\":[\"x\"]}"},"finish_reason":"stop"}],"usage":{"prompt_tokens":10,"completion_tokens":5}}""";
    private const string SchemaFailed = """{"error":{"message":"Generated JSON does not match the expected schema.","type":"invalid_request_error","code":"json_validate_failed"}}""";

    private static OpenAiCompatibleChatProvider Groq(FakeHandler h, int maxRetries = 1) =>
        new("groq-schema-" + Guid.NewGuid().ToString("N"), new HttpClient(h),
            new HostedProviderOptions { Kind = "openai-compatible", BaseUrl = "https://api.groq.com/openai/v1", Model = "openai/gpt-oss-120b", ApiKeySetting = "GROQ_API_KEY",
                StructuredOutput = true, MaxRetries = maxRetries, Timeout = TimeSpan.FromSeconds(10) },
            () => "k", NullLogger<OpenAiCompatibleChatProvider>.Instance) { Pacer = new TokenPacer(0) };

    private static ChatRequest Req(bool schema = true) =>
        new([new ChatMessage(ChatRole.User, "q")], MaxOutputTokens: 900, Schema: schema ? KeyedDocument.Schema(Fields) : null);

    [Fact] public async Task The_prepare_schema_sent_to_groq_meets_strict_mode_rules()
    {
        string? body = null;
        var h = new FakeHandler(async (r, ct) => { body = await r.Content!.ReadAsStringAsync(ct); return FakeHandler.Json(Ok); });
        await Groq(h).ChatAsync(Req());
        var format = JsonNode.Parse(body!)!["response_format"]!;
        Assert.Equal("json_schema", (string?)format["type"]);
        Assert.True((bool)format["json_schema"]!["strict"]!);
        Assert.Matches("^[A-Za-z0-9_-]{1,64}$", (string?)format["json_schema"]!["name"]);
        // Strict mode: every object lists all its properties as required and forbids others; no keyword outside the strict subset.
        void Check(JsonNode? node)
        {
            if (node is JsonObject obj)
            {
                if ((string?)obj["type"] == "object")
                {
                    Assert.False((bool)obj["additionalProperties"]!);
                    var required = obj["required"]!.AsArray().Select(x => (string)x!).ToHashSet();
                    Assert.True(obj["properties"]!.AsObject().Select(p => p.Key).ToHashSet().SetEquals(required));
                }
                foreach (var keyword in new[] { "minItems", "maxItems", "minimum", "maximum", "minLength", "maxLength", "pattern", "format" })
                    Assert.False(obj.ContainsKey(keyword), keyword);
                foreach (var child in obj) Check(child.Value);
            }
            else if (node is JsonArray array) foreach (var item in array) Check(item);
        }
        Check(format["json_schema"]!["schema"]);
    }

    [Fact] public async Task One_schema_rejected_generation_is_generated_again_and_the_valid_one_returned()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json(h0++ == 0 ? SchemaFailed : Ok, h0 == 1 ? HttpStatusCode.BadRequest : HttpStatusCode.OK)));
        var reply = await Groq(h).ChatAsync(Req());
        Assert.Equal(2, h.Calls);
        Assert.True(reply.Structured);
        Assert.Equal("""{"Outcomes":["x"]}""", reply.Text);
    }
    private int h0;

    [Fact] public async Task Repeated_schema_failures_end_as_an_error_after_the_retry_budget()
    {
        var h = new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json(SchemaFailed, HttpStatusCode.BadRequest)));
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => Groq(h).ChatAsync(Req()));
        Assert.Equal(AiErrorKind.BadResponse, ex.Kind);
        Assert.Equal(2, h.Calls);   // first generation + one retry (MaxRetries 1)
        var none = new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json(SchemaFailed, HttpStatusCode.BadRequest)));
        await Assert.ThrowsAsync<AiProviderException>(() => Groq(none, maxRetries: 0).ChatAsync(Req()));
        Assert.Equal(1, none.Calls);
    }

    [Theory]
    [InlineData("""{"error":{"code":"invalid_request_error","message":"bad"}}""", true)]    // another 400 is not retried
    [InlineData(SchemaFailed, false)]                                                       // no schema in the request: not retried
    public async Task Other_bad_requests_are_not_retried(string error, bool schema)
    {
        var h = new FakeHandler((_, _) => Task.FromResult(FakeHandler.Json(error, HttpStatusCode.BadRequest)));
        await Assert.ThrowsAsync<AiProviderException>(() => Groq(h).ChatAsync(Req(schema)));
        Assert.Equal(1, h.Calls);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ar")]
    public void The_format_note_names_the_schema_shape_and_keeps_the_content_rules(string language)
    {
        var note = KeyedDocument.FormatNote(language);
        Assert.Contains("JSON", note);
        Assert.Contains("\"evidence\"", note);
        Assert.Contains("\"source\"", note);
        Assert.Contains("\"fact\"", note);
        if (language == "ar") Assert.True(note.Count(c => c >= '\u0600' && c <= '\u06FF') > note.Length / 3);
    }
}

public class FormatNotePlacementTests
{
    [Fact] public void The_note_is_added_to_the_last_user_message_only()
    {
        var messages = new[] { new ChatMessage(ChatRole.System, "rules"), new ChatMessage(ChatRole.User, "first"), new ChatMessage(ChatRole.Assistant, "a"), new ChatMessage(ChatRole.User, "PREPARE lesson: force.  ") };
        var result = RagService.WithFormatNote(messages, "NOTE");
        Assert.Equal(4, result.Count);
        Assert.Equal(["rules", "first", "a"], result.Take(3).Select(m => m.Content));
        Assert.Equal("PREPARE lesson: force.\n\nNOTE", result[3].Content);
        Assert.Equal(ChatRole.User, result[3].Role);
    }

    [Fact] public void Without_a_user_message_the_note_becomes_one()
    {
        var result = RagService.WithFormatNote([new ChatMessage(ChatRole.System, "rules")], "NOTE");
        Assert.Equal(2, result.Count);
        Assert.Equal(new ChatMessage(ChatRole.User, "NOTE"), result[1]);
    }
}
