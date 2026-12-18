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
///   Development + nothing configured     -> Simulated (unchanged developer experience)
///   AreaMigrationTest + "JopaccSandbox"  -> JopaccSandbox (its own isolated-catalog guard still applies)
/// </summary>
public static class PaymentProviderSelection
{
    public const string Simulated = "Simulated";
    public const string JopaccSandbox = "JopaccSandbox";
    public const string Unavailable = "Unavailable";

    /// <summary>The simulated provider is test-only: Development and the isolated verification environment.</summary>
    public static bool IsSimulatedAllowed(IHostEnvironment environment) =>
        environment.IsDevelopment() || environment.IsEnvironment("AreaMigrationTest");

    /// <summary>Returns one of <see cref="Simulated"/>, <see cref="JopaccSandbox"/> or <see cref="Unavailable"/>,
    /// or throws when the configuration asks for something that must never run in this environment.</summary>
    public static string Resolve(string? configuredProvider, IHostEnvironment environment)
    {
        // Nothing configured: keep the old developer default where it is safe, otherwise switch payments off.
        if (string.IsNullOrWhiteSpace(configuredProvider))
        {
            if (IsSimulatedAllowed(environment))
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

        // JoPACC Sandbox keeps its own, stricter isolated-catalog check in CommercialServiceRegistration.
        if (configuredProvider == JopaccSandbox)
            return JopaccSandbox;

        // A typo must never silently fall back to a provider that approves payments.
        throw new InvalidOperationException(
            $"Unknown payment provider '{configuredProvider}' in Orbit:Commercial:PaymentProvider.");
    }
}
