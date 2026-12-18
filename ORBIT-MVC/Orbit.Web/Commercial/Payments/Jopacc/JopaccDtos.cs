using System.Text.Json.Serialization;

namespace Orbit.Web.Commercial.Payments.Jopacc;

// Every shape below matches exactly what C:\Projects\Jopacc\WebApplication1\Controllers\CheckoutController.cs
// builds and reads - the only part of JoPACC's PIS v0.4.3 contract this project actually exercised. Nothing
// here is invented: see docs/JOPACC-PAYMENT-INTEGRATION-PLAN-2026-12-15.md section 2 for exactly what is and
// is not confirmed. Response DTOs only declare the fields the reference project actually reads (messageId,
// totalResult, instructionId) - everything else JoPACC might return is simply ignored, not guessed at.

public sealed class JopaccAmount
{
    // A JSON number, not a string - matches the reference project's own literal code exactly (CheckoutController.cs:
    // `amount = plan.Price`, an unquoted C# decimal). Confirmed against the live sandbox while verifying this
    // integration: it rejected a quoted amount on one call ("must be a number") after having accepted one on an
    // earlier, structurally identical call - the sandbox is not fully deterministic, so this follows the
    // reference project's own code as the one thing actually confirmed, rather than either observed behavior.
    [JsonPropertyName("amount")] public decimal Amount { get; set; }
    [JsonPropertyName("currency")] public string Currency { get; set; } = "";
}

public sealed class JopaccGroupHeader
{
    // JoPACC's sandbox rejects these as JSON booleans/numbers ("must be a string") - confirmed live against the
    // real sandbox while verifying this integration, exactly matching how the reference project's own
    // CheckoutController.cs builds this request (batchBooking = "true", numberOfTrx = "1", both quoted strings).
    [JsonPropertyName("batchBooking")] public string BatchBooking { get; set; } = "true";
    [JsonPropertyName("numberOfTrx")] public string NumberOfTrx { get; set; } = "1";
    [JsonPropertyName("paymentMethod")] public string PaymentMethod { get; set; } = "DOMESTIC.CLIQ";
    [JsonPropertyName("totalTrxAmount")] public JopaccAmount TotalTrxAmount { get; set; } = new();
    [JsonPropertyName("batchPurpose")] public string BatchPurpose { get; set; } = "PIS.IPS.Initiation.ecom";
}

public sealed class JopaccIdentifications
{
    [JsonPropertyName("endToEnd")] public string EndToEnd { get; set; } = "";
}

public sealed class JopaccRemittanceInformation
{
    [JsonPropertyName("unstructured")] public List<string> Unstructured { get; set; } = [];
}

public sealed class JopaccInstructionInfo
{
    [JsonPropertyName("trxAmount")] public JopaccAmount TrxAmount { get; set; } = new();
    [JsonPropertyName("identifications")] public JopaccIdentifications Identifications { get; set; } = new();
    [JsonPropertyName("remittanceInformation")] public JopaccRemittanceInformation RemittanceInformation { get; set; } = new();
}

public sealed class JopaccInitiationRequest
{
    [JsonPropertyName("groupHeader")] public JopaccGroupHeader GroupHeader { get; set; } = new();
    [JsonPropertyName("instructionsInfo")] public List<JopaccInstructionInfo> InstructionsInfo { get; set; } = [];
}

public sealed class JopaccResponseInstructionInfo
{
    [JsonPropertyName("instructionId")] public string? InstructionId { get; set; }
}

public sealed class JopaccInitiationResponse
{
    [JsonPropertyName("messageId")] public string? MessageId { get; set; }
    [JsonPropertyName("totalResult")] public string? TotalResult { get; set; }
    [JsonPropertyName("instructionsInfo")] public List<JopaccResponseInstructionInfo>? InstructionsInfo { get; set; }
}

public sealed class JopaccStatusResponse
{
    [JsonPropertyName("messageId")] public string? MessageId { get; set; }
    [JsonPropertyName("totalResult")] public string? TotalResult { get; set; }
}

/// <summary>Carries the raw provider response body for server-side logging only - RawProviderBody must never
/// be relayed into anything a customer sees (the reference project's own CheckoutController does exactly that,
/// and it is a real information-disclosure bug, not a pattern to copy).</summary>
public sealed class JopaccApiException(string message, string rawProviderBody) : Exception(message)
{
    public string RawProviderBody { get; } = rawProviderBody;
}
