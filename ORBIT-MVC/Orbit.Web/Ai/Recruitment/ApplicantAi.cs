using System.Security.Claims;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Providers;
using Orbit.Ai.Providers.Ollama;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Structured;
using Orbit.Web.Recruitment;

namespace Orbit.Web.Ai.Recruitment;

/// <summary>The settings of the recruitment assistant alone. No other AI feature reads them.</summary>
public sealed class ApplicantAiOptions
{
    public const string SectionName = "Orbit:Recruitment:Ai";

    public bool Enabled { get; set; }
    /// <summary>The name of an entry in Orbit:Ai:Providers:Hosted. Its address, model and key are the ones that the other AI features use. Empty: no AI.</summary>
    public string Provider { get; set; } = "";
    /// <summary>Sending records to a model outside ORBIT needs its own approval, separate from <see cref="Enabled"/>.</summary>
    public bool ExternalAllowed { get; set; }
    /// <summary>
    /// The model that reads real applicants: normally <see cref="ApplicantAiSetup.LocalModel"/>. It must run on ORBIT's own computer. Empty: real applicants are compared
    /// by the fixed rules alone.
    /// </summary>
    public string LocalProvider { get; set; } = "";
    public TimeSpan PerCall { get; set; } = TimeSpan.FromSeconds(45);
    /// <summary>The longest time for reading all applicants of one job together.</summary>
    public TimeSpan Total { get; set; } = TimeSpan.FromSeconds(120);
    public int AtOnce { get; set; } = 3;
    /// <summary>The local model has no graphics card here and reads one applicant after the other, so it gets more time.</summary>
    public TimeSpan LocalPerCall { get; set; } = TimeSpan.FromMinutes(2);
    public TimeSpan LocalTotal { get; set; } = TimeSpan.FromMinutes(8);
    public int MaxTokens { get; set; } = 1800;

    public bool IsValid() => PerCall >= TimeSpan.FromSeconds(1) && PerCall <= Total && Total <= TimeSpan.FromMinutes(5) &&
        LocalPerCall >= TimeSpan.FromSeconds(1) && LocalPerCall <= LocalTotal && LocalTotal <= TimeSpan.FromMinutes(15) && AtOnce is >= 1 and <= 5 && MaxTokens is >= 300 and <= 4000;
}

/// <summary>How a request ended. Only "Read" changes anything; after every other end the results of the fixed rules stay as they are.</summary>
public enum ReadState { Off, NoConsent, NothingToRead, Read, Unavailable, TimedOut, Refused, Limit }

public sealed record ReadResult(ReadState State, ApplicantReading? Reading = null);
public sealed record ExplainResult(ReadState State, Explanation? Explanation = null);

/// <summary>
/// Asks a model of ORBIT about applicants, through the shared StructuredAi: quota first, then the request, the server's check, one correction and a row in the usage
/// log. It stores nothing else and never writes to an application. Every school may use it for every applicant. Only the place where the records are read differs:
/// <code>
/// invented account (example.test) -> the hosted model
/// everybody else                  -> the model on ORBIT's own computer, so nothing about a real person leaves it
/// </code>
/// The terms of the NVIDIA trial exclude personal data, and the applicants agreed only to share their record with the school (docs/AI-RECRUITMENT.md).
/// </summary>
public sealed class ApplicantAi(IOptions<ApplicantAiOptions> options, IOptions<AiOptions> ai, AiFeatureGate feature, IServiceScopeFactory scopes, IServiceProvider services, ILogger<ApplicantAi> log)
{
    public ApplicantAiOptions Options => options.Value;
    public bool IsOn => ModelFor(true) is not null || ModelFor(false) is not null;
    /// <summary>True when these records are read on ORBIT's own computer, one applicant after the other.</summary>
    public bool ReadsLocally(bool invented) => ModelFor(invented) is { Slow: true };

    /// <summary>The model for these records. The hosted one only when all of them belong to invented accounts and every switch allows it.</summary>
    private (IChatModelProvider Model, bool Slow)? ModelFor(bool invented)
    {
        if (!Options.Enabled || !feature.IsEnabled) return null;
        if (Named(Options.Provider) is { } main && (main.IsLocal || invented && Options.ExternalAllowed && ai.Value.Providers.HostedAllowed)) return (main, false);
        // IsLocal is decided from the configured address. A "local" model on somebody else's server is therefore refused too.
        return Named(Options.LocalProvider) is { IsLocal: true } local ? (local, true) : null;
    }

    private IChatModelProvider? Named(string name) =>
        name.Length == 0 || ai.Value.Providers.Hosted.GetValueOrDefault(name) is { EvaluationOnly: true } ? null : services.GetKeyedService<IChatModelProvider>(name);

    /// <summary>The manager as the quota and the usage log know them, or null when they are not the manager of exactly this school.</summary>
    public async Task<AiPrincipal?> ManagerAsync(ClaimsPrincipal user, Guid schoolId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<SchoolAiAccess>().GetManagerAsync(user, schoolId, ct);
    }

    /// <summary>Reads one applicant. The request holds nothing about any other applicant.</summary>
    /// <param name="invented">The applicant's account is an invented one. Only then may the records leave ORBIT.</param>
    /// <param name="limit">Ends when the time for the whole job is over or when the manager stops.</param>
    /// <param name="stopped">Ends only when the manager stops. That is the one case that leaves with an exception.</param>
    public async Task<ReadResult> ReadAsync(AiPrincipal who, bool invented, ApplicantRecord record, IReadOnlyList<Finding> findings, string? applicantName, string language, CancellationToken limit, CancellationToken stopped)
    {
        if (ApplicantRequest.Of(record, findings, applicantName, language) is not { } request) return new(ReadState.NothingToRead);
        var (state, reading) = await AskAsync(who, invented, request.Messages, ApplicantRequest.Schema, [applicantName],
            (reply, last) => ApplicantAnswerCheck.Check(reply, request, applicantName, last), limit, stopped);
        return new(state, reading);
    }

    /// <summary>Asks which application documents the job best, and why. The model does not learn what the rule of the server chose.</summary>
    /// <param name="allInvented">True only when every one of the candidates has an invented account, because one request holds the records of all of them.</param>
    public async Task<ExplainResult> ExplainAsync(AiPrincipal who, bool allInvented, IReadOnlyList<Candidate> candidates, string language, CancellationToken stopped)
    {
        if (ExplanationRequest.Of(candidates, language) is not { } request) return new(ReadState.NothingToRead);
        var (state, explanation) = await AskAsync(who, allInvented, request.Messages, ExplanationRequest.Schema, [.. candidates.Select(one => one.Name)],
            (reply, last) => ExplanationCheck.Check(reply, request, last), stopped, stopped);
        return new(state, explanation);
    }

    private async Task<(ReadState State, T? Value)> AskAsync<T>(AiPrincipal who, bool invented, List<ChatMessage> messages, ResponseSchema schema, IReadOnlyList<string?> names,
        Func<string, bool, (T? Value, string Problem)> check, CancellationToken limit, CancellationToken stopped) where T : class
    {
        if (ModelFor(invented) is not var (model, slow)) return (ReadState.Off, null);
        var perCall = slow ? Options.LocalPerCall : Options.PerCall;
        // Several applicants are read at the same time, and one database connection cannot serve them together. Each request therefore has its own scope.
        await using var scope = scopes.CreateAsyncScope();
        var usage = ActivatorUtilities.CreateInstance<RecruitmentUsageLog>(scope.ServiceProvider);
        var shared = ActivatorUtilities.CreateInstance<StructuredAi>(scope.ServiceProvider, usage);
        var rules = messages[0].Content;
        // ReportAnalysis is the nearest task that the quota knows: a school manager's question with a structured answer. It has no price at present.
        var task = new StructuredTask<T>(EducationalTask.ReportAnalysis, schema, Options.MaxTokens, _ => [.. messages], (_, reply, last) => check(reply, last))
        {
            // The last look before anything leaves ORBIT. The rules are ORBIT's own fixed text, so an ordinary word in them is not a name.
            Forbidden = text => text != rules && names.Any(name => ApplicantPrivacy.NamesApplicant(text, name)),
            PerCall = perCall, Total = perCall * 2
        };
        try
        {
            using var call = CancellationTokenSource.CreateLinkedTokenSource(limit, stopped);
            var answer = await shared.AskAsync(who, [new ChatCandidate(model, model.IsLocal, model.Capabilities)], task, call.Token);
            if (answer.Value is not null) return (ReadState.Read, answer.Value);
            return (Failed(answer.Outcome, usage.Last), null);
        }
        catch (OperationCanceledException) when (!stopped.IsCancellationRequested) { return (Failed(AiOutcome.Unavailable, AnswerStatus.Timeout), null); }
    }

    private ReadState Failed(AiOutcome outcome, AnswerStatus? status)
    {
        var state = outcome switch
        {
            AiOutcome.Off => ReadState.Off,
            AiOutcome.Limit => ReadState.Limit,
            AiOutcome.NotVerified => ReadState.Refused,
            _ => status == AnswerStatus.Timeout ? ReadState.TimedOut : ReadState.Unavailable
        };
        log.LogWarning("The recruitment assistant got no usable answer ({State}). The fixed rules stay in use.", state);
        return state;
    }
}

public static class ApplicantAiSetup
{
    /// <summary>The name under which the recruitment assistant finds ORBIT's own Ollama model. No other feature uses this name.</summary>
    public const string LocalModel = "recruitment-local";

    /// <summary>It may be switched on only in Development and in the isolated test environment.</summary>
    public static IServiceCollection AddRecruitmentAi(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        if (configuration.GetValue<bool>(ApplicantAiOptions.SectionName + ":Enabled") && !environment.IsDevelopment() && !environment.IsEnvironment("AreaMigrationTest"))
            throw new InvalidOperationException(ApplicantAiOptions.SectionName + ":Enabled is permitted only in Development and AreaMigrationTest.");
        services.AddOptions<ApplicantAiOptions>().BindConfiguration(ApplicantAiOptions.SectionName)
            .Validate(settings => settings.IsValid(), ApplicantAiOptions.SectionName + " limits are out of range.").ValidateOnStart();
        services.AddKeyedSingleton<IChatModelProvider>(LocalModel, (provider, _) => provider.GetRequiredService<OllamaProvider>());
        services.AddSingleton<ApplicantAi>();
        return services;
    }
}
