using Microsoft.Extensions.DependencyInjection.Extensions;
using Orbit.Ai.Contracts;
using Orbit.Ai.Rag;
using Orbit.Ai.Security;

namespace Orbit.Web.Ai;

/// <summary>Permits authenticated local development use without commercial request quotas.</summary>
public sealed class DevelopmentAiAccess : IAiQuotaPolicy
{
    public Task<bool> TryConsumeAsync(AiPrincipal principal, EducationalTask task, CancellationToken ct = default)
    {
        var allowed = Guid.TryParse(principal.UserId, out _) &&
            principal.Role is AiRole.Student or AiRole.Teacher or AiRole.SchoolAdmin or AiRole.PlatformAdmin;
        return Task.FromResult(allowed);
    }
}

public static class DevelopmentAiSetup
{
    public const string SettingName = "Orbit:Ai:DevelopmentAccess:Enabled";

    public static IServiceCollection AddDevelopmentAiIfRequested(this IServiceCollection services,
        IConfiguration configuration, IHostEnvironment environment)
    {
        if (!configuration.GetValue<bool>(SettingName)) return services;
        if (!environment.IsDevelopment())
            throw new InvalidOperationException($"{SettingName} is permitted only in Development.");

        // The production registration stays closed. Development must opt in explicitly.
        services.Replace(ServiceDescriptor.Singleton<IAiQuotaPolicy, DevelopmentAiAccess>());
        return services;
    }
}
