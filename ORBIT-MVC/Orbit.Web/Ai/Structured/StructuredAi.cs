using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Providers;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Chat;
using Orbit.Web.Ai.Entitlement;

namespace Orbit.Web.Ai.Structured;

/// <summary>How a request to a model ended. Only Done has a value.</summary>
public enum AiOutcome { Done, Off, Unavailable, NotVerified, Limit, Busy }

/// <summary>One question to a model whose answer must be a JSON object of a fixed form.</summary>
/// <param name="Kind">Chooses the model (Orbit:Ai:Providers:Routes) and the quota.</param>
/// <param name="Messages">What each model is sent. A model outside ORBIT can be given less than a local one.</param>
/// <param name="Check">The server's own check: the value, or the reason why the answer is refused. The bool says that it is the last attempt.</param>
public sealed record StructuredTask<T>(EducationalTask Kind, ResponseSchema Schema, int MaxTokens, Func<ChatCandidate, List<ChatMessage>> Messages, Func<ChatCandidate, string, bool, (T? Value, string Problem)> Check) where T : class
{
    /// <summary>True for a text that must not leave ORBIT, for example because it names a person. Without this rule nothing is sent to a model outside.</summary>
    public Func<string, bool>? Forbidden { get; init; }
    /// <summary>Whether an accepted answer costs the person a use. Reading a request is free; the finished text is charged.</summary>
    public bool Charge { get; init; }
    public TimeSpan Total { get; init; } = TimeSpan.FromSeconds(110);
    public TimeSpan PerCall { get; init; } = TimeSpan.FromSeconds(60);
    /// <summary>Called when an answer has arrived and its check begins.</summary>
    public Func<Task>? Checking { get; init; }
}

public sealed record StructuredAnswer<T>(T? Value, AiOutcome Outcome, string? Model = null) where T : class;

/// <summary>
/// The shared way to ask a model for a checked, structured answer. AI Reports use it to read a request and to write the text; another feature adds only its own
/// schema, its own check and its own privacy rule:
/// <code>
/// quota -> model 1 -> JSON -> Check -> value
///             |        '- refused: sent back once with the reason
///             '- does not answer: model 2, or no value, and the caller uses its own rules
/// </code>
/// It never decides who may see what. The caller checks the role first, and treats the value as a proposal and not as a permission.
/// </summary>
public sealed class StructuredAi(ChatFallbacks models, AiFeatureGate feature, IAiQuotaPolicy quota, IAiUsageConfirmation confirmation, IAiUsageLog usage, ChatCapacity capacity, TimeProvider clock, ILogger<StructuredAi> log)
{
    private const int Attempts = 2, LongestReply = 6000;

    /// <summary>The models this task may use, the best one first. Empty when AI is off.</summary>
    /// <param name="outside">The feature's own answer to: may this person's data go to a model outside ORBIT?</param>
    public List<ChatCandidate> Candidates(EducationalTask kind, bool outside) => feature.IsEnabled ? models.For(kind.ToString()).Where(m => m.IsLocal || outside).ToList() : [];

    /// <summary>Only an accepted answer is charged. The usage log gets the status and the time, never a text.</summary>
    public async Task<StructuredAnswer<T>> AskAsync<T>(AiPrincipal who, IReadOnlyList<ChatCandidate> candidates, StructuredTask<T> task, CancellationToken ct) where T : class
    {
        if (candidates.Count == 0) return new(null, AiOutcome.Off);
        if (!await quota.TryConsumeAsync(who, task.Kind, ct)) return new(null, AiOutcome.Limit);
        if (!capacity.TryEnter()) return new(null, AiOutcome.Busy);
        var (watch, status) = (Stopwatch.StartNew(), AnswerStatus.Error);
        string? model = null;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(task.Total);
            foreach (var candidate in candidates)
            {
                try
                {
                    var messages = task.Messages(candidate);
                    for (var attempt = 0; attempt < Attempts; attempt++)
                    {
                        // The last look before anything leaves ORBIT. A school can also have put a person's name into the name of a class.
                        if (!candidate.IsLocal && (task.Forbidden is null || messages.Any(m => task.Forbidden(m.Content)))) throw new AiProviderException(AiErrorKind.Rejected, "orbit", "The text may name a person and was not sent.");
                        var reply = await candidate.Provider.ChatAsync(new ChatRequest(messages, Temperature: 0, MaxOutputTokens: task.MaxTokens, Timeout: task.PerCall, Schema: task.Schema, Purpose: task.Kind.ToString()), limit.Token);
                        model = reply.Model;
                        if (task.Checking is not null) await task.Checking();
                        var (value, problem) = reply.Truncated ? (null, "the reply was cut off. Be shorter.") : task.Check(candidate, reply.Text, attempt == Attempts - 1);
                        if (value is not null)
                        {
                            status = AnswerStatus.Grounded;
                            if (task.Charge) await confirmation.ConfirmSuccessfulUseAsync(who, task.Kind, ct);
                            return new(value, AiOutcome.Done, model);
                        }
                        messages.Add(new ChatMessage(ChatRole.Assistant, reply.Text.Length > LongestReply ? "(too long)" : reply.Text));
                        messages.Add(new ChatMessage(ChatRole.User, $"Not accepted: {problem} Send the whole JSON again, corrected."));
                    }
                    status = AnswerStatus.Rejected;
                    break;
                }
                // The time limit, or the provider. What was asked is not logged.
                catch (Exception ex) when (!ct.IsCancellationRequested && ex is (OperationCanceledException or AiProviderException))
                {
                    var kind = (ex as AiProviderException)?.Kind ?? AiErrorKind.Timeout;
                    status = kind is AiErrorKind.Timeout or AiErrorKind.Cancelled ? AnswerStatus.Timeout : AnswerStatus.ProviderUnavailable;
                    log.LogWarning("Structured AI ({Task}): a model did not answer ({Kind}, local: {Local}).", task.Schema.Name, kind, candidate.IsLocal);
                    if (limit.IsCancellationRequested) break;
                }
            }
            return new(null, status == AnswerStatus.Rejected ? AiOutcome.NotVerified : AiOutcome.Unavailable, model);
        }
        catch (Exception ex) when (ct.IsCancellationRequested && ex is (OperationCanceledException or AiProviderException))
        {
            status = AnswerStatus.Cancelled;
            throw new OperationCanceledException("The person stopped the work.", ex, ct);
        }
        finally
        {
            capacity.Leave();
            try { await usage.RecordAsync(new AiUsageEntry(who.UserId, who.SchoolId, who.Role, task.Kind, status, model, watch.Elapsed, 1, clock.GetUtcNow()), CancellationToken.None); }
            catch (Exception ex) { log.LogWarning(ex, "The usage row of a structured AI request could not be saved."); }   // a missing log row must not cost the person the answer
        }
    }

    // Unknown fields and numbers in place of names are refused, so an answer holds nothing that was not asked for.
    private static readonly JsonSerializerOptions Read = new() { PropertyNameCaseInsensitive = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, Converters = { new JsonStringEnumConverter(allowIntegerValues: false) } };

    /// <summary>The JSON object in an answer; null when it does not have exactly the form of T.</summary>
    public static T? Parse<T>(string text) where T : class
    {
        var (start, end) = (text.IndexOf('{'), text.LastIndexOf('}'));   // some models put the object in a code fence
        try { return start < 0 || end <= start ? null : JsonSerializer.Deserialize<T>(text[start..(end + 1)], Read); }
        catch (JsonException) { return null; }
    }

    /// <summary>The values of a closed list, for the "enum" of a schema.</summary>
    public static string Values<T>() where T : struct, Enum => Values(Enum.GetNames<T>());
    public static string Values(IEnumerable<string> names) => string.Join(',', names.Select(n => JsonSerializer.Serialize(n)));
}
