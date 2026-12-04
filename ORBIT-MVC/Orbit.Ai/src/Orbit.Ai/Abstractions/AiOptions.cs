namespace Orbit.Ai.Abstractions;

/// <summary>Bound from the "Orbit:Ai" configuration section. Contains no secrets: the local provider needs none.</summary>
public sealed class AiOptions
{
    public const string SectionName = "Orbit:Ai";
    public OllamaOptions Ollama { get; set; } = new();
    public RagOptions Rag { get; set; } = new();
}

public sealed class OllamaOptions
{
    public string BaseUrl { get; set; } = "http://localhost:11434";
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
