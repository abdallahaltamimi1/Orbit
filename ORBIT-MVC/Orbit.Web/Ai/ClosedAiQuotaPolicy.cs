using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;

namespace Orbit.Web.Ai;

/// <summary>
/// The quota policy used until real limits exist. It refuses every request ("fail closed").
///
/// Why: AI requests cost real CPU/GPU time. Until the product owner decides the Free/Pro limits and Step 5.2.8 implements
/// them, no workflow may consume AI by accident. The step that adds the first AI workflow must register a real policy in
/// place of this one (or change this class) as part of its own approval.
/// </summary>
public sealed class ClosedAiQuotaPolicy : IAiQuotaPolicy
{
    public Task<bool> TryConsumeAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default)
        => Task.FromResult(false);
}
