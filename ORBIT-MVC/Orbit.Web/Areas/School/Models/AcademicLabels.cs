using System.Globalization;
using Orbit.Web.Areas.School.Controllers;

namespace Orbit.Web.Areas.School.Models.AcademicYears;

/// <summary>Display only. Keep stored names, import keys and placement snapshots unchanged.</summary>
public static class AcademicLabels
{
    private static bool Arabic => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";

    public static string Grade(string name) => GradeNames.DisplayName(name, Arabic);

    public static string Section(string name)
    {
        // Use the very same A–Z aliases as section creation and Excel matching.
        var aliases = AcademicYearsController.ArabicSections;
        var value = name.Trim();
        foreach (var prefix in new[] { "Section ", "شعبة ", "الشعبة " })
        {
            if (!value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            value = value[prefix.Length..].Trim();
            break;
        }
        if (value == "هـ") value = "ه";
        if (value.Length != 1) return name;
        var code = char.ToUpperInvariant(value[0]);
        var index = code is >= 'A' and <= 'Z' ? code - 'A' : Array.IndexOf(aliases, value);
        if (index < 0) return name;
        return Arabic ? "شعبة " + (index == 4 ? "هـ" : aliases[index]) : "Section " + (char)('A' + index);
    }

    public static string Placement(string grade, string section) => $"{Grade(grade)} · {Section(section)}";

    // Both account issuance and Excel imports use ST- plus a GUID when no school number exists.
    public static string? StudentNumber(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var value = code.Trim();
        var identifier = value.StartsWith("ST-", StringComparison.OrdinalIgnoreCase) ? value[3..] : value;
        return Guid.TryParse(identifier, out _) ? null : value;
    }

    public static string Initial(string name) =>
        string.IsNullOrWhiteSpace(name) ? "" : StringInfo.GetNextTextElement(name.Trim());
}
