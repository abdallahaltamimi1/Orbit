using System.Globalization;

namespace Orbit.Web;

/// <summary>
/// Picks the Arabic or English text of a server message (errors, conflicts, validation) from the current request's UI language.
/// Used where a controller has no resource localizer; the same rule as the controllers' own Say helpers.
/// </summary>
public static class ServerText
{
    public static string Say(string arabic, string english) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" ? arabic : english;
}
