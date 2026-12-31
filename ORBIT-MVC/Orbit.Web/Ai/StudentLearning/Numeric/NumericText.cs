using System.Globalization;
using System.Text.RegularExpressions;
using Orbit.Ai.Calculation;

namespace Orbit.Web.Ai.StudentLearning.Numeric;

/// <summary>A number of a text with its unit ("m/s²"), or without one (empty).</summary>
/// <param name="Grouped">"2,500" can be 2500 or 2.5.</param>
public sealed record Amount(double Value, string Unit, bool Grouped, int Index, int End);

/// <summary>
/// Reads numbers and units as students and the model write them: both kinds of digits, "م/ث²", "m/s2", «ثانيتين», «عشرة أمتار في الثانية».
/// The basic reading is <see cref="SchoolQuantities"/>; this class only brings other spellings into a form that it knows.
/// </summary>
public static partial class NumericText
{
    [GeneratedRegex(@"[\u064B-\u0652\u0670\u0640]")] private static partial Regex Marks();
    [GeneratedRegex(@"(?<=\d)،(?=\d)")] private static partial Regex ArabicComma();
    // "m/s2", "م/ث^2", "متر لكل ثانية مربعة", "م/ث تربيع": one spelling for "per second squared".
    [GeneratedRegex(@"(?<=(?:/\s*|لكل\s+|في\s+ال|per\s+)(?:sec|second|s|ثانية|ثانيه|ث))\s*(?:\^?\s*2|²|(?:ال)?مربع[ةه]?|(?:ال)?تربيع|squared|/\s*(?:s|ث)|per\s+second|لكل\s+ثاني[ةه])(?![\p{L}\p{N}])")]
    private static partial Regex PerSecondSquared();
    [GeneratedRegex(@"(?<=\d\s*)m\s*[.·]?\s*s\s*(?:\^?\s*\(?[-−]2\)?|⁻²)")] private static partial Regex NegativeSquare();
    [GeneratedRegex(@"(?<=\d\s*)m\s*[.·]?\s*s\s*(?:\^?\s*\(?[-−]1\)?|⁻¹)")] private static partial Regex NegativeOne();
    [GeneratedRegex(@"(?<=\p{L})\s+(?:(?:ال)?مكعب[ةه]?|cubed)(?!\p{L})")] private static partial Regex Cubed();
    [GeneratedRegex(@"(?<!\p{L})(?:km/hr|km/hour|kmh|kph|كم/س)(?!\p{L})")] private static partial Regex KilometresPerHour();
    [GeneratedRegex(@"(?<!\p{L})(?<unit>ثاني|دقيق|ساع)(?:تين|تان)(?!\p{L})")] private static partial Regex TwoOfTime();
    [GeneratedRegex(@"(?<!\p{L})(?<unit>كيلومتر|سنتيمتر|كيلوغرام|متر|غرام)(?:ين|ان)(?!\p{L})")] private static partial Regex TwoOfLength();
    [GeneratedRegex(@"(?<!\p{L})(?<unit>ثاني[ةه]|دقيق[ةه]|ساع[ةه])\s+واحد[ةه](?!\p{L})")] private static partial Regex OneOfTime();
    [GeneratedRegex(@"(?<!\p{L})نصف\s+(?=(?:ثاني|دقيق|ساع|متر|كيلو))")] private static partial Regex HalfOf();
    // The momentum unit is a product, which the basic reader does not join.
    [GeneratedRegex(@"\G\s*[.·⋅*×]?\s*(?:m|م|متر)\s*(?:/|لكل|في\s+ال|per)\s*(?:s|ث|ثاني[ةه]|second)(?![\p{L}²^])")] private static partial Regex MetrePerSecondAfter();
    [GeneratedRegex(@"\G\s*[.·⋅*×]?\s*(?:s|ث|ثاني[ةه])(?!\p{L})")] private static partial Regex SecondAfter();
    [GeneratedRegex(@"\G\s*(?:%|٪|°|درج[ةه]|degree|percent)")] private static partial Regex OtherMeasure();
    [GeneratedRegex(@"\A\s*(?:إلى|الى|حتى|to|و|and)\s*\z")] private static partial Regex Between();

    private static readonly Dictionary<string, int> Ones = new()
    {
        ["صفر"] = 0, ["واحد"] = 1, ["واحدة"] = 1, ["اثنان"] = 2, ["اثنين"] = 2, ["اثنا"] = 2, ["ثلاث"] = 3, ["أربع"] = 4, ["اربع"] = 4, ["خمس"] = 5, ["ست"] = 6, ["سبع"] = 7, ["ثماني"] = 8, ["ثمان"] = 8, ["تسع"] = 9, ["عشر"] = 10,
        ["zero"] = 0, ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7, ["eight"] = 8, ["nine"] = 9, ["ten"] = 10, ["twelve"] = 12, ["fifteen"] = 15
    };
    private static readonly Dictionary<string, int> Tens = new()
    {
        ["عشر"] = 20, ["ثلاث"] = 30, ["أربع"] = 40, ["اربع"] = 40, ["خمس"] = 50, ["ست"] = 60, ["سبع"] = 70, ["ثمان"] = 80, ["تسع"] = 90,
        ["twenty"] = 20, ["thirty"] = 30, ["forty"] = 40, ["fifty"] = 50, ["sixty"] = 60, ["seventy"] = 70, ["eighty"] = 80, ["ninety"] = 90
    };
    private const string One = @"صفر|واحدة|واحد|اثنان|اثنين|ثلاث|أربع|اربع|خمس|ست|سبع|ثماني|ثمان|تسع|عشر";
    // The parts are tried from long to short: «خمسة وعشرين», «خمسة عشر», «عشرين», «خمسة», «مئة».
    [GeneratedRegex(@"(?<!\p{L})(?:(?:(?<one>" + One + @")[ةه]?\s+و)?(?<ten>عشر|ثلاث|أربع|اربع|خمس|ست|سبع|ثمان|تسع)(?:ون|ين)|(?<teen>اثنا|ثلاث|أربع|اربع|خمس|ست|سبع|ثماني|تسع)[ةه]?\s+عشرة?|(?<hundred>مئة|مائة|مئه|مائه|hundred)|(?<two>مئتين|مئتان|مائتين|مائتان)|(?:ال)?(?<one>" + One + @")[ةه]?" +
        @"|(?<ten>twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety)(?:[-\s](?<one>one|two|three|four|five|six|seven|eight|nine))?|(?<one>zero|one|two|three|four|five|six|seven|eight|nine|ten|twelve|fifteen))(?!\p{L})", RegexOptions.IgnoreCase)]
    private static partial Regex NumberWord();

    /// <summary>The text with ASCII digits, number words as digits and one spelling for each unit. Letters keep their case: "N" and "n" differ.</summary>
    /// <param name="everyWord">True for a student's answer («خمسة»). In a question a number word counts only in front of a unit, so «قوتان» or "one body" is no quantity.</param>
    public static string Plain(string text, bool everyWord = false)
    {
        var plain = ArabicComma().Replace(Marks().Replace(SchoolQuantities.AsciiDigits(text), ""), ".").Replace('\u00A0', ' ').Replace('\u202F', ' ');
        plain = KilometresPerHour().Replace(plain, "km/h");
        plain = NegativeSquare().Replace(plain, "m/s²");
        plain = NegativeOne().Replace(plain, "m/s");
        plain = PerSecondSquared().Replace(plain, "²");
        plain = Cubed().Replace(plain, "³");
        plain = TwoOfTime().Replace(plain, "2 ${unit}ة");
        plain = TwoOfLength().Replace(plain, "2 ${unit}");
        plain = OneOfTime().Replace(plain, "1 ${unit}");
        plain = HalfOf().Replace(plain, "0.5 ");
        return NumberWord().Replace(plain, match => everyWord || CountsAsNumber(plain[(match.Index + match.Length)..]) ? Value(match).ToString(CultureInfo.InvariantCulture) : match.Value);
    }

    private static bool CountsAsNumber(string rest)
    {
        // «من عشرة إلى عشرين مترًا في الثانية»: the unit stands only after the second number.
        var next = Regex.Match(rest, @"\A\s*(?:إلى|الى|to)\s+(?:\d[\d.,]*|\p{L}+)");
        if (next.Success) return true;
        return SchoolQuantities.Read("1" + rest) is [{ Unit.Length: > 0, Index: 0 }, ..];
    }

    private static int Value(Match match)
    {
        int Of(string group, Dictionary<string, int> values) => match.Groups[group].Success ? values.GetValueOrDefault(match.Groups[group].Value.ToLowerInvariant()) : 0;
        if (match.Groups["hundred"].Success) return 100;
        if (match.Groups["two"].Success) return 200;
        if (match.Groups["teen"].Success) return 10 + Of("teen", Ones);
        return Of("ten", Tens) + Of("one", Ones);
    }

    /// <summary>The amounts of a text that went through <see cref="Plain"/>.</summary>
    public static List<Amount> Read(string plain)
    {
        var found = new List<Amount>();
        foreach (var x in SchoolQuantities.Read(plain))
        {
            var (unit, end) = (x.Unit, x.Index + x.Length);
            if (unit == "kg" && MetrePerSecondAfter().Match(plain, end) is { Success: true } momentum) (unit, end) = ("kg·m/s", momentum.Index + momentum.Length);
            else if (unit == "N" && SecondAfter().Match(plain, end) is { Success: true } impulse) (unit, end) = ("N·s", impulse.Index + impulse.Length);
            else if (unit.Length == 0 && OtherMeasure().Match(plain, end) is { Success: true } other) (unit, end) = ("?", other.Index + other.Length);
            found.Add(new((double)x.Value, unit, x.Grouped, x.Index, end));
        }
        // "from 2 to 6 m/s": the first number has the unit of the second.
        for (var i = found.Count - 2; i >= 0; i--)
            if (found[i].Unit.Length == 0 && Between().IsMatch(plain[found[i].End..found[i + 1].Index])) found[i] = found[i] with { Unit = found[i + 1].Unit };
        return found;
    }

    /// <summary>The value in another unit of the same quantity, or null when the units do not measure the same thing.</summary>
    public static double? Convert(double value, string from, string to)
    {
        if (from == to) return value;
        if (from.Length == 0 || to.Length == 0 || !ScientificCalculator.TryConvert(1, from, to, out var one)) return null;
        return value * (double)one.Value;
    }

    /// <summary>A number as a student reads it: "1", "33.333", "5 × 10^-7".</summary>
    public static string Show(double value)
    {
        if (value == 0) return "0";
        var size = Math.Abs(value);
        if (size is >= 0.01 and < 1e9) return value.ToString(size < 1 ? "0.#####" : "0.###", CultureInfo.InvariantCulture);
        var power = (int)Math.Floor(Math.Log10(size));
        return $"{(value / Math.Pow(10, power)).ToString("0.###", CultureInfo.InvariantCulture)} × 10^{power}";
    }

    public static string Show(double value, string unit) => unit.Length == 0 ? Show(value) : Show(value) + " " + unit;
}
