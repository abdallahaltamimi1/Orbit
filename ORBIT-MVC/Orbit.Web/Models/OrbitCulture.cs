using System.Globalization;
using System.Text.RegularExpressions;

namespace Orbit.Web.Models;

/// <summary>Current request culture helpers. Arabic (right-to-left) is the default; English is left-to-right.</summary>
public static class OrbitCulture
{
    public static readonly string[] Supported = ["ar", "en"];
    public const string Default = "ar";

    private static readonly Regex LangAttribute = new(@"\blang=""[^""]*""", RegexOptions.Compiled);
    private static readonly Regex DirAttribute = new(@"\bdir=""[^""]*""", RegexOptions.Compiled);

    public static string Code => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : Default;
    public static bool IsRtl => Code == "ar";
    public static string Dir => IsRtl ? "rtl" : "ltr";
    public static string Other => IsRtl ? "en" : "ar";

    /// <summary>Rewrites the lang and dir values of an html attribute string (for example <c>lang="ar" dir="rtl"</c>) to the request culture.</summary>
    public static string HtmlAttributes(string? existing)
    {
        var value = string.IsNullOrWhiteSpace(existing) ? "lang=\"ar\" dir=\"rtl\"" : existing;
        value = LangAttribute.IsMatch(value) ? LangAttribute.Replace(value, $"lang=\"{Code}\"") : value + $" lang=\"{Code}\"";
        value = DirAttribute.IsMatch(value) ? DirAttribute.Replace(value, $"dir=\"{Dir}\"") : value + $" dir=\"{Dir}\"";
        return value;
    }
}
