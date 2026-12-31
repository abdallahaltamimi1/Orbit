using Microsoft.Extensions.Logging.Abstractions;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Ingestion;
using Orbit.Ai.Knowledge;
using Orbit.Ai.Retrieval;
using Orbit.Ai.Security;

namespace Orbit.Ai.Tests;

/// <summary>
/// Educational AI Phase 1 (security review): text from a source that is not national curriculum must never be sent to a non-local
/// embedding provider - in ingestion, in retrieval (query + vectors) and in the teacher-document verifier. A national textbook may.
/// </summary>
public class EmbeddingPrivacyTests
{
    /// <summary>An embedding provider that counts what it is asked to embed. <paramref name="local"/> says whether it stays in-house.</summary>
    private sealed class CountingEmbedder(bool local) : IEmbeddingProvider
    {
        public int Calls, Texts;
        public string Name => local ? "in-house" : "hosted";
        public bool IsLocal => local;
        public string DefaultModel => "test";
        public Task<EmbeddingResult> EmbedAsync(IReadOnlyList<string> inputs, string? model = null, CancellationToken ct = default)
        {
            Calls++; Texts += inputs.Count;
            return Task.FromResult(new EmbeddingResult(inputs.Select(_ => new float[] { 1, 0, 0 }).ToList(), "test", Name, TimeSpan.Zero));
        }
    }

    private static IngestionService Ingest(SqliteKnowledgeStore store, IEmbeddingProvider embedder) =>
        new([new PlainTextExtractor()], store, T.Opts(o => o.Ollama.EmbeddingModel = "m"), NullLogger<IngestionService>.Instance, embedder);

    [Fact] public void The_rule_allows_curriculum_anywhere_and_private_text_only_in_house()
    {
        var local = new CountingEmbedder(true);
        var hosted = new CountingEmbedder(false);
        Assert.False(EmbeddingPrivacy.MayEmbed(null, [SourceScope.Curriculum]));
        Assert.True(EmbeddingPrivacy.MayEmbed(local, [SourceScope.School, SourceScope.TeacherPrivate]));
        Assert.True(EmbeddingPrivacy.MayEmbed(hosted, [SourceScope.Curriculum, SourceScope.Curriculum]));
        Assert.False(EmbeddingPrivacy.MayEmbed(hosted, [SourceScope.Curriculum, SourceScope.School]));
        Assert.False(EmbeddingPrivacy.MayEmbed(hosted, [SourceScope.TeacherPrivate]));
        Assert.False(EmbeddingPrivacy.MayEmbed(hosted, [SourceScope.TeacherOnly]));
    }

    [Fact] public async Task A_hosted_provider_never_receives_a_private_school_document_at_ingestion()
    {
        var hosted = new CountingEmbedder(false);
        var store = new SqliteKnowledgeStore(":memory:");
        var result = await Ingest(store, hosted).IngestAsync(T.SchoolAdminA, T.Source("policy", scope: SourceScope.School, school: "schoolA"), T.Text(T.ArabicPhysics), "policy.txt");
        Assert.True(result.ChunkCount > 0);
        Assert.Equal(0, hosted.Calls);                       // nothing left the building
        Assert.Equal(0, result.EmbeddedCount);
        Assert.Null(result.Version.EmbeddingModel);
        Assert.Contains(result.Warnings, w => w.Contains("not local") && w.Contains("lexical"));
    }

    [Fact] public async Task A_hosted_provider_may_embed_a_national_textbook()
    {
        var hosted = new CountingEmbedder(false);
        var store = new SqliteKnowledgeStore(":memory:");
        var result = await Ingest(store, hosted).IngestAsync(T.Admin, T.Source("textbook"), T.Text(T.ArabicPhysics), "textbook.txt");
        Assert.True(hosted.Calls > 0 && result.EmbeddedCount > 0);
        // Step 5: the version records the embedding PROVIDER's model (for Ollama this is the configured Orbit:Ai:Ollama:EmbeddingModel).
        Assert.Equal("test", result.Version.EmbeddingModel);
    }

    [Fact] public async Task An_in_house_provider_still_embeds_a_private_school_document()
    {
        var local = new CountingEmbedder(true);
        var store = new SqliteKnowledgeStore(":memory:");
        var result = await Ingest(store, local).IngestAsync(T.SchoolAdminA, T.Source("policy", scope: SourceScope.School, school: "schoolA"), T.Text(T.ArabicPhysics), "policy.txt");
        Assert.True(local.Calls > 0 && result.EmbeddedCount > 0);
    }

    [Fact] public async Task Retrieval_does_not_send_the_question_to_a_hosted_provider_when_private_sources_are_searched()
    {
        // Vectors exist (made in-house), but the searching provider is hosted: the question must stay home and retrieval falls back to words.
        var (store, _, _) = await T.SeedAsync(scope: SourceScope.School, school: "schoolA", emb: new CountingEmbedder(true), cfg: o => o.Ollama.EmbeddingModel = "m");
        var hosted = new CountingEmbedder(false);
        var retriever = new HybridRetriever(store, T.Opts(o => o.Ollama.EmbeddingModel = "m"), hosted);
        var result = await retriever.RetrieveAsync("ما هي الأرقام المعنوية؟", new RetrievalFilter(T.Student));
        Assert.Equal(0, hosted.Calls);
        Assert.Equal("lexical", result.Mode);
        Assert.NotEmpty(result.Chunks);                      // still answerable from the words
    }

    [Fact] public async Task Retrieval_may_use_a_hosted_provider_for_national_curriculum_only()
    {
        var (store, _, _) = await T.SeedAsync(emb: new CountingEmbedder(true), cfg: o => o.Ollama.EmbeddingModel = "m");
        var hosted = new CountingEmbedder(false);
        var retriever = new HybridRetriever(store, T.Opts(o => o.Ollama.EmbeddingModel = "m"), hosted);
        var result = await retriever.RetrieveAsync("ما هي الأرقام المعنوية؟", new RetrievalFilter(T.Student));
        Assert.Equal(1, hosted.Calls);
        Assert.Equal("hybrid", result.Mode);
    }
}
