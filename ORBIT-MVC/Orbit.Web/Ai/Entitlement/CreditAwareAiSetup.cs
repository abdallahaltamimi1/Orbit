using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orbit.Ai.Contracts;

namespace Orbit.Web.Ai.Entitlement;

/// <summary>
/// Opt-in registration for <see cref="CreditAwareAiQuotaPolicy"/>, following the exact same isolation rule
/// <see cref="VerificationAiSetup"/> already uses: permitted only in the isolated <c>AreaMigrationTest</c>
/// environment (itself only reachable through one of the approved, exactly-named isolated LocalDB catalogs -
/// see <c>OrbitAuthentication</c>), and only when explicitly requested. Asking for it anywhere else stops the
/// application at start-up. Production keeps <see cref="ClosedAiQuotaPolicy"/> and real payments disabled,
/// regardless of this setting.
///
/// Composes with whatever <see cref="IAiQuotaPolicy"/> is already registered at this point - Development,
/// Verification, or the real-model <c>BoundedVerificationQuotaPolicy</c> - by wrapping it (see
/// <see cref="CreditAwareAiQuotaPolicy"/>'s own doc comment for why that matters). Call this AFTER
/// <c>AddDevelopmentAiIfRequested</c>/<c>AddVerificationAiIfRequested</c> so there is something real to wrap.
/// </summary>
public static class CreditAwareAiSetup
{
    public const string SettingName = "Orbit:Ai:Entitlement:CreditAware:Enabled";

    public static IServiceCollection AddCreditAwareAiIfRequested(this IServiceCollection services,
        IConfiguration configuration, IHostEnvironment environment)
    {
        if (!configuration.GetValue<bool>(SettingName)) return services;
        if (!environment.IsEnvironment("AreaMigrationTest"))
            throw new InvalidOperationException($"{SettingName} is only allowed in the isolated AreaMigrationTest environment.");

        var innerDescriptor = services.LastOrDefault(d => d.ServiceType == typeof(IAiQuotaPolicy))
            ?? throw new InvalidOperationException("No IAiQuotaPolicy is registered yet to wrap.");
        services.Replace(ServiceDescriptor.Singleton(sp => new CreditAwareAiQuotaPolicy(
            ResolveInner(innerDescriptor, sp), sp.GetRequiredService<IServiceScopeFactory>(), sp.GetRequiredService<AiFeatureGate>())));
        services.Replace(ServiceDescriptor.Singleton<IAiQuotaPolicy>(sp => sp.GetRequiredService<CreditAwareAiQuotaPolicy>()));
        services.Replace(ServiceDescriptor.Singleton<IAiUsageConfirmation>(sp => sp.GetRequiredService<CreditAwareAiQuotaPolicy>()));
        return services;
    }

    /// <summary>Builds the policy that was registered a moment ago, the same way the DI container itself would -
    /// there is no built-in "decorate an existing registration" helper in plain Microsoft.Extensions.DependencyInjection,
    /// so this reproduces it from whichever one of <see cref="ServiceDescriptor"/>'s three construction forms the
    /// prior registration actually used.</summary>
    private static IAiQuotaPolicy ResolveInner(ServiceDescriptor descriptor, IServiceProvider sp)
    {
        if (descriptor.ImplementationInstance is IAiQuotaPolicy instance) return instance;
        if (descriptor.ImplementationFactory is not null) return (IAiQuotaPolicy)descriptor.ImplementationFactory(sp);
        return (IAiQuotaPolicy)ActivatorUtilities.CreateInstance(sp, descriptor.ImplementationType!);
    }
}
