using System.Globalization;
using System.Numerics;

namespace Orbit.Ai.Calculation;

/// <summary>An exact fraction, so that 1/3 × 3 is 1 and a school answer is right or wrong without a rounding question.</summary>
public readonly record struct Rational : IComparable<Rational>
{
    public BigInteger Top { get; }
    private readonly BigInteger _bottom;
    public BigInteger Bottom => _bottom.IsZero ? BigInteger.One : _bottom;   // default(Rational) is 0

    public Rational(BigInteger top, BigInteger bottom)
    {
        if (bottom.IsZero) throw new DivideByZeroException();
        var common = BigInteger.GreatestCommonDivisor(top, bottom) * bottom.Sign;
        (Top, _bottom) = (top / common, bottom / common);
    }

    public static Rational Of(BigInteger value) => new(value, 1);
    public bool IsZero => Top.IsZero;
    public static Rational operator +(Rational a, Rational b) => new(a.Top * b.Bottom + b.Top * a.Bottom, a.Bottom * b.Bottom);
    public static Rational operator -(Rational a, Rational b) => new(a.Top * b.Bottom - b.Top * a.Bottom, a.Bottom * b.Bottom);
    public static Rational operator *(Rational a, Rational b) => new(a.Top * b.Top, a.Bottom * b.Bottom);
    public static Rational operator /(Rational a, Rational b) => new(a.Top * b.Bottom, a.Bottom * b.Top);
    public static Rational operator -(Rational a) => new(-a.Top, a.Bottom);
    public int CompareTo(Rational other) => (Top * other.Bottom).CompareTo(other.Top * Bottom);
    public bool Equals(Rational other) => Top == other.Top && Bottom == other.Bottom;
    public override int GetHashCode() => HashCode.Combine(Top, Bottom);

    /// <summary>A number written with ASCII digits and an optional decimal point.</summary>
    public static Rational? Read(string number)
    {
        var parts = number.Split('.');
        return parts.Length <= 2 && BigInteger.TryParse(string.Concat(parts), NumberStyles.None, CultureInfo.InvariantCulture, out var digits)
            ? new(digits, BigInteger.Pow(10, parts.Length == 2 ? parts[1].Length : 0)) : null;
    }

    /// <summary>The square root when it is a fraction itself (√25, √(9/4)), otherwise null.</summary>
    public Rational? Root()
    {
        static BigInteger? Whole(BigInteger value)
        {
            if (value.Sign < 0 || value > new BigInteger(1e15)) return null;
            var root = new BigInteger(Math.Round(Math.Sqrt((double)value)));
            return root * root == value ? root : null;
        }
        return Whole(Top) is { } top && Whole(Bottom) is { } bottom ? new(top, bottom) : null;
    }

    public override string ToString() => Bottom.IsOne ? Top.ToString(CultureInfo.InvariantCulture)
        : string.Create(CultureInfo.InvariantCulture, $"{Top}/{Bottom}");
}
