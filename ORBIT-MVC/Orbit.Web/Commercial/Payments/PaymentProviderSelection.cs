using Microsoft.Extensions.Hosting;

namespace Orbit.Web.Commercial.Payments;

/// <summary>
/// Decides which payment provider the application may use, from the configured name
/// (<c>Orbit:Commercial:PaymentProvider</c>) and the hosting environment.
///
/// Why this exists: the simulated provider approves every payment. That is exactly what development and the
/// isolated test catalogs need, but anywhere else it would hand out paid plans for free. So the rule is
/// "fail closed": the simulated provider is only allowed in Development and the isolated AreaMigrationTest
/// environment. Everywhere else (Production, Staging, any custom environment) online checkout stays switched
/// off until a real provider is explicitly configured.
///
/// Example:
///   Production + nothing configured      -> Unavailable (checkout shows "online payment is not available")
///   Production + "Simulated"             -> startup error (a dangerous misconfiguration is refused loudly)
///   Development + nothing configured     -> Unavailable (a missing setting must not look like a working checkout)
///   Development + "Simulated"            -> Simulated (a deliberate choice)
///   AreaMigrationTest + "JopaccSandbox"  -> JopaccSandbox (its own database guard still applies)
///   Development + "PayPalSandbox,JopaccSandbox" -> both, offered side by side at checkout (first one is the default)
/// </summary>
public static class PaymentProviderSelection
{
    public const string Simulated = "Simulated";
    public const string JopaccSandbox = "JopaccSandbox";
    public const string PayPalSandbox = "PayPalSandbox";
    public const string Unavailable = "Unavailable";

    /// <summary>Resolves a comma-separated list. Only real providers can be combined: the simulated provider approves
    /// everything, so it must never sit beside one that takes payments.</summary>
    public static IReadOnlyList<string> ResolveAll(string? configuredProviders, IHostEnvironment environment)
    {
        var names = (configuredProviders ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal).ToList();
        if (names.Count <= 1) return [Resolve(names.FirstOrDefault(), environment)];
        if (names.Contains(Simulated) || names.Contains(Unavailable))
            throw new InvalidOperationException("The simulated or unavailable payment provider cannot be combined with another provider.");
        return names.Select(name => Resolve(name, environment)).ToList();
    }

    /// <summary>The simulated provider is test-only: Development and the isolated verification environment.</summary>
    public static bool IsSimulatedAllowed(IHostEnvironment environment) =>
        environment.IsDevelopment() || environment.IsEnvironment("AreaMigrationTest");

    /// <summary>Returns one of <see cref="Simulated"/>, <see cref="JopaccSandbox"/> or <see cref="Unavailable"/>,
    /// or throws when the configuration asks for something that must never run in this environment.</summary>
    public static string Resolve(string? configuredProvider, IHostEnvironment environment)
    {
        // Nothing configured: only the isolated check environment simulates by itself. Everywhere else payments are off.
        if (string.IsNullOrWhiteSpace(configuredProvider))
        {
            if (environment.IsEnvironment("AreaMigrationTest"))
                return Simulated;
            return Unavailable;
        }

        if (configuredProvider == Unavailable)
            return Unavailable;

        if (configuredProvider == Simulated)
        {
            if (IsSimulatedAllowed(environment))
                return Simulated;
            throw new InvalidOperationException(
                $"The simulated payment provider approves every payment and is not allowed in the " +
                $"'{environment.EnvironmentName}' environment. Configure a real payment provider, or leave " +
                "Orbit:Commercial:PaymentProvider empty to keep online checkout disabled.");
        }

        // A sandbox takes test money only, so outside development it would hand out paid plans for free.
        if (configuredProvider == PayPalSandbox)
            return IsSimulatedAllowed(environment) ? PayPalSandbox : throw new InvalidOperationException(
                $"PayPal Sandbox takes test money only and is not allowed in the '{environment.EnvironmentName}' environment.");

        // JoPACC Sandbox keeps its own, stricter database check in CommercialServiceRegistration.
        if (configuredProvider == JopaccSandbox)
            return JopaccSandbox;

        // A typo must never silently fall back to a provider that approves payments.
        throw new InvalidOperationException(
            $"Unknown payment provider '{configuredProvider}' in Orbit:Commercial:PaymentProvider.");
    }
}
