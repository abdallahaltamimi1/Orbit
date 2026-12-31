using System.Globalization;
using System.Text;

namespace Orbit.Ai.Calculation;

public sealed record CalculationResult(decimal Value, string Unit, string Trace);

/// <summary>
/// Deterministic, allowlisted arithmetic and SI conversion. It never executes model text as code.
/// Unsupported units, dimensions and expressions return false instead of a guessed answer.
/// </summary>
public static class ScientificCalculator
{
    private readonly record struct Dimension(int Length, int Mass, int Time, int Current, int Temperature,
        int Amount, int Light)
    {
        public static Dimension operator +(Dimension a, Dimension b) => new(a.Length + b.Length, a.Mass + b.Mass,
            a.Time + b.Time, a.Current + b.Current, a.Temperature + b.Temperature,
            a.Amount + b.Amount, a.Light + b.Light);
        public Dimension Scale(int power) => new(Length * power, Mass * power, Time * power, Current * power,
            Temperature * power, Amount * power, Light * power);
    }

    private readonly record struct Unit(decimal Factor, Dimension Dimension);
    private static readonly Dimension Length = new(1, 0, 0, 0, 0, 0, 0);
    private static readonly Dimension Mass = new(0, 1, 0, 0, 0, 0, 0);
    private static readonly Dimension Time = new(0, 0, 1, 0, 0, 0, 0);

    private static readonly Dictionary<string, Unit> Units = new(StringComparer.Ordinal)
    {
        ["m"] = new(1, Length), ["kg"] = new(1, Mass), ["g"] = new(0.001m, Mass),
        ["s"] = new(1, Time), ["min"] = new(60, Time), ["h"] = new(3600, Time),
        ["A"] = new(1, new(0, 0, 0, 1, 0, 0, 0)),
        ["K"] = new(1, new(0, 0, 0, 0, 1, 0, 0)),
        ["mol"] = new(1, new(0, 0, 0, 0, 0, 1, 0)),
        ["cd"] = new(1, new(0, 0, 0, 0, 0, 0, 1)),
        ["Hz"] = new(1, new(0, 0, -1, 0, 0, 0, 0)),
        ["N"] = new(1, new(1, 1, -2, 0, 0, 0, 0)),
        ["J"] = new(1, new(2, 1, -2, 0, 0, 0, 0)),
        ["W"] = new(1, new(2, 1, -3, 0, 0, 0, 0)),
        ["Pa"] = new(1, new(-1, 1, -2, 0, 0, 0, 0)),
        ["L"] = new(0.001m, new(3, 0, 0, 0, 0, 0, 0)),
        ["V"] = new(1, new(2, 1, -3, -1, 0, 0, 0)),
        ["Ω"] = new(1, new(2, 1, -3, -2, 0, 0, 0))
    };

    // SI prefix definitions are standards, not values taken from one textbook.
    private static readonly Dictionary<string, decimal> Prefixes = new(StringComparer.Ordinal)
    {
        ["P"] = 1000000000000000m, ["T"] = 1000000000000m, ["G"] = 1000000000m,
        ["M"] = 1000000m, ["k"] = 1000m, ["h"] = 100m, ["da"] = 10m,
        ["d"] = 0.1m, ["c"] = 0.01m, ["m"] = 0.001m, ["µ"] = 0.000001m,
        ["μ"] = 0.000001m, ["n"] = 0.000000001m, ["p"] = 0.000000000001m,
        ["f"] = 0.000000000000001m
    };

    public static bool TryConvert(decimal value, string from, string to, out CalculationResult result)
    {
        result = new CalculationResult(0, "", "");
        if (!TryParseUnit(from, out var source) || !TryParseUnit(to, out var target) ||
            source.Dimension != target.Dimension) return false;
        try
        {
            // Composite factors such as km/h contain repeating decimal quotients.
            // Round to 18 significant figures, preserving very small valid quantities.
            var raw = checked(value * source.Factor / target.Factor);
            if (value != 0 && raw == 0) return false;
            if (!TryRoundSignificant(raw, 18, out var converted)) return false;
            result = new CalculationResult(converted, to,
                $"{value.ToString(CultureInfo.InvariantCulture)} {from} × {source.Factor.ToString(CultureInfo.InvariantCulture)} / {target.Factor.ToString(CultureInfo.InvariantCulture)} = {converted.ToString(CultureInfo.InvariantCulture)} {to}");
            return true;
        }
        catch (OverflowException) { return false; }
        catch (DivideByZeroException) { return false; }
    }

    public static int CountSignificantFigures(string number)
    {
        var value = Normalize(number).Trim();
        var exponent = value.IndexOfAny(['e', 'E']);
        if (exponent >= 0) value = value[..exponent];
        var timesTen = value.IndexOf("*10^", StringComparison.Ordinal);
        if (timesTen >= 0) value = value[..timesTen];
        if (value.StartsWith('+') || value.StartsWith('-')) value = value[1..];
        if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _)) return 0;
        var decimalPoint = value.Contains('.');
        var digits = value.Replace(".", "").TrimStart('0');
        if (!decimalPoint) digits = digits.TrimEnd('0');
        return Math.Max(1, digits.Length);
    }

    public static bool TryRoundSignificant(decimal value, int figures, out decimal rounded)
    {
        rounded = 0;
        if (figures is < 1 or > 28) return false;
        if (value == 0) return true;
        try
        {
            var magnitude = Math.Abs(value);
            var exponent = 0;
            while (magnitude >= 10) { magnitude /= 10; exponent++; }
            while (magnitude < 1) { magnitude *= 10; exponent--; }
            var places = figures - 1 - exponent;
            rounded = places >= 0
                ? decimal.Round(value, Math.Min(places, 28), MidpointRounding.AwayFromZero)
                : checked(decimal.Round(value / Pow(10, -places), 0, MidpointRounding.AwayFromZero) * Pow(10, -places));
            return true;
        }
        catch (OverflowException) { return false; }
    }

    public static bool TryEvaluate(string expression, out decimal value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(expression) || expression.Length > 120) return false;
        try
        {
            var parser = new ArithmeticParser(Normalize(expression));
            value = parser.Parse();
            return true;
        }
        catch (FormatException) { return false; }
        catch (OverflowException) { return false; }
        catch (DivideByZeroException) { return false; }
    }

    private static bool TryParseUnit(string text, out Unit unit)
    {
        unit = new Unit(1, new Dimension());
        var normalized = Normalize(text).Replace(" ", "");
        var at = 0;
        var sign = 1;
        try
        {
            while (at < normalized.Length)
            {
                if (normalized[at] is '*' or '·' or '.') { sign = 1; at++; continue; }
                if (normalized[at] == '/') { sign = -1; at++; continue; }
                var start = at;
                while (at < normalized.Length && (char.IsLetter(normalized[at]) || normalized[at] is 'µ' or 'μ')) at++;
                if (at == start) return false;
                var symbol = normalized[start..at];
                if (!TrySingleUnit(symbol, out var part)) return false;
                var power = 1;
                if (at < normalized.Length && normalized[at] == '^')
                {
                    at++;
                    var powerStart = at;
                    if (at < normalized.Length && normalized[at] is '+' or '-') at++;
                    while (at < normalized.Length && char.IsDigit(normalized[at])) at++;
                    if (!int.TryParse(normalized[powerStart..at], NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out power) || Math.Abs(power) > 12) return false;
                }
                power *= sign;
                unit = new Unit(checked(unit.Factor * Pow(part.Factor, power)),
                    unit.Dimension + part.Dimension.Scale(power));
                if (unit.Factor == 0) return false;
            }
            return text.Length > 0;
        }
        catch (OverflowException) { return false; }
        catch (DivideByZeroException) { return false; }
    }

    private static bool TrySingleUnit(string symbol, out Unit unit)
    {
        if (Units.TryGetValue(symbol, out unit)) return true;
        foreach (var prefix in Prefixes.Keys.OrderByDescending(key => key.Length))
        {
            if (!symbol.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var baseSymbol = symbol[prefix.Length..];
            if (!Units.TryGetValue(baseSymbol, out var baseUnit) || baseSymbol is "kg" or "min" or "h") continue;
            unit = new Unit(Prefixes[prefix] * baseUnit.Factor, baseUnit.Dimension);
            return true;
        }
        unit = default;
        return false;
    }

    private static decimal Pow(decimal value, int power)
    {
        var result = 1m;
        for (var i = 0; i < Math.Abs(power); i++) result = checked(result * value);
        if (result == 0) throw new OverflowException("Unit factor underflowed decimal precision.");
        return power < 0 ? 1m / result : result;
    }

    private static string Normalize(string text)
    {
        const string superscript = "⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻";
        const string regular = "0123456789+-";
        var result = new StringBuilder();
        var inScript = false;
        foreach (var ch in text)
        {
            var scriptIndex = superscript.IndexOf(ch);
            if (scriptIndex >= 0)
            {
                if (!inScript) result.Append('^');
                result.Append(regular[scriptIndex]);
                inScript = true;
                continue;
            }
            inScript = false;
            if (ch is >= '٠' and <= '٩') result.Append((char)('0' + ch - '٠'));
            else if (ch is >= '۰' and <= '۹') result.Append((char)('0' + ch - '۰'));
            else result.Append(ch switch { '٫' => '.', '٬' => '\0', '×' => '*', '÷' => '/', '−' => '-', _ => ch });
        }
        return result.ToString().Replace("\0", "");
    }

    private sealed class ArithmeticParser(string expression)
    {
        private int _at;

        public decimal Parse()
        {
            var value = Expression();
            SkipSpaces();
            if (_at != expression.Length) throw new FormatException();
            return value;
        }

        private decimal Expression()
        {
            var value = Term();
            while (true)
            {
                SkipSpaces();
                if (Take('+')) value = checked(value + Term());
                else if (Take('-')) value = checked(value - Term());
                else return value;
            }
        }

        private decimal Term()
        {
            var value = Factor();
            while (true)
            {
                SkipSpaces();
                if (Take('*')) value = checked(value * Factor());
                else if (Take('/')) value = checked(value / Factor());
                else return value;
            }
        }

        private decimal Factor()
        {
            SkipSpaces();
            if (Take('+')) return Factor();
            if (Take('-')) return checked(-Factor());
            decimal value;
            if (Take('('))
            {
                value = Expression();
                if (!Take(')')) throw new FormatException();
            }
            else
            {
                var start = _at;
                while (_at < expression.Length && (char.IsDigit(expression[_at]) || expression[_at] == '.')) _at++;
                if (_at < expression.Length && expression[_at] is 'e' or 'E')
                {
                    _at++;
                    if (_at < expression.Length && expression[_at] is '+' or '-') _at++;
                    var exponentStart = _at;
                    while (_at < expression.Length && char.IsDigit(expression[_at])) _at++;
                    if (exponentStart == _at) throw new FormatException();
                }
                if (start == _at || !decimal.TryParse(expression[start.._at], NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out value))
                {
                    if (!decimal.TryParse(expression[start.._at], NumberStyles.Float,
                        CultureInfo.InvariantCulture, out value)) throw new FormatException();
                }
            }
            if (Take('^'))
            {
                var start = _at;
                if (_at < expression.Length && expression[_at] is '+' or '-') _at++;
                while (_at < expression.Length && char.IsDigit(expression[_at])) _at++;
                if (!int.TryParse(expression[start.._at], NumberStyles.Integer, CultureInfo.InvariantCulture,
                    out var power) || Math.Abs(power) > 12) throw new FormatException();
                value = Pow(value, power);
            }
            return value;
        }

        private void SkipSpaces() { while (_at < expression.Length && char.IsWhiteSpace(expression[_at])) _at++; }
        private bool Take(char value)
        {
            SkipSpaces();
            if (_at >= expression.Length || expression[_at] != value) return false;
            _at++;
            return true;
        }
    }
}
