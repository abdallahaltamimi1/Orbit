using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Orbit.Web.Commercial.Payments.PayPal;

/// <summary>
/// Reads the PayPal Sandbox pair that Set-PayPalSandbox.ps1 stored outside Git. The secret in that file is encrypted by Windows for
/// one Windows account (DPAPI), so only that account can open it. This way ORBIT finds the same credentials whether it is
/// started from Visual Studio or from the start script. The values never reach a log or a message.
/// </summary>
public static class PayPalCredentialFile
{
    /// <summary>Null when the file is missing or cannot be opened by this Windows account.</summary>
    public static (string ClientId, string Secret)? Read(string path)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(path)) return null;
        try
        {
            var values = XDocument.Load(path).Descendants().Where(e => e.Attribute("N") is not null).ToList();
            var id = values.FirstOrDefault(e => e.Name.LocalName == "S" && e.Attribute("N")!.Value == "ClientId")?.Value;
            var secret = values.FirstOrDefault(e => e.Name.LocalName == "SS" && e.Attribute("N")!.Value == "Secret")?.Value;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(secret)) return null;
            return (id.Trim(), Decrypt(secret));
        }
        catch (Exception error) when (error is XmlException or FormatException or CryptographicException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The value named "Secret" of any credential file of this kind, for example the NVIDIA key. Null when this Windows account cannot open it.</summary>
    public static string? ReadSecret(string path)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(path)) return null;
        try
        {
            var secret = XDocument.Load(path).Descendants().FirstOrDefault(e => e.Name.LocalName == "SS" && e.Attribute("N")?.Value == "Secret")?.Value;
            return string.IsNullOrWhiteSpace(secret) ? null : Decrypt(secret);
        }
        catch (Exception error) when (error is XmlException or FormatException or CryptographicException or IOException or UnauthorizedAccessException) { return null; }
    }

    [SupportedOSPlatform("windows")]
    private static string Decrypt(string hex) =>
        Encoding.Unicode.GetString(ProtectedData.Unprotect(Convert.FromHexString(hex.Trim()), null, DataProtectionScope.CurrentUser));
}
