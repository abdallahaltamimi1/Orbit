namespace Orbit.Web.Commercial.Payments.PayPal;

/// <summary>
/// Bound from Orbit:Commercial:PayPal. The client id and secret are supplied by the machine that runs ORBIT
/// (environment or user secrets) and are never written to a committed file or a log.
/// </summary>
public sealed class PayPalOptions
{
    /// <summary>The only PayPal host this integration talks to. The live host is not supported on purpose.</summary>
    public const string SandboxApi = "https://api-m.sandbox.paypal.com";

    public string ClientId { get; set; } = "";
    public string Secret { get; set; } = "";

    /// <summary>Optional, development only: the encrypted file written by Set-PayPalSandbox.ps1. Used when no id and secret are configured.</summary>
    public string? CredentialFile { get; set; }

    /// <summary>The address PayPal sends the buyer back to, e.g. https://localhost:5153. Configured, never taken from
    /// the request's Host header.</summary>
    public string PublicBaseUrl { get; set; } = "";

    /// <summary>Automated checks only: a PayPal stand-in on this computer. Refused outside AreaMigrationTest.</summary>
    public string? TestApiBaseUrl { get; set; }

    public int TimeoutSeconds { get; set; } = 30;

    public Uri ApiBase => new(string.IsNullOrWhiteSpace(TestApiBaseUrl) ? SandboxApi : TestApiBaseUrl);

    public void Validate(IHostEnvironment environment)
    {
        if (string.IsNullOrWhiteSpace(ClientId) || string.IsNullOrWhiteSpace(Secret))
            throw new InvalidOperationException("PayPal Sandbox is selected but Orbit:Commercial:PayPal:ClientId or Secret is not configured.");
        if (!Uri.TryCreate(PublicBaseUrl, UriKind.Absolute, out var site) || site.Scheme != Uri.UriSchemeHttps && !(site.IsLoopback && site.Scheme == Uri.UriSchemeHttp))
            throw new InvalidOperationException("Orbit:Commercial:PayPal:PublicBaseUrl must be ORBIT's own https address.");
        if (!string.IsNullOrWhiteSpace(TestApiBaseUrl) &&
            (!environment.IsEnvironment("AreaMigrationTest") || !Uri.TryCreate(TestApiBaseUrl, UriKind.Absolute, out var test) || !test.IsLoopback))
            throw new InvalidOperationException("Orbit:Commercial:PayPal:TestApiBaseUrl is only for isolated checks against this computer.");
    }
}
