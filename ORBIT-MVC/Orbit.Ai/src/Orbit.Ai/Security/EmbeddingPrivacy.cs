using Orbit.Ai.Abstractions;
using Orbit.Ai.Knowledge;

namespace Orbit.Ai.Security;

/// <summary>
/// One rule for every place the engine sends source TEXT to an embedding provider (ingestion, retrieval, and the teacher-document
/// verifier): text from a source that is not national curriculum (school material, teacher-private or teacher-only documents)
/// may only go to a provider that stays inside ORBIT's own infrastructure (<see cref="IEmbeddingProvider.IsLocal"/>).
///
/// This is the embedding counterpart of the chat rule in <c>RagService</c> ("a non-local chat provider never sees non-curriculum
/// chunks"). Today the only provider is the local Ollama, so nothing changes; the rule exists so that adding a hosted provider later
/// cannot silently send private school material out through the embedding side.
///
/// Example: a hosted embedding provider may embed a national textbook, but a school's own policy document is left without vectors
/// (retrieval for it is then lexical only) instead of being sent away.
/// </summary>
public static class EmbeddingPrivacy
{
    /// <summary>True when <paramref name="provider"/> may receive text from sources of the given scopes.</summary>
    public static bool MayEmbed(IEmbeddingProvider? provider, IEnumerable<SourceScope> scopes) =>
        provider is not null && (provider.IsLocal || scopes.All(scope => scope == SourceScope.Curriculum));
}
