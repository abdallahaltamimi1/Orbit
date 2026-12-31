using System.Text.RegularExpressions;

namespace Orbit.Ai.Calculation;

/// <summary>
/// An equation as a school text writes it: "2x + 3 = 11", "x = 8 / 2 = 4", "3² + 4² = 25", «س + ٣ = ٧». Both sides are read as polynomials in at most one
/// unknown with exact fractions, so ORBIT can solve it, put a value into it, or say that a calculation is wrong. Nothing is guessed: two unknowns, a unit,
/// a function or a sign it does not know make the text unreadable (null), and other checks decide.
/// </summary>
public sealed partial class AlgebraicEquation
{
    private readonly IReadOnlyList<Rational[]> _sides;   // [constant, x, x², ...]
    private readonly bool _rounded;

    /// <summary>The unknown, or null for a calculation with numbers only.</summary>
    public char? Unknown { get; }
    public string Text { get; }
    public int Index { get; }
    private AlgebraicEquation(string text, int index, char? unknown, IReadOnlyList<Rational[]> sides, bool rounded) => (Text, Index, Unknown, _sides, _rounded) = (text, index, unknown, sides, rounded);

    // Letters that schools use for an unknown and that are no unit. "m", "s" and "g" after a number are units, so they are never read as an unknown.
    private const string Unknowns = "xyznabcسصعن";
    [GeneratedRegex(@"(?:[\d.+\-−–×*·÷/^²³√()=\s]|(?<!\p{L})[" + Unknowns + @"](?!\p{L}))+")] private static partial Regex Run();
    [GeneratedRegex(@"(?<=\d\s?)[xX](?=\s?\d)")] private static partial Regex TimesLetter();
    [GeneratedRegex(@"\G\s*[\p{L}°Ω%]+")] private static partial Regex WordAfter();
    [GeneratedRegex(@"(?<=\d)\s+a\s+$")] private static partial Regex Article();
    [GeneratedRegex(@"[\p{L}\d°%]$")] private static partial Regex WordBefore();

    /// <summary>Every equation in a text that can be read whole.</summary>
    public static IReadOnlyList<AlgebraicEquation> Find(string text)
    {
        var plain = TimesLetter().Replace(SchoolQuantities.AsciiDigits(text), "×");
        var found = new List<AlgebraicEquation>();
        foreach (Match run in Run().Matches(plain))
        {
            if (!run.Value.Contains('=')) continue;
            // "= 6 V", "5 N + 3 N = 8 N", "10% = 3": a number with a unit is a quantity and is checked with its unit elsewhere.
            if (WordAfter().Match(plain, run.Index + run.Length) is { Success: true } after && (after.Value.Trim() is "%" or "°" || SchoolQuantities.Unit(after.Value.Trim()) is not null)) continue;
            // A sign after a word may belong to a quantity in front of it ("5 N - 3 = ..."), and "v2 = 4" is a name with a number.
            if (WordBefore().IsMatch(plain[..run.Index]) && (!char.IsWhiteSpace(run.Value[0]) || "+-−–×*·÷/^=".Contains(run.Value.Trim()[0]))) continue;
            // "Is x = 2 a solution ...": an article in front of a word is no unknown.
            var part = (WordAfter().IsMatch(plain, run.Index + run.Length) ? Article().Replace(run.Value, "") : run.Value).Trim().TrimEnd('.').Trim();
            if (part.StartsWith('(') && part.EndsWith(')') && Read(part) is null) part = part[1..^1];
            else if (part.EndsWith(')') && part.Count(x => x == ')') > part.Count(x => x == '(')) part = part[..^1];
            else if (part.StartsWith('(') && part.Count(x => x == '(') > part.Count(x => x == ')')) part = part[1..];
            if (Read(part, run.Index) is { } equation) found.Add(equation);
        }
        return found;
    }

    /// <summary>The text as one equation, or null.</summary>
    public static AlgebraicEquation? Read(string text, int index = 0)
    {
        var plain = TimesLetter().Replace(SchoolQuantities.AsciiDigits(text), "×");
        if (plain.Length > 160) return null;
        var parser = new Parser();
        try
        {
            var sides = plain.Split('=').Select(parser.Side).ToList();
            return sides.Count < 2 ? null : new(text.Trim(), index, parser.Unknown, sides, plain.Contains('.'));
        }
        catch (Exception x) when (x is FormatException or DivideByZeroException) { return null; }
    }

    /// <summary>A value: "4", "x = 4", "2/5", "-3". The unknown is null when none is written.</summary>
    public static (char? Unknown, Rational Value)? Value(string text)
    {
        var plain = SchoolQuantities.AsciiDigits(text).Trim().TrimEnd('.', '،', ',');
        if (Read(plain) is { Unknown: { } unknown } equation) return equation.Solved is { } value ? (unknown, value) : null;
        if (plain.Contains('=') || plain.Length is 0 or > 40) return null;
        var parser = new Parser();
        try { return parser.Side(plain) is { Length: 1 } side && parser.Unknown is null ? (null, side[0]) : null; }
        catch (Exception x) when (x is FormatException or DivideByZeroException) { return null; }
    }

    /// <summary>The value when the equation only states it ("x = 4", "x = 8 / 2 = 4"); null for one that still has to be solved.</summary>
    public Rational? Solved => Unknown is not null && _sides[0] is [var constant, var one] && constant.IsZero && one == Rational.Of(1) && _sides.Skip(1).All(x => x.Length == 1) && _sides.Skip(1).Distinct(Same.Instance).Count() == 1
        ? _sides[1][0] : null;

    /// <summary>The coefficient and the constant of "2x + 3 = 11" as it is written. Null for every other form, where the words can mean several numbers.</summary>
    public (Rational Coefficient, Rational Constant)? Parts => Unknown is { } unknown && _sides is [[var constant, var coefficient], [_]] && !constant.IsZero && !Text.Contains('(') && Text.Count(x => x == unknown) == 1 ? (coefficient, constant) : null;

    /// <summary>Whether a calculation with numbers only is right. Null when the equation has an unknown.</summary>
    public bool? IsRight => Unknown is not null ? null : _sides.Zip(_sides.Skip(1)).All(x => Close(x.First[0], x.Second[0]));

    /// <summary>All values that make every "=" right, or null when ORBIT cannot name them (no unknown, any number is right, a root that is no fraction).</summary>
    public IReadOnlyList<Rational>? Solutions()
    {
        if (Unknown is null) return null;
        List<Rational>? all = null;
        foreach (var (left, right) in _sides.Zip(_sides.Skip(1)))
        {
            var one = Zeros(Minus(left, right));
            if (one is null) return null;
            all = all is null ? one : all.Intersect(one).ToList();
        }
        return all;
    }

    /// <summary>The value of the first side when the unknown has this value.</summary>
    public Rational SideAt(Rational value) => _sides[0].Reverse().Aggregate(default(Rational), (sum, x) => sum * value + x);

    private static List<Rational>? Zeros(Rational[] p)
    {
        if (p.Length == 1) return p[0].IsZero ? null : [];
        if (p.Length == 2) return [-p[0] / p[1]];
        if (p.Length != 3) return null;
        var under = p[1] * p[1] - Rational.Of(4) * p[2] * p[0];
        if (under.Top.Sign < 0) return [];
        if (under.Root() is not { } root) return null;
        return new[] { (-p[1] - root) / (Rational.Of(2) * p[2]), (-p[1] + root) / (Rational.Of(2) * p[2]) }.Distinct().ToList();
    }

    // Exact numbers must be equal. A written decimal ("10 ÷ 3 = 3.33") may be rounded.
    private bool Close(Rational a, Rational b)
    {
        if (a == b) return true;
        if (!_rounded) return false;
        var (difference, size) = (a - b, a);
        return Math.Abs((double)difference.Top / (double)difference.Bottom) <= 0.005 * Math.Abs((double)size.Top / (double)size.Bottom);
    }

    private sealed class Same : IEqualityComparer<Rational[]>
    {
        public static readonly Same Instance = new();
        public bool Equals(Rational[]? a, Rational[]? b) => a!.SequenceEqual(b!);
        public int GetHashCode(Rational[] x) => x.Aggregate(0, HashCode.Combine);
    }

    // ---- Polynomials ------------------------------------------------------------------------------------------------------------------------

    private const int MaxDegree = 6;
    private static Rational[] Trimmed(Rational[] p) { var n = p.Length; while (n > 1 && p[n - 1].IsZero) n--; return p[..n]; }
    private static Rational[] Plus(Rational[] a, Rational[] b) => Trimmed([.. Enumerable.Range(0, Math.Max(a.Length, b.Length)).Select(i => a.ElementAtOrDefault(i) + b.ElementAtOrDefault(i))]);
    private static Rational[] Minus(Rational[] a, Rational[] b) => Plus(a, [.. b.Select(x => -x)]);
    private static Rational[] Times(Rational[] a, Rational[] b)
    {
        if (a.Length + b.Length - 2 > MaxDegree) throw new FormatException();
        var result = new Rational[a.Length + b.Length - 1];
        for (var i = 0; i < a.Length; i++) for (var j = 0; j < b.Length; j++) result[i + j] += a[i] * b[j];
        return Trimmed(result);
    }

    /// <summary>A small recursive descent parser: sums of products of powers. It reads one side after the other and remembers the unknown.</summary>
    private sealed class Parser
    {
        private string _text = "";
        private int _at;
        public char? Unknown { get; private set; }

        public Rational[] Side(string text)
        {
            (_text, _at) = (text, 0);
            var value = Sum();
            if (Next() != '\0') throw new FormatException();
            return value;
        }

        private char Next()
        {
            while (_at < _text.Length && char.IsWhiteSpace(_text[_at])) _at++;
            return _at < _text.Length ? _text[_at] : '\0';
        }

        private Rational[] Sum()
        {
            var value = Product();
            while (true)
            {
                switch (Next())
                {
                    case '+': _at++; value = Plus(value, Product()); break;
                    case '-' or '−' or '–': _at++; value = Minus(value, Product()); break;
                    default: return value;
                }
            }
        }

        private Rational[] Product()
        {
            var value = Signed();
            while (true)
            {
                var next = Next();
                if (next is '×' or '*' or '·') { _at++; value = Times(value, Signed()); }
                else if (next is '÷' or '/')
                {
                    _at++;
                    if (Signed() is not [var by]) throw new FormatException();
                    // "1 / 2x" is written for two different things.
                    if (Next() is var after && (after == '(' || Unknowns.Contains(after))) throw new FormatException();
                    value = [.. value.Select(x => x / by)];
                }
                // Side by side: "2x", "3(x + 1)". Two numbers side by side are no product.
                else if (next is '(' or '√' || next != '\0' && Unknowns.Contains(next)) value = Times(value, Power());
                else return value;
            }
        }

        private Rational[] Signed()
        {
            if (Next() is '-' or '−' or '–') { _at++; return [.. Signed().Select(x => -x)]; }
            return Power();
        }

        private Rational[] Power()
        {
            var value = Atom();
            var next = Next();
            var power = next == '²' ? 2 : next == '³' ? 3 : 1;
            if (power > 1) _at++;
            else if (next == '^')
            {
                _at++;
                if (!char.IsAsciiDigit(Next())) throw new FormatException();
                power = _text[_at++] - '0';
            }
            var result = power == 0 ? [Rational.Of(1)] : value;
            for (var i = 1; i < power; i++) result = Times(result, value);
            return result;
        }

        private Rational[] Atom()
        {
            var next = Next();
            if (next == '(')
            {
                _at++;
                var inside = Sum();
                if (Next() != ')') throw new FormatException();
                _at++;
                return inside;
            }
            if (next == '√') { _at++; return Atom() is [var under] && under.Root() is { } root ? [root] : throw new FormatException(); }
            if (next != '\0' && Unknowns.Contains(next))
            {
                if (Unknown is { } known && known != next) throw new FormatException();
                (Unknown, _at) = (next, _at + 1);
                return [default, Rational.Of(1)];
            }
            var from = _at;
            while (_at < _text.Length && (char.IsAsciiDigit(_text[_at]) || _text[_at] == '.' && _at + 1 < _text.Length && char.IsAsciiDigit(_text[_at + 1]))) _at++;
            return from < _at && Rational.Read(_text[from.._at]) is { } number ? [number] : throw new FormatException();
        }
    }
}
