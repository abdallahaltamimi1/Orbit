namespace Orbit.Web.Commercial.Payments.Jopacc;

/// <summary>
/// Bound from configuration section Orbit:Commercial:Jopacc - never shipped with real values in any committed
/// appsettings file. Only the sandbox base URL/path the reference project (C:\Projects\Jopacc) actually verified
/// belong in a dev/test-only config source (see tests/JopaccSandboxFixture); production values are a later,
/// separate go-live decision (docs/JOPACC-PAYMENT-INTEGRATION-PLAN-2026-12-15.md section 8).
/// </summary>
public sealed class JopaccOptions
{
    public string BaseUrl { get; set; } = "";

    /// <summary>Both initiate (POST here) and status-check (GET here + "/" + messageId) use this one path -
    /// exactly how the reference project uses it. No ConfirmationPath: that endpoint's real semantics are
    /// unconfirmed, so this phase does not call it at all (see JopaccSandboxPaymentProvider's class doc).</summary>
    public string InitiationPath { get; set; } = "";

    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>How long a Pending JoPACC payment may sit unresolved before JopaccPendingPaymentReconciler lets
    /// it expire (fail cleanly, never succeed). JoPACC's own CliQ approval-window length is unconfirmed (see
    /// docs/JOPACC-PAYMENT-INTEGRATION-PLAN-2026-12-15.md section 2) - this default is deliberately
    /// conservative, not a documented JoPACC value, and should be revisited once that is known.</summary>
    public int PendingPaymentExpiryMinutes { get; set; } = 15;

    public int ReconciliationIntervalSeconds { get; set; } = 60;
}
