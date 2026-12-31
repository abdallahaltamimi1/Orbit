using System.Security.Claims;
using Microsoft.Extensions.Options;
using Orbit.Ai.Abstractions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Providers;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;
using Orbit.Web.Ai.Structured;
using Orbit.Web.Data;
using Orbit.Web.Scheduling;

namespace Orbit.Web.Ai.Scheduling;

/// <summary>The settings of the scheduling instructions alone. No other AI feature reads them.</summary>
public sealed class SchedulingAiOptions
{
    public const string SectionName = "Orbit:Scheduling:Ai";

    public bool Enabled { get; set; }
    /// <summary>The name of an entry in Orbit:Ai:Providers:Hosted. Its address, model and key are the ones that the other AI features use. Empty: no AI.</summary>
    public string Provider { get; set; } = "";
    /// <summary>Sending an instruction to a model outside ORBIT needs its own approval, separate from <see cref="Enabled"/>.</summary>
    public bool ExternalAllowed { get; set; }
    public TimeSpan PerCall { get; set; } = TimeSpan.FromSeconds(40);
    public int MaxTokens { get; set; } = 2000;

    public bool IsValid() => PerCall >= TimeSpan.FromSeconds(1) && PerCall <= TimeSpan.FromMinutes(2) && MaxTokens is >= 300 and <= 4000;
}

public enum InstructionState { Read, Question, Off, NotAllowed, Unavailable, NotUnderstood, Limit }
public sealed record InstructionResult(InstructionState State, InstructionReading? Reading = null);

/// <summary>
/// Turns a sentence of the manager into rules, through the shared StructuredAi (quota, request, check, one correction, usage log). It decides nothing about a
/// timetable: the rules are only proposed, and the solver and the checks in Orbit.Web.Scheduling do the rest without any AI. When AI is off, the page still offers
/// the same rules as lists to choose from.
/// </summary>
public sealed class SchedulingAi(IOptions<SchedulingAiOptions> options, IOptions<AiOptions> ai, AiFeatureGate feature, IServiceScopeFactory scopes, IServiceProvider services)
{
    public bool IsOn => Model is not null;

    private IChatModelProvider? Model
    {
        get
        {
            var settings = options.Value;
            if (!settings.Enabled || !feature.IsEnabled || settings.Provider.Length == 0 || ai.Value.Providers.Hosted.GetValueOrDefault(settings.Provider) is { EvaluationOnly: true }) return null;
            var model = services.GetKeyedService<IChatModelProvider>(settings.Provider);
            return model is { IsLocal: true } || settings.ExternalAllowed && ai.Value.Providers.HostedAllowed ? model : null;
        }
    }

    public async Task<InstructionResult> ReadAsync(ClaimsPrincipal user, Guid schoolId, string text, SchoolFacts facts, string language, CancellationToken ct)
    {
        if (Model is not { } model) return new(InstructionState.Off);
        await using var scope = scopes.CreateAsyncScope();
        if (await scope.ServiceProvider.GetRequiredService<SchoolAiAccess>().GetManagerAsync(user, schoolId, ct) is not { } who) return new(InstructionState.NotAllowed);
        var request = InstructionRequest.Of(text, facts, language);
        // An unclear name is asked here, so nothing is sent and nothing is counted.
        if (request.Named.Question is { } question) return new(InstructionState.Question, new([], [], [question]));

        var usage = ActivatorUtilities.CreateInstance<SchedulingUsageLog>(scope.ServiceProvider);
        var shared = ActivatorUtilities.CreateInstance<StructuredAi>(scope.ServiceProvider, usage);
        // ReportAnalysis is the nearest task that the quota knows: a school manager's question with a structured answer.
        var task = new StructuredTask<InstructionReading>(EducationalTask.ReportAnalysis, InstructionRequest.Schema, options.Value.MaxTokens, _ => [.. request.Messages], (_, reply, last) => InstructionCheck.Check(reply, request, last))
        {
            // The last look before anything leaves ORBIT. Only the manager's sentence can hold a name: the rules are fixed, and the lists were cleaned.
            Forbidden = message => message == request.Messages[1].Content && TeacherNames.Names(request.Named.Text, facts),
            PerCall = options.Value.PerCall, Total = options.Value.PerCall * 2
        };
        var answer = await shared.AskAsync(who, [new ChatCandidate(model, model.IsLocal, model.Capabilities)], task, ct);
        return answer.Value is { } reading
            ? new(reading.Rules.Count == 0 && reading.Questions.Count > 0 ? InstructionState.Question : InstructionState.Read, reading)
            : new(answer.Outcome switch
            {
                AiOutcome.Off => InstructionState.Off,
                AiOutcome.Limit => InstructionState.Limit,
                AiOutcome.NotVerified => InstructionState.NotUnderstood,
                _ => InstructionState.Unavailable
            });
    }
}

/// <summary>Writes these requests into ORBIT's AI usage log under a name of their own: who, when, how long and with what result. It holds no text.</summary>
public sealed class SchedulingUsageLog(OrbitIdentityContext db) : IAiUsageLog
{
    public const string TaskName = "Scheduling";

    public async Task RecordAsync(AiUsageEntry entry, CancellationToken ct = default)
    {
        if (entry.Role == AiRole.Anonymous || !Guid.TryParse(entry.UserId, out var user)) throw new ArgumentException("Only signed-in users are recorded.", nameof(entry));
        db.Set<AiUsageRecord>().Add(new AiUsageRecord
        {
            UserId = user, SchoolId = Guid.TryParse(entry.SchoolId, out var school) ? school : null, Role = entry.Role.ToString(), Task = TaskName, Status = entry.Status.ToString(),
            Model = entry.Model is { Length: > 100 } model ? model[..100] : entry.Model, ElapsedMilliseconds = (int)Math.Min(entry.Elapsed.TotalMilliseconds, int.MaxValue),
            SourceCount = entry.SourceCount, At = entry.At
        });
        await db.SaveChangesAsync(ct);
    }
}

public static class SchedulingAiSetup
{
    /// <summary>It may be switched on only in Development and in the isolated test environment.</summary>
    public static IServiceCollection AddSchedulingAi(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        if (configuration.GetValue<bool>(SchedulingAiOptions.SectionName + ":Enabled") && !environment.IsDevelopment() && !environment.IsEnvironment("AreaMigrationTest"))
            throw new InvalidOperationException(SchedulingAiOptions.SectionName + ":Enabled is permitted only in Development and AreaMigrationTest.");
        services.AddOptions<SchedulingAiOptions>().BindConfiguration(SchedulingAiOptions.SectionName)
            .Validate(settings => settings.IsValid(), SchedulingAiOptions.SectionName + " limits are out of range.").ValidateOnStart();
        services.AddSingleton<SchedulingAi>();
        return services;
    }
}
