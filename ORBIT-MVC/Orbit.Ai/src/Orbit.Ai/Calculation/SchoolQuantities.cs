using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Orbit.Ai.Text;

namespace Orbit.Ai.Calculation;

/// <summary>
/// A number of a text and the unit after it. Number is the text of the number with ASCII digits and a decimal point ("0.052"), Unit is the Latin
/// symbol ("km") or empty. Grouped: written with a separator that may be a thousands or a decimal separator ("4,070").
/// </summary>
public sealed record SchoolQuantity(decimal Value, string Number, string Unit, bool Grouped, int Index, int Length);

/// <summary>
/// Reads the quantities of a school question in Arabic or English: both kinds of digits, «كم», «متر» or "km", powers of ten, and small numbers
/// written as words. It only reads. What a quantity means is decided by the callers, which leave a question undecided when anything is unclear.
/// </summary>
public static partial class SchoolQuantities
{
    [GeneratedRegex(@"(?<![A-Za-z\p{Nd}.,])(?<number>[1-9]\d{0,2}(?:,\d{3})+(?!\d)|\d+(?:[.,]\d+)?)(?:\s*[×x*]\s*10\s*(?:\^\s*\(?(?<power>[-+−]?\d{1,2})\)?|(?<power>[⁺⁻⁰¹²³⁴⁵⁶⁷⁸⁹]{1,3})))?")]
    private static partial Regex Number();
    [GeneratedRegex(@"\G\s*\(?\s*(?<unit>[\p{L}\p{M}µμ]+(?:(?:\s*/\s*|\s+لكل\s+|\s+في\s+ال(?=ثاني|ساع|دقيق)|\s+per\s+)[\p{L}\p{M}µμ]+)?)(?<power>[²³]|\^[23]|\s+(?:تربيع|مربع|مربعة|squared))?")]
    private static partial Regex UnitAfter();
    [GeneratedRegex(@"\s*/\s*|\s+لكل\s+|\s+في\s+ال|\s+per\s+")] private static partial Regex Per();

    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["متر"] = "m", ["امتار"] = "m", ["م"] = "m", ["سنتيمتر"] = "cm", ["سنتمتر"] = "cm", ["سنتيمترات"] = "cm", ["سم"] = "cm",
        ["مليمتر"] = "mm", ["ملليمتر"] = "mm", ["ميليمتر"] = "mm", ["ملم"] = "mm", ["مم"] = "mm", ["كيلومتر"] = "km", ["كيلومترات"] = "km", ["كم"] = "km",
        ["كيلوغرام"] = "kg", ["كيلوجرام"] = "kg", ["كغم"] = "kg", ["كجم"] = "kg", ["كغ"] = "kg", ["غرام"] = "g", ["جرام"] = "g", ["غرامات"] = "g", ["جرامات"] = "g", ["غم"] = "g", ["جم"] = "g", ["غ"] = "g",
        ["مليغرام"] = "mg", ["ملليغرام"] = "mg", ["ميليغرام"] = "mg", ["ملغ"] = "mg", ["ملغم"] = "mg",
        ["ثانيه"] = "s", ["ثواني"] = "s", ["ثوان"] = "s", ["ث"] = "s", ["دقيقه"] = "min", ["دقائق"] = "min", ["دقايق"] = "min", ["ساعه"] = "h", ["ساعات"] = "h",
        ["لتر"] = "L", ["لترات"] = "L", ["مليلتر"] = "mL", ["ملليلتر"] = "mL", ["مل"] = "mL", ["نيوتن"] = "N", ["كيلونيوتن"] = "kN", ["جول"] = "J", ["كيلوجول"] = "kJ",
        ["واط"] = "W", ["كيلوواط"] = "kW", ["باسكال"] = "Pa", ["هرتز"] = "Hz", ["كلفن"] = "K", ["امبير"] = "A", ["فولت"] = "V", ["اوم"] = "Ω", ["مول"] = "mol",
        ["metre"] = "m", ["metres"] = "m", ["meter"] = "m", ["meters"] = "m", ["centimetre"] = "cm", ["centimetres"] = "cm", ["centimeter"] = "cm", ["centimeters"] = "cm",
        ["millimetre"] = "mm", ["millimetres"] = "mm", ["millimeter"] = "mm", ["millimeters"] = "mm", ["kilometre"] = "km", ["kilometres"] = "km", ["kilometer"] = "km", ["kilometers"] = "km",
        ["gram"] = "g", ["grams"] = "g", ["kilogram"] = "kg", ["kilograms"] = "kg", ["milligram"] = "mg", ["milligrams"] = "mg", ["second"] = "s", ["seconds"] = "s",
        ["minute"] = "min", ["minutes"] = "min", ["hour"] = "h", ["hours"] = "h", ["litre"] = "L", ["litres"] = "L", ["liter"] = "L", ["liters"] = "L", ["millilitre"] = "mL", ["millilitres"] = "mL",
        ["milliliter"] = "mL", ["milliliters"] = "mL", ["newton"] = "N", ["newtons"] = "N", ["joule"] = "J", ["joules"] = "J", ["watt"] = "W", ["watts"] = "W", ["pascal"] = "Pa", ["hertz"] = "Hz",
        ["ampere"] = "A", ["amperes"] = "A", ["volt"] = "V", ["volts"] = "V", ["ohm"] = "Ω", ["ohms"] = "Ω"
    };

    /// <summary>The Latin symbol of a unit written in any of these forms, or null when it is not a unit ORBIT can calculate with.</summary>
    public static string? Unit(string token)
    {
        var parts = Per().Split(token.Trim());
        if (parts.Length is < 1 or > 2) return null;
        var symbols = parts.Select(One).ToList();
        return symbols.Contains(null) ? null : string.Join('/', symbols);
    }

    private static string? One(string part)
    {
        var plain = ArabicText.Normalize(part);
        foreach (var form in new[] { plain, plain.StartsWith("ال", StringComparison.Ordinal) ? plain[2..] : plain })
        {
            if (Names.TryGetValue(form, out var symbol)) return symbol;
            // «مترًا», «غرامًا»: the ending of the counted noun.
            if (form.Length > 3 && form[^1] == 'ا' && Names.TryGetValue(form[..^1], out symbol)) return symbol;
        }
        return part.All(ch => ch is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or 'µ' or 'μ' or 'Ω') && ScientificCalculator.TryConvert(1, part, part, out _) ? part : null;
    }

    /// <summary>ASCII digits and a decimal point; everything else, and every position, stays as it was.</summary>
    public static string AsciiDigits(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var ch in text)
            result.Append(ch switch { >= '٠' and <= '٩' => (char)('0' + ch - '٠'), >= '۰' and <= '۹' => (char)('0' + ch - '۰'), '٫' => '.', '٬' => ',', _ => ch });
        return result.ToString();
    }

    public static IReadOnlyList<SchoolQuantity> Read(string text)
    {
        var plain = AsciiDigits(text);
        var found = new List<SchoolQuantity>();
        foreach (Match match in Number().Matches(plain))
        {
            var written = match.Groups["number"].Value;
            // "1,000" is one thousand; "0,052" and "2,5" have a decimal comma.
            var grouped = written.Contains(',') && written.Split(',').Skip(1).All(x => x.Length == 3) && written[0] != '0';
            var number = grouped ? written.Replace(",", "") : written.Replace(',', '.');
            var power = 0;
            if (match.Groups["power"].Success && !int.TryParse(Plain(match.Groups["power"].Value), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out power)) continue;
            var expression = power == 0 ? number : $"{number}*10^{power}";
            if (Math.Abs(power) > 12 || !ScientificCalculator.TryEvaluate(expression, out var value)) continue;
            // A minus sign that belongs to the number, not a hyphen or a subtraction.
            if (match.Index > 0 && plain[match.Index - 1] is '-' or '−' && (match.Index == 1 || !char.IsLetterOrDigit(plain[match.Index - 2]))) value = -value;
            var (unit, end) = ("", match.Index + match.Length);
            if (UnitAfter().Match(plain, end) is { Success: true } after && Unit(after.Groups["unit"].Value) is { } symbol)
            {
                unit = symbol + (after.Groups["power"] is { Success: true, Value: var written2 } ? written2.EndsWith('3') || written2 == "³" ? "³" : "²" : "");
                end = after.Index + after.Length;
            }
            found.Add(new(value, number, unit, grouped, match.Index, end - match.Index));
        }
        return found;
    }

    private static string Plain(string power) => string.Concat(power.Select(ch => ch switch
    {
        '⁻' or '−' => '-', '⁺' => '+', '¹' => '1', '²' => '2', '³' => '3', '⁰' => '0', >= '⁴' and <= '⁹' => (char)('4' + ch - '⁴'), _ => ch
    }));

    /// <summary>The same amount, whatever the unit it is written in. A quantity without a unit only equals another one without a unit.</summary>
    public static bool Same(SchoolQuantity a, SchoolQuantity b)
    {
        if (a.Unit.Length == 0 || b.Unit.Length == 0) return a.Unit == b.Unit && a.Value == b.Value;
        return ScientificCalculator.TryConvert(a.Value, a.Unit, b.Unit, out var converted) && Close(converted.Value, b.Value);
    }

    /// <summary>Equal apart from the last digits of a repeating decimal.</summary>
    public static bool Close(decimal a, decimal b) => a == b || Math.Abs(a - b) <= 0.000001m * Math.Max(Math.Abs(a), Math.Abs(b));

    /// <summary>Whether <paramref name="written"/> is <paramref name="exact"/>, or exact correctly rounded to the digits that were written (at least three).</summary>
    public static bool IsRounded(SchoolQuantity written, decimal exact)
    {
        if (Close(written.Value, exact)) return true;
        var figures = ScientificCalculator.CountSignificantFigures(written.Number);
        return figures >= 3 && ScientificCalculator.TryRoundSignificant(exact, figures, out var rounded) && rounded == written.Value;
    }

    // ---- Numbers written as words, 1 to 10 ---------------------------------------------------------------------------------------------

    private static readonly (string Words, int Value)[] Small =
    [
        ("رقمان|رقمين|اثنان|اثنين|اثنتان|اثنتين|two", 2), ("ثلاثه|ثلاث|three", 3), ("اربعه|اربع|four", 4), ("خمسه|خمس|five", 5), ("سته|ست|six", 6),
        ("سبعه|سبع|seven", 7), ("ثمانيه|ثماني|ثمان|eight", 8), ("تسعه|تسع|nine", 9), ("عشره|عشر|ten", 10)
    ];
    private static readonly Regex SmallWord = new(@"(?<!\p{L})(?<!(?:احد|احدي|اثنا|اثني|اثنتا|اثنتي)\s|ty[\s-])(?:" + string.Join('|', Small.Select((x, i) => $"(?<w{i}>{x.Words})")) + @")(?!\p{L})", RegexOptions.Compiled);

    /// <summary>
    /// The text (see <see cref="ArabicText.Normalize"/>) with small number words as digits, so «ثلاثة أرقام» and «3 أرقام» compare equal.
    /// «رقمان» holds both the number and the noun and becomes "2 ارقام".
    /// </summary>
    public static string WordsToDigits(string normalized) => SmallWord.Replace(normalized, match =>
    {
        var value = Small[Enumerable.Range(0, Small.Length).First(i => match.Groups["w" + i].Success)].Value.ToString(CultureInfo.InvariantCulture);
        return match.Value.StartsWith("رقم", StringComparison.Ordinal) ? value + " ارقام" : value;
    });
}
