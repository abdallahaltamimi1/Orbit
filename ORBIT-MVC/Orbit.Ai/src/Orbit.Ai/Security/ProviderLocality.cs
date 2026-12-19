using System.Net;

namespace Orbit.Ai.Security;

/// <summary>
/// Whether an AI endpoint may receive protected data (school material, teacher-private text, system records).
///
/// An endpoint is TRUSTED LOCAL only when it is:
///   - this machine: the host is exactly "localhost" or a loopback IP literal (127.0.0.0/8, ::1, IPv4-mapped loopback); or
///   - explicitly trusted: its host is listed, exactly, in Orbit:Ai:Ollama:TrustedLocalHosts (a server under the school's own control),
///     AND it is reached over https (the traffic leaves this machine, so it must be encrypted).
/// Nothing else is trusted. A private network address (10.x, 192.168.x, fe80::...) is NOT trusted by itself: a private address can belong
/// to anyone on the network, and a name can be re-pointed. Look-alike names ("localhost.example.com", "127.0.0.1.nip.io") are not loopback.
///
/// The HTTP clients that talk to AI endpoints never follow redirects (see the client registration), so a trusted endpoint cannot hand a
/// request on to an untrusted one.
/// </summary>
public static class ProviderLocality
{
    /// <summary>True when <paramref name="baseUrl"/> is a trusted local endpoint under the rules above.</summary>
    public static bool IsTrustedLocal(string? baseUrl, IEnumerable<string>? trustedHosts) => Describe(baseUrl, trustedHosts).Trusted;

    /// <summary>The decision and its reason (for start-up validation and the admin health view). Never contains secrets.</summary>
    public static (bool Trusted, string Reason) Describe(string? baseUrl, IEnumerable<string>? trustedHosts)
    {
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return (false, "not an absolute http or https address");
        if (uri.UserInfo.Length > 0) return (false, "the address contains credentials");
        var host = uri.IdnHost.Trim('[', ']');
        if (IsLoopback(host)) return (true, "this machine (loopback)");
        var trusted = (trustedHosts ?? []).Select(NormalizeHost).Where(h => h.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!trusted.Contains(NormalizeHost(host))) return (false, "not this machine and not listed in Orbit:Ai:Ollama:TrustedLocalHosts");
        if (uri.Scheme != Uri.UriSchemeHttps) return (false, "a trusted host other than this machine must be reached over https");
        return (true, "explicitly trusted host over https");
    }

    /// <summary>A problem with one TrustedLocalHosts entry, or null. Entries are bare host names or IP addresses: no scheme, path, port or wildcard.</summary>
    public static string? EntryProblem(string? entry)
    {
        if (string.IsNullOrWhiteSpace(entry)) return "an entry is empty";
        var value = entry.Trim();
        if (value.Contains("://") || value.Contains('/') || value.Contains('*') || value.Contains('@') || value.Contains('?') || value.Contains('#'))
            return $"'{value}' must be a bare host name or IP address (no scheme, path, wildcard or credentials)";
        if (Uri.CheckHostName(value.Trim('[', ']')) == UriHostNameType.Unknown) return $"'{value}' is not a valid host name or IP address";
        return null;
    }

    private static string NormalizeHost(string host) => host.Trim().Trim('[', ']').TrimEnd('.').ToLowerInvariant();

    private static bool IsLoopback(string host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (!IPAddress.TryParse(host, out var address)) return false;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return IPAddress.IsLoopback(address);
    }
}
