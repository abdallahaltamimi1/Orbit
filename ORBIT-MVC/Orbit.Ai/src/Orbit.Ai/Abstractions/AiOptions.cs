namespace Orbit.Ai.Abstractions;

/// <summary>Bound from the "Orbit:Ai" configuration section. Contains no secrets: the local provider needs none.</summary>
public sealed class AiOptions
{
    public const string SectionName = "Orbit:Ai";
    public OllamaOptions Ollama { get; set; } = new();
    public RagOptions Rag { get; set; } = new();
    public AiProviderOptions Providers { get; set; } = new();
    public LessonGenerationOptions Lessons { get; set; } = new();
}

/// <summary>
/// "Orbit:Ai:Lessons": how long a hosted model may take to write a lesson. A lesson is ten times longer than a short answer, so the provider's own
/// Timeout does not fit it. Each value covers one call with its waits and retries, not each attempt. The local model keeps Ollama:ChatTimeout.
/// </summary>
public sealed class LessonGenerationOptions
{
    /// <summary>A lesson as typed parts, and a correction of such parts.</summary>
    public TimeSpan GenerationTimeout { get; set; } = TimeSpan.FromSeconds(240);
    /// <summary>A lesson, or some of its sections, written as text: the fallback when the typed answer cannot be used.</summary>
    public TimeSpan TextTimeout { get; set; } = TimeSpan.FromSeconds(240);
}

/// <summary>
/// "Orbit:Ai:Providers" (Step 5): which chat provider answers which task. Holds NO secrets: a hosted provider reads its key from user secrets
/// or an environment variable through its own adapter, never from this object. Defaults keep today's behaviour exactly (local Ollama for everything).
/// </summary>
public sealed class AiProviderOptions
{
    /// <summary>The default chat provider: "ollama" (built in) or the name of a provider registered by the host as a keyed IChatModelProvider.</summary>
    public string Chat { get; set; } = OllamaName;
    /// <summary>Per-task overrides, keyed by EducationalTask name ("TeacherLessonPlan" -> "anthropic"). Empty: every task uses <see cref="Chat"/>.</summary>
    public Dictionary<string, string> Routes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// Providers to try, in this order, when the one of <see cref="Routes"/> or <see cref="Chat"/> cannot answer a task or may not receive its data. Used
    /// only by a task that asks for it (<see cref="Providers.ChatFallbacks"/>): today "ReportAnalysis". Empty: no second provider.
    /// </summary>
    public Dictionary<string, List<string>> Fallbacks { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>A provider that is not local (prompts leave ORBIT's infrastructure) may be selected only when this is true. Off by default.</summary>
    public bool HostedAllowed { get; set; }
    /// <summary>
    /// Curriculum (textbook) passages may be sent to a hosted provider only when this is true - a separate, explicit licensing/data decision.
    /// Private school material is never sent to a hosted provider, whatever this says.
    /// </summary>
    public bool HostedTextbookTransmissionApproved { get; set; }
    /// <summary>
    /// Text that a person typed (a question, a student's answer, a teacher's instructions) may be sent to a hosted provider only when this is
    /// true. Such text can name real students, so it needs its own decision. Off by default: the request is refused before any call.
    /// </summary>
    public bool HostedUserTextApproved { get; set; }
    /// <summary>
    /// Test accounts (ORBIT user ids) whose typed text may be sent to a hosted provider while <see cref="HostedUserTextApproved"/> stays off for
    /// everybody else. For accounts that are used with invented text only. Empty by default.
    /// </summary>
    public List<string> HostedTestUserIds { get; set; } = [];
    /// <summary>
    /// The tasks of which each role may use a hosted provider, for every signed-in account of that role ("Teacher" -> "TeacherLessonPlan"). It opens nothing
    /// else: the feature switch, the subscription, the credits and the rate limits are checked before, and the source approvals below still apply.
    /// Empty by default.
    /// </summary>
    public Dictionary<string, List<string>> HostedAccess { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// Curriculum sources (source ids) whose passages may be sent to a hosted provider while <see cref="HostedTextbookTransmissionApproved"/>
    /// stays off for every other source. For texts ORBIT owns or has permission to send. Empty by default.
    /// </summary>
    public List<string> HostedApprovedSourceIds { get; set; } = [];
    /// <summary>Ask schema-capable providers for structured JSON for keyed documents (Prepare Lesson). Off by default; text providers are unaffected.</summary>
    public bool StructuredOutput { get; set; }

    /// <summary>
    /// Step 6: hosted chat providers, keyed by the name used in <see cref="Chat"/> / <see cref="Routes"/> (for example "gemini", "groq",
    /// "openrouter"). Each entry is registered as a keyed provider; it can only be SELECTED with <see cref="HostedAllowed"/>, and it receives
    /// textbook passages only with <see cref="HostedTextbookTransmissionApproved"/>.
    /// </summary>
    public Dictionary<string, HostedProviderOptions> Hosted { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Step 6: external AI budget in US dollars. 0 (the default) means hosted entries must keep RequireFreeModel on.</summary>
    public decimal ExternalBudgetUsd { get; set; }

    public const string OllamaName = "ollama";
}

/// <summary>
/// One hosted provider (Step 6). Holds NO secret: <see cref="ApiKeySetting"/> is the NAME of the setting (user secret or environment variable)
/// that holds the key, read by the adapter on the server at call time. The key is never logged, never placed in an exception message and never
/// sent anywhere except the provider's own HTTPS endpoint.
/// </summary>
public sealed class HostedProviderOptions
{
    public const string GeminiKind = "gemini", OpenAiCompatibleKind = "openai-compatible";

    /// <summary>"gemini" (Google Gemini API generateContent) or "openai-compatible" (Groq, OpenRouter and other /chat/completions APIs).</summary>
    public string Kind { get; set; } = "";
    /// <summary>API root, for example https://generativelanguage.googleapis.com/v1beta, https://api.groq.com/openai/v1, https://openrouter.ai/api/v1.</summary>
    public string BaseUrl { get; set; } = "";
    public string Model { get; set; } = "";
    /// <summary>What people see as the author of a text, for example "NVIDIA Nemotron Super". Empty: the provider's name and the model.</summary>
    public string DisplayName { get; set; } = "";
    /// <summary>Name of the setting holding the key, for example "ORBIT_GEMINI_API_KEY". Never the key itself.</summary>
    public string ApiKeySetting { get; set; } = "";
    /// <summary>
    /// The entry may be used only by the manual evaluation tool, with invented text. While true, ORBIT refuses to start if this provider is
    /// selected for any task. Set it to false only after the model was accepted and its terms allow the intended use.
    /// </summary>
    public bool EvaluationOnly { get; set; }
    /// <summary>The model enforces JSON schemas (verified for this model in the provider's documentation). False: text contract only.</summary>
    public bool StructuredOutput { get; set; }
    /// <summary>The model also follows the nested schema of a whole lesson (tested, see docs). False: lessons are generated in text. Needs <see cref="StructuredOutput"/>.</summary>
    public bool StructuredLessons { get; set; }
    /// <summary>OpenAI-compatible only: the model accepts tools and answers with tool calls. False: ORBIT asks for tools as checked JSON instead.</summary>
    public bool ToolCalling { get; set; }
    /// <summary>
    /// Zero-cost guard (default ON). OpenRouter: only ":free" models are accepted. Any provider: a response that reports a non-zero cost stops
    /// the call with an error. It cannot see a provider-side billing switch (Gemini/Groq): use keys from accounts with no billing enabled.
    /// </summary>
    public bool RequireFreeModel { get; set; } = true;
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(3);
    /// <summary>Retries for rate limiting (429) and temporary unavailability, inside the request timeout. Never for auth or bad requests.</summary>
    public int MaxRetries { get; set; } = 1;
    /// <summary>Minimum spacing between two calls to this provider (free tiers allow few requests per minute; 3000 ms = 20 per minute).</summary>
    public int MinRequestIntervalMs { get; set; }
    /// <summary>Gemini only: thinking depth (MINIMAL, LOW, MEDIUM, HIGH). Empty: the model's default.</summary>
    public string ThinkingLevel { get; set; } = "";
    /// <summary>
    /// G1: reasoning models (Groq openai/gpt-oss-*) spend hidden reasoning tokens from the same output budget as the answer, so a 2,600-token
    /// lesson was cut off with about 1,400 characters of text (Step 6). "none" / "low" / "medium" / "high" sent as reasoning_effort (empty: not sent).
    /// </summary>
    public string ReasoningEffort { get; set; } = "";
    /// <summary>G1: sent as include_reasoning when set (Groq gpt-oss). False: the reasoning text is not returned (ORBIT never uses it).</summary>
    public bool? IncludeReasoning { get; set; }
    /// <summary>G1: extra output tokens added to the request's budget for hidden reasoning, so the visible answer keeps its full budget.</summary>
    public int ReasoningTokenAllowance { get; set; }
    /// <summary>G1: the request field for the output budget: "max_tokens" (OpenRouter, default) or "max_completion_tokens" (Groq; max_tokens is deprecated there).</summary>
    public string MaxTokensParameter { get; set; } = "max_tokens";
    /// <summary>G2: the provider's tokens-per-minute limit for this key (0: no budget pacing; provider rate-limit headers are still honoured).</summary>
    public int TokensPerMinute { get; set; }
    /// <summary>
    /// OpenAI-compatible only: a JSON object whose fields are added to the request, for switches that only one model has, for example
    /// {"chat_template_kwargs":{"enable_thinking":false}}. It cannot replace the fields ORBIT sets itself. Empty: none.
    /// </summary>
    public string ExtraBodyJson { get; set; } = "";
    /// <summary>OpenAI-compatible only: a JSON object sent as "provider" (OpenRouter routing preferences, e.g. data-policy filters). Empty: none.</summary>
    public string ProviderPreferencesJson { get; set; } = "";
    /// <summary>OpenAI-compatible only: optional attribution headers (OpenRouter "HTTP-Referer", "X-OpenRouter-Title"). Never credentials.</summary>
    public Dictionary<string, string> Headers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class OllamaOptions
{
    public string BaseUrl { get; set; } = "http://localhost:11434";
    /// <summary>
    /// Hosts other than this machine that may receive protected data (school material, system records): a server under the school's own
    /// control, reached over https. Bare host names or IP addresses only. Empty by default: only loopback is trusted, and a private network
    /// address is never trusted by itself (see <see cref="Security.ProviderLocality"/>).
    /// </summary>
    public List<string> TrustedLocalHosts { get; set; } = [];
    /// <summary>Default generation model. Selected from the benchmark; override per environment.</summary>
    public string ChatModel { get; set; } = "gemma3:4b";
    /// <summary>Embedding model. Empty means "not configured": retrieval falls back to lexical search.</summary>
    public string EmbeddingModel { get; set; } = "";
    /// <summary>Per-request ceiling for generation. CPU-only hardware is slow, so this is generous.</summary>
    public TimeSpan ChatTimeout { get; set; } = TimeSpan.FromMinutes(5);
    public TimeSpan EmbedTimeout { get; set; } = TimeSpan.FromSeconds(60);
    public TimeSpan HealthTimeout { get; set; } = TimeSpan.FromSeconds(5);
    /// <summary>How long Ollama keeps the model resident after a call (Ollama keep_alive syntax).</summary>
    public string KeepAlive { get; set; } = "5m";
    /// <summary>GPU layers to offload. 0 forces CPU (needed on the dev laptop: the MX330 triggers a CUDA PTX error). Null lets Ollama decide.</summary>
    public int? NumGpu { get; set; }
    /// <summary>Reasoning ("thinking") mode for models that support it. Off by default: gemma4:12b spent its whole token budget thinking and returned empty answers (measured), and thinking triples latency on CPU.</summary>
    public bool Think { get; set; } = false;
    public int ContextTokens { get; set; } = 4096;
    /// <summary>Simultaneous generations per Ollama endpoint. 1 on CPU-only hosts; raise only with a GPU. Waiting time counts against the request timeout.</summary>
    public int MaxConcurrentRequests { get; set; } = 1;
    public int MaxOutputTokens { get; set; } = 700;
    /// <summary>Retries for transient failures (connection refused during model load). Not applied to timeouts or cancellation.</summary>
    public int MaxRetries { get; set; } = 1;
}

public sealed class RagOptions
{
    public int ChunkTargetChars { get; set; } = 900;
    public int ChunkOverlapChars { get; set; } = 150;
    public int TopK { get; set; } = 5;
    /// <summary>Retrieval candidates before the permission-aware reranking cut.</summary>
    public int CandidatePool { get; set; } = 20;
    /// <summary>Minimum fused relevance (0..1, normalised) required before the model is allowed to answer from sources.</summary>
    public double MinRelevance { get; set; } = 0.18;
    /// <summary>Minimum fraction of distinctive question terms that must appear in the retrieved text. Guards against topical-but-unanswerable questions.</summary>
    public double MinTermCoverage { get; set; } = 0.34;
    /// <summary>Cosine similarity above which a vector hit is accepted even with weak lexical overlap (needed for cross-lingual questions). Model-specific: calibrate per embedding model.</summary>
    public double MinVectorSimilarity { get; set; } = 0.6;
    public int MaxContextChars { get; set; } = 5500;
    /// <summary>Answers whose cited sentences share less than this fraction of their content words with the cited chunks are discarded as unsupported (0 disables).</summary>
    public double MinGroundingScore { get; set; } = 0.35;
    /// <summary>Per-embedding-model cosine thresholds (key = model name without tag). Cosine scales differ per model, so one global value is wrong; values come from the Phase 5.1 benchmark.</summary>
    public Dictionary<string, double> VectorThresholds { get; set; } = new(StringComparer.OrdinalIgnoreCase) { ["bge-m3"] = 0.45, ["embeddinggemma"] = 0.30 };
}
